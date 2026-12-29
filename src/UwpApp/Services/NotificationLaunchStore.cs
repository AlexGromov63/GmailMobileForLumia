using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Windows.Storage;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    /// <summary>
    /// Password-free preview of one message that a toast may open. Only the
    /// bounded fields the reader needs immediately are kept; never a message
    /// body or attachment.
    /// </summary>
    public sealed class NotificationLaunchRecord
    {
        internal NotificationLaunchRecord()
        {
            AccountKey = string.Empty;
            EmailId = string.Empty;
            Folder = string.Empty;
            UidValidity = string.Empty;
            From = string.Empty;
            To = string.Empty;
            Subject = string.Empty;
            Snippet = string.Empty;
            Body = string.Empty;
            StoredUtc = DateTime.UtcNow;
        }

        public string AccountKey { get; internal set; }
        public string EmailId { get; internal set; }
        public string Folder { get; internal set; }
        public string UidValidity { get; internal set; }
        public long Uid { get; internal set; }
        public string From { get; internal set; }
        public string To { get; internal set; }
        public string Subject { get; internal set; }
        public string Snippet { get; internal set; }
        public string Body { get; internal set; }
        public DateTime Timestamp { get; internal set; }
        public DateTime StoredUtc { get; internal set; }
        public bool IsPartial { get; internal set; }

        /// <summary>Rebuilds the reader-ready preview for this record.</summary>
        public Email ToEmail()
        {
            return new Email
            {
                Id = EmailId ?? string.Empty,
                ThreadId = string.Empty,
                From = From ?? string.Empty,
                To = To ?? string.Empty,
                Subject = Subject ?? string.Empty,
                Snippet = MailPreviewText.Readable(Snippet),
                Body = Body ?? string.Empty,
                Timestamp = Timestamp,
                IsPartial = IsPartial,
                IsRead = false
            };
        }
    }

    /// <summary>
    /// Small bounded per-account store of toast launch previews. Each account
    /// has its own versioned JSON file in LocalFolder written through a unique
    /// temporary file and an atomic replace, avoiding the settings container's
    /// 8 KiB per-value limit. It keeps at most <see cref="MaxRecordsPerAccount"/>
    /// message records plus one summary target (account only, no message).
    /// Message bodies are never persisted. Records survive a restart so a
    /// toast tap can open the reader cold, and are cleared per account on
    /// removal/rejection/sign-out. No password is ever stored.
    /// Every failure is contained; reads degrade to "not found".
    /// </summary>
    public static class NotificationLaunchStore
    {
        public const int MaxRecordsPerAccount = 25;

        private const int FormatVersion = 2;
        private const string KeyPrefix = "mail_notification_launch_";
        private const string FileSuffix = ".json";
        private const int MaxJsonBytes = 65536;
        private const int MaxFromChars = 200;
        private const int MaxToChars = 200;
        private const int MaxSubjectChars = 300;
        private const int MaxSnippetChars = 500;

        private static readonly object Sync = new object();

        [DataContract]
        private sealed class LaunchDto
        {
            [DataMember(Name = "v")] public int Version { get; set; }
            [DataMember(Name = "account")] public string AccountKey { get; set; }
            [DataMember(Name = "summary")] public string SummaryAccountKey { get; set; }
            [DataMember(Name = "items")] public List<LaunchItemDto> Items { get; set; }
        }

        [DataContract]
        private sealed class LaunchItemDto
        {
            [DataMember(Name = "id")] public string EmailId { get; set; }
            [DataMember(Name = "folder")] public string Folder { get; set; }
            [DataMember(Name = "validity")] public string UidValidity { get; set; }
            [DataMember(Name = "uid")] public long Uid { get; set; }
            [DataMember(Name = "from")] public string From { get; set; }
            [DataMember(Name = "to")] public string To { get; set; }
            [DataMember(Name = "subject")] public string Subject { get; set; }
            [DataMember(Name = "snippet")] public string Snippet { get; set; }
            [DataMember(Name = "ts")] public long TimestampTicks { get; set; }
            [DataMember(Name = "stored")] public long StoredTicks { get; set; }
            [DataMember(Name = "partial")] public bool IsPartial { get; set; }
        }

        /// <summary>
        /// Parses a stable folder:UIDVALIDITY:UID identity. Returns false for
        /// anything malformed (empty parts, non-numeric or oversized validity
        /// or UID); never throws.
        /// </summary>
        public static bool TryParseStableId(string emailId, out string folder, out string uidValidity, out long uid)
        {
            folder = null;
            uidValidity = null;
            uid = 0;
            if (string.IsNullOrWhiteSpace(emailId)) return false;
            var parts = emailId.Trim().Split(':');
            if (parts.Length != 3) return false;
            if (string.IsNullOrWhiteSpace(parts[0]) || parts[0].Trim().Length != parts[0].Length) return false;
            if (!IsDigits(parts[1]) || parts[1].Length > 20) return false;
            long parsed;
            if (!IsDigits(parts[2]) ||
                !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out parsed) ||
                parsed <= 0)
                return false;
            folder = parts[0];
            uidValidity = parts[1];
            uid = parsed;
            return true;
        }

        internal static bool IsDigits(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            for (int i = 0; i < value.Length; i++)
                if (value[i] < '0' || value[i] > '9') return false;
            return true;
        }

        /// <summary>
        /// Stores (or replaces) the preview for one message of one account,
        /// evicting beyond the bound. Only valid stable identities are kept.
        /// The body is intentionally never stored.
        /// </summary>
        public static bool Record(string accountKey, Email email)
        {
            var key = AccountStore.NormalizeKey(accountKey);
            var record = CreateRecord(key, email);
            return record != null && RecordRecord(record);
        }

        private static NotificationLaunchRecord CreateRecord(string key, Email email)
        {
            if (key == null || email == null) return null;
            string folder, validity;
            long uid;
            if (!TryParseStableId(email.Id, out folder, out validity, out uid)) return null;
            return new NotificationLaunchRecord
            {
                AccountKey = key,
                EmailId = email.Id.Trim(),
                Folder = folder,
                UidValidity = validity,
                Uid = uid,
                From = Limit(email.From, MaxFromChars),
                To = Limit(email.To, MaxToChars),
                Subject = Limit(email.Subject, MaxSubjectChars),
                Snippet = Limit(email.Snippet, MaxSnippetChars),
                Body = string.Empty,
                Timestamp = email.Timestamp,
                IsPartial = email.IsPartial,
                StoredUtc = DateTime.UtcNow
            };
        }

        // One serialized load/save cycle for an entire toast burst.
        internal static bool RecordBatch(string accountKey, IReadOnlyList<Email> messages, bool includeSummary)
        {
            var key = AccountStore.NormalizeKey(accountKey);
            if (key == null || messages == null || messages.Count == 0) return false;
            lock (Sync)
            {
                var existing = LoadLocked(key);
                var items = new List<NotificationLaunchRecord>(existing.Items);
                foreach (var message in messages)
                {
                    var record = CreateRecord(key, message);
                    if (record == null) return false;
                    items.RemoveAll(item => string.Equals(item.EmailId, record.EmailId, StringComparison.Ordinal));
                    items.Add(record);
                }
                items.Sort(CompareNewestFirst);
                if (items.Count > MaxRecordsPerAccount)
                    items.RemoveRange(MaxRecordsPerAccount, items.Count - MaxRecordsPerAccount);
                existing.Items = items;
                if (includeSummary) existing.SummaryAccountKey = key;
                return SaveLocked(key, existing);
            }
        }

        internal static bool RecordRecord(NotificationLaunchRecord record)
        {
            if (record == null) return false;
            var key = AccountStore.NormalizeKey(record.AccountKey);
            if (key == null || string.IsNullOrWhiteSpace(record.EmailId)) return false;
            lock (Sync)
            {
                var existing = LoadLocked(key);
                var items = new List<NotificationLaunchRecord>();
                for (int i = 0; i < existing.Items.Count; i++)
                {
                    if (!string.Equals(existing.Items[i].EmailId, record.EmailId, StringComparison.Ordinal))
                        items.Add(existing.Items[i]);
                }
                record.AccountKey = key;
                record.Body = string.Empty;
                items.Add(record);
                items.Sort(CompareNewestFirst);
                if (items.Count > MaxRecordsPerAccount)
                    items.RemoveRange(MaxRecordsPerAccount, items.Count - MaxRecordsPerAccount);
                existing.Items = items;
                return SaveLocked(key, existing);
            }
        }

        /// <summary>Records only a summary (account/Inbox) activation target.</summary>
        public static bool RecordSummary(string accountKey)
        {
            var key = AccountStore.NormalizeKey(accountKey);
            if (key == null) return false;
            lock (Sync)
            {
                var existing = LoadLocked(key);
                existing.SummaryAccountKey = key;
                return SaveLocked(key, existing);
            }
        }

        public static bool TryGet(string accountKey, string emailId, out NotificationLaunchRecord record)
        {
            record = null;
            var key = AccountStore.NormalizeKey(accountKey);
            if (key == null || string.IsNullOrWhiteSpace(emailId)) return false;
            lock (Sync)
            {
                var stored = LoadLocked(key);
                for (int i = 0; i < stored.Items.Count; i++)
                {
                    if (string.Equals(stored.Items[i].EmailId, emailId.Trim(), StringComparison.Ordinal))
                    {
                        record = stored.Items[i];
                        return true;
                    }
                }
                return false;
            }
        }

        /// <summary>The bounded records for one account, newest UID first.</summary>
        public static IReadOnlyList<NotificationLaunchRecord> GetRecent(string accountKey)
        {
            var key = AccountStore.NormalizeKey(accountKey);
            if (key == null) return new NotificationLaunchRecord[0];
            lock (Sync)
            {
                var stored = LoadLocked(key);
                var items = new List<NotificationLaunchRecord>(stored.Items);
                items.Sort(CompareNewestFirst);
                return new System.Collections.ObjectModel.ReadOnlyCollection<NotificationLaunchRecord>(items);
            }
        }

        public static int Count(string accountKey)
        {
            var key = AccountStore.NormalizeKey(accountKey);
            if (key == null) return 0;
            lock (Sync) { return LoadLocked(key).Items.Count; }
        }

        /// <summary>Returns the recorded summary target for an account, if any.</summary>
        public static bool TryGetSummaryTarget(string accountKey, out string summaryAccountKey)
        {
            summaryAccountKey = null;
            var key = AccountStore.NormalizeKey(accountKey);
            if (key == null) return false;
            lock (Sync)
            {
                var stored = LoadLocked(key);
                if (string.IsNullOrEmpty(stored.SummaryAccountKey)) return false;
                summaryAccountKey = stored.SummaryAccountKey;
                return true;
            }
        }

        /// <summary>Removes every launch record and the summary target of one account. Never throws.</summary>
        public static bool ClearAccount(string accountKey)
        {
            var key = AccountStore.NormalizeKey(accountKey);
            if (key == null) return false;
            lock (Sync)
            {
                try
                {
                    return Task.Run(() => ClearCoreAsync(key)).GetAwaiter().GetResult();
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        private sealed class StoredSet
        {
            internal string SummaryAccountKey;
            internal List<NotificationLaunchRecord> Items = new List<NotificationLaunchRecord>();
        }

        // Caller must hold Sync.
        private static StoredSet LoadLocked(string normalizedKey)
        {
            try
            {
                return Task.Run(() => LoadCoreAsync(normalizedKey)).GetAwaiter().GetResult();
            }
            catch (Exception)
            {
                return new StoredSet();
            }
        }

        private static async Task<StoredSet> LoadCoreAsync(string normalizedKey)
        {
            var empty = new StoredSet();
            try
            {
                string json = await ReadFileAsync(FileName(normalizedKey)).ConfigureAwait(false);
                if (string.IsNullOrEmpty(json) || json.Length > MaxJsonBytes) return empty;
                var dto = Deserialize(json);
                if (dto == null || dto.Version != FormatVersion ||
                    !string.Equals(dto.AccountKey, normalizedKey, StringComparison.Ordinal))
                    return empty;
                var set = new StoredSet { SummaryAccountKey = dto.SummaryAccountKey };
                if (dto.Items != null)
                {
                    for (int i = 0; i < dto.Items.Count && set.Items.Count < MaxRecordsPerAccount; i++)
                    {
                        var item = dto.Items[i];
                        if (item == null) continue;
                        string folder, validity;
                        long uid;
                        if (!TryParseStableId(item.EmailId, out folder, out validity, out uid)) continue;
                        if (!string.Equals(item.UidValidity, validity, StringComparison.Ordinal) || item.Uid != uid) continue;
                        set.Items.Add(new NotificationLaunchRecord
                        {
                            AccountKey = normalizedKey,
                            EmailId = item.EmailId,
                            Folder = item.Folder ?? folder,
                            UidValidity = validity,
                            Uid = uid,
                            From = item.From ?? string.Empty,
                            To = item.To ?? string.Empty,
                            Subject = item.Subject ?? string.Empty,
                            Snippet = item.Snippet ?? string.Empty,
                            Body = string.Empty,
                            Timestamp = ToUtc(item.TimestampTicks),
                            StoredUtc = ToUtc(item.StoredTicks),
                            IsPartial = item.IsPartial
                        });
                    }
                }
                return set;
            }
            catch (Exception)
            {
                return empty;
            }
        }

        // Caller must hold Sync.
        private static bool SaveLocked(string normalizedKey, StoredSet set)
        {
            try
            {
                var dto = new LaunchDto
                {
                    Version = FormatVersion,
                    AccountKey = normalizedKey,
                    SummaryAccountKey = set.SummaryAccountKey,
                    Items = new List<LaunchItemDto>()
                };
                for (int i = 0; i < set.Items.Count; i++)
                {
                    var r = set.Items[i];
                    dto.Items.Add(new LaunchItemDto
                    {
                        EmailId = r.EmailId,
                        Folder = r.Folder,
                        UidValidity = r.UidValidity,
                        Uid = r.Uid,
                        From = r.From,
                        To = r.To,
                        Subject = r.Subject,
                        Snippet = r.Snippet,
                        TimestampTicks = ToTicks(r.Timestamp),
                        StoredTicks = ToTicks(r.StoredUtc),
                        IsPartial = r.IsPartial
                    });
                }
                // Match the reader's byte limit even for escaped or multibyte
                // previews. Discard older entries before dropping a new toast.
                var bytes = Serialize(dto);
                while (bytes.Length > MaxJsonBytes && dto.Items.Count > 1)
                {
                    int keep = Math.Max(1, dto.Items.Count * MaxJsonBytes / bytes.Length);
                    dto.Items.RemoveRange(keep, dto.Items.Count - keep);
                    bytes = Serialize(dto);
                }
                if (bytes.Length > MaxJsonBytes) return false;
                return Task.Run(() => SaveCoreAsync(normalizedKey, bytes)).GetAwaiter().GetResult();
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static async Task<string> ReadFileAsync(string fileName)
        {
            try
            {
                var folder = ApplicationData.Current.LocalFolder;
                StorageFile file;
                try { file = await folder.GetFileAsync(fileName).AsTask().ConfigureAwait(false); }
                catch (FileNotFoundException) { return null; }
                using (var input = await file.OpenStreamForReadAsync().ConfigureAwait(false))
                using (var memory = new MemoryStream())
                {
                    var buffer = new byte[4096];
                    while (true)
                    {
                        int read = await input.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                        if (read <= 0) break;
                        if (memory.Length + read > MaxJsonBytes) return null;
                        memory.Write(buffer, 0, read);
                    }
                    return Encoding.UTF8.GetString(memory.ToArray(), 0, (int)memory.Length);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static async Task<bool> SaveCoreAsync(string normalizedKey, byte[] bytes)
        {
            var folder = ApplicationData.Current.LocalFolder;
            string fileName = FileName(normalizedKey);
            StorageFile temporary = null;
            try
            {
                // OpenIfExists creates the destination once; CopyAndReplaceAsync
                // then atomically replaces that existing file, leaving the prior
                // valid JSON untouched if the write or replacement fails.
                var target = await folder.CreateFileAsync(fileName,
                    CreationCollisionOption.OpenIfExists).AsTask().ConfigureAwait(false);
                temporary = await folder.CreateFileAsync(
                    fileName + "." + Guid.NewGuid().ToString("N") + ".tmp",
                    CreationCollisionOption.GenerateUniqueName).AsTask().ConfigureAwait(false);
                using (var output = await temporary.OpenStreamForWriteAsync().ConfigureAwait(false))
                {
                    output.SetLength(0);
                    await output.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    await output.FlushAsync().ConfigureAwait(false);
                }
                await temporary.CopyAndReplaceAsync(target).AsTask().ConfigureAwait(false);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                if (temporary != null)
                {
                    try { await temporary.DeleteAsync().AsTask().ConfigureAwait(false); }
                    catch (Exception) { }
                }
            }
        }

        private static async Task<bool> ClearCoreAsync(string normalizedKey)
        {
            bool removed = true;
            try
            {
                var folder = ApplicationData.Current.LocalFolder;
                string canonical = FileName(normalizedKey);
                var files = await folder.GetFilesAsync().AsTask().ConfigureAwait(false);
                foreach (var file in files)
                {
                    bool target = file.Name.Equals(canonical, StringComparison.OrdinalIgnoreCase);
                    bool temporary = file.Name.StartsWith(canonical + ".", StringComparison.OrdinalIgnoreCase) &&
                        file.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
                    if (!target && !temporary) continue;
                    try { await file.DeleteAsync().AsTask().ConfigureAwait(false); }
                    catch (FileNotFoundException) { }
                    catch (Exception) { removed = false; }
                }
                return removed;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static int CompareNewestFirst(NotificationLaunchRecord first, NotificationLaunchRecord second)
        {
            int byUid = second.Uid.CompareTo(first.Uid);
            if (byUid != 0) return byUid;
            return second.StoredUtc.CompareTo(first.StoredUtc);
        }

        private static string Limit(string value, int maxChars)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var trimmed = value.Trim();
            return trimmed.Length <= maxChars ? trimmed : trimmed.Substring(0, maxChars);
        }

        private static string FileName(string normalizedKey)
        {
            return StorageKey(normalizedKey) + FileSuffix;
        }

        private static string StorageKey(string normalizedKey)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(normalizedKey));
                var key = new StringBuilder(KeyPrefix.Length + 32);
                key.Append(KeyPrefix);
                for (int i = 0; i < 16; i++) key.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
                return key.ToString();
            }
        }

        private static byte[] Serialize(LaunchDto dto)
        {
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(LaunchDto)).WriteObject(stream, dto);
                return stream.ToArray();
            }
        }

        private static LaunchDto Deserialize(string json)
        {
            try
            {
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    return (LaunchDto)new DataContractJsonSerializer(typeof(LaunchDto)).ReadObject(stream);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static long ToTicks(DateTime value) =>
            value == default(DateTime) ? 0L : value.ToUniversalTime().Ticks;

        private static DateTime ToUtc(long ticks)
        {
            if (ticks <= 0 || ticks > DateTime.MaxValue.Ticks) return default(DateTime);
            return new DateTime(ticks, DateTimeKind.Utc);
        }
    }
}
