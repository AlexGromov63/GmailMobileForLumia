using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Windows.Security.Credentials;
using Windows.Storage;

namespace GmailMobile.Services
{
    /// <summary>
    /// Distinguishes a confirmed removal from a vault read outage, a removal
    /// that left a matching credential behind, and an absent match. AuthService
    /// uses this to decide whether a tombstone is needed without treating a
    /// pre-read outage as a deletion attempt.
    /// </summary>
    internal enum CredentialRemovalStatus
    {
        NotFound,
        Removed,
        ReadFailed,
        RemovalFailed
    }

    /// <summary>
    /// One authoritative vault enumeration. <see cref="Addresses"/> lists every
    /// saved account name (picker display never depends on secret readability);
    /// <see cref="Accounts"/> lists only credentials whose secret could be read
    /// and are therefore usable for IMAP. <see cref="ReadFailed"/> marks an
    /// authoritative vault read error, which must never be treated as an empty
    /// or wiped locker.
    /// </summary>
    internal sealed class VaultSnapshot
    {
        internal VaultSnapshot(List<MailAccount> accounts, List<string> addresses, bool readFailed)
        {
            Accounts = accounts;
            Addresses = addresses;
            ReadFailed = readFailed;
        }

        /// <summary>Secret-readable accounts, sorted by normalized address.</summary>
        internal List<MailAccount> Accounts { get; }

        /// <summary>Every saved account name (superset of Accounts), sorted by
        /// normalized address. Treat both lists as read-only.</summary>
        internal List<string> Addresses { get; }

        /// <summary>True when the locker could not be read authoritatively.</summary>
        internal bool ReadFailed { get; }
    }

    /// <summary>
    /// Thread-safe storage for saved Gmail credentials and the active-account
    /// preference. Passwords live only in the Windows PasswordVault. Local
    /// settings persist just the active address, never a password.
    ///
    /// All vault and settings operations take <see cref="SyncRoot"/>. AuthService
    /// uses the same lock for state transitions, so a vault change and the
    /// matching Current/active-address change are atomic. Monitor locking is
    /// reentrant, so AuthService may call these methods while holding the lock.
    /// </summary>
    internal static class AccountStore
    {
        internal static readonly object SyncRoot = new object();

        internal const string Resource = "GmailMobile.IMAP";
        internal const string LegacyResource = "GmailMobile";

        // ERROR_NOT_FOUND: the real locker throws exactly this HRESULT for an
        // empty credential store. It is a normal state, never a read failure.
        internal const int EmptyVaultHResult = unchecked((int)0x80070490);

        // LocalSettings key for the active account address only (no secret).
        private const string ActiveAddressKey = "GmailMobile.ActiveAccount.Address";

        // Exact-credential tombstones: normalized account key + SHA-256 of the
        // secret, one per line. Never stores a raw password; the in-memory set
        // mirrors LocalSettings and keeps protection when a settings write is
        // temporarily unavailable.
        private const string TombstonesKey = "GmailMobile.CredentialTombstones";
        private static readonly HashSet<string> Tombstones =
            new HashSet<string>(StringComparer.Ordinal);
        private static bool tombstonesLoaded;

        internal static string NormalizeKey(string address)
        {
            if (string.IsNullOrWhiteSpace(address)) return null;
            return address.Trim().ToLowerInvariant();
        }

        internal static bool IsSameAccount(string first, string second)
        {
            var firstKey = NormalizeKey(first);
            return firstKey != null && firstKey == NormalizeKey(second);
        }

        private static string SecretHash(string secret)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(secret ?? string.Empty));
                return BitConverter.ToString(hash).Replace("-", "");
            }
        }

        private static string TombstoneId(string key, string secret) =>
            key + "|" + SecretHash(secret);

        private static string SignOutTombstoneId(string key, string secret) =>
            key + "|signout|" + SecretHash(secret);

        // Caller must hold SyncRoot. A failed initial read is not a loaded,
        // empty marker set: callers fail closed and a later operation retries.
        private static bool EnsureTombstonesLoadedLocked()
        {
            if (tombstonesLoaded) return true;
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                if (values == null) return false;
                var loaded = new HashSet<string>(StringComparer.Ordinal);
                if (values.ContainsKey(TombstonesKey))
                {
                    var raw = values[TombstonesKey] as string;
                    if (!string.IsNullOrEmpty(raw))
                    {
                        string[] entries = raw.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        foreach (var rawEntry in entries)
                        {
                            var entry = rawEntry.Trim();
                            int separator = entry.IndexOf('|');
                            if (separator <= 0 || separator >= entry.Length - 1) continue;
                            loaded.Add(entry);
                        }
                    }
                }
                Tombstones.Clear();
                Tombstones.UnionWith(loaded);
                tombstonesLoaded = true;
                return true;
            }
            catch (Exception ex)
            {
                tombstonesLoaded = false;
                PlatformDiagnostics.Failure("credential tombstone read", ex);
                return false;
            }
        }

        // Caller must hold SyncRoot. Durability is explicit: callers must not
        // complete a removal that still needs this marker when saving fails.
        private static bool SaveTombstonesLocked()
        {
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                if (values == null) return false;
                if (Tombstones.Count == 0)
                {
                    if (values.ContainsKey(TombstonesKey)) values.Remove(TombstonesKey);
                    return true;
                }
                var sorted = new List<string>(Tombstones);
                sorted.Sort(StringComparer.Ordinal);
                values[TombstonesKey] = string.Join("\n", sorted.ToArray());
                return true;
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("credential tombstone write", ex);
                return false;
            }
        }

        // Caller must hold SyncRoot.
        private static bool IsTombstonedLocked(string key, string secret)
        {
            if (key == null) return false;
            if (!EnsureTombstonesLoadedLocked()) return true;
            return Tombstones.Contains(TombstoneId(key, secret)) ||
                Tombstones.Contains(SignOutTombstoneId(key, secret));
        }

        // Caller must hold SyncRoot.
        private static bool HasTombstoneForKeyLocked(string key)
        {
            if (key == null) return false;
            if (!EnsureTombstonesLoadedLocked()) return true;
            var prefix = key + "|";
            foreach (var entry in Tombstones)
                if (entry.StartsWith(prefix, StringComparison.Ordinal)) return true;
            return false;
        }

        internal static bool IsTombstoned(string address, string password)
        {
            var key = NormalizeKey(address);
            if (key == null) return false;
            lock (SyncRoot) { return IsTombstonedLocked(key, password); }
        }

        internal static bool HasTombstoneForKey(string address)
        {
            var key = NormalizeKey(address);
            if (key == null) return false;
            lock (SyncRoot) { return HasTombstoneForKeyLocked(key); }
        }

        private static bool AddMarker(string address, string password, bool signOut)
        {
            var key = NormalizeKey(address);
            if (key == null) return false;
            lock (SyncRoot)
            {
                if (!EnsureTombstonesLoadedLocked()) return false;
                string marker = signOut ? SignOutTombstoneId(key, password) : TombstoneId(key, password);
                if (Tombstones.Contains(marker)) return true;
                Tombstones.Add(marker);
                if (SaveTombstonesLocked()) return true;
                // Do not pretend an in-memory-only marker is durable. A caller
                // can abort the auth transition without hiding its still-active
                // account from this session's enumeration.
                Tombstones.Remove(marker);
                return false;
            }
        }

        internal static bool AddTombstone(string address, string password) =>
            AddMarker(address, password, false);

        internal static bool AddSignOutTombstone(string address, string password) =>
            AddMarker(address, password, true);

        internal static bool IsRejectedTombstoned(string address, string password)
        {
            var key = NormalizeKey(address);
            if (key == null) return false;
            lock (SyncRoot)
            {
                if (!EnsureTombstonesLoadedLocked()) return true;
                return Tombstones.Contains(TombstoneId(key, password));
            }
        }

        internal static void ClearTombstonesForKey(string address)
        {
            var key = NormalizeKey(address);
            if (key == null) return;
            lock (SyncRoot)
            {
                if (!EnsureTombstonesLoadedLocked()) return;
                var prefix = key + "|";
                var removed = new List<string>();
                foreach (var entry in Tombstones)
                    if (entry.StartsWith(prefix, StringComparison.Ordinal)) removed.Add(entry);
                if (removed.Count == 0) return;
                foreach (var entry in removed) Tombstones.Remove(entry);
                // A failed clear stays cleared for this explicitly verified
                // session. The old persisted marker merely fails closed on the
                // next launch instead of disabling the current account now.
                SaveTombstonesLocked();
            }
        }

        /// <summary>Test-only isolation: clears persisted and in-memory tombstones.</summary>
        internal static void ResetTombstonesForTests()
        {
            lock (SyncRoot)
            {
                Tombstones.Clear();
                tombstonesLoaded = true;
                try
                {
                    var values = ApplicationData.Current.LocalSettings.Values;
                    if (values != null && values.ContainsKey(TombstonesKey))
                        values.Remove(TombstonesKey);
                }
                catch (Exception) { }
            }
        }

        /// <summary>Test-only: re-reads the persisted tombstone set.</summary>
        internal static void ReloadTombstonesForTests()
        {
            lock (SyncRoot)
            {
                Tombstones.Clear();
                tombstonesLoaded = false;
                EnsureTombstonesLoadedLocked();
            }
        }

        /// <summary>
        /// Loads every saved account with a readable secret (primary resource
        /// first, legacy resource migrated when possible), deduplicated by
        /// normalized address and sorted deterministically. A transient vault
        /// read error yields an empty list instead of throwing on the startup
        /// path; use <see cref="ReadVault"/> when the error must be told apart
        /// from an empty locker.
        /// </summary>
        internal static List<MailAccount> LoadAll()
        {
            return TryLoadAll(out List<MailAccount> accounts)
                ? accounts : new List<MailAccount>();
        }

        /// <summary>
        /// Secret-bearing enumeration for sync/switch. Returns false only for
        /// an authoritative vault read error (never for an empty locker, which
        /// yields a true result with an empty list). Credentials whose secret
        /// cannot be read are excluded here but still appear in
        /// <see cref="VaultSnapshot.Addresses"/> for the picker.
        /// </summary>
        internal static bool TryLoadAll(out List<MailAccount> accounts)
        {
            VaultSnapshot snapshot = ReadVault();
            accounts = snapshot.Accounts;
            return !snapshot.ReadFailed;
        }

        /// <summary>
        /// Single authoritative vault enumeration behind every account read.
        /// Only HRESULT 0x80070490 means an empty locker; any other
        /// <see cref="PasswordVault.RetrieveAll"/> failure is a real read error
        /// reported through <see cref="VaultSnapshot.ReadFailed"/>, so callers
        /// can keep their last known state instead of treating the locker as
        /// wiped. A failed read never destroys entries or crashes startup.
        /// </summary>
        internal static VaultSnapshot ReadVault()
        {
            lock (SyncRoot)
            {
                var vault = new PasswordVault();
                List<PasswordCredential> entries;
                try
                {
                    var all = vault.RetrieveAll();
                    entries = all == null
                        ? new List<PasswordCredential>()
                        : new List<PasswordCredential>(all);
                }
                catch (Exception ex) when (ex.HResult == EmptyVaultHResult)
                {
                    // A normal "no credentials yet" state, never an error.
                    return new VaultSnapshot(new List<MailAccount>(), new List<string>(), false);
                }
                catch (Exception ex)
                {
                    // Any other read failure is authoritative, not empty.
                    PlatformDiagnostics.Failure("vault read", ex);
                    return new VaultSnapshot(null, null, true);
                }

                var byKey = new Dictionary<string, MailAccount>(StringComparer.Ordinal);
                var legacyByKey = new Dictionary<string, LegacyEntry>(StringComparer.Ordinal);
                var duplicatePrimaries = new List<PasswordCredential>();
                var addresses = new List<string>();
                var addressKeys = new HashSet<string>(StringComparer.Ordinal);

                if (!EnsureTombstonesLoadedLocked())
                    return new VaultSnapshot(null, null, true);
                foreach (var entry in entries)
                {
                    if (entry == null) continue;
                    var isPrimary = string.Equals(entry.Resource, Resource, StringComparison.OrdinalIgnoreCase);
                    var isLegacy = string.Equals(entry.Resource, LegacyResource, StringComparison.OrdinalIgnoreCase);
                    if (!isPrimary && !isLegacy) continue;

                    var address = entry.UserName == null ? null : entry.UserName.Trim();
                    var key = NormalizeKey(address);
                    if (key == null) continue;

                    var secretReadable = true;
                    try { entry.RetrievePassword(); }
                    catch (Exception ex)
                    {
                        secretReadable = false;
                        PlatformDiagnostics.Failure("vault secret read", ex);
                    }

                    if (!secretReadable)
                    {
                        // With a tombstone for this address an unreadable secret
                        // cannot be proven fresh: hide/disable it safely instead
                        // of offering a possibly tombstoned credential.
                        if (HasTombstoneForKeyLocked(key)) continue;
                        // The name survives even when the secret cannot be read,
                        // so a picker summary never loses the account; the
                        // credential stays unusable for IMAP until retrieval
                        // succeeds.
                        if (addressKeys.Add(key)) addresses.Add(address);
                        continue;
                    }

                    var secret = entry.Password ?? string.Empty;
                    // Exact-credential tombstones suppress primary and legacy
                    // duplicates alike from every authoritative enumeration.
                    if (IsTombstonedLocked(key, secret)) continue;

                    if (addressKeys.Add(key)) addresses.Add(address);

                    var account = new MailAccount(address, secret);
                    if (isPrimary)
                    {
                        if (byKey.ContainsKey(key)) duplicatePrimaries.Add(entry);
                        else byKey[key] = account;
                    }
                    else if (!legacyByKey.ContainsKey(key))
                    {
                        legacyByKey[key] = new LegacyEntry(entry, account);
                    }
                }

                foreach (var legacy in legacyByKey.Values)
                {
                    var key = legacy.Account.Key;
                    if (byKey.ContainsKey(key))
                    {
                        // Primary credential wins; drop the legacy duplicate.
                        TryRemove(vault, legacy.Entry);
                        continue;
                    }

                    try
                    {
                        vault.Add(new PasswordCredential(Resource, legacy.Account.Address, legacy.Account.Password));
                        byKey[key] = legacy.Account;
                        // Primary copy now exists, so the legacy copy can go.
                        TryRemove(vault, legacy.Entry);
                    }
                    catch (Exception)
                    {
                        // Migration failed: leave the legacy entry untouched so
                        // the credential is not lost, but keep it usable.
                        byKey[key] = legacy.Account;
                    }
                }

                foreach (var duplicate in duplicatePrimaries) TryRemove(vault, duplicate);

                var accounts = new List<MailAccount>(byKey.Values);
                accounts.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.Ordinal));
                addresses.Sort((a, b) => string.Compare(NormalizeKey(a), NormalizeKey(b), StringComparison.Ordinal));
                return new VaultSnapshot(accounts, addresses, false);
            }
        }

        internal static MailAccount Find(string address)
        {
            var key = NormalizeKey(address);
            if (key == null) return null;
            if (!TryLoadAll(out List<MailAccount> accounts)) return null;
            foreach (var account in accounts)
                if (account.Key == key) return account;
            return null;
        }

        /// <summary>
        /// Adds or replaces the credential for an account. The address keeps
        /// its normal (trimmed) form for IMAP login while lookups compare the
        /// normalized key. If replacing the credential fails part-way, the
        /// previous credential is restored on a best-effort basis.
        /// </summary>
        internal static void SaveCredential(MailAccount account)
        {
            if (account == null) return;
            var address = account.Address == null ? null : account.Address.Trim();
            var key = NormalizeKey(address);
            if (key == null) return;

            lock (SyncRoot)
            {
                var vault = new PasswordVault();
                var entries = RetrieveAllOrThrowOnRealErrors(vault);

                PasswordCredential previousPrimary = null;
                string previousAddress = null;
                string previousPassword = null;
                var legacyMatches = new List<PasswordCredential>();

                foreach (var entry in entries)
                {
                    if (entry == null) continue;
                    if (!IsSameAccount(entry.UserName, address)) continue;
                    if (string.Equals(entry.Resource, Resource, StringComparison.OrdinalIgnoreCase))
                    {
                        if (previousPrimary == null)
                        {
                            previousPrimary = entry;
                            try { entry.RetrievePassword(); previousAddress = entry.UserName; previousPassword = entry.Password; }
                            catch (Exception) { previousAddress = null; previousPassword = null; }
                        }
                    }
                    else if (string.Equals(entry.Resource, LegacyResource, StringComparison.OrdinalIgnoreCase))
                    {
                        legacyMatches.Add(entry);
                    }
                }

                try
                {
                    foreach (var entry in entries)
                    {
                        if (entry != null &&
                            string.Equals(entry.Resource, Resource, StringComparison.OrdinalIgnoreCase) &&
                            IsSameAccount(entry.UserName, address))
                        {
                            vault.Remove(entry);
                        }
                    }
                    vault.Add(new PasswordCredential(Resource, address, account.Password ?? string.Empty));
                }
                catch (Exception)
                {
                    if (previousPrimary != null && previousPassword != null)
                    {
                        try { vault.Add(new PasswordCredential(Resource, previousAddress, previousPassword)); }
                        catch (Exception) { /* best-effort rollback only */ }
                    }
                    throw;
                }

                foreach (var legacy in legacyMatches) TryRemove(vault, legacy);
            }
        }

        /// <summary>
        /// Removes primary and legacy credentials for one normalized address.
        /// When <paramref name="expectedPassword"/> is non-null, only entries
        /// still holding that exact secret are removed, so a stale rejection
        /// cannot delete a newer credential saved by a later sign-in.
        /// Returns true only after a post-deletion vault verification proves
        /// that no matching primary or legacy credential with that exact secret
        /// remains. Vault errors are swallowed: removal callers run inside
        /// catch/rethrow paths and must never mask the original failure.
        /// </summary>
        internal static bool RemoveCredential(string address, string expectedPassword,
            Action<CredentialRemovalStatus> report = null)
        {
            var key = NormalizeKey(address);
            if (key == null)
            {
                if (report != null) report(CredentialRemovalStatus.NotFound);
                return false;
            }

            lock (SyncRoot)
            {
                var vault = new PasswordVault();
                List<PasswordCredential> entries;
                try
                {
                    var all = vault.RetrieveAll();
                    entries = all == null
                        ? new List<PasswordCredential>()
                        : new List<PasswordCredential>(all);
                }
                catch (Exception ex) when (ex.HResult == EmptyVaultHResult)
                {
                    // An empty locker holds nothing to remove.
                    if (report != null) report(CredentialRemovalStatus.NotFound);
                    return false;
                }
                catch (Exception ex)
                {
                    // A failed read must never delete credentials.
                    PlatformDiagnostics.Failure("vault read", ex);
                    if (report != null) report(CredentialRemovalStatus.ReadFailed);
                    return false;
                }

                bool matched = false;
                foreach (var entry in entries)
                {
                    if (entry == null) continue;
                    if (!string.Equals(entry.Resource, Resource, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(entry.Resource, LegacyResource, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (NormalizeKey(entry.UserName) != key) continue;

                    if (expectedPassword != null)
                    {
                        try { entry.RetrievePassword(); }
                        catch (Exception)
                        {
                            // The secret could not be read, so this entry may be
                            // the matching one. Verification below will refuse
                            // success if it stays unreadable.
                            continue;
                        }
                        if (!string.Equals(entry.Password, expectedPassword, StringComparison.Ordinal)) continue;
                    }

                    matched = true;
                    try
                    {
                        vault.Remove(entry);
                    }
                    catch (Exception)
                    {
                        // Keep trying the remaining matching instances; the
                        // post-deletion read below decides whether any matching
                        // credential still remains.
                    }
                }

                // Verify the postcondition directly from the locker instead of
                // trusting any per-entry removal call. A stale or duplicate
                // primary/legacy copy must keep this a failure.
                List<PasswordCredential> remaining;
                try
                {
                    var all = vault.RetrieveAll();
                    remaining = all == null
                        ? new List<PasswordCredential>()
                        : new List<PasswordCredential>(all);
                }
                catch (Exception ex) when (ex.HResult == EmptyVaultHResult)
                {
                    remaining = new List<PasswordCredential>();
                }
                catch (Exception ex)
                {
                    PlatformDiagnostics.Failure("vault read", ex);
                    if (report != null)
                        report(matched ? CredentialRemovalStatus.RemovalFailed : CredentialRemovalStatus.ReadFailed);
                    return false;
                }

                foreach (var entry in remaining)
                {
                    if (entry == null) continue;
                    if (!string.Equals(entry.Resource, Resource, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(entry.Resource, LegacyResource, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (NormalizeKey(entry.UserName) != key) continue;
                    if (expectedPassword != null)
                    {
                        try { entry.RetrievePassword(); }
                        catch (Exception)
                        {
                            // Cannot prove the exact secret is gone.
                            if (report != null) report(CredentialRemovalStatus.RemovalFailed);
                            return false;
                        }
                        if (!string.Equals(entry.Password, expectedPassword, StringComparison.Ordinal)) continue;
                    }
                    // A matching primary/legacy credential remains.
                    if (report != null) report(CredentialRemovalStatus.RemovalFailed);
                    return false;
                }

                if (!matched)
                {
                    if (report != null) report(CredentialRemovalStatus.NotFound);
                    return false;
                }
                if (report != null) report(CredentialRemovalStatus.Removed);
                return true;
            }
        }

        internal static string GetActiveAddress()
        {
            lock (SyncRoot)
            {
                try
                {
                    var values = ApplicationData.Current.LocalSettings.Values;
                    if (values == null || !values.ContainsKey(ActiveAddressKey)) return null;
                    var saved = values[ActiveAddressKey] as string;
                    return string.IsNullOrWhiteSpace(saved) ? null : saved.Trim();
                }
                catch (Exception)
                {
                    // Settings may be unavailable in design-time hosts.
                    return null;
                }
            }
        }

        internal static void SetActiveAddress(string address)
        {
            lock (SyncRoot)
            {
                try
                {
                    var values = ApplicationData.Current.LocalSettings.Values;
                    if (values == null) return;
                    var trimmed = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
                    if (trimmed == null)
                    {
                        if (values.ContainsKey(ActiveAddressKey)) values.Remove(ActiveAddressKey);
                    }
                    else
                    {
                        values[ActiveAddressKey] = trimmed;
                    }
                }
                catch (Exception)
                {
                    // The in-memory active account still applies for this session.
                }
            }
        }

        private static List<PasswordCredential> RetrieveAllOrThrowOnRealErrors(PasswordVault vault)
        {
            try
            {
                var all = vault.RetrieveAll();
                return all == null ? new List<PasswordCredential>() : new List<PasswordCredential>(all);
            }
            catch (Exception ex) when (ex.HResult == EmptyVaultHResult)
            {
                // Empty locker is a normal "no credentials yet" state.
                return new List<PasswordCredential>();
            }
            catch (Exception ex)
            {
                // Real read errors stay visible: they are never an empty
                // locker, and callers must be able to attribute the failure.
                PlatformDiagnostics.Failure("vault read", ex);
                throw;
            }
        }

        private static void TryRemove(PasswordVault vault, PasswordCredential entry)
        {
            try { vault.Remove(entry); }
            catch (Exception) { /* best-effort dedup/migration cleanup */ }
        }

        private sealed class LegacyEntry
        {
            internal readonly PasswordCredential Entry;
            internal readonly MailAccount Account;

            internal LegacyEntry(PasswordCredential entry, MailAccount account)
            {
                Entry = entry;
                Account = account;
            }
        }
    }
}
