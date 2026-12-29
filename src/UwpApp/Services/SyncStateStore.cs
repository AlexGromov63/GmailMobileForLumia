using System;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using Windows.Storage;

namespace GmailMobile.Services
{
    internal enum SyncReadStatus { Present, Absent, Unavailable, Invalid }

    /// <summary>
    /// Password-free incremental synchronization state for one saved account.
    /// Every value is a bounded scalar, so the persisted record stays a few
    /// hundred bytes on a phone and later notification surfaces can use the
    /// last-notified UID as an O(1) duplicate filter.
    /// </summary>
    public sealed class SyncState
    {
        internal SyncState()
        {
        }

        /// <summary>Normalized (trimmed, lower-case) account address.</summary>
        public string AccountKey { get; internal set; }

        /// <summary>INBOX UIDVALIDITY the remaining values belong to.</summary>
        public string UidValidity { get; internal set; }

        /// <summary>Highest INBOX UID already processed for this validity.</summary>
        public long HighWaterUid { get; internal set; }

        /// <summary>Last reported STATUS INBOX UNSEEN value.</summary>
        public int UnreadCount { get; internal set; }

        /// <summary>UTC time of the last successful INBOX synchronization.</summary>
        public DateTime LastSuccessfulSyncUtc { get; internal set; }

        /// <summary>
        /// True once a baseline was established. A first run (or a UIDVALIDITY
        /// reset) stores the current high-water mark and reports no history.
        /// </summary>
        public bool IsBaselineInitialized { get; internal set; }

        /// <summary>UIDVALIDITY the last-notified UID belongs to.</summary>
        public string NotifiedUidValidity { get; internal set; }

        /// <summary>
        /// Highest UID already handed to a notification/tile surface. Later
        /// surfaces advance it so the same message is never announced twice,
        /// including after a restart.
        /// </summary>
        public long LastNotifiedUid { get; internal set; }

        /// <summary>New messages observed by the last successful run.</summary>
        public int LastNewMessageCount { get; internal set; }

        /// <summary>UTC time a later surface last recorded a notification.</summary>
        public DateTime LastNotificationUtc { get; internal set; }

        // Oldest UID whose toast was not accepted. Independent of HighWaterUid,
        // so the next sync can rediscover it without replaying successful work.
        public long NotificationRetryUid { get; internal set; }
        public string NotificationRetryUidValidity { get; internal set; }
    }

    /// <summary>
    /// Versioned, atomic per-account persistence for <see cref="SyncState"/>.
    /// One small JSON value per account is written to LocalSettings, so a
    /// single assignment is coherent even if the process is terminated; there
    /// is no in-memory cache, which makes the state survive a restart and an
    /// account switch by construction. No password is ever stored here.
    /// Storage failures are contained and never throw.
    /// </summary>
    public static class SyncStateStore
    {
        internal const int FormatVersion = 1;

        // LocalSettings keys are limited in length, so the normalized account
        // key is hashed for the key name and stored verbatim inside the record
        // for verification. The record itself contains no secret.
        private const string KeyPrefix = "mail_sync_state_";
        private const int MaxJsonBytes = 4096;
        private static readonly object Sync = new object();

        [DataContract]
        private sealed class SyncStateDto
        {
            [DataMember(Name = "v")] public int Version { get; set; }
            [DataMember(Name = "account")] public string AccountKey { get; set; }
            [DataMember(Name = "validity")] public string UidValidity { get; set; }
            [DataMember(Name = "highwater")] public long HighWaterUid { get; set; }
            [DataMember(Name = "unread")] public int UnreadCount { get; set; }
            [DataMember(Name = "synced")] public long LastSuccessfulSyncTicks { get; set; }
            [DataMember(Name = "baseline")] public bool IsBaselineInitialized { get; set; }
            [DataMember(Name = "notified_validity")] public string NotifiedUidValidity { get; set; }
            [DataMember(Name = "notified_uid")] public long LastNotifiedUid { get; set; }
            [DataMember(Name = "new_count")] public int LastNewMessageCount { get; set; }
            [DataMember(Name = "notified_ticks")] public long LastNotificationTicks { get; set; }
            [DataMember(Name = "retry_uid")] public long NotificationRetryUid { get; set; }
            [DataMember(Name = "retry_validity")] public string NotificationRetryUidValidity { get; set; }
        }

        // Read-only consumers may display an empty snapshot on failure.
        // Writers must distinguish a first launch from a failed read.
        public static SyncState Load(string accountKey)
        {
            Read(accountKey, out var state);
            return state;
        }

        internal static SyncReadStatus Read(string accountKey, out SyncState state)
        {
            var normalized = AccountStore.NormalizeKey(accountKey);
            state = new SyncState { AccountKey = normalized };
            if (normalized == null) return SyncReadStatus.Invalid;
            lock (Sync) return ReadLocked(normalized, out state);
        }

        internal static bool RepairInvalid(string accountKey)
        {
            lock (Sync)
                return Read(accountKey, out _) == SyncReadStatus.Invalid && Clear(accountKey);
        }

        /// <summary>
        /// Atomically replaces the state for the account named by
        /// <see cref="SyncState.AccountKey"/>. Returns false when storage is
        /// unavailable; the caller's in-memory result still stands.
        /// </summary>
        public static bool Save(SyncState state)
        {
            if (state == null) return false;
            var normalized = AccountStore.NormalizeKey(state.AccountKey);
            if (normalized == null) return false;
            lock (Sync)
            {
                return SaveLocked(normalized, state);
            }
        }

        /// <summary>Removes the stored state for one account. Never throws.</summary>
        public static bool Clear(string accountKey)
        {
            var normalized = AccountStore.NormalizeKey(accountKey);
            if (normalized == null) return false;
            lock (Sync)
            {
                try
                {
                    var values = ApplicationData.Current.LocalSettings.Values;
                    if (values == null) return false;
                    var key = StorageKey(normalized);
                    if (!values.ContainsKey(key)) return true;
                    values.Remove(key);
                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// Records that a later surface (toast, tile) handled every new message
        /// up to <paramref name="lastUid"/>. The load/save pair runs under one
        /// lock so a concurrent sync cannot lose the marker. Returns false when
        /// the account has no baseline yet or storage fails.
        /// </summary>
        public static bool RecordNotification(string accountKey, string uidValidity, long lastUid, int count)
        {
            var normalized = AccountStore.NormalizeKey(accountKey);
            if (normalized == null) return false;
            lock (Sync)
            {
                if (ReadLocked(normalized, out var state) != SyncReadStatus.Present ||
                    !state.IsBaselineInitialized || (uidValidity != null && state.UidValidity != uidValidity))
                    return false;
                state.NotifiedUidValidity = uidValidity ?? state.UidValidity;
                state.LastNotifiedUid = Math.Max(0L, lastUid);
                state.LastNotificationUtc = DateTime.UtcNow;
                state.LastNewMessageCount = Math.Max(0, count);
                state.NotificationRetryUid = 0;
                state.NotificationRetryUidValidity = null;
                return SaveLocked(normalized, state);
            }
        }

        public static bool SetNotificationRetry(string accountKey, string uidValidity, long firstUid)
        {
            var normalized = AccountStore.NormalizeKey(accountKey);
            if (normalized == null || firstUid <= 0) return false;
            lock (Sync)
            {
                if (ReadLocked(normalized, out var state) != SyncReadStatus.Present ||
                    !state.IsBaselineInitialized || (uidValidity != null && state.UidValidity != uidValidity))
                    return false;
                if (state.NotificationRetryUid > 0 &&
                    string.Equals(state.NotificationRetryUidValidity, uidValidity, StringComparison.Ordinal))
                    state.NotificationRetryUid = Math.Min(state.NotificationRetryUid, firstUid);
                else state.NotificationRetryUid = firstUid;
                state.NotificationRetryUidValidity = uidValidity ?? state.UidValidity;
                return SaveLocked(normalized, state);
            }
        }

        // Caller must hold Sync.
        private static SyncReadStatus ReadLocked(string normalizedKey, out SyncState state)
        {
            state = new SyncState { AccountKey = normalizedKey };
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                if (values == null) return SyncReadStatus.Unavailable;
                var storageKey = StorageKey(normalizedKey);
                if (!values.ContainsKey(storageKey)) return SyncReadStatus.Absent;
                var json = values[storageKey] as string;
                if (string.IsNullOrEmpty(json) || json.Length > MaxJsonBytes) return SyncReadStatus.Invalid;
                var dto = Deserialize(json);
                if (dto == null ||
                    dto.Version != FormatVersion || !dto.IsBaselineInitialized ||
                    string.IsNullOrWhiteSpace(dto.UidValidity) ||
                    dto.HighWaterUid < 0 || dto.HighWaterUid > uint.MaxValue ||
                    dto.NotificationRetryUid < 0 ||
                    (dto.NotificationRetryUid > 0 && dto.NotificationRetryUidValidity != dto.UidValidity) ||
                    !string.Equals(dto.AccountKey, normalizedKey, StringComparison.Ordinal))
                {
                    return SyncReadStatus.Invalid;
                }
                state = new SyncState
                {
                    AccountKey = normalizedKey,
                    UidValidity = dto.UidValidity,
                    HighWaterUid = dto.HighWaterUid,
                    UnreadCount = dto.UnreadCount,
                    LastSuccessfulSyncUtc = ToUtc(dto.LastSuccessfulSyncTicks),
                    IsBaselineInitialized = dto.IsBaselineInitialized,
                    NotifiedUidValidity = dto.NotifiedUidValidity,
                    LastNotifiedUid = dto.LastNotifiedUid,
                    LastNewMessageCount = dto.LastNewMessageCount,
                    LastNotificationUtc = ToUtc(dto.LastNotificationTicks),
                    NotificationRetryUid = dto.NotificationRetryUid,
                    NotificationRetryUidValidity = dto.NotificationRetryUidValidity
                };
                return SyncReadStatus.Present;
            }
            catch (Exception)
            {
                return SyncReadStatus.Unavailable;
            }
        }

        // Caller must hold Sync.
        private static bool SaveLocked(string normalizedKey, SyncState state)
        {
            try
            {
                var dto = new SyncStateDto
                {
                    Version = FormatVersion,
                    AccountKey = normalizedKey,
                    UidValidity = state.UidValidity,
                    HighWaterUid = state.HighWaterUid,
                    UnreadCount = state.UnreadCount,
                    LastSuccessfulSyncTicks = ToTicks(state.LastSuccessfulSyncUtc),
                    IsBaselineInitialized = state.IsBaselineInitialized,
                    NotifiedUidValidity = state.NotifiedUidValidity,
                    LastNotifiedUid = state.LastNotifiedUid,
                    LastNewMessageCount = state.LastNewMessageCount,
                    LastNotificationTicks = ToTicks(state.LastNotificationUtc),
                    NotificationRetryUid = state.NotificationRetryUid,
                    NotificationRetryUidValidity = state.NotificationRetryUidValidity
                };
                var json = Serialize(dto);
                if (string.IsNullOrEmpty(json) || json.Length > MaxJsonBytes) return false;
                var values = ApplicationData.Current.LocalSettings.Values;
                if (values == null) return false;
                values[StorageKey(normalizedKey)] = json;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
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

        private static string Serialize(SyncStateDto dto)
        {
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(SyncStateDto)).WriteObject(stream, dto);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static SyncStateDto Deserialize(string json)
        {
            try
            {
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    return (SyncStateDto)new DataContractJsonSerializer(typeof(SyncStateDto)).ReadObject(stream);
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
