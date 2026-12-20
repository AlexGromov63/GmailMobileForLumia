using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
            string latestFrom, string latestSubject, bool showDetails, IReadOnlyList<TileMessage> messages = null)
        {
            TotalUnread = totalUnread;
            AccountCount = accountCount;
            LatestAddress = latestAddress;
            LatestFrom = latestFrom;
            LatestSubject = latestSubject;
            ShowDetails = showDetails;
            Messages = showDetails && messages != null ? messages : new TileMessage[0];
        }

        public IReadOnlyList<TileMessage> Messages { get; }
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
    /// TileMessageStore — it never performs network work and never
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

        private static readonly object Sync = new object();
        private static bool _subscribed;
        private static LiveTileUpdate _lastUpdate;
        private static string[] _publishedCards;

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
                EmailService.EmailChanged += OnEmailChanged;
                MailUpdateSettings.Current.SettingsChanged += OnSettingsChanged;
                _subscribed = true;
            }
        }

        /// <summary>
        /// Recomputes the aggregate from the persisted stores and publishes
        /// it. Zero unread clears the badge; recent messages remain on the tile. Every failure
        /// is contained; the computed update is still returned/recorded.
        /// </summary>
        public static LiveTileUpdate Refresh()
        {
            // Serialize with account removal: a stale worker cannot republish
            // a removed account's private tile after the purge has completed.
            lock (AccountStore.SyncRoot)
            {
                LiveTileUpdate update;
                try { update = ComputeUpdate(); }
                catch (Exception) { update = new LiveTileUpdate(0, 0, null, null, null, true); }
                lock (Sync) { _lastUpdate = update; }
                try { Publish(update); }
                catch (Exception) { /* a tile failure can never fail sync/auth */ }
                return update;
            }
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
            var messages = new List<TileMessage>();
            foreach (var account in accounts)
            {
                if (account == null || account.Key == null) continue;
                var state = SyncStateStore.Load(account.Key);
                if (state.IsBaselineInitialized) total += Math.Max(0, state.UnreadCount);
                if (!details) continue;
                foreach (var message in TileMessageStore.Load(account.Key))
                {
                    if (state.IsBaselineInitialized && message.Id.Split(':')[1] != state.UidValidity) continue;
                    message.Address = account.Address;
                    messages.Add(message);
                }
            }
            var newest = messages.OrderByDescending(m => m.Timestamp)
                .ThenByDescending(m => long.Parse(m.Id.Split(':')[2])).Take(5).ToArray();
            var latest = newest.FirstOrDefault();
            return new LiveTileUpdate((int)Math.Min(int.MaxValue, total), accounts.Count,
                latest?.Address, latest?.From, latest?.Subject, details, newest);
        }

        private static void Publish(LiveTileUpdate update)
        {
            LastTileXml = BuildTileXml(update);
            try
            {
                var badge = BadgeUpdateManager.CreateBadgeUpdaterForApplication();
                LastBadgeXml = update.TotalUnread > 0 ? BuildBadgeXml(update.TotalUnread) : null;
                if (badge != null)
                {
                    if (update.TotalUnread > 0) badge.Update(new BadgeNotification(BuildBadgeDocument(update.TotalUnread)));
                    else badge.Clear();
                }
            }
            catch (Exception) { /* A badge failure must not prevent tile updates. */ }
            // Rebuilding an unchanged queue on every IMAP check restarts
            // rotation. Keep the current cards until their contents change.
            var cards = update.Messages.Select((message, index) => BuildMessageDocument(update, index)).ToList();
            if (cards.Count == 0 && update.TotalUnread > 0) cards.Add(BuildTileDocument(update));
            var payloads = cards.Select(card => card.GetXml()).ToArray();
            if (_publishedCards != null && _publishedCards.SequenceEqual(payloads)) return;

            var tile = TileUpdateManager.CreateTileUpdaterForApplication();
            if (tile == null) return;
            // Windows retains its queue across process restarts. On first
            // publication or a shorter queue, remove any obsolete private cards.
            bool replace = _publishedCards == null || cards.Count != _publishedCards.Length ||
                !update.ShowDetails || update.Messages.Count == 0;
            var previous = _publishedCards;
            _publishedCards = null; // Retry a partial publication from scratch.
            if (replace) tile.Clear();
            tile.EnableNotificationQueue(cards.Count > 1);
            for (int i = 0; i < cards.Count; i++)
            {
                if (!replace && previous[i] == payloads[i]) continue;
                tile.Update(new TileNotification(cards[i])
                { Tag = "mail" + i.ToString(CultureInfo.InvariantCulture) });
            }
            _publishedCards = payloads;
        }

        private static XmlDocument BuildMessageDocument(LiveTileUpdate update, int index)
        {
            var message = update.Messages[index];
            var next = update.Messages.Count > 1 ? update.Messages[(index + 1) % update.Messages.Count] : null;
            var doc = new XmlDocument();
            var tile = doc.CreateElement("tile"); doc.AppendChild(tile);
            var visual = doc.CreateElement("visual"); tile.AppendChild(visual);
            foreach (var size in new[] { "TileMedium", "TileWide", "TileLarge" })
            {
                var binding = doc.CreateElement("binding");
                binding.SetAttribute("template", size);
                binding.SetAttribute("branding", "name");
                visual.AppendChild(binding);
                bool large = size == "TileLarge";
                bool pair = next != null && size != "TileMedium";
                AddPreview(doc, binding, message, large, pair);
                if (pair) AddPreview(doc, binding, next, large, true);
                if (size != "TileMedium" && (!pair || (large && next.Address == message.Address)))
                    AddAdaptiveText(doc, binding, message.Address, "captionSubtle", 1);
            }
            return doc;
        }

        private static void AddPreview(XmlDocument doc, XmlElement binding, TileMessage message,
            bool large, bool pair)
        {
            AddAdaptiveText(doc, binding, message.Subject, large ? "subtitle" : "base", pair && !large ? 1 : 2);
            AddAdaptiveText(doc, binding, string.IsNullOrWhiteSpace(message.Snippet)
                ? AppStrings.Current.NoPreview : message.Snippet, large ? "body" : "captionSubtle",
                large ? (pair ? 2 : 6) : pair ? 1 : 2);
        }

        private static void AddAdaptiveText(XmlDocument doc, XmlElement binding, string value, string style, int lines)
        {
            var text = doc.CreateElement("text");
            text.SetAttribute("hint-style", style);
            text.SetAttribute("hint-wrap", "true");
            text.SetAttribute("hint-maxLines", lines.ToString(CultureInfo.InvariantCulture));
            text.AppendChild(doc.CreateTextNode(MailPreviewText.Plain(value, 160)));
            binding.AppendChild(text);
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

        /// <summary>Newest-message XML, or counts-only XML when details are hidden.</summary>
        public static string BuildTileXml(LiveTileUpdate update) => BuildTileDocument(update).GetXml();

        internal static XmlDocument BuildTileDocument(LiveTileUpdate update)
        {
            if (update == null) update = new LiveTileUpdate(0, 0, null, null, null, true);
            if (update.ShowDetails && update.Messages.Count > 0) return BuildMessageDocument(update, 0);
            var strings = AppStrings.Current;
            var doc = new XmlDocument();
            var tile = doc.CreateElement("tile"); doc.AppendChild(tile);
            var visual = doc.CreateElement("visual"); tile.AppendChild(visual);
            string line = update.TotalUnread > 0
                ? string.Format(strings.Culture, strings.TileUnreadLine, update.TotalUnread)
                : strings.TileNoUnread;
            foreach (var size in new[] { "TileMedium", "TileWide", "TileLarge" })
            {
                var binding = doc.CreateElement("binding");
                binding.SetAttribute("template", size);
                visual.AppendChild(binding);
                AddAdaptiveText(doc, binding, line, "base", 2);
            }
            return doc;
        }

        private static void OnSyncCompleted(object sender, MailSyncCompletedEventArgs args)
        {
            try
            {
                if (args?.Run != null)
                    foreach (var result in args.Run.Results)
                        if (result.IsSuccess)
                        {
                            if (result.IsBaseline)
                            {
                                // A first sync can finish after the Inbox already
                                // supplied previews. Keep rows from this generation.
                                if (TileMessageStore.Load(result.AccountKey).Any(m =>
                                    m.Id.Split(':')[1] != result.UidValidity))
                                    TileMessageStore.Clear(result.AccountKey);
                            }
                            else TileMessageStore.Merge(result.Account, result.NewMessages);
                        }
                Refresh();
            }
            catch (Exception) { /* Tile work must never interrupt sync. */ }
        }

        private static void OnEmailChanged(object sender, EmailChangeEventArgs args)
        {
            if (args.Kind != EmailChangeKind.Deleted) return;
            TileMessageStore.Remove(args.AccountKey, args.EmailId);
            Refresh();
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
                    EmailService.EmailChanged -= OnEmailChanged;
                    MailUpdateSettings.Current.SettingsChanged -= OnSettingsChanged;
                    _subscribed = false;
                }
                _lastUpdate = null;
                _publishedCards = null;
            }
            LastTileXml = null;
            LastBadgeXml = null;
        }
    }
}
