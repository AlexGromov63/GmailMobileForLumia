using System;
using System.Collections.Generic;
using System.Globalization;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using GmailMobile.Localization;

namespace GmailMobile.Services
{
    /// <summary>
    /// Snapshot published by <see cref="LiveTileService.Refresh"/>. In private
    /// mode the latest-message fields are null: counts only reach the tile.
    /// </summary>
    public sealed class LiveTileUpdate
    {
        internal LiveTileUpdate(int totalUnread, int accountCount, string latestAddress,
            string latestFrom, string latestSubject, bool showDetails)
        {
            TotalUnread = totalUnread;
            AccountCount = accountCount;
            LatestAddress = latestAddress;
            LatestFrom = latestFrom;
            LatestSubject = latestSubject;
            ShowDetails = showDetails;
        }

        public int TotalUnread { get; }
        public int AccountCount { get; }
        public string LatestAddress { get; }
        public string LatestFrom { get; }
        public string LatestSubject { get; }
        public bool ShowDetails { get; }
        public bool HasLatest => ShowDetails && LatestFrom != null;
    }

    /// <summary>
    /// Aggregate unread Live Tile + numeric badge across every saved account.
    /// Reads only AuthService.SavedAccounts, SyncStateStore and
    /// NotificationLaunchStore — it never performs network work and never
    /// throws into a sync pass. Subscribes once to sync completion and to
    /// AuthChanged; account removal/rejection reaches it through the purge
    /// in AuthService.PurgeCachesAsync, which calls Refresh after the removed
    /// account's state is cleared, so only remaining accounts contribute.
    /// Goal E: reuse Refresh()/EnsureSubscribed(); do not publish tiles from
    /// a wake path directly.
    /// </summary>
    public static class LiveTileService
    {
        public const int MaxBadgeValue = 99;
        private const int MaxTextChars = 160;

        private static readonly object Sync = new object();
        private static bool _subscribed;
        private static LiveTileUpdate _lastUpdate;

        /// <summary>Last computed update (also set when publishing failed).</summary>
        public static LiveTileUpdate LastUpdate
        {
            get { lock (Sync) { return _lastUpdate; } }
        }

        /// <summary>Last tile XML computed, or the neutral zero XML when cleared.</summary>
        public static string LastTileXml { get; private set; }

        /// <summary>Last badge XML computed, or null when the badge was cleared.</summary>
        public static string LastBadgeXml { get; private set; }

        public static void EnsureSubscribed()
        {
            lock (Sync)
            {
                if (_subscribed) return;
                MailSyncService.SyncCompleted += OnSyncCompleted;
                AuthService.AuthChanged += OnAuthChanged;
                MailUpdateSettings.Current.SettingsChanged += OnSettingsChanged;
                _subscribed = true;
            }
        }

        /// <summary>
        /// Recomputes the aggregate from the persisted stores and publishes
        /// it. Zero total clears tile and badge (neutral tile). Every failure
        /// is contained; the computed update is still returned/recorded.
        /// </summary>
        public static LiveTileUpdate Refresh()
        {
            LiveTileUpdate update;
            try
            {
                update = ComputeUpdate();
            }
            catch (Exception)
            {
                update = new LiveTileUpdate(0, 0, null, null, null, true);
            }
            lock (Sync) { _lastUpdate = update; }
            try { Publish(update); }
            catch (Exception) { /* a tile failure can never fail sync/auth */ }
            return update;
        }

        internal static LiveTileUpdate ComputeUpdate()
        {
            var settings = MailUpdateSettings.Current;
            try { settings.Reload(); } catch (Exception) { /* in-memory values stand */ }
            bool details = settings.ShowMessageDetails;

            IReadOnlyList<SavedAccountSummary> accounts;
            try { accounts = AuthService.SavedAccounts; }
            catch (Exception) { accounts = new SavedAccountSummary[0]; }
            if (accounts == null) accounts = new SavedAccountSummary[0];

            long total = 0;
            NotificationLaunchRecord latest = null;
            string latestAddress = null;
            for (int i = 0; i < accounts.Count; i++)
            {
                var summary = accounts[i];
                if (summary == null || summary.Key == null) continue;
                var state = SyncStateStore.Load(summary.Key);
                if (state.IsBaselineInitialized && state.UnreadCount > 0)
                    total += state.UnreadCount;
                if (!details) continue;
                var recent = NotificationLaunchStore.GetRecent(summary.Key);
                for (int r = 0; r < recent.Count; r++)
                {
                    var candidate = recent[r];
                    if (latest == null || CompareLatest(candidate, latest) > 0)
                    {
                        latest = candidate;
                        latestAddress = summary.Address;
                    }
                }
            }
            if (total > int.MaxValue) total = int.MaxValue;
            return new LiveTileUpdate(
                (int)total,
                accounts.Count,
                details ? latestAddress : null,
                details && latest != null ? MailNotificationService.LimitText(latest.From, MaxTextChars) : null,
                details && latest != null ? MailNotificationService.LimitText(latest.Subject, MaxTextChars) : null,
                details);
        }

        private static int CompareLatest(NotificationLaunchRecord candidate, NotificationLaunchRecord current)
        {
            int byStored = candidate.StoredUtc.CompareTo(current.StoredUtc);
            if (byStored != 0) return byStored;
            int byTimestamp = candidate.Timestamp.CompareTo(current.Timestamp);
            if (byTimestamp != 0) return byTimestamp;
            return candidate.Uid.CompareTo(current.Uid);
        }

        private static void Publish(LiveTileUpdate update)
        {
            LastTileXml = BuildTileXml(update);
            if (update.TotalUnread <= 0)
            {
                LastBadgeXml = null;
                try
                {
                    var badge = BadgeUpdateManager.CreateBadgeUpdaterForApplication();
                    if (badge != null) badge.Clear();
                }
                catch (Exception) { /* contained by Refresh */ }
                try
                {
                    var tile = TileUpdateManager.CreateTileUpdaterForApplication();
                    if (tile != null) tile.Clear();
                }
                catch (Exception) { /* contained by Refresh */ }
                return;
            }

            LastBadgeXml = BuildBadgeXml(update.TotalUnread);
            var badgeUpdater = BadgeUpdateManager.CreateBadgeUpdaterForApplication();
            if (badgeUpdater != null)
                badgeUpdater.Update(new BadgeNotification(BuildBadgeDocument(update.TotalUnread)));

            var tileUpdater = TileUpdateManager.CreateTileUpdaterForApplication();
            if (tileUpdater != null)
            {
                try { tileUpdater.EnableNotificationQueue(false); } catch (Exception) { }
                tileUpdater.Update(new TileNotification(BuildTileDocument(update)));
            }
        }

        /// <summary>Numeric badge XML; values above 99 display as 99+ by the OS.</summary>
        public static string BuildBadgeXml(int totalUnread)
        {
            var doc = BuildBadgeDocument(totalUnread);
            return doc.GetXml();
        }

        internal static XmlDocument BuildBadgeDocument(int totalUnread)
        {
            int value = Math.Max(0, Math.Min(MaxBadgeValue, totalUnread));
            var doc = new XmlDocument();
            var badge = doc.CreateElement("badge");
            badge.SetAttribute("value", value.ToString(CultureInfo.InvariantCulture));
            badge.SetAttribute("version", "1");
            doc.AppendChild(badge);
            return doc;
        }

        /// <summary>
        /// Square + wide tile XML for an update. DOM text nodes only, so all
        /// dynamic text is escaped by the XML layer. Zero renders the neutral
        /// "no unread" tile (Refresh clears instead of publishing it).
        /// </summary>
        public static string BuildTileXml(LiveTileUpdate update)
        {
            return BuildTileDocument(update).GetXml();
        }

        internal static XmlDocument BuildTileDocument(LiveTileUpdate update)
        {
            if (update == null) update = new LiveTileUpdate(0, 0, null, null, null, true);
            var strings = AppStrings.Current;
            var doc = new XmlDocument();
            var tile = doc.CreateElement("tile");
            doc.AppendChild(tile);
            var visual = doc.CreateElement("visual");
            tile.AppendChild(visual);

            if (update.TotalUnread <= 0)
            {
                AppendBinding(doc, visual, "TileSquare150x150Block",
                    new[] { strings.TileNoUnread });
                AppendBinding(doc, visual, "TileWide310x150Block",
                    new[] { strings.TileNoUnread });
                AppendBinding(doc, visual, "TileSquare71x71Block",
                    new[] { strings.TileNoUnread });
                return doc;
            }

            string count = update.TotalUnread.ToString(CultureInfo.InvariantCulture);
            string unreadLine = string.Format(strings.Culture, strings.TileUnreadLine, update.TotalUnread);
            string accessibilityUnread = string.Format(strings.Culture, strings.NotificationAccessibilityUnread, update.TotalUnread);

            if (update.ShowDetails && update.HasLatest)
            {
                string sender = MailNotificationService.LimitText(update.LatestFrom, MaxTextChars);
                string subject = MailNotificationService.LimitText(update.LatestSubject, MaxTextChars);
                string address = MailNotificationService.LimitText(update.LatestAddress, MaxTextChars);
                AppendBinding(doc, visual, "TileSquare150x150Text02",
                    new[] { sender, subject, unreadLine });
                AppendBinding(doc, visual, "TileWide310x150Text01",
                    new[] { sender, subject, address, unreadLine });
                AppendBinding(doc, visual, "TileSquare71x71Block", new[] { count });
            }
            else
            {
                AppendBinding(doc, visual, "TileSquare150x150Block", new[] { count });
                AppendBinding(doc, visual, "TileWide310x150Block", new[] { accessibilityUnread });
                AppendBinding(doc, visual, "TileSquare71x71Block", new[] { count });
            }
            return doc;
        }

        private static void AppendBinding(XmlDocument doc, XmlElement visual, string template, string[] lines)
        {
            var binding = doc.CreateElement("binding");
            binding.SetAttribute("template", template);
            visual.AppendChild(binding);
            if (lines == null) return;
            for (int i = 0; i < lines.Length; i++)
            {
                var text = MailNotificationService.LimitText(lines[i], MaxTextChars);
                if (text.Length == 0) continue;
                var element = doc.CreateElement("text");
                element.SetAttribute("id", (i + 1).ToString(CultureInfo.InvariantCulture));
                element.AppendChild(doc.CreateTextNode(text));
                binding.AppendChild(element);
            }
        }

        private static void OnSyncCompleted(object sender, MailSyncCompletedEventArgs args)
        {
            try { Refresh(); } catch (Exception) { /* Refresh already contains failures */ }
        }

        private static void OnAuthChanged(object sender, AuthChangedEventArgs args)
        {
            try { Refresh(); } catch (Exception) { /* contained */ }
        }

        private static void OnSettingsChanged(object sender, EventArgs args)
        {
            // Privacy changes must redact an already pinned tile immediately,
            // not wait for the next mail sync or process restart.
            try { Refresh(); } catch (Exception) { /* contained */ }
        }

        /// <summary>Test-only isolation: unsubscribes and clears the remembered update.</summary>
        internal static void ResetForTests()
        {
            lock (Sync)
            {
                if (_subscribed)
                {
                    MailSyncService.SyncCompleted -= OnSyncCompleted;
                    AuthService.AuthChanged -= OnAuthChanged;
                    MailUpdateSettings.Current.SettingsChanged -= OnSettingsChanged;
                    _subscribed = false;
                }
                _lastUpdate = null;
            }
            LastTileXml = null;
            LastBadgeXml = null;
        }
    }
}
