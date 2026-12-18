using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
#if WINDOWS_UWP
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Core;
using Windows.Storage.Streams;
#endif

namespace GmailMobile.Services
{
    /// <summary>
    /// Complete-original message cache. Cache metadata is serialized through one
    /// global queue; replay streams outside it while holding a per-file lease.
    /// Every destructive operation invalidates older in-flight stores before it
    /// is queued, and failed deletions remain persisted as pending work.
    /// </summary>
    internal static class MessageCacheService
    {
        /// <summary>
        /// UWP-compatible incremental SHA256 hasher using Windows.Security.Cryptography.Core.
        /// Works on UWP 15063 where CryptoStream(SHA256) is not supported.
        /// </summary>
#if WINDOWS_UWP
        private sealed class IncrementalSha256 : IDisposable
        {
            private readonly HashAlgorithmProvider provider;
            private readonly CryptographicHash hash;

            internal IncrementalSha256()
            {
                provider = HashAlgorithmProvider.OpenAlgorithm(HashAlgorithmNames.Sha256);
                hash = provider.CreateHash();
            }

            internal void Append(byte[] buffer, int offset, int count)
            {
                if (buffer == null || count == 0) return;
                // Create bounded copy for WinRT IBuffer
                var bounded = new byte[count];
                System.Buffer.BlockCopy(buffer, offset, bounded, 0, count);
                hash.Append(CryptographicBuffer.CreateFromByteArray(bounded));
            }

            internal string GetValueAndReset()
            {
                IBuffer result = hash.GetValueAndReset();
                byte[] digest;
                CryptographicBuffer.CopyToByteArray(result, out digest);
                return BitConverter.ToString(digest).Replace("-", "");
            }

            public void Dispose()
            {
                // CryptographicHash doesn't implement IDisposable
            }
        }
#endif

        public const long MaxMessageBytes = 25L * 1024 * 1024;
        public const long MaxTotalBytes = 100L * 1024 * 1024;

        private const int IndexVersion = 2;
        private const string IndexFileName = "message-index-v1.json";
        private const string PendingIndexFileName = "message-pending-v1.json";
        private const string RawFilePrefix = "msg-v1-";
        private const string TempSuffix = ".tmp";
        private static readonly TimeSpan LookupQueueTimeout = TimeSpan.FromMilliseconds(250);

        private static readonly object GlobalSync = new object();
        private static Task GlobalOperationTail = Task.CompletedTask;
        private static long invalidationSequence;
        private static readonly Dictionary<string, int> ReplayLeases =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        [DataContract]
        private sealed class CacheIndex
        {
            [DataMember] public int Version { get; set; }
            [DataMember] public long AccessSequence { get; set; }
            [DataMember] public List<IndexEntry> Entries { get; set; } = new List<IndexEntry>();
            [DataMember] public List<string> PendingOrphans { get; set; } = new List<string>();
        }

        [DataContract]
        internal sealed class IndexEntry
        {
            [DataMember] public string AccountKey { get; set; }
            [DataMember] public string MessageId { get; set; }
            [DataMember] public string RawFileName { get; set; }
            [DataMember] public long ByteSize { get; set; }
            [DataMember] public string Sha256 { get; set; }
            [DataMember] public long LastAccess { get; set; }
            [DataMember] public bool PendingDelete { get; set; }
        }

        internal sealed class CacheHandle
        {
            public string RawFileName { get; internal set; }
            public long ByteSize { get; internal set; }
            public IndexEntry Entry { get; internal set; }
        }

        private sealed class MessageCacheLookupTimeoutException : Exception { }

        private static CacheIndex NewIndex() => new CacheIndex { Version = IndexVersion };

        private static string NormalizeAccount(string accountKey) =>
            string.IsNullOrWhiteSpace(accountKey) ? null : accountKey.Trim().ToLowerInvariant();

        private static string Hash(string value)
        {
#if WINDOWS_UWP
            using (var hasher = new IncrementalSha256())
            {
                var bytes = Encoding.UTF8.GetBytes(value);
                hasher.Append(bytes, 0, bytes.Length);
                return hasher.GetValueAndReset();
            }
#else
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
#endif
        }

        private static string RawFileNameFor(string accountKey, string messageId, string digest) =>
            RawFilePrefix + Hash(accountKey + "\n" + messageId) + "-" + digest + ".eml";

        private static bool IsRawFile(string name) =>
            !string.IsNullOrEmpty(name) &&
            name.StartsWith(RawFilePrefix, StringComparison.OrdinalIgnoreCase) &&
            name.EndsWith(".eml", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(name, Path.GetFileName(name), StringComparison.Ordinal);

        private static bool IsRawTempFile(string name) =>
            !string.IsNullOrEmpty(name) &&
            name.StartsWith(RawFilePrefix, StringComparison.OrdinalIgnoreCase) &&
            name.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(name, Path.GetFileName(name), StringComparison.Ordinal);

        private static bool IsTrackedRawFile(string name) => IsRawFile(name) || IsRawTempFile(name);

        private static bool IsMessageTempFile(string name) =>
            !string.IsNullOrEmpty(name) && name.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase) &&
            (name.StartsWith(RawFilePrefix, StringComparison.OrdinalIgnoreCase) ||
             name.StartsWith(IndexFileName, StringComparison.OrdinalIgnoreCase) ||
             name.StartsWith(PendingIndexFileName, StringComparison.OrdinalIgnoreCase));

        private static bool IsDigest(string value) =>
            !string.IsNullOrEmpty(value) && value.Length == 64 &&
            value.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F'));

        internal static long CaptureGeneration() => Interlocked.Read(ref invalidationSequence);

        private static void InvalidateStores() => Interlocked.Increment(ref invalidationSequence);

        // Only predecessor waits are bounded. Store copies and atomic commits are
        // never abandoned halfway through; a timed-out replay has not fed bytes.
        private static async Task WaitPredecessorAsync(Task previous, CancellationToken cancellation, bool bounded)
        {
            cancellation.ThrowIfCancellationRequested();
            if (previous == null || previous.IsCompleted)
            {
                try { if (previous != null) await previous.ConfigureAwait(false); }
                catch (Exception) { }
                return;
            }
            if (!bounded && !cancellation.CanBeCanceled)
            {
                try { await previous.ConfigureAwait(false); }
                catch (Exception) { }
                return;
            }

            CancellationTokenSource boundedSource = null;
            try
            {
                CancellationToken waitToken = cancellation;
                if (bounded)
                {
                    boundedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                    boundedSource.CancelAfter(LookupQueueTimeout);
                    waitToken = boundedSource.Token;
                }
                Task delay = Task.Delay(Timeout.Infinite, waitToken);
                Task completed = await Task.WhenAny(previous, delay).ConfigureAwait(false);
                if (completed != previous)
                {
                    cancellation.ThrowIfCancellationRequested();
                    throw new MessageCacheLookupTimeoutException();
                }
                if (boundedSource != null) boundedSource.Cancel();
                try { await previous.ConfigureAwait(false); }
                catch (Exception) { }
            }
            finally { boundedSource?.Dispose(); }
        }

        private static Task QueueGlobalOperation(Func<Task> operation,
            CancellationToken cancellation = default(CancellationToken), bool bounded = false) =>
            QueueGlobalOperation(async () => { await operation().ConfigureAwait(false); return true; },
                cancellation, bounded);

        private static Task<T> QueueGlobalOperation<T>(Func<Task<T>> operation,
            CancellationToken cancellation = default(CancellationToken), bool bounded = false)
        {
            Task previous;
            TaskCompletionSource<bool> tail;
            var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (GlobalSync)
            {
                previous = GlobalOperationTail;
                tail = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                GlobalOperationTail = tail.Task;
            }

            // The returned task may cancel/timeout immediately, but the private
            // tail cannot complete until every earlier operation has finished.
            // Otherwise a canceled lookup would let Clear/Store skip its parent.
            _ = Task.Run(async () =>
            {
                bool execute = false;
                try
                {
                    await WaitPredecessorAsync(previous, cancellation, bounded).ConfigureAwait(false);
                    execute = true;
                }
                catch (OperationCanceledException) { result.TrySetCanceled(); }
                catch (Exception ex) { result.TrySetException(ex); }

                if (!execute)
                {
                    try { if (previous != null) await previous.ConfigureAwait(false); }
                    catch (Exception) { }
                    tail.TrySetResult(true);
                    return;
                }

                try
                {
                    T value = await operation().ConfigureAwait(false);
                    result.TrySetResult(value);
                }
                catch (OperationCanceledException) { result.TrySetCanceled(); }
                catch (Exception ex) { result.TrySetException(ex); }
                finally { tail.TrySetResult(true); }
            });
            return result.Task;
        }

        private static bool HasLease(string rawFileName)
        {
            lock (GlobalSync) return ReplayLeases.ContainsKey(rawFileName);
        }

        private static void AcquireLease(string rawFileName)
        {
            lock (GlobalSync)
            {
                int count;
                ReplayLeases.TryGetValue(rawFileName, out count);
                ReplayLeases[rawFileName] = count + 1;
            }
        }

        private static void ReleaseLeaseLocal(string rawFileName)
        {
            lock (GlobalSync)
            {
                int count;
                if (!ReplayLeases.TryGetValue(rawFileName, out count)) return;
                if (count <= 1) ReplayLeases.Remove(rawFileName);
                else ReplayLeases[rawFileName] = count - 1;
            }
        }

        private static void Detach(Task task)
        {
            if (task == null) return;
            task.ContinueWith(completed => { _ = completed.Exception; },
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        private static void ReleaseReplayLease(string rawFileName)
        {
            ReleaseLeaseLocal(rawFileName);
            // Physical deletion is retryable maintenance and must not delay a
            // completed/cancelled replay or its network fallback.
            Detach(QueueGlobalOperation(async () =>
            {
                try
                {
                    var index = await LoadIndexAsync().ConfigureAwait(false);
                    await RetryPendingDeletionsAsync(index).ConfigureAwait(false);
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("MessageCache lease cleanup: " + ex); }
            }));
        }

        private static bool ValidIndex(CacheIndex index)
        {
            if (index == null || index.Version != IndexVersion || index.Entries == null ||
                index.PendingOrphans == null || index.AccessSequence < 0) return false;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var rawNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in index.Entries)
            {
                if (entry == null || NormalizeAccount(entry.AccountKey) != entry.AccountKey ||
                    string.IsNullOrEmpty(entry.MessageId) || !IsDigest(entry.Sha256) ||
                    entry.ByteSize < 0 || entry.ByteSize > MaxMessageBytes || entry.LastAccess < 0 ||
                    entry.LastAccess > index.AccessSequence ||
                    RawFileNameFor(entry.AccountKey, entry.MessageId, entry.Sha256) != entry.RawFileName ||
                    !ids.Add(entry.AccountKey + "\n" + entry.MessageId) || !rawNames.Add(entry.RawFileName))
                    return false;
            }
            foreach (string raw in index.PendingOrphans)
                if (!IsTrackedRawFile(raw) || !rawNames.Add(raw)) return false;
            return true;
        }

        private static async Task<CacheIndex> LoadIndexAsync()
        {
            try
            {
                var file = await ApplicationData.Current.LocalCacheFolder.GetFileAsync(IndexFileName).AsTask().ConfigureAwait(false);
                CacheIndex index;
                using (var input = await file.OpenStreamForReadAsync().ConfigureAwait(false))
                {
                    var serializer = new DataContractJsonSerializer(typeof(CacheIndex));
                    index = serializer.ReadObject(input) as CacheIndex;
                }
                if (!ValidIndex(index)) throw new InvalidDataException("Invalid message cache index.");
                return await MergePendingIndexAsync(index).ConfigureAwait(false);
            }
            catch (FileNotFoundException) { return await MergePendingIndexAsync(NewIndex()).ConfigureAwait(false); }
            catch (Exception ex) when (ex is SerializationException || ex is InvalidDataException || ex is FormatException)
            {
                // Only proven malformed metadata is corruption. An IOException,
                // sharing violation or permission failure must leave the entire
                // offline cache untouched and surface a retryable miss instead.
                return await RebuildCorruptIndexAsync().ConfigureAwait(false);
            }
        }

        private static async Task<CacheIndex> RebuildCorruptIndexAsync()
        {
            var index = NewIndex();
            bool durable = false;
            try
            {
                var files = await ApplicationData.Current.LocalCacheFolder.GetFilesAsync().AsTask().ConfigureAwait(false);
                foreach (var file in files)
                    if (IsTrackedRawFile(file.Name)) index.PendingOrphans.Add(file.Name);
                index.PendingOrphans = index.PendingOrphans.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                await SaveIndexAsync(index).ConfigureAwait(false);
                durable = true;
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("MessageCache index rebuild: " + ex); }
            // Never let an in-memory rebuild authorize cross-account deletion
            // when its pending-delete record could not be saved durably.
            if (durable)
            {
                try { await RetryPendingDeletionsAsync(index).ConfigureAwait(false); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("MessageCache index cleanup: " + ex); }
            }
            return index;
        }

        // Throws on failure. Callers decide whether an operation is best-effort;
        // an in-memory replacement is never treated as committed when this fails.
        private static Task SaveIndexAsync(CacheIndex index) => SaveIndexFileAsync(index, IndexFileName);

        private static async Task SaveIndexFileAsync(CacheIndex index, string fileName)
        {
            StorageFile temp = null;
            try
            {
                var folder = ApplicationData.Current.LocalCacheFolder;
                var target = await folder.CreateFileAsync(fileName,
                    CreationCollisionOption.OpenIfExists).AsTask().ConfigureAwait(false);
                temp = await folder.CreateFileAsync(fileName + TempSuffix,
                    CreationCollisionOption.GenerateUniqueName).AsTask().ConfigureAwait(false);
                byte[] json;
                using (var memory = new MemoryStream())
                {
                    new DataContractJsonSerializer(typeof(CacheIndex)).WriteObject(memory, index);
                    json = memory.ToArray();
                }
                using (var output = await temp.OpenStreamForWriteAsync().ConfigureAwait(false))
                {
                    output.SetLength(0);
                    await output.WriteAsync(json, 0, json.Length).ConfigureAwait(false);
                    await output.FlushAsync().ConfigureAwait(false);
                }
                await temp.CopyAndReplaceAsync(target).AsTask().ConfigureAwait(false);
            }
            finally
            {
                // WinRT leaves the temporary source after a successful copy.
                // Delete it on every path; an already-moved test double simply
                // reports a contained missing-file failure.
                if (temp != null)
                {
                    try { await temp.DeleteAsync().AsTask().ConfigureAwait(false); }
                    catch (Exception) { }
                }
            }
        }

        private static async Task SavePendingIndexAsync(CacheIndex index)
        {
            var pending = NewIndex();
            pending.AccessSequence = index.AccessSequence;
            pending.Entries = index.Entries.Where(entry => entry.PendingDelete).ToList();
            pending.PendingOrphans = index.PendingOrphans.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            await SaveIndexFileAsync(pending, PendingIndexFileName).ConfigureAwait(false);
        }

        private static async Task DeletePendingIndexFileAsync()
        {
            try
            {
                var file = await ApplicationData.Current.LocalCacheFolder
                    .GetFileAsync(PendingIndexFileName).AsTask().ConfigureAwait(false);
                await file.DeleteAsync().AsTask().ConfigureAwait(false);
            }
            catch (FileNotFoundException) { }
            catch (Exception) { }
        }

        private static async Task<CacheIndex> MergePendingIndexAsync(CacheIndex index)
        {
            CacheIndex pending;
            try
            {
                var file = await ApplicationData.Current.LocalCacheFolder
                    .GetFileAsync(PendingIndexFileName).AsTask().ConfigureAwait(false);
                using (var input = await file.OpenStreamForReadAsync().ConfigureAwait(false))
                    pending = new DataContractJsonSerializer(typeof(CacheIndex)).ReadObject(input) as CacheIndex;
                if (pending == null || pending.Entries == null || pending.PendingOrphans == null) return index;
            }
            catch (FileNotFoundException) { return index; }
            catch (Exception) { return index; }

            bool changed = false;
            foreach (var tombstone in pending.Entries)
            {
                var existing = index.Entries.FirstOrDefault(entry => entry.RawFileName == tombstone.RawFileName);
                if (existing != null)
                {
                    if (!existing.PendingDelete) { existing.PendingDelete = true; changed = true; }
                }
                else if (!index.PendingOrphans.Contains(tombstone.RawFileName, StringComparer.OrdinalIgnoreCase))
                {
                    index.PendingOrphans.Add(tombstone.RawFileName);
                    changed = true;
                }
            }
            foreach (string raw in pending.PendingOrphans)
            {
                if (index.Entries.Any(entry => entry.RawFileName == raw)) continue;
                if (!index.PendingOrphans.Contains(raw, StringComparer.OrdinalIgnoreCase))
                {
                    index.PendingOrphans.Add(raw);
                    changed = true;
                }
            }
            if (pending.AccessSequence > index.AccessSequence)
            {
                index.AccessSequence = pending.AccessSequence;
                changed = true;
            }
            if (changed) await SaveIndexAsync(index).ConfigureAwait(false);
            // The pending file is redundant only after the main index contains it.
            await DeletePendingIndexFileAsync().ConfigureAwait(false);
            return index;
        }

        private static async Task<bool> TryDeleteRawFileAsync(string rawFileName)
        {
            try
            {
                var file = await ApplicationData.Current.LocalCacheFolder.GetFileAsync(rawFileName).AsTask().ConfigureAwait(false);
                await file.DeleteAsync().AsTask().ConfigureAwait(false);
                return true;
            }
            catch (FileNotFoundException) { return true; }
            catch (Exception) { return false; }
        }

        private static async Task RetryPendingDeletionsAsync(CacheIndex index, bool commit = true)
        {
            bool changed = false;
            foreach (var entry in index.Entries.Where(e => e.PendingDelete).ToList())
            {
                if (HasLease(entry.RawFileName)) continue;
                if (await TryDeleteRawFileAsync(entry.RawFileName).ConfigureAwait(false))
                {
                    index.Entries.Remove(entry);
                    changed = true;
                }
            }
            foreach (string raw in index.PendingOrphans.ToList())
            {
                if (index.Entries.Any(e => e.RawFileName.Equals(raw, StringComparison.OrdinalIgnoreCase)))
                {
                    index.PendingOrphans.Remove(raw);
                    changed = true;
                    continue;
                }
                if (HasLease(raw)) continue;
                if (await TryDeleteRawFileAsync(raw).ConfigureAwait(false))
                {
                    index.PendingOrphans.Remove(raw);
                    changed = true;
                }
            }
            if (changed && commit) await SaveIndexAsync(index).ConfigureAwait(false);
        }

        private static async Task DeleteUnreferencedRawAsync(CacheIndex index, IEnumerable<string> rawFiles)
        {
            bool changed = false;
            foreach (string raw in rawFiles.Where(r => !string.IsNullOrEmpty(r))
                .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (index.Entries.Any(e => e.RawFileName.Equals(raw, StringComparison.OrdinalIgnoreCase)))
                {
                    if (index.PendingOrphans.Remove(raw)) changed = true;
                    continue;
                }
                if (HasLease(raw))
                {
                    if (!index.PendingOrphans.Contains(raw, StringComparer.OrdinalIgnoreCase))
                    {
                        index.PendingOrphans.Add(raw);
                        changed = true;
                    }
                    continue;
                }
                if (await TryDeleteRawFileAsync(raw).ConfigureAwait(false))
                {
                    if (index.PendingOrphans.Remove(raw)) changed = true;
                }
                else if (!index.PendingOrphans.Contains(raw, StringComparer.OrdinalIgnoreCase))
                {
                    index.PendingOrphans.Add(raw);
                    changed = true;
                }
            }
            if (changed) await SaveIndexAsync(index).ConfigureAwait(false);
        }

        private static long ToSignedByteSize(ulong size)
        {
            if (size > (ulong)long.MaxValue)
                throw new InvalidDataException("Cached file size exceeds the supported range.");
            return (long)size;
        }

        internal static async Task<long> GetCacheSizeAsync()
        {
            return await QueueGlobalOperation(async () =>
            {
                var index = await LoadIndexAsync().ConfigureAwait(false);
                try
                {
                    var files = await ApplicationData.Current.LocalCacheFolder.GetFilesAsync().AsTask().ConfigureAwait(false);
                    var rawFiles = files.Where(file => IsTrackedRawFile(file.Name)).ToList();
                    long total = 0;
                    var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var file in rawFiles)
                    {
                        present.Add(file.Name);
                        try
                        {
                            long fileSize = ToSignedByteSize(
                                (await file.GetBasicPropertiesAsync().AsTask().ConfigureAwait(false)).Size);
                            total = checked(total + fileSize);
                        }
                        catch (Exception)
                        {
                            var entry = index.Entries.FirstOrDefault(e => e.RawFileName == file.Name);
                            if (entry != null) total = checked(total + entry.ByteSize);
                        }
                    }
                    bool changed = false;
                    foreach (var entry in index.Entries.Where(e => !present.Contains(e.RawFileName)).ToList())
                    {
                        index.Entries.Remove(entry);
                        changed = true;
                    }
                    foreach (string raw in present)
                    {
                        if (!index.Entries.Any(e => e.RawFileName.Equals(raw, StringComparison.OrdinalIgnoreCase)) &&
                            !index.PendingOrphans.Contains(raw, StringComparer.OrdinalIgnoreCase))
                        {
                            index.PendingOrphans.Add(raw);
                            changed = true;
                        }
                    }
                    foreach (string raw in index.PendingOrphans.Where(raw => !present.Contains(raw)).ToList())
                    {
                        index.PendingOrphans.Remove(raw);
                        changed = true;
                    }
                    if (changed)
                    {
                        // Reconciliation is metadata-only. Its commit failure must
                        // not replace the actual on-disk byte count with zero.
                        try { await SaveIndexAsync(index).ConfigureAwait(false); }
                        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("MessageCache size index: " + ex); }
                    }
                    return total;
                }
                catch (Exception)
                {
                    // Enumeration/property failure must not hide known bytes.
                    long known = 0;
                    foreach (var entry in index.Entries)
                        known = checked(known + entry.ByteSize);
                    foreach (string raw in index.PendingOrphans)
                    {
                        try
                        {
                            var file = await ApplicationData.Current.LocalCacheFolder.GetFileAsync(raw).AsTask().ConfigureAwait(false);
                            long fileSize = ToSignedByteSize(
                                (await file.GetBasicPropertiesAsync().AsTask().ConfigureAwait(false)).Size);
                            known = checked(known + fileSize);
                        }
                        catch (Exception) { }
                    }
                    return known;
                }
            }).ConfigureAwait(false);
        }

        private static async Task<bool> CommitDestructiveAsync(CacheIndex index, bool commitRequired)
        {
            bool committed = !commitRequired;
            if (commitRequired)
            {
                for (int attempt = 0; attempt < 2 && !committed; attempt++)
                {
                    try { await SaveIndexAsync(index).ConfigureAwait(false); committed = true; }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine("MessageCache destructive commit: " + ex); }
                }
            }
            if (committed)
            {
                try
                {
                    await RetryPendingDeletionsAsync(index).ConfigureAwait(false);
                    return true;
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("MessageCache deletion commit: " + ex); }
            }

            // Main-index failure is observable, but privacy deletion still proceeds.
            // A separate pending index preserves tombstones when it is writable.
            try { await SavePendingIndexAsync(index).ConfigureAwait(false); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("MessageCache pending commit: " + ex); }
            await RetryPendingDeletionsAsync(index, commit: false).ConfigureAwait(false);
            return false;
        }

        internal static async Task<bool> ClearAllAsync()
        {
            InvalidateStores();
            return await QueueGlobalOperation(async () =>
            {
                try
                {
                    var index = await LoadIndexAsync().ConfigureAwait(false);
                    foreach (var entry in index.Entries) entry.PendingDelete = true;
                    var files = await ApplicationData.Current.LocalCacheFolder.GetFilesAsync().AsTask().ConfigureAwait(false);
                    foreach (var file in files)
                    {
                        if (IsTrackedRawFile(file.Name) &&
                            !index.Entries.Any(e => e.RawFileName.Equals(file.Name, StringComparison.OrdinalIgnoreCase)) &&
                            !index.PendingOrphans.Contains(file.Name, StringComparer.OrdinalIgnoreCase))
                            index.PendingOrphans.Add(file.Name);
                    }
                    bool result = await CommitDestructiveAsync(index, commitRequired: true).ConfigureAwait(false);
                    // Every raw/index temp file has an independent failure boundary.
                    foreach (var file in files)
                    {
                        if (!IsMessageTempFile(file.Name)) continue;
                        try { await file.DeleteAsync().AsTask().ConfigureAwait(false); }
                        catch (Exception) { }
                    }
                    return result;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("MessageCache ClearAll: " + ex);
                    return false;
                }
            }).ConfigureAwait(false);
        }

        private static async Task<CacheHandle> AwaitLookupDeadlineAsync(
            Task<CacheHandle> pending, CancellationToken cancellation, bool lease)
        {
            using (var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                Task delay = Task.Delay(LookupQueueTimeout, timer.Token);
                Task completed = await Task.WhenAny(pending, delay).ConfigureAwait(false);
                if (completed == pending)
                {
                    timer.Cancel();
                    return await pending.ConfigureAwait(false);
                }

                // The queue operation continues in registration order. Observe its
                // result and release any lease it acquired after our deadline.
                _ = pending.ContinueWith(task =>
                {
                    if (task.Status == TaskStatus.RanToCompletion && lease && task.Result != null)
                        ReleaseReplayLease(task.Result.RawFileName);
                    _ = task.Exception;
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                cancellation.ThrowIfCancellationRequested();
                throw new MessageCacheLookupTimeoutException();
            }
        }

        private static async Task<CacheHandle> FindCachedAsync(string accountKey, string messageId,
            CancellationToken cancellation, bool lease, bool bounded)
        {
            string normalized = NormalizeAccount(accountKey);
            if (normalized == null) return null;
            Task<CacheHandle> pending = QueueGlobalOperation(async () =>
            {
                cancellation.ThrowIfCancellationRequested();
                var index = await LoadIndexAsync().ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                var entry = index.Entries.FirstOrDefault(e => !e.PendingDelete &&
                    e.AccountKey == normalized && e.MessageId == messageId);
                if (entry == null) return null;
                try
                {
                    if (entry.ByteSize > EffectiveMaxMessageBytes)
                        throw new InvalidDataException("Cached message exceeds the configured limit.");
                    var file = await ApplicationData.Current.LocalCacheFolder
                        .GetFileAsync(entry.RawFileName).AsTask().ConfigureAwait(false);
                    var properties = await file.GetBasicPropertiesAsync().AsTask().ConfigureAwait(false);
                    if (ToSignedByteSize(properties.Size) != entry.ByteSize)
                        throw new InvalidDataException("Cached message size changed.");
                }
                catch (FileNotFoundException)
                {
                    // OS cleanup or an already completed purge is a clean miss.
                    index.Entries.Remove(entry);
                    await SaveIndexAsync(index).ConfigureAwait(false);
                    return null;
                }
                catch (InvalidDataException ex)
                {
                    cancellation.ThrowIfCancellationRequested();
                    entry.PendingDelete = true;
                    await SaveIndexAsync(index).ConfigureAwait(false);
                    await RetryPendingDeletionsAsync(index).ConfigureAwait(false);
                    throw new MessageCacheCorruptException("Cached message metadata is unreadable.", ex);
                }

                if (lease) AcquireLease(entry.RawFileName);
                try
                {
                    entry.LastAccess = ++index.AccessSequence;
                    await SaveIndexAsync(index).ConfigureAwait(false);
                    return new CacheHandle { RawFileName = entry.RawFileName, ByteSize = entry.ByteSize, Entry = entry };
                }
                catch
                {
                    if (lease) ReleaseLeaseLocal(entry.RawFileName);
                    throw;
                }
            }, cancellation, bounded: false);
            return bounded ? await AwaitLookupDeadlineAsync(pending, cancellation, lease).ConfigureAwait(false) :
                await pending.ConfigureAwait(false);
        }

        internal static Task<CacheHandle> TryGetCachedAsync(string accountKey, string messageId,
            CancellationToken cancellation = default(CancellationToken)) =>
            FindCachedAsync(accountKey, messageId, cancellation, lease: false, bounded: false);

        internal static async Task StoreAsync(string accountKey, string messageId, MessageDocument document,
            long generation = -1L)
        {
            string normalized = NormalizeAccount(accountKey);
            if (normalized == null || document == null || !document.Complete) return;
            if (generation < 0) generation = CaptureGeneration();
            await QueueGlobalOperation(async () =>
            {
                string tempName = null;
                string newRaw = null;
                bool rawCommitted = false;
                bool indexCommitted = false;
                bool oldReferencedNew = false;
                CacheIndex index = null;
                IndexEntry existing = null;
                try
                {
                    if (generation != CaptureGeneration()) return;
                    string rawPath = document.RawPath;
                    var sourceRaw = new FileInfo(rawPath);
                    if (!sourceRaw.Exists || sourceRaw.Length > EffectiveMaxMessageBytes) return;
                    long rawSize = sourceRaw.Length;
                    var folder = ApplicationData.Current.LocalCacheFolder;
                    tempName = RawFilePrefix + "write-" + Guid.NewGuid().ToString("N") + TempSuffix;
                    var tempRaw = await folder.CreateFileAsync(tempName,
                        CreationCollisionOption.GenerateUniqueName).AsTask().ConfigureAwait(false);
                    tempName = tempRaw.Name;
                    string digest;
#if WINDOWS_UWP
                    using (var hasher = new IncrementalSha256())
                    {
                        using (var input = sourceRaw.OpenRead())
                        using (var output = await tempRaw.OpenStreamForWriteAsync().ConfigureAwait(false))
                        {
                            output.SetLength(0);
                            // Copy and hash incrementally without CryptoStream
                            var buffer = new byte[65536];
                            int read;
                            while ((read = await input.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                            {
                                hasher.Append(buffer, 0, read);
                                await output.WriteAsync(buffer, 0, read).ConfigureAwait(false);
                            }
                            await output.FlushAsync().ConfigureAwait(false);
                        }
                        digest = hasher.GetValueAndReset();
                    }
#else
                    using (var sha = SHA256.Create())
                    {
                        using (var input = sourceRaw.OpenRead())
                        using (var output = await tempRaw.OpenStreamForWriteAsync().ConfigureAwait(false))
                        {
                            output.SetLength(0);
                            using (var crypto = new CryptoStream(output, sha, CryptoStreamMode.Write))
                            {
                                await input.CopyToAsync(crypto).ConfigureAwait(false);
                                crypto.FlushFinalBlock();
                            }
                        }
                        digest = BitConverter.ToString(sha.Hash).Replace("-", "");
                    }
#endif
                    newRaw = RawFileNameFor(normalized, messageId, digest);
                    var targetRaw = await folder.CreateFileAsync(newRaw,
                        CreationCollisionOption.OpenIfExists).AsTask().ConfigureAwait(false);
                    await tempRaw.CopyAndReplaceAsync(targetRaw).AsTask().ConfigureAwait(false);
                    rawCommitted = true;

                    index = await LoadIndexAsync().ConfigureAwait(false);
                    existing = index.Entries.FirstOrDefault(e =>
                        e.AccountKey == normalized && e.MessageId == messageId);
                    oldReferencedNew = existing != null && existing.RawFileName == newRaw;
                    if (generation != CaptureGeneration())
                    {
                        if (existing == null || existing.RawFileName != newRaw)
                            await DeleteUnreferencedRawAsync(index, new[] { newRaw }).ConfigureAwait(false);
                        return;
                    }
                    // A pending delete of the identical digest must finish before
                    // that pathname can become active again. Skipping this cache
                    // write is safe and avoids a delayed delete of the new entry.
                    if (existing != null && existing.PendingDelete && existing.RawFileName == newRaw) return;
                    if (index.PendingOrphans.Contains(newRaw, StringComparer.OrdinalIgnoreCase)) return;

                    index.Entries.Remove(existing);
                    index.Entries.Add(new IndexEntry
                    {
                        AccountKey = normalized,
                        MessageId = messageId,
                        RawFileName = newRaw,
                        ByteSize = rawSize,
                        Sha256 = digest,
                        LastAccess = ++index.AccessSequence
                    });
                    var evicted = SelectEvictions(index);
                    if (generation != CaptureGeneration())
                    {
                        if (!oldReferencedNew)
                        {
                            index.Entries.RemoveAll(e => e.RawFileName == newRaw);
                            await DeleteUnreferencedRawAsync(index, new[] { newRaw }).ConfigureAwait(false);
                        }
                        return;
                    }
                    await SaveIndexAsync(index).ConfigureAwait(false);
                    indexCommitted = true;

                    var obsolete = evicted.Select(e => e.RawFileName).ToList();
                    if (existing != null && existing.RawFileName != newRaw) obsolete.Add(existing.RawFileName);
                    await DeleteUnreferencedRawAsync(index, obsolete).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    // Failed index commit leaves the old index/raw intact. A new
                    // uncommitted digest file is removed now or by orphan cleanup.
                    if (rawCommitted && !indexCommitted && index != null && !oldReferencedNew)
                    {
                        try
                        {
                            index.Entries.RemoveAll(e => e.RawFileName == newRaw);
                            await DeleteUnreferencedRawAsync(index, new[] { newRaw }).ConfigureAwait(false);
                        }
                        catch (Exception) { }
                    }
                    System.Diagnostics.Debug.WriteLine("MessageCache Store: " + ex);
                }
                finally
                {
                    if (tempName != null)
                    {
                        bool removed = await TryDeleteRawFileAsync(tempName).ConfigureAwait(false);
                        if (!removed && index != null &&
                            !index.PendingOrphans.Contains(tempName, StringComparer.OrdinalIgnoreCase))
                        {
                            index.PendingOrphans.Add(tempName);
                            try { await SaveIndexAsync(index).ConfigureAwait(false); }
                            catch (Exception) { }
                        }
                    }
                }
            }).ConfigureAwait(false);
        }

        private static List<IndexEntry> SelectEvictions(CacheIndex index)
        {
            var evicted = new List<IndexEntry>();
            long total = 0;
            foreach (var entry in index.Entries)
                total = checked(total + entry.ByteSize);
            if (total <= EffectiveMaxTotalBytes) return evicted;
            foreach (var entry in index.Entries.OrderBy(e => e.LastAccess).ToList())
            {
                if (total <= EffectiveMaxTotalBytes) break;
                if (HasLease(entry.RawFileName)) continue;
                index.Entries.Remove(entry);
                evicted.Add(entry);
                total -= entry.ByteSize;
            }
            return evicted;
        }

        private static async Task<bool> PurgeMatchingAsync(string accountKey, Func<IndexEntry, bool> matches)
        {
            return await QueueGlobalOperation(async () =>
            {
                try
                {
                    var index = await LoadIndexAsync().ConfigureAwait(false);
                    bool changed = false;
                    foreach (var entry in index.Entries.Where(matches))
                    {
                        if (!entry.PendingDelete) changed = true;
                        entry.PendingDelete = true;
                    }
                    return await CommitDestructiveAsync(index, changed).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("MessageCache purge: " + ex);
                    return false;
                }
            }).ConfigureAwait(false);
        }

        internal static async Task<bool> DeleteAsync(string accountKey, string messageId)
        {
            string normalized = NormalizeAccount(accountKey);
            if (normalized == null) return true;
            InvalidateStores();
            return await PurgeMatchingAsync(normalized, e =>
                e.AccountKey == normalized && e.MessageId == messageId).ConfigureAwait(false);
        }

        internal static async Task<bool> PurgeAccountAsync(string accountKey)
        {
            string normalized = NormalizeAccount(accountKey);
            if (normalized == null) return true;
            InvalidateStores();
            return await PurgeMatchingAsync(normalized, e => e.AccountKey == normalized).ConfigureAwait(false);
        }

        internal static async Task<bool> PurgeAccountFolderAsync(string accountKey, string folder)
        {
            string normalized = NormalizeAccount(accountKey);
            if (normalized == null) return true;
            InvalidateStores();
            string prefix = folder + ":";
            return await PurgeMatchingAsync(normalized, e => e.AccountKey == normalized &&
                e.MessageId.StartsWith(prefix, StringComparison.Ordinal)).ConfigureAwait(false);
        }

        internal static async Task<bool> PurgePurgedIdsAsync(string accountKey, string[] purgedIds)
        {
            string normalized = NormalizeAccount(accountKey);
            if (normalized == null || purgedIds == null || purgedIds.Length == 0) return true;
            InvalidateStores();
            var ids = new HashSet<string>(purgedIds, StringComparer.Ordinal);
            return await PurgeMatchingAsync(normalized, e => e.AccountKey == normalized && ids.Contains(e.MessageId)).ConfigureAwait(false);
        }

        // Corruption removes only the exact generation that failed replay. It does
        // not invalidate the load's store token or a newer replacement entry.
        private static async Task MarkCorruptAsync(string accountKey, string messageId, string rawFileName)
        {
            string normalized = NormalizeAccount(accountKey);
            if (normalized == null) return;
            await QueueGlobalOperation(async () =>
            {
                try
                {
                    var index = await LoadIndexAsync().ConfigureAwait(false);
                    var entry = index.Entries.FirstOrDefault(e => e.AccountKey == normalized &&
                        e.MessageId == messageId && e.RawFileName == rawFileName);
                    if (entry == null) return;
                    entry.PendingDelete = true;
                    await SaveIndexAsync(index).ConfigureAwait(false);
                    await RetryPendingDeletionsAsync(index).ConfigureAwait(false);
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("MessageCache corrupt cleanup: " + ex); }
            }).ConfigureAwait(false);
        }

        internal static async Task<bool> ReplayCachedAsync(string accountKey, string messageId,
            MessageDocument document, CancellationToken cancellation)
        {
            CacheHandle handle;
            try
            {
                handle = await FindCachedAsync(accountKey, messageId, cancellation,
                    lease: true, bounded: true).ConfigureAwait(false);
            }
            catch (MessageCacheLookupTimeoutException)
            {
                cancellation.ThrowIfCancellationRequested();
                return false;
            }
            catch (IOException)
            {
                // Metadata/index I/O before any document bytes is a clean miss.
                cancellation.ThrowIfCancellationRequested();
                return false;
            }
            if (handle == null) return false;

            try
            {
                cancellation.ThrowIfCancellationRequested();
                var file = await ApplicationData.Current.LocalCacheFolder
                    .GetFileAsync(handle.RawFileName).AsTask().ConfigureAwait(false);
#if WINDOWS_UWP
                using (var hasher = new IncrementalSha256())
                using (var input = await file.OpenStreamForReadAsync().ConfigureAwait(false))
                {
                    const int chunkSize = 65536;
                    byte[] buffer = new byte[chunkSize];
                    int read;
                    long total = 0;
                    while ((read = await input.ReadAsync(buffer, 0, chunkSize, cancellation).ConfigureAwait(false)) > 0)
                    {
                        hasher.Append(buffer, 0, read);
                        // Explicit bounded copy instead of AsMemory().ToArray()
                        var chunk = new byte[read];
                        System.Buffer.BlockCopy(buffer, 0, chunk, 0, read);
                        await document.AppendAsync(chunk, handle.ByteSize).ConfigureAwait(false);
                        total += read;
                    }
                    string digest = hasher.GetValueAndReset();
                    if (total != handle.ByteSize || digest != handle.Entry.Sha256)
                        throw new InvalidDataException("Cached message integrity check failed.");
                    document.Finish();
                    return true;
                }
#else
                using (var sha = SHA256.Create())
                using (var input = await file.OpenStreamForReadAsync().ConfigureAwait(false))
                {
                    const int chunkSize = 65536;
                    byte[] buffer = new byte[chunkSize];
                    int read;
                    long total = 0;
                    while ((read = await input.ReadAsync(buffer, 0, chunkSize, cancellation).ConfigureAwait(false)) > 0)
                    {
                        sha.TransformBlock(buffer, 0, read, null, 0);
                        // Explicit bounded copy instead of AsMemory().ToArray()
                        var chunk = new byte[read];
                        System.Buffer.BlockCopy(buffer, 0, chunk, 0, read);
                        await document.AppendAsync(chunk, handle.ByteSize).ConfigureAwait(false);
                        total += read;
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    string digest = BitConverter.ToString(sha.Hash).Replace("-", "");
                    if (total != handle.ByteSize || digest != handle.Entry.Sha256)
                        throw new InvalidDataException("Cached message integrity check failed.");
                    document.Finish();
                    return true;
                }
#endif
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                cancellation.ThrowIfCancellationRequested();
                Detach(MarkCorruptAsync(accountKey, messageId, handle.RawFileName));
                throw new MessageCacheCorruptException("Cached message replay failed.", ex);
            }
            finally
            {
                ReleaseReplayLease(handle.RawFileName);
            }
        }

        internal static async Task CleanupTempFilesAsync()
        {
            await QueueGlobalOperation(async () =>
            {
                try
                {
                    var index = await LoadIndexAsync().ConfigureAwait(false);
                    var files = await ApplicationData.Current.LocalCacheFolder.GetFilesAsync().AsTask().ConfigureAwait(false);
                    bool changed = false;
                    foreach (var file in files)
                    {
                        if (IsTrackedRawFile(file.Name) &&
                            !index.Entries.Any(e => e.RawFileName.Equals(file.Name, StringComparison.OrdinalIgnoreCase)) &&
                            !index.PendingOrphans.Contains(file.Name, StringComparer.OrdinalIgnoreCase))
                        {
                            index.PendingOrphans.Add(file.Name);
                            changed = true;
                        }
                    }
                    if (changed) await SaveIndexAsync(index).ConfigureAwait(false);
                    await RetryPendingDeletionsAsync(index).ConfigureAwait(false);
                    foreach (var file in files)
                    {
                        if (!IsMessageTempFile(file.Name)) continue;
                        try { await file.DeleteAsync().AsTask().ConfigureAwait(false); }
                        catch (Exception) { }
                    }
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("MessageCache maintenance: " + ex); }
            }).ConfigureAwait(false);
        }

#if RELEASECHECKS
        internal static long TestMaxMessageBytes;
        internal static long TestMaxTotalBytes;
        internal static void ResetTestLimits()
        {
            TestMaxMessageBytes = 0;
            TestMaxTotalBytes = 0;
        }
#endif

        private static long EffectiveMaxMessageBytes
        {
            get
            {
#if RELEASECHECKS
                return TestMaxMessageBytes > 0 ? TestMaxMessageBytes : MaxMessageBytes;
#else
                return MaxMessageBytes;
#endif
            }
        }

        private static long EffectiveMaxTotalBytes
        {
            get
            {
#if RELEASECHECKS
                return TestMaxTotalBytes > 0 ? TestMaxTotalBytes : MaxTotalBytes;
#else
                return MaxTotalBytes;
#endif
            }
        }
    }

    internal sealed class MessageCacheCorruptException : Exception
    {
        internal MessageCacheCorruptException(string message) : base(message) { }
        internal MessageCacheCorruptException(string message, Exception inner) : base(message, inner) { }
    }
}
