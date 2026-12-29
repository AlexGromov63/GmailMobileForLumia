using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GmailMobile.Models;
using Windows.Storage;

namespace GmailMobile.Services
{
    /// <summary>A password-free, first-page mailbox snapshot suitable for background agents.</summary>
    public sealed class PreviewCacheSnapshot
    {
        public Email[] Emails { get; set; } = new Email[0];
        public string UidValidity { get; set; }
        // This is always the cursor produced by the first-page request. It must
        // not advance when the user appends older pages during this session.
        public string FirstPageCursor { get; set; }
        public bool HasMore { get; set; }
        // Dirty snapshots may be displayed offline but must reconcile immediately.
        public bool NeedsReconciliation { get; set; }
        // Locally purged IDs remain separate from the unfiltered server page.
        public string[] PurgedIds { get; set; } = new string[0];
        public DateTime LastSuccessfulSyncUtc { get; set; }
        public string ScrollAnchorId { get; set; }
        public double ScrollAnchorTop { get; set; }
        public double ScrollVerticalOffset { get; set; }
    }

    /// <summary>
    /// Outcome of one preview cache read. Missing is a clean miss (no usable
    /// cache exists); Error marks a transient storage failure that may succeed
    /// on a later read and must never be treated as a permanent miss.
    /// </summary>
    public enum PreviewCacheLoadStatus
    {
        Missing,
        Loaded,
        Error
    }

    /// <summary>The result of one preview cache read.</summary>
    public sealed class PreviewCacheRead
    {
        internal PreviewCacheRead(PreviewCacheLoadStatus status, PreviewCacheSnapshot snapshot)
        {
            Status = status;
            Snapshot = snapshot;
        }

        public PreviewCacheLoadStatus Status { get; }

        /// <summary>Non-null only when Status is Loaded.</summary>
        public PreviewCacheSnapshot Snapshot { get; }
    }

    /// <summary>
    /// Versioned preview persistence. All storage work is dispatched off the
    /// caller's thread and all failures are contained, so cache I/O can never
    /// prevent an IMAP request or application startup.
    /// </summary>
    public static class PreviewCacheService
    {
        public const int PreviewLimit = 25;
        private const int FormatVersion = 2; // Discard old regex-generated HTML previews.
        private const int MaxJsonBytes = 2 * 1024 * 1024;
        private const string FilePrefix = "preview-v1-";

        private static readonly ConcurrentDictionary<string, SemaphoreSlim> FileLocks =
            new ConcurrentDictionary<string, SemaphoreSlim>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> AccountLocks =
            new ConcurrentDictionary<string, SemaphoreSlim>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, AccountState> AccountStates =
            new ConcurrentDictionary<string, AccountState>(StringComparer.OrdinalIgnoreCase);
        private static readonly object GlobalSync = new object();
        private static long writeSequence;
        private static long globalGeneration;
        private static Task currentClearBarrier = Task.CompletedTask;
        private static Task<bool> clearTail = Task.FromResult(true);

        private sealed class AccountState
        {
            internal readonly object Sync = new object();
            internal readonly System.Collections.Generic.Dictionary<string, long> LatestWrites =
                new System.Collections.Generic.Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            internal long Generation;
            internal Task OperationTail = Task.CompletedTask;
        }

        private sealed class WriteTicket
        {
            internal long FileGeneration;
            internal long AccountGeneration;
            internal long GlobalGeneration;
        }

        [DataContract]
        private sealed class CacheFileDto
        {
            [DataMember] public int Version { get; set; }
            [DataMember] public string AccountHash { get; set; }
            [DataMember] public string Folder { get; set; }
            [DataMember] public string Category { get; set; }
            [DataMember] public string UidValidity { get; set; }
            [DataMember] public string FirstPageCursor { get; set; }
            [DataMember] public bool HasMore { get; set; }
            [DataMember] public bool NeedsReconciliation { get; set; }
            [DataMember] public string[] PurgedIds { get; set; }
            [DataMember] public long LastSuccessfulSyncUtcTicks { get; set; }
            [DataMember] public PreviewRow[] Rows { get; set; }
            [DataMember] public string ScrollAnchorId { get; set; }
            [DataMember] public double ScrollAnchorTop { get; set; }
            [DataMember] public double ScrollVerticalOffset { get; set; }
        }

        [DataContract]
        private sealed class PreviewRow
        {
            [DataMember] public string Id { get; set; }
            [DataMember] public string ThreadId { get; set; }
            [DataMember] public string From { get; set; }
            [DataMember] public string To { get; set; }
            [DataMember] public string Subject { get; set; }
            [DataMember] public string Snippet { get; set; }
            [DataMember] public string Body { get; set; }
            [DataMember] public long TimestampTicks { get; set; }
            [DataMember] public int TimestampKind { get; set; }
            [DataMember] public bool IsPartial { get; set; }
            [DataMember] public bool IsInTrash { get; set; }
            [DataMember] public bool IsRead { get; set; }

            internal static PreviewRow FromEmail(Email email) => new PreviewRow
            {
                Id = email.Id ?? string.Empty,
                ThreadId = email.ThreadId ?? string.Empty,
                From = email.From ?? string.Empty,
                To = email.To ?? string.Empty,
                Subject = email.Subject ?? string.Empty,
                Snippet = email.Snippet ?? string.Empty,
                Body = email.Body ?? string.Empty,
                TimestampTicks = email.Timestamp.Ticks,
                TimestampKind = (int)email.Timestamp.Kind,
                IsPartial = email.IsPartial,
                IsInTrash = email.IsInTrash,
                IsRead = email.IsRead
            };

            internal Email ToEmail() => new Email
            {
                Id = Id ?? string.Empty,
                ThreadId = ThreadId ?? string.Empty,
                From = From ?? string.Empty,
                To = To ?? string.Empty,
                Subject = Subject ?? string.Empty,
                Snippet = MailPreviewText.Readable(Snippet),
                Body = MailPreviewText.Readable(Body),
                Timestamp = new DateTime(TimestampTicks, (DateTimeKind)TimestampKind),
                IsPartial = IsPartial,
                IsInTrash = IsInTrash,
                IsRead = IsRead
            };
        }

        private sealed class CachePath
        {
            internal string AccountHash;
            internal string Folder;
            internal string Category;
            internal string FileName;
            internal string LockKey;
        }

        private static string NormalizeAccount(string accountKey)
        {
            if (string.IsNullOrWhiteSpace(accountKey))
                throw new ArgumentException("An account key is required.", nameof(accountKey));
            return accountKey.Trim().ToLowerInvariant();
        }

        private static string NormalizeFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                throw new ArgumentException("A folder is required.", nameof(folder));
            return folder.Trim().ToUpperInvariant();
        }

        private static string Hash(string value)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
        }

        private static CachePath PathFor(string accountKey, string folder, string category)
        {
            string accountHash = Hash(NormalizeAccount(accountKey));
            string normalizedFolder = NormalizeFolder(folder);
            string normalizedCategory = (category ?? string.Empty).Trim().ToLowerInvariant();
            string mailboxHash = Hash(normalizedFolder + "\n" + normalizedCategory);
            string name = FilePrefix + accountHash + "-" + mailboxHash + ".json";
            return new CachePath
            {
                AccountHash = accountHash,
                Folder = normalizedFolder,
                Category = normalizedCategory,
                FileName = name,
                LockKey = ApplicationData.Current.LocalCacheFolder.Path + "\n" + name
            };
        }

        private static SemaphoreSlim FileLock(CachePath path) =>
            FileLocks.GetOrAdd(path.LockKey, _ => new SemaphoreSlim(1, 1));

        private static SemaphoreSlim AccountLock(string accountHash) =>
            AccountLocks.GetOrAdd(accountHash, _ => new SemaphoreSlim(1, 1));

        private static AccountState StateFor(string accountHash) =>
            AccountStates.GetOrAdd(accountHash, _ => new AccountState());

        // Called while holding state.Sync. Storage operations themselves are
        // chained in invocation order; callers never need to await deletion on
        // the UI thread merely to protect a subsequent save from being removed.
        private static Task QueueOperation(AccountState state, Func<Task> operation)
        {
            Task previous = state.OperationTail;
            Task queued = Task.Run(async () =>
            {
                try { await previous.ConfigureAwait(false); }
                catch (Exception) { }
                await operation().ConfigureAwait(false);
            });
            state.OperationTail = queued;
            return queued;
        }

        private static Task<T> QueueOperation<T>(AccountState state, Func<Task<T>> operation)
        {
            Task previous = state.OperationTail;
            Task<T> queued = Task.Run(async () =>
            {
                try { await previous.ConfigureAwait(false); }
                catch (Exception) { }
                return await operation().ConfigureAwait(false);
            });
            state.OperationTail = queued;
            return queued;
        }

        private static bool IsCurrentWrite(CachePath path, WriteTicket ticket)
        {
            var state = StateFor(path.AccountHash);
            lock (state.Sync)
                return ticket.GlobalGeneration == Volatile.Read(ref globalGeneration) &&
                    state.Generation == ticket.AccountGeneration &&
                    state.LatestWrites.TryGetValue(path.LockKey, out long latest) &&
                    latest == ticket.FileGeneration;
        }

        // Keeps a save from writing while a global clear is deleting files, and
        // rejects saves registered before the latest clear.
        private static async Task<bool> WaitForWritesAllowedAsync(CachePath path, WriteTicket ticket)
        {
            while (true)
            {
                Task barrier;
                lock (GlobalSync)
                {
                    if (!IsCurrentWrite(path, ticket)) return false;
                    barrier = currentClearBarrier;
                }
                if (barrier.IsCompleted) return true;
                try { await barrier.ConfigureAwait(false); }
                catch (Exception) { return false; }
            }
        }

        /// <summary>
        /// Status-bearing load used by interactive restore: Missing means the
        /// mailbox has no cache (a clean miss), Loaded carries the snapshot,
        /// and Error marks a transient storage failure that must stay
        /// retryable — it is never evidence that the cache is gone.
        /// </summary>
        public static Task<PreviewCacheRead> LoadWithStatusAsync(string accountKey, string folder,
            string category, string expectedUidValidity = null)
        {
            string accountHash = Hash(NormalizeAccount(accountKey));
            var state = StateFor(accountHash);
            lock (state.Sync)
            {
                var path = PathFor(accountKey, folder, category);
                // Loads share the mutation queue. A load registered before a
                // delete/save sees the old file before those operations; a load
                // registered after them sees their completed result.
                return QueueOperation(state, () => LoadCoreAsync(path, expectedUidValidity));
            }
        }

        /// <summary>Compatibility wrapper: the snapshot when loaded, otherwise null.</summary>
        public static async Task<PreviewCacheSnapshot> LoadAsync(string accountKey, string folder,
            string category, string expectedUidValidity = null)
        {
            PreviewCacheRead read = await LoadWithStatusAsync(accountKey, folder, category,
                expectedUidValidity).ConfigureAwait(false);
            return read == null ? null : read.Snapshot;
        }

        private static async Task<PreviewCacheRead> LoadCoreAsync(CachePath path,
            string expectedUidValidity)
        {
            var gate = FileLock(path);
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var folder = ApplicationData.Current.LocalCacheFolder;
                // Empty categories are normal on first launch. Look up the
                // optional preview without throwing for each missing file.
                var file = await folder.TryGetItemAsync(path.FileName).AsTask().ConfigureAwait(false) as StorageFile;
                if (file == null) return new PreviewCacheRead(PreviewCacheLoadStatus.Missing, null);

                byte[] json;
                try
                {
                    using (var input = await file.OpenStreamForReadAsync().ConfigureAwait(false))
                    {
                        if (input.Length <= 0 || input.Length > MaxJsonBytes) json = null;
                        else
                        {
                            using (var memory = new MemoryStream((int)input.Length))
                            {
                                await input.CopyToAsync(memory).ConfigureAwait(false);
                                json = memory.ToArray();
                            }
                        }
                    }
                }
                catch (FileNotFoundException)
                {
                    return new PreviewCacheRead(PreviewCacheLoadStatus.Missing, null);
                }
                catch (Exception ex)
                {
                    // A transient storage/access failure is not evidence that
                    // the last good cache is corrupt: report Error without
                    // deleting so a later read can retry the same file.
                    PlatformDiagnostics.Failure("preview cache read", ex);
                    return new PreviewCacheRead(PreviewCacheLoadStatus.Error, null);
                }

                if (json == null)
                {
                    // Empty or oversized content is definitively unusable.
                    await SafeDeleteAsync(file).ConfigureAwait(false);
                    return new PreviewCacheRead(PreviewCacheLoadStatus.Missing, null);
                }

                CacheFileDto dto;
                try
                {
                    using (var memory = new MemoryStream(json, false))
                    {
                        var serializer = new DataContractJsonSerializer(typeof(CacheFileDto));
                        dto = serializer.ReadObject(memory) as CacheFileDto;
                    }
                    if (!IsValid(dto, path)) throw new InvalidDataException("Invalid preview cache.");
                }
                catch (Exception ex)
                {
                    await SafeDeleteAsync(file).ConfigureAwait(false);
                    PlatformDiagnostics.Failure("preview cache parse", ex);
                    return new PreviewCacheRead(PreviewCacheLoadStatus.Missing, null);
                }

                if (!string.IsNullOrEmpty(expectedUidValidity) &&
                    !string.IsNullOrEmpty(dto.UidValidity) &&
                    !string.Equals(expectedUidValidity, dto.UidValidity, StringComparison.Ordinal))
                {
                    await SafeDeleteAsync(file).ConfigureAwait(false);
                    return new PreviewCacheRead(PreviewCacheLoadStatus.Missing, null);
                }
                return new PreviewCacheRead(PreviewCacheLoadStatus.Loaded, ToSnapshot(dto));
            }
            catch (Exception ex)
            {
                // Anything unexpected (including folder-level storage
                // failures) stays retryable rather than becoming a miss.
                PlatformDiagnostics.Failure("preview cache read", ex);
                return new PreviewCacheRead(PreviewCacheLoadStatus.Error, null);
            }
            finally { gate.Release(); }
        }

        private static bool IsValid(CacheFileDto dto, CachePath path)
        {
            if (dto == null || dto.Version != FormatVersion || dto.Rows == null ||
                dto.Rows.Length > PreviewLimit || dto.AccountHash != path.AccountHash ||
                dto.Folder != path.Folder || dto.Category != path.Category ||
                dto.LastSuccessfulSyncUtcTicks <= 0 ||
                dto.LastSuccessfulSyncUtcTicks > DateTime.MaxValue.Ticks ||
                double.IsNaN(dto.ScrollAnchorTop) || double.IsInfinity(dto.ScrollAnchorTop) ||
                double.IsNaN(dto.ScrollVerticalOffset) || double.IsInfinity(dto.ScrollVerticalOffset))
                return false;

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in dto.Rows)
            {
                if (row == null || string.IsNullOrWhiteSpace(row.Id) || !ids.Add(row.Id) ||
                    row.TimestampTicks < 0 || row.TimestampTicks > DateTime.MaxValue.Ticks ||
                    row.TimestampKind < (int)DateTimeKind.Unspecified ||
                    row.TimestampKind > (int)DateTimeKind.Local) return false;
                string validity = ValidityFromId(row.Id, path.Folder);
                if (validity != null && dto.UidValidity != null && validity != dto.UidValidity) return false;
            }
            if (dto.PurgedIds != null)
            {
                if (dto.PurgedIds.Length > 100) return false;
                var purged = new HashSet<string>(StringComparer.Ordinal);
                foreach (string id in dto.PurgedIds)
                    if (string.IsNullOrWhiteSpace(id) || !purged.Add(id)) return false;
            }
            if (!string.IsNullOrEmpty(dto.ScrollAnchorId) && !ids.Contains(dto.ScrollAnchorId))
                return false;
            if (string.IsNullOrEmpty(dto.ScrollAnchorId) &&
                (dto.ScrollAnchorTop != 0 || dto.ScrollVerticalOffset != 0)) return false;
            string cursorValidity = ValidityFromId(dto.FirstPageCursor, path.Folder);
            return cursorValidity == null || dto.UidValidity == null || cursorValidity == dto.UidValidity;
        }

        private static PreviewCacheSnapshot ToSnapshot(CacheFileDto dto) => new PreviewCacheSnapshot
        {
            Emails = dto.Rows.Select(row => row.ToEmail()).ToArray(),
            UidValidity = dto.UidValidity,
            FirstPageCursor = dto.FirstPageCursor,
            HasMore = dto.HasMore,
            NeedsReconciliation = dto.NeedsReconciliation,
            PurgedIds = dto.PurgedIds ?? new string[0],
            LastSuccessfulSyncUtc = new DateTime(dto.LastSuccessfulSyncUtcTicks, DateTimeKind.Utc),
            ScrollAnchorId = dto.ScrollAnchorId,
            ScrollAnchorTop = dto.ScrollAnchorTop,
            ScrollVerticalOffset = dto.ScrollVerticalOffset
        };

        /// <summary>
        /// Saves at most the first 25 rows in their supplied Gmail order. The
        /// newest call wins even if threadpool work is scheduled out of order.
        /// </summary>
        public static Task SaveAsync(string accountKey, string folder, string category,
            PreviewCacheSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            string accountHash = Hash(NormalizeAccount(accountKey));
            lock (GlobalSync)
            {
                var state = StateFor(accountHash);
                lock (state.Sync)
                {
                    var path = PathFor(accountKey, folder, category);
                    var dto = FromSnapshot(snapshot, path);
                    var ticket = new WriteTicket
                    {
                        FileGeneration = Interlocked.Increment(ref writeSequence),
                        AccountGeneration = state.Generation,
                        GlobalGeneration = Volatile.Read(ref globalGeneration)
                    };
                    state.LatestWrites[path.LockKey] = ticket.FileGeneration;
                    return QueueOperation(state, () => SaveCoreAsync(path, dto, ticket));
                }
            }
        }

        private static CacheFileDto FromSnapshot(PreviewCacheSnapshot snapshot, CachePath path)
        {
            var rows = (snapshot.Emails ?? new Email[0]).Take(PreviewLimit)
                .Where(email => email != null && !string.IsNullOrWhiteSpace(email.Id))
                .Select(PreviewRow.FromEmail).ToArray();
            var ids = new HashSet<string>(rows.Select(row => row.Id), StringComparer.Ordinal);
            string anchor = snapshot.ScrollAnchorId;
            bool keepAnchor = !string.IsNullOrEmpty(anchor) && ids.Contains(anchor);
            DateTime loaded = snapshot.LastSuccessfulSyncUtc == default(DateTime)
                ? DateTime.UtcNow : snapshot.LastSuccessfulSyncUtc.ToUniversalTime();
            return new CacheFileDto
            {
                Version = FormatVersion,
                AccountHash = path.AccountHash,
                Folder = path.Folder,
                Category = path.Category,
                UidValidity = snapshot.UidValidity,
                FirstPageCursor = snapshot.FirstPageCursor,
                HasMore = snapshot.HasMore,
                NeedsReconciliation = snapshot.NeedsReconciliation,
                PurgedIds = (snapshot.PurgedIds ?? new string[0])
                    .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)
                    .Take(100).ToArray(),
                LastSuccessfulSyncUtcTicks = loaded.Ticks,
                Rows = rows,
                ScrollAnchorId = keepAnchor ? anchor : null,
                ScrollAnchorTop = keepAnchor ? snapshot.ScrollAnchorTop : 0,
                ScrollVerticalOffset = keepAnchor ? snapshot.ScrollVerticalOffset : 0
            };
        }

        private static async Task SaveCoreAsync(CachePath path, CacheFileDto dto, WriteTicket ticket)
        {
            if (!await WaitForWritesAllowedAsync(path, ticket).ConfigureAwait(false)) return;
            var accountGate = AccountLock(path.AccountHash);
            await accountGate.WaitAsync().ConfigureAwait(false);
            var fileGate = FileLock(path);
            try
            {
                await fileGate.WaitAsync().ConfigureAwait(false);
                StorageFile temporary = null;
                try
                {
                    if (!await WaitForWritesAllowedAsync(path, ticket).ConfigureAwait(false)) return;

                    byte[] json;
                    using (var memory = new MemoryStream())
                    {
                        var serializer = new DataContractJsonSerializer(typeof(CacheFileDto));
                        serializer.WriteObject(memory, dto);
                        if (memory.Length > MaxJsonBytes) return;
                        json = memory.ToArray();
                    }
                    if (!await WaitForWritesAllowedAsync(path, ticket).ConfigureAwait(false)) return;

                    var folder = ApplicationData.Current.LocalCacheFolder;
                    // Create the destination first: CopyAndReplaceAsync then
                    // replaces one existing StorageFile rather than exposing a
                    // partially-written JSON document under the final name.
                    var target = await folder.CreateFileAsync(path.FileName,
                        CreationCollisionOption.OpenIfExists).AsTask().ConfigureAwait(false);
                    temporary = await folder.CreateFileAsync(path.FileName + ".tmp",
                        CreationCollisionOption.GenerateUniqueName).AsTask().ConfigureAwait(false);
                    using (var output = await temporary.OpenStreamForWriteAsync().ConfigureAwait(false))
                    {
                        output.SetLength(0);
                        await output.WriteAsync(json, 0, json.Length).ConfigureAwait(false);
                        await output.FlushAsync().ConfigureAwait(false);
                    }
                    if (!await WaitForWritesAllowedAsync(path, ticket).ConfigureAwait(false)) return;
                    await temporary.CopyAndReplaceAsync(target).AsTask().ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Cache storage is strictly best-effort. In particular, do
                    // not surface quota/access/atomic-replace errors to IMAP.
                }
                finally
                {
                    if (temporary != null) await SafeDeleteAsync(temporary).ConfigureAwait(false);
                }
            }
            finally
            {
                fileGate.Release();
                accountGate.Release();
            }
        }

        /// <summary>Deletes one account/folder/category cache and invalidates pending writes.</summary>
        public static Task DeleteAsync(string accountKey, string folder, string category)
        {
            string accountHash = Hash(NormalizeAccount(accountKey));
            var state = StateFor(accountHash);
            lock (state.Sync)
            {
                var path = PathFor(accountKey, folder, category);
                state.LatestWrites[path.LockKey] = Interlocked.Increment(ref writeSequence);
                return QueueOperation(state, () => DeleteCoreAsync(path));
            }
        }

        private static async Task DeleteCoreAsync(CachePath path)
        {
            var accountGate = AccountLock(path.AccountHash);
            await accountGate.WaitAsync().ConfigureAwait(false);
            var fileGate = FileLock(path);
            try
            {
                await fileGate.WaitAsync().ConfigureAwait(false);
                try
                {
                    var file = await ApplicationData.Current.LocalCacheFolder
                        .GetFileAsync(path.FileName).AsTask().ConfigureAwait(false);
                    await SafeDeleteAsync(file).ConfigureAwait(false);
                }
                catch (Exception) { }
            }
            finally
            {
                fileGate.Release();
                accountGate.Release();
            }
        }

        /// <summary>
        /// Deletes every preview file belonging to an account, without touching
        /// any other account. Account-removal code can call this directly.
        /// </summary>
        public static Task DeleteAccountAsync(string accountKey)
        {
            string accountHash = Hash(NormalizeAccount(accountKey));
            var state = StateFor(accountHash);
            lock (state.Sync)
            {
                // Invalidates saves requested before deletion, including those
                // that have not created a destination file. Later re-add saves
                // use this new generation and queue behind the actual deletion.
                state.Generation = Interlocked.Increment(ref writeSequence);
                return QueueOperation(state, () => DeleteAccountCoreAsync(accountHash));
            }
        }

        private static async Task DeleteAccountCoreAsync(string accountHash)
        {
            var accountGate = AccountLock(accountHash);
            await accountGate.WaitAsync().ConfigureAwait(false);
            try
            {
                IReadOnlyList<StorageFile> files;
                try { files = await ApplicationData.Current.LocalCacheFolder.GetFilesAsync().AsTask().ConfigureAwait(false); }
                catch (Exception) { return; }
                string prefix = FilePrefix + accountHash + "-";
                foreach (var file in files.Where(file => file.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                {
                    string lockKey = ApplicationData.Current.LocalCacheFolder.Path + "\n" + file.Name;
                    // AccountGeneration already invalidated every pre-delete
                    // ticket at invocation time. Do not invalidate again here:
                    // a legitimate post-delete/re-add ticket may already exist.
                    var fileGate = FileLocks.GetOrAdd(lockKey, _ => new SemaphoreSlim(1, 1));
                    await fileGate.WaitAsync().ConfigureAwait(false);
                    try { await SafeDeleteAsync(file).ConfigureAwait(false); }
                    finally { fileGate.Release(); }
                }

                // Clean up locks for this account
                CleanupAccountLocks(accountHash);
            }
            catch (Exception) { }
            finally { accountGate.Release(); }
        }

        private static void CleanupAccountLocks(string accountHash)
        {
            try
            {
                // Remove FileLocks for this account
                var fileLockKeysToRemove = new List<string>();
                foreach (var key in FileLocks.Keys)
                {
                    int prefixIndex = key.IndexOf(FilePrefix + accountHash + "-", StringComparison.OrdinalIgnoreCase);
                    if (prefixIndex >= 0)
                        fileLockKeysToRemove.Add(key);
                }
                foreach (var key in fileLockKeysToRemove)
                {
                    SemaphoreSlim removed;
                    FileLocks.TryRemove(key, out removed);
                }

                // Remove AccountLock for this account
                SemaphoreSlim removedAccountLock;
                AccountLocks.TryRemove(accountHash, out removedAccountLock);
            }
            catch (Exception)
            {
                // Best effort cleanup
            }
        }

        /// <summary>
        /// Deletes every preview-v1 file on the device, including orphaned files
        /// for accounts that are no longer saved. Saves registered before this
        /// call are invalidated and cannot recreate data after the clear; saves
        /// registered afterwards wait for the clear and may rebuild the cache.
        /// </summary>
        public static Task<bool> ClearAllAsync()
        {
            Task previousClear;
            List<Task> preClearTails = new List<Task>();
            var barrier = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<bool> clearTask;
            lock (GlobalSync)
            {
                Interlocked.Increment(ref globalGeneration);
                previousClear = clearTail;
                currentClearBarrier = barrier.Task;
                foreach (var state in AccountStates.Values)
                {
                    lock (state.Sync)
                        preClearTails.Add(state.OperationTail);
                }
                clearTask = RunClearAsync(previousClear, preClearTails, barrier);
                clearTail = clearTask;
            }
            return clearTask;
        }

        private static Task<bool> RunClearAsync(Task previousClear, List<Task> preClearTails,
            TaskCompletionSource<bool> barrier)
        {
            return Task.Run(async () =>
            {
                bool result = false;
                try
                {
                    try { await previousClear.ConfigureAwait(false); }
                    catch (Exception) { }
                    foreach (Task tail in preClearTails)
                    {
                        try { await tail.ConfigureAwait(false); }
                        catch (Exception) { }
                    }
                    result = await DeleteAllPreviewFilesCoreAsync().ConfigureAwait(false);
                }
                catch (Exception)
                {
                    result = false;
                }
                finally
                {
                    try { barrier.TrySetResult(result); }
                    catch (Exception) { }
                }
                return result;
            });
        }

        private static async Task<bool> DeleteAllPreviewFilesCoreAsync()
        {
            bool allDeleted = true;
            try
            {
                var folder = ApplicationData.Current.LocalCacheFolder;
                IReadOnlyList<StorageFile> files;
                try { files = await folder.GetFilesAsync().AsTask().ConfigureAwait(false); }
                catch (Exception) { return false; }

                foreach (var file in files)
                {
                    if (file == null ||
                        !file.Name.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase))
                        continue;
                    string lockKey = folder.Path + "\n" + file.Name;
                    var fileGate = FileLocks.GetOrAdd(lockKey, _ => new SemaphoreSlim(1, 1));
                    await fileGate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        if (!await TryDeleteAsync(file).ConfigureAwait(false))
                            allDeleted = false;
                    }
                    finally { fileGate.Release(); }
                }

                // Clean up FileLocks and AccountLocks dictionaries to prevent memory leak
                CleanupUnusedLocks(folder);

                try
                {
                    IReadOnlyList<StorageFile> remaining =
                        await folder.GetFilesAsync().AsTask().ConfigureAwait(false);
                    if (remaining.Any(file => file != null &&
                        file.Name.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase)))
                        return false;
                }
                catch (Exception)
                {
                    return false;
                }
                return allDeleted;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static async Task<bool> TryDeleteAsync(StorageFile file)
        {
            try
            {
                await file.DeleteAsync().AsTask().ConfigureAwait(false);
                return true;
            }
            catch (FileNotFoundException)
            {
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static async Task SafeDeleteAsync(StorageFile file)
        {
            try { await file.DeleteAsync().AsTask().ConfigureAwait(false); }
            catch (Exception) { }
        }

        private static void CleanupUnusedLocks(StorageFolder folder)
        {
            try
            {
                // Collect lock keys for files that still exist
                var existingLockKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var files = folder.GetFilesAsync().AsTask().ConfigureAwait(false).GetAwaiter().GetResult();
                foreach (var file in files)
                {
                    if (file != null && file.Name.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        existingLockKeys.Add(folder.Path + "\n" + file.Name);
                    }
                }

                // Remove FileLocks for deleted files
                var fileLockKeysToRemove = new List<string>();
                foreach (var key in FileLocks.Keys)
                {
                    if (!existingLockKeys.Contains(key))
                        fileLockKeysToRemove.Add(key);
                }
                foreach (var key in fileLockKeysToRemove)
                {
                    SemaphoreSlim removed;
                    FileLocks.TryRemove(key, out removed);
                }

                // Remove AccountLocks for accounts with no remaining files
                var accountHashesInUse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var key in existingLockKeys)
                {
                    // Extract account hash from lock key (format: path\npreview-v1-<accountHash>-<mailboxHash>.json)
                    int prefixIndex = key.IndexOf(FilePrefix, StringComparison.OrdinalIgnoreCase);
                    if (prefixIndex >= 0)
                    {
                        int hashStart = prefixIndex + FilePrefix.Length;
                        int hashEnd = key.IndexOf('-', hashStart);
                        if (hashEnd > hashStart)
                        {
                            string accountHash = key.Substring(hashStart, hashEnd - hashStart);
                            accountHashesInUse.Add(accountHash);
                        }
                    }
                }

                var accountLockKeysToRemove = new List<string>();
                foreach (var key in AccountLocks.Keys)
                {
                    if (!accountHashesInUse.Contains(key))
                        accountLockKeysToRemove.Add(key);
                }
                foreach (var key in accountLockKeysToRemove)
                {
                    SemaphoreSlim removed;
                    AccountLocks.TryRemove(key, out removed);
                }
            }
            catch (Exception)
            {
                // Best effort cleanup - don't fail the main operation
            }
        }

        private static string ValidityFromId(string id, string folder)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string prefix = (folder ?? string.Empty) + ":";
            if (!id.StartsWith(prefix, StringComparison.Ordinal)) return null;
            int start = prefix.Length;
            int end = id.IndexOf(':', start);
            return end > start ? id.Substring(start, end - start) : null;
        }
    }
}
