using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using GmailMobile.Localization;

namespace GmailMobile.Services
{
    /// <summary>
    /// Outcome of resolving a saved account for switch/remove flows. A vault
    /// read or secret-read failure is distinct from an unknown address so a
    /// transient locker outage is never mistaken for "not saved".
    /// </summary>
    internal enum AccountLookupResult
    {
        Found,
        Unknown,
        SecretUnreadable,
        ReadFailed
    }

    internal sealed class MailAccount
    {
        internal readonly string Address;
        internal readonly string Password;
        // Normalized (trimmed, lower-case) address used for all account
        // comparisons. The password is never exposed through this key.
        internal readonly string Key;

        internal MailAccount(string address, string password)
        {
            Address = address;
            Password = password;
            Key = AccountStore.NormalizeKey(address);
        }
    }

    /// <summary>
    /// Password-free description of one saved account, for account pickers.
    /// </summary>
    public sealed class SavedAccountSummary
    {
        internal SavedAccountSummary(string address, bool isCurrent)
        {
            Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
            Key = AccountStore.NormalizeKey(address);
            IsCurrent = isCurrent;
        }

        /// <summary>Address as saved, in its normal form for display/login.</summary>
        public string Address { get; }

        /// <summary>Normalized (trimmed, lower-case) comparison key.</summary>
        public string Key { get; }

        /// <summary>True when this is the currently active account.</summary>
        public bool IsCurrent { get; }

        public override string ToString() => Address ?? string.Empty;
    }

    /// <summary>
    /// Carries only account addresses (never passwords). PreviousAddress is
    /// null when previously signed out; CurrentAddress is null when now
    /// signed out.
    /// </summary>
    public sealed class AuthChangedEventArgs : EventArgs
    {
        internal AuthChangedEventArgs(string previousAddress, string currentAddress)
        {
            PreviousAddress = previousAddress;
            CurrentAddress = currentAddress;
        }

        public string PreviousAddress { get; }
        public string CurrentAddress { get; }
        public bool IsAuthenticated => CurrentAddress != null;
    }

    public static class AuthService
    {
        private static MailAccount _current;
        private static string _lastError;
        private static bool _credentialStoreUnavailable;
        private static long _generation;

        // Last successful authoritative vault enumeration, kept so a transient
        // read failure cannot blank the picker, the fallback or background
        // sync. A successful empty read clears it. Access only while holding
        // AccountStore.SyncRoot; never leaves memory (no passwords in logs,
        // DTOs or settings).
        private static VaultSnapshot _lastGoodVault;

        internal static MailAccount Current
        {
            get { lock (AccountStore.SyncRoot) { return _current; } }
            private set { lock (AccountStore.SyncRoot) { _current = value; } }
        }

        /// <summary>
        /// Monotonically increasing generation counter. Incremented whenever the
        /// active account changes (sign-in, switch, sign-out, rejection). Used
        /// by sync operations to detect account changes during long IMAP operations.
        /// </summary>
        public static long Generation
        {
            get { lock (AccountStore.SyncRoot) { return _generation; } }
            private set { lock (AccountStore.SyncRoot) { _generation = value; } }
        }

        public static bool IsAuthenticated => Current != null;

        public static string LastError
        {
            get { lock (AccountStore.SyncRoot) { return _lastError; } }
            private set { lock (AccountStore.SyncRoot) { _lastError = value; } }
        }

        /// <summary>
        /// True when the last cold/startup authoritative vault read failed and
        /// no retryable recovery has succeeded yet. The UI uses this to show a
        /// credential-store retry state instead of an ordinary sign-in prompt.
        /// </summary>
        public static bool CredentialStoreUnavailable
        {
            get { lock (AccountStore.SyncRoot) { return _credentialStoreUnavailable; } }
        }

        internal static int EffectiveSavedAccountCount
        {
            get
            {
                lock (AccountStore.SyncRoot)
                {
                    VaultSnapshot vault = ReadVaultLocked();
                    var keys = new HashSet<string>(StringComparer.Ordinal);
                    if (vault.Addresses != null)
                    {
                        foreach (var address in vault.Addresses)
                        {
                            var key = AccountStore.NormalizeKey(address);
                            if (key != null) keys.Add(key);
                        }
                    }
                    if (vault.Accounts != null)
                    {
                        foreach (var account in vault.Accounts)
                        {
                            if (account == null || account.Key == null) continue;
                            if (AccountStore.IsTombstoned(account.Address, account.Password)) continue;
                            keys.Add(account.Key);
                        }
                    }
                    if (_current != null && _current.Key != null &&
                        !AccountStore.IsTombstoned(_current.Address, _current.Password))
                        keys.Add(_current.Key);
                    return keys.Count;
                }
            }
        }

        internal static bool HasEffectiveSavedAccounts() => EffectiveSavedAccountCount > 0;

        /// <summary>
        /// Raised after Current changes (sign-in, switch, sign-out of the
        /// current account, rejection of the current account, or restore at
        /// initialization). Handlers run outside the auth lock on the thread
        /// that made the change, so UI handlers must marshal to the UI thread.
        /// A throwing handler is isolated so it cannot mask the operation.
        /// Removing an inactive saved account does not raise this event.
        /// </summary>
        public static event EventHandler<AuthChangedEventArgs> AuthChanged;

        /// <summary>
        /// Snapshot of saved accounts (address/key only, no passwords),
        /// sorted deterministically by normalized address. Every saved name
        /// is listed, including accounts whose secret cannot currently be
        /// read. During a transient vault read failure the last successful
        /// enumeration stands in, so picker names never vanish; a successful
        /// empty read clears that retention.
        /// </summary>
        public static IReadOnlyList<SavedAccountSummary> SavedAccounts
        {
            get
            {
                lock (AccountStore.SyncRoot)
                {
                    VaultSnapshot vault = ReadVaultLocked();
                    var currentKey = _current == null ? null : _current.Key;
                    var summaries = new List<SavedAccountSummary>();
                    if (vault.Addresses != null)
                    {
                        foreach (var address in vault.Addresses)
                            summaries.Add(new SavedAccountSummary(address,
                                AccountStore.NormalizeKey(address) == currentKey));
                    }
                    if (vault.Addresses == null && _current != null &&
                        !AccountStore.IsTombstoned(_current.Address, _current.Password))
                    {
                        // No successful enumeration is available this session:
                        // never blank the active account out of the picker.
                        summaries.Add(new SavedAccountSummary(_current.Address, true));
                    }
                    return new System.Collections.ObjectModel.ReadOnlyCollection<SavedAccountSummary>(summaries.ToArray());
                }
            }
        }

        /// <summary>
        /// Caller must hold AccountStore.SyncRoot. Reads the vault once and
        /// maintains the last-successful-enumeration retention: successful
        /// reads update it (an empty read clears it), failed reads fall back
        /// to it while keeping ReadFailed set so callers never mistake stale
        /// data for a fresh view of the locker.
        /// </summary>
        private static VaultSnapshot FilterTombstonedLocked(VaultSnapshot snapshot)
        {
            if (snapshot == null) return null;
            var accounts = new List<MailAccount>();
            var accountKeys = new HashSet<string>(StringComparer.Ordinal);
            if (snapshot.Accounts != null)
            {
                foreach (var account in snapshot.Accounts)
                {
                    if (account == null) continue;
                    if (AccountStore.IsTombstoned(account.Address, account.Password)) continue;
                    accounts.Add(account);
                    if (account.Key != null) accountKeys.Add(account.Key);
                }
            }
            var addresses = new List<string>();
            if (snapshot.Addresses != null)
            {
                foreach (var address in snapshot.Addresses)
                {
                    if (address == null) continue;
                    var key = AccountStore.NormalizeKey(address);
                    if (key == null) continue;
                    // If an address has any tombstone and no known non-tombstoned
                    // credential remains for it, hide it safely; otherwise keep
                    // the still-valid account name in the picker.
                    if (AccountStore.HasTombstoneForKey(address) && !accountKeys.Contains(key)) continue;
                    addresses.Add(address);
                }
            }
            return new VaultSnapshot(accounts, addresses, snapshot.ReadFailed);
        }

        private static VaultSnapshot ReadVaultLocked()
        {
            VaultSnapshot fresh = AccountStore.ReadVault();
            if (!fresh.ReadFailed)
            {
                if (_credentialStoreUnavailable)
                {
                    _credentialStoreUnavailable = false;
                    // Clear even if the UI language changed while the vault was
                    // unavailable; recovery must never retain a stale cold error.
                    _lastError = null;
                }
                _lastGoodVault = fresh.Addresses != null && fresh.Addresses.Count > 0 ? fresh : null;
                return fresh;
            }
            VaultSnapshot last = _lastGoodVault;
            if (last != null)
            {
                VaultSnapshot filtered = FilterTombstonedLocked(last);
                return new VaultSnapshot(filtered.Accounts, filtered.Addresses, true);
            }
            return fresh;
        }

        // Caller must hold AccountStore.SyncRoot. Resolves a saved account by
        // address for switch/remove flows, distinguishing an unknown address
        // from a vault read failure or an unreadable secret. Only a
        // successful authoritative read may report "unknown".
        private static MailAccount LookupAccountLocked(string address, out AccountLookupResult result)
        {
            result = AccountLookupResult.Unknown;
            var key = AccountStore.NormalizeKey(address);
            if (key == null) return null;
            VaultSnapshot vault = ReadVaultLocked();
            if (vault.ReadFailed || vault.Addresses == null)
            {
                result = AccountLookupResult.ReadFailed;
                return null;
            }
            var named = false;
            foreach (var candidate in vault.Addresses)
            {
                if (AccountStore.NormalizeKey(candidate) == key) { named = true; break; }
            }
            if (!named) return null;
            if (vault.Accounts != null)
            {
                foreach (var account in vault.Accounts)
                {
                    if (account.Key == key)
                    {
                        result = AccountLookupResult.Found;
                        return account;
                    }
                }
            }
            result = AccountLookupResult.SecretUnreadable;
            return null;
        }

        // Hashed identity for a signed-out session. '#' cannot begin a valid
        // Gmail address, so it never collides with an account draft name.
        private const string SignedOutDraftIdentity = "#signed-out";

        internal static string DraftFileName
        {
            get
            {
                var current = Current;
                var address = current == null ? null : current.Address;
                // Drafts are per account. A signed-out session still needs a
                // stable file name (the composer reads this while signed out).
                var identity = string.IsNullOrWhiteSpace(address)
                    ? SignedOutDraftIdentity
                    : address.ToLowerInvariant();
                using (var sha = SHA256.Create())
                {
                    var bytes = Encoding.UTF8.GetBytes(identity);
                    return "draft-" + BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") + ".json";
                }
            }
        }

        public static Task InitializeAsync()
        {
            AuthChangedEventArgs pending = null;
            lock (AccountStore.SyncRoot)
            {
                if (_current != null) return Task.CompletedTask;

                VaultSnapshot vault = ReadVaultLocked();
                // A transient read failure restores nothing and signs nobody
                // out; the next initialization or refresh retries the read.
                // Unlike an ordinary signed-out state, expose a retryable
                // credential-store error that the mailbox empty state surfaces.
                if (vault.ReadFailed || vault.Accounts == null)
                {
                    _credentialStoreUnavailable = true;
                    _lastError = AppStrings.Current.CredentialStoreUnavailable;
                    return Task.CompletedTask;
                }
                var accounts = vault.Accounts;
                if (accounts.Count == 0) return Task.CompletedTask;

                var activeAddress = AccountStore.GetActiveAddress();
                MailAccount chosen = null;
                if (activeAddress != null)
                {
                    foreach (var account in accounts)
                    {
                        if (AccountStore.IsSameAccount(account.Address, activeAddress))
                        {
                            chosen = account;
                            break;
                        }
                    }
                }
                if (chosen == null) chosen = accounts[0];

                _current = new MailAccount(chosen.Address, chosen.Password);
                _generation++;
                AccountStore.SetActiveAddress(_current.Address);
                _lastError = null;
                pending = new AuthChangedEventArgs(null, _current.Address);
            }
            RaiseAuthChanged(pending);
            return Task.CompletedTask;
        }

        public static async Task<bool> SignInAsync()
        {
            LastError = null;
            var dialog = new Views.SignInDialog();
            var result = await dialog.ShowAsync();
            var secret = dialog.Secret;
            var email = dialog.Address;
            dialog.ClearSecret();
            if (result != Windows.UI.Xaml.Controls.ContentDialogResult.Primary) return false;

            if (!MailConnection.IsAddress(email) || !Regex.IsMatch(secret, @"\A[a-zA-Z0-9]{16}\z"))
            {
                LastError = AppStrings.Current.InvalidSignInDetails;
                return false;
            }

            var account = new MailAccount(email, secret);
            // Network verification stays outside every lock.
            await Task.Run(() => GmailImap.VerifyAsync(account));

            AuthChangedEventArgs pending = null;
            bool rejectedTombstone = false;
            bool wasCredentialStoreUnavailable = false;
            lock (AccountStore.SyncRoot)
            {
                // If vault was unavailable during init, clear the error state now that we have a working credential
                wasCredentialStoreUnavailable = _credentialStoreUnavailable;
                
                // Server-rejected/removed exact secrets stay blocked. Ordinary
                // sign-out markers are different: explicit verification may
                // reactivate the same password, while automatic restore cannot.
                if (AccountStore.IsRejectedTombstoned(account.Address, account.Password))
                {
                    _lastError = AppStrings.Current.SignInRejected;
                    rejectedTombstone = true;
                }
                else
                {
                    // Adds a new credential or replaces the existing one for
                    // this normalized address, then makes the account active.
                    AccountStore.SaveCredential(account);
                    AccountStore.ClearTombstonesForKey(account.Address);
                    var previousAddress = _current == null ? null : _current.Address;
                    _current = account;
                    _generation++;
                    AccountStore.SetActiveAddress(account.Address);
                    _lastError = null;
                    pending = new AuthChangedEventArgs(previousAddress, account.Address);
                    
                    // Clear credential store unavailable flag on successful sign-in
                    if (_credentialStoreUnavailable)
                    {
                        _credentialStoreUnavailable = false;
                    }
                }
            }
            if (rejectedTombstone) return false;
            RaiseAuthChanged(pending);
            
            // If vault was previously unavailable, trigger a fresh vault read to recover
            if (wasCredentialStoreUnavailable)
            {
                _ = Task.Run(async () => 
                {
                    try { await InitializeAsync().ConfigureAwait(false); }
                    catch (Exception) { }
                });
            }
            
            // H2: a successful first sign-in, or sign-out -> sign-in, restores
            // the periodic TimeTrigger without a relaunch. Fire-and-forget so
            // the sign-in result is never delayed, outside AccountStore.SyncRoot,
            // after AuthChanged, with every failure contained.
            _ = EnsureBackgroundChecksAsync();
            return true;
        }

        /// <summary>
        /// Makes an already-saved account active without any network work.
        /// A later caller (for example MainPage/App) is responsible for
        /// cancelling in-flight work for the previous account. Returns false
        /// and leaves Current untouched for unknown or invalid addresses, for
        /// a transient vault read failure, and for a target whose secret
        /// cannot be read; each refusal sets LastError, distinguishing an
        /// unknown address from a vault read/secret failure so the caller can
        /// surface it. Switching to the already-active account with unchanged
        /// credentials is a successful no-op that keeps the same MailAccount
        /// reference.
        /// </summary>
        public static Task<bool> SwitchAccountAsync(string address)
        {
            AuthChangedEventArgs pending = null;
            var switched = false;
            lock (AccountStore.SyncRoot)
            {
                var target = LookupAccountLocked(address, out AccountLookupResult lookup);
                if (target == null)
                {
                    // A refused switch never changes Current or the persisted
                    // preference. An unknown address and a vault read/secret
                    // failure are distinct outcomes and both surface a
                    // localized error instead of being silently discarded.
                    _lastError = lookup == AccountLookupResult.Unknown
                        ? AppStrings.Current.ToastActivationAccountUnavailable
                        : AppStrings.Current.CouldNotLoad;
                    return Task.FromResult(false);
                }

                if (_current != null &&
                    _current.Key == target.Key &&
                    string.Equals(_current.Password, target.Password, StringComparison.Ordinal))
                {
                    _lastError = null;
                    return Task.FromResult(true);
                }

                var previousAddress = _current == null ? null : _current.Address;
                // New MailAccount instance: MainPage cache checks use
                // ReferenceEquals to detect the account change.
                _current = new MailAccount(target.Address, target.Password);
                _generation++;
                AccountStore.SetActiveAddress(_current.Address);
                _lastError = null;
                switched = true;
                pending = new AuthChangedEventArgs(previousAddress, _current.Address);
            }
            RaiseAuthChanged(pending);
            return Task.FromResult(switched);
        }

        /// <summary>
        /// Removes one saved account by address. Removing the active account
        /// activates the deterministic first remaining account, or signs out
        /// when none remain. Removing an inactive account leaves Current and
        /// AuthChanged untouched. Returns false for unknown addresses and when
        /// the vault refuses the removal, in which case Current, the
        /// active-address preference and AuthChanged all stay unchanged.
        /// A confirmed removal also purges that account's cached previews;
        /// cache storage failures never change the reported result.
        /// </summary>
        public static async Task<bool> RemoveSavedAccountAsync(string address)
        {
            AuthChangedEventArgs pending = null;
            var removed = false;
            string purgeKey = null;
            lock (AccountStore.SyncRoot)
            {
                var target = LookupAccountLocked(address, out AccountLookupResult lookup);
                if (target == null)
                {
                    // Only a successful authoritative read may report a saved
                    // account as unknown. A vault read or secret failure
                    // refuses the removal without changing any state, so the
                    // credential is never lost to a transient locker error.
                    return false;
                }

                // A failed vault removal must not report success or move away
                // from Current: the account is still saved and still usable,
                // so its cached previews stay as well. Track the failure kind:
                // only a real removal attempt/failure records a tombstone; a
                // pre-read outage must not tombstone.
                CredentialRemovalStatus removalStatus = CredentialRemovalStatus.NotFound;
                bool credentialRemoved = AccountStore.RemoveCredential(
                    target.Address, target.Password, status => removalStatus = status);
                if (removalStatus == CredentialRemovalStatus.ReadFailed) return false;
                if (removalStatus == CredentialRemovalStatus.RemovalFailed)
                {
                    AccountStore.AddTombstone(target.Address, target.Password);
                    return false;
                }
                if (!credentialRemoved) return false;
                // Confirmed removal and failed removal both protect the exact
                // secret against resurrection from a stale duplicate/tombstone.
                AccountStore.AddTombstone(target.Address, target.Password);

                var wasActive = _current != null && _current.Key == target.Key;
                var previousAddress = _current == null ? null : _current.Address;
                removed = true;
                // Only the removed account's own cache is purged, never the
                // fallback account's (the key is captured before activation).
                purgeKey = target.Key;

                if (wasActive)
                {
                    ActivateFirstRemainingLocked(target.Key, target.Password);
                    _lastError = null;
                    pending = new AuthChangedEventArgs(previousAddress, _current == null ? null : _current.Address);
                }
            }
            RaiseAuthChanged(pending);
            if (removed && EffectiveSavedAccountCount == 0)
                await CleanupAfterLastAccountAsync().ConfigureAwait(false);
            // Cache I/O stays outside the auth lock and after the state change.
            // PurgeCachesAsync contains every failure, so a confirmed
            // credential removal is never reported as failed because of it.
            if (purgeKey != null) await PurgeCachesAsync(purgeKey).ConfigureAwait(false);
            return removed;
        }

        /// <summary>
        /// Snapshot of every saved internal account (including passwords)
        /// for sequential background sync, in deterministic address order.
        /// The active account is included; its snapshot objects are distinct
        /// from Current, so background code must match by Key/Password value
        /// when calling Reject, not by reference.
        /// </summary>
        internal static IReadOnlyList<MailAccount> GetAllAccounts()
        {
            lock (AccountStore.SyncRoot)
            {
                // A transient read failure falls back to the last successful
                // enumeration (below) instead of appearing to have wiped the
                // saved accounts; secret-unreadable credentials stay excluded.
                VaultSnapshot vault = ReadVaultLocked();
                var accounts = new List<MailAccount>();
                if (vault.Accounts != null) accounts.AddRange(vault.Accounts);
                if (_current != null &&
                    !AccountStore.IsTombstoned(_current.Address, _current.Password))
                {
                    var containsCurrent = false;
                    foreach (var account in accounts)
                    {
                        if (account.Key == _current.Key &&
                            string.Equals(account.Password, _current.Password, StringComparison.Ordinal))
                        {
                            containsCurrent = true;
                            break;
                        }
                    }
                    if (!containsCurrent)
                    {
                        var hasSameKey = false;
                        foreach (var account in accounts)
                            if (account.Key == _current.Key) { hasSameKey = true; break; }
                        // A newer vault credential for the same key wins over
                        // the in-memory copy; otherwise keep the active
                        // account available even if the vault read failed.
                        if (!hasSameKey) accounts.Add(_current);
                    }
                }
                accounts.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.Ordinal));
                return new System.Collections.ObjectModel.ReadOnlyCollection<MailAccount>(accounts);
            }
        }

        // Fresh exact-credential validation for committing captured background
        // work. Unlike picker fallback snapshots, a vault read failure returns
        // false so stale credentials can never republish private data.
        internal static bool IsAccountUsable(MailAccount account)
        {
            if (account == null || account.Key == null) return false;
            lock (AccountStore.SyncRoot)
            {
                VaultSnapshot vault = AccountStore.ReadVault();
                if (vault.ReadFailed || vault.Accounts == null) return false;
                foreach (var candidate in vault.Accounts)
                    if (candidate.Key == account.Key &&
                        string.Equals(candidate.Password, account.Password, StringComparison.Ordinal))
                        return true;
                return false;
            }
        }

        internal static void Reject(MailAccount account)
        {
            if (account == null || account.Key == null) return;

            AuthChangedEventArgs pending = null;
            string purgeKey = null;
            lock (AccountStore.SyncRoot)
            {
                var matchesCurrent =
                    _current != null &&
                    _current.Key == account.Key &&
                    string.Equals(_current.Password, account.Password, StringComparison.Ordinal);

                // Conditional on the exact secret: a stale operation cannot
                // delete a credential refreshed by a newer sign-in.
                var removed = AccountStore.RemoveCredential(account.Address, account.Password);
                // Regardless of whether the vault removal succeeded, the exact
                // rejected secret must never be resurrected by a stale copy or
                // a later launch. If both deletion and durable marking failed,
                // refuse the transition instead of reporting a safe sign-out.
                bool tombstoned = AccountStore.AddTombstone(account.Address, account.Password);
                if (!removed && !tombstoned)
                {
                    if (matchesCurrent) _lastError = AppStrings.Current.CredentialStoreUnavailable;
                    return;
                }
                if (!removed && !matchesCurrent) return;

                if (!matchesCurrent)
                {
                    // Inactive saved account rejected: Current, LastError and
                    // the persisted active account stay as they are. Its exact
                    // credential is gone, so its cached previews go too.
                    purgeKey = account.Key;
                }
                else
                {
                    var previousAddress = _current.Address;
                    // Legacy behavior: report the rejection. If a fallback
                    // account is activated below, it was not itself rejected;
                    // Switch/SignOut clear this message again.
                    _lastError = AppStrings.Current.SignInRejected;
                    // If the vault refused the removal, the rejected credential
                    // is still readable: never activate it again with the same
                    // secret.
                    ActivateFirstRemainingLocked(account.Key, account.Password);
                    pending = new AuthChangedEventArgs(previousAddress, _current == null ? null : _current.Address);
                    // The server rejected this account even if the vault kept
                    // the credential: its cached previews must not survive.
                    purgeKey = account.Key;
                }
            }
            RaiseAuthChanged(pending);
            // Reject is a void API, so cleanup is fire-and-forget only now that
            // Current/fallback and the event are settled. Both helpers contain
            // every failure, leaving no unobserved exception.
            if (purgeKey != null && EffectiveSavedAccountCount == 0) _ = CleanupAfterLastAccountAsync();
            if (purgeKey != null) _ = PurgeCachesAsync(purgeKey);
        }

        /// <summary>
        /// Removes only the current account, then activates another saved
        /// account if one remains. With no current account this is a no-op
        /// (other saved accounts are preserved). The signed-out account's
        /// cached previews are purged; other accounts' caches are untouched.
        /// Returns false when the durable sign-out marker could not be
        /// persisted: Current, the active-address preference, the mailbox and
        /// AuthChanged then stay untouched and LastError carries the localized
        /// credential-store error, so a caller can never present the failed
        /// sign-out as a success. Returns true otherwise.
        /// </summary>
        public static async Task<bool> SignOutAsync()
        {
            AuthChangedEventArgs pending = null;
            string purgeKey = null;
            lock (AccountStore.SyncRoot)
            {
                _lastError = null;
                if (_current == null) return true;

                var previousAddress = _current.Address;
                var signedOutAddress = _current.Address;
                var signedOutPassword = _current.Password;
                // Captured before the fallback runs so only the account the
                // user signed out of is purged, never the fallback account.
                purgeKey = _current.Key;
                // Persist the reversible sign-out marker before deleting the
                // credential. If neither operation can be made durable, leave
                // Current untouched and report an incomplete sign-out instead
                // of letting the next process silently restore the account.
                if (!AccountStore.AddSignOutTombstone(signedOutAddress, signedOutPassword))
                {
                    purgeKey = null;
                    _lastError = AppStrings.Current.CredentialStoreUnavailable;
                    return false;
                }
                AccountStore.RemoveCredential(_current.Address, _current.Password);
                // Even when the vault removal failed, the durable marker keeps
                // the exact signed-out secret out of automatic restoration.
                // Even when the vault removal failed, never fall back to the
                // account being signed out; sign out when it is the only one.
                ActivateFirstRemainingLocked(_current.Key, _current.Password);
                _lastError = null;
                pending = new AuthChangedEventArgs(previousAddress, _current == null ? null : _current.Address);
            }
            RaiseAuthChanged(pending);
            if (EffectiveSavedAccountCount == 0)
                await CleanupAfterLastAccountAsync().ConfigureAwait(false);
            // State and fallback are settled; cache I/O runs outside the lock
            // and cannot fail the sign-out the user already completed.
            if (purgeKey != null) await PurgeCachesAsync(purgeKey).ConfigureAwait(false);
            return true;
        }

        private static async Task CleanupAfterLastAccountAsync()
        {
            try { SocketBrokerService.InvalidateForLifecycle("No saved accounts", true); }
            catch (Exception) { }
            try { await BackgroundSyncService.UnregisterAsync().ConfigureAwait(false); }
            catch (Exception) { }
        }

        // Inverse of CleanupAfterLastAccountAsync for the foreground sign-in
        // path: the timer is re-ensured against the saved settings after the
        // account is saved/activated and AuthChanged has run, so the first
        // account and the last-account cleanup stay symmetric. Callers must not
        // hold AccountStore.SyncRoot. EnsureRegisteredAsync honors
        // BackgroundChecksEnabled and the saved-account count, so a disabled
        // preference registers nothing and never prompts. A background
        // activation has no CoreWindow on this thread and must not raise the
        // access prompt, so registration is skipped there. Every failure is
        // contained: an already confirmed sign-in can never fail here.
        private static async Task EnsureBackgroundChecksAsync()
        {
            try
            {
                if (Windows.UI.Core.CoreWindow.GetForCurrentThread() == null) return;
                await BackgroundSyncService.EnsureRegisteredAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The next launch or settings change retries registration.
            }
        }

        // Caller must hold AccountStore.SyncRoot. Removes already happened;
        // the caller then decides LastError. Picks the deterministic first
        // remaining saved account or signs out.
        //
        // The account that was just rejected/removed is skipped by its exact
        // (normalized key, password) pair: if the vault refused to delete it,
        // it is still returned by the enumeration and must not become Current
        // again. A different password for the same key is a newer credential
        // from a later sign-in and stays eligible. When only the excluded
        // credential remains, the session signs out and drops the
        // active-address preference instead of resurrecting the rejected
        // account.
        //
        // A transient vault read failure must not sign out or discard a valid
        // fallback: the last successful enumeration stands in for the locker.
        private static void ActivateFirstRemainingLocked(string excludedKey, string excludedPassword)
        {
            VaultSnapshot vault = ReadVaultLocked();
            var remaining = vault.Accounts ?? new List<MailAccount>();
            foreach (var account in remaining)
            {
                if (excludedKey != null &&
                    account.Key == excludedKey &&
                    string.Equals(account.Password, excludedPassword, StringComparison.Ordinal))
                {
                    continue;
                }
                _current = new MailAccount(account.Address, account.Password);
                _generation++;
                AccountStore.SetActiveAddress(_current.Address);
                return;
            }

            _current = null;
            _generation++;
            AccountStore.SetActiveAddress(null);
        }

        // Purges the cached previews AND full messages of exactly one account
        // by normalized key. Must be awaited outside AccountStore.SyncRoot and
        // after the auth state change, so a slow or failing cache delete
        // cannot delay or alter sign-out/removal. Storage is best-effort:
        // every failure is contained, and only the address key is passed,
        // never a password.
        private static async Task PurgeCachesAsync(string accountKey)
        {
            if (string.IsNullOrWhiteSpace(accountKey)) return;
            // Goal D surfaces first, synchronously and independently: toast
            // history for this account only, launch previews, sync state,
            // then a tile refresh recomputed from the remaining accounts.
            // Each step is contained so one failure cannot skip the others,
            // no other account is touched, and no static initialization cycle
            // is introduced (none of these services touches AuthService from
            // a static initializer; Refresh reads SavedAccounts here, outside
            // AccountStore.SyncRoot, exactly as the existing cache purge does).
            try { MailNotificationService.ClearAccount(accountKey); }
            catch (Exception) { /* notification history is best-effort */ }
            try { NotificationLaunchStore.ClearAccount(accountKey); }
            catch (Exception) { /* launch previews are best-effort */ }
            try { SyncStateStore.Clear(accountKey); }
            catch (Exception) { /* sync state is best-effort */ }
            DeliveryStatus.Clear(accountKey);
            TileMessageStore.Clear(accountKey);
            try { LiveTileService.Refresh(); }
            catch (Exception) { /* tile state is best-effort */ }
            try
            {
                await PreviewCacheService.DeleteAccountAsync(accountKey).ConfigureAwait(false);
                // Invalidation and queue registration happen synchronously inside
                // PurgeAccountAsync. Full-message deletion must not hold auth/UI.
                _ = MessageCacheService.PurgeAccountAsync(accountKey);
            }
            catch (Exception)
            {
                // A confirmed credential removal/rejection stays confirmed;
                // an orphaned cache file is not a user-visible auth failure.
            }
        }

        private static void RaiseAuthChanged(AuthChangedEventArgs args)
        {
            if (args == null) return;
            var handler = AuthChanged;
            if (handler == null) return;
            foreach (var subscriber in handler.GetInvocationList())
            {
                try { ((EventHandler<AuthChangedEventArgs>)subscriber)(null, args); }
                catch (Exception) { /* state change already applied; isolate handlers */ }
            }
        }
    }
}
