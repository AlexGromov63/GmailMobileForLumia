using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using GmailMobile.Localization;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    /// <summary>
    /// Toast surface for Goal D (and the entry point Goal E live sources must
    /// reuse). Subscribes at most once to <see cref="MailSyncService.AccountSynced"/>;
    /// a later IDLE/socket source must feed results through
    /// <see cref="HandleResult"/> (or the shared sync gate, which raises the
    /// same event) instead of inventing its own toasts, so grouping, tags and
    /// dedupe stay identical for every source.
    ///
    /// Rules: a successful non-baseline result only; one candidate shows a
    /// single-message toast, several show one summary toast; persisted
    /// LastNotifiedUid plus a bounded in-memory seen-set make a second source
    /// replaying the same UIDs a no-op. Preferences are reloaded for every
    /// result. When the app is foreground and foreground popups are off, the
    /// toast is still posted with SuppressPopup=true so it reaches Action
    /// Center. Dedupe is committed only after Show succeeds and launch
    /// previews are stored when possible. A missing preview routes to the Inbox.
    /// </summary>
    public static class MailNotificationService
    {
        public const string ArgumentPrefix = "gmailmobile:toast:";
        public const string MessageArgumentKind = "msg";
        public const string SummaryArgumentKind = "summary";
        private const int MaxArgumentChars = 1024;
        private const int MaxSeenIdentities = 512;
        private const int MaxTextChars = 160;
        private const int MaxGroupChars = 64;
        private const string LastMailToastKey = "mail_last_real_toast_utc";
        internal static DateTime? LastMailToastUtc => BackgroundSyncService.ReadTimestamp(LastMailToastKey);

        private static readonly object Sync = new object();
        private static readonly HashSet<string> Seen = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Queue<string> SeenOrder = new Queue<string>();
        private static bool _subscribed;

        /// <summary>
        /// Test-only foreground override. Null uses the visibility captured by
        /// App's UI-thread lifecycle callbacks; background launches start false.
        /// </summary>
        internal static bool? ForegroundOverrideForTests;

        /// <summary>Subscribes to sync completion exactly once per process.</summary>
        public static void EnsureSubscribed()
        {
            lock (Sync)
            {
                if (_subscribed) return;
                MailSyncService.AccountSynced += OnAccountSynced;
                _subscribed = true;
            }
        }

        private static volatile bool appForeground;

        // Called by App on its UI lifecycle callbacks. Sync runs on workers,
        // where Window.Current is null or inaccessible; never query XAML here.
        internal static void SetAppForeground(bool visible)
        {
            appForeground = visible;
        }

        public static bool IsAppForeground()
        {
            var overrideValue = ForegroundOverrideForTests;
            return overrideValue.HasValue ? overrideValue.Value : appForeground;
        }

        /// <summary>Stable per-account toast group. Identical across runs/sources.</summary>
        public static string GetGroup(string accountKey)
        {
            var key = AccountStore.NormalizeKey(accountKey) ?? string.Empty;
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
                var group = new StringBuilder("gmail-");
                for (int i = 0; i < 16 && group.Length < MaxGroupChars; i++)
                    group.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
                return group.ToString();
            }
        }

        /// <summary>Stable per-message tag: repeated deliveries replace, never stack.</summary>
        public static string GetMessageTag(string emailId)
        {
            string folder, validity;
            long uid;
            if (!NotificationLaunchStore.TryParseStableId(emailId, out folder, out validity, out uid))
                return null;
            return "inbox-v" + SanitizeTagPart(validity) + "-u" + uid.ToString(CultureInfo.InvariantCulture);
        }

        internal static string GetSummaryTag(string uidValidity, long lastUid)
        {
            return "summary-v" + SanitizeTagPart(uidValidity) + "-u" +
                Math.Max(0L, lastUid).ToString(CultureInfo.InvariantCulture);
        }

        public static string BuildMessageArgument(string accountKey, string emailId)
        {
            var key = AccountStore.NormalizeKey(accountKey);
            if (key == null || string.IsNullOrWhiteSpace(emailId)) return null;
            return ArgumentPrefix + MessageArgumentKind + ":" +
                Uri.EscapeDataString(key) + ":" + Uri.EscapeDataString(emailId.Trim());
        }

        public static string BuildSummaryArgument(string accountKey)
        {
            var key = AccountStore.NormalizeKey(accountKey);
            if (key == null) return null;
            return ArgumentPrefix + SummaryArgumentKind + ":" + Uri.EscapeDataString(key);
        }

        /// <summary>
        /// Handles one sync result. Returns 1 when a toast was shown, else 0.
        /// Baseline/reset, failed and rejected results never show a toast;
        /// a rejected result clears that account's toast group instead.
        /// Never throws into the sync pass.
        /// </summary>
        public static int HandleResult(MailSyncResult result)
        {
            try
            {
                lock (AccountStore.SyncRoot)
                {
                    // Publication and exact-credential revalidation share the
                    // removal gate. A sign-out either wins first (no toast), or
                    // runs afterwards and purges the toast/launch state we just
                    // committed; it can never race a late private preview back.
                    if (result != null && !result.IsRejected &&
                        !AuthService.IsAccountUsable(result.Account)) return 0;
                    return HandleResultCore(result);
                }
            }
            catch (Exception ex)
            {
                // Toast delivery must never fail the mail sync, but do retain a
                // useful diagnostic instead of silently losing the notification.
                PlatformDiagnostics.Failure("MailNotificationService.HandleResult", ex);
                return 0;
            }
        }

        private static int HandleResultCore(MailSyncResult result)
        {
            if (result == null) return 0;
            var key = AccountStore.NormalizeKey(result.AccountKey);
            if (key == null) return 0;
            if (result.IsRejected)
            {
                ClearAccount(result.AccountKey);
                return 0;
            }
            if (!result.IsSuccess || result.IsBaseline || result.NewMessages == null ||
                result.NewMessages.Count == 0)
                return 0;

            var settings = CurrentSettings();

            var read = SyncStateStore.Read(key, out var state);
            if (read == SyncReadStatus.Unavailable || read == SyncReadStatus.Invalid) return 0;
            long floor = 0;
            if (state.IsBaselineInitialized && result.UidValidity != null &&
                string.Equals(state.NotifiedUidValidity, result.UidValidity, StringComparison.Ordinal))
                floor = state.LastNotifiedUid;

            var candidates = new List<Email>();
            var seenInBatch = new HashSet<string>(StringComparer.Ordinal);
            Email latest = null;
            long maxUid = 0;
            long minUid = long.MaxValue;
            for (int i = 0; i < result.NewMessages.Count; i++)
            {
                var email = result.NewMessages[i];
                if (email == null) continue;
                string folder, validity;
                long uid;
                if (!NotificationLaunchStore.TryParseStableId(email.Id, out folder, out validity, out uid)) continue;
                if (!string.Equals(folder, "INBOX", StringComparison.OrdinalIgnoreCase)) continue;
                if (result.UidValidity != null &&
                    !string.Equals(validity, result.UidValidity, StringComparison.Ordinal)) continue;
                if (uid <= floor) continue;
                var identity = key + "|" + email.Id.Trim();
                if (seenInBatch.Contains(identity)) continue;
                lock (Sync) { if (Seen.Contains(identity)) continue; }
                seenInBatch.Add(identity);
                candidates.Add(email);
                if (uid > maxUid) { maxUid = uid; latest = email; }
                if (uid < minUid) minUid = uid;
            }
            if (candidates.Count == 0) return 0;

            if (!settings.NotificationsEnabled)
            {
                DeliveryStatus.Toast(key, "Disabled");
                PlatformDiagnostics.Step("mail toast skipped: app notifications disabled");
                return 0;
            }
            // Persist the retry floor before any platform/launch operation that
            // can reject publication. RecordNotification clears it on success.
            if (state.NotificationRetryUid == 0 || state.NotificationRetryUid > minUid ||
                state.NotificationRetryUidValidity != result.UidValidity)
                SyncStateStore.SetNotificationRetry(key, result.UidValidity, minUid);
            bool foreground = IsAppForeground();
            bool suppressPopup = foreground && !settings.NotifyWhileForeground;

            ToastNotifier notifier;
            try
            {
                notifier = ToastNotificationManager.CreateToastNotifier();
                if (notifier == null)
                {
                    DeliveryStatus.Toast(key, "No notifier");
                    PlatformDiagnostics.Step("mail toast skipped: Windows returned no notifier");
                    return 0;
                }
                var setting = notifier.Setting;
                if (setting != NotificationSetting.Enabled)
                {
                    DeliveryStatus.Toast(key, setting.ToString());
                    PlatformDiagnostics.Step("mail toast blocked: " + setting + " — " + DescribeNotificationSetting(setting));
                    return 0;
                }
            }
            catch (Exception ex)
            {
                DeliveryStatus.Toast(key, "Setting unavailable");
                PlatformDiagnostics.Failure("MailNotificationService notifier settings", ex);
                // A setting that cannot be read must not crash sync.
                // Keep the retry cursor so a later pass can try again.
                return 0;
            }

            // SEARCH already starts at the pending floor, including on a retry.
            int effectiveCount = Math.Max(candidates.Count, result.NewMessageCount);
            bool summary = effectiveCount > 1 || candidates.Count > 1;
            // A full or temporarily unavailable preview cache must not
            // prevent a banner. The account Inbox route needs no preview.
            bool previewSaved = false;
            try { previewSaved = NotificationLaunchStore.RecordBatch(key, candidates, summary); }
            catch (Exception ex) { PlatformDiagnostics.Failure("Toast preview cache", ex); }

            string argument, tag, title, line1, line2;
            var strings = AppStrings.Current;
            bool details = settings.ShowMessageDetails;
            if (!summary)
            {
                var email = candidates[0];
                argument = previewSaved ? BuildMessageArgument(key, email.Id) : BuildSummaryArgument(key);
                tag = GetMessageTag(email.Id);
                if (details)
                {
                    string subject = MailPreviewText.Header(email.Subject);
                    title = subject.Length > 0 ? subject : email.DisplaySender;
                    line1 = subject.Length > 0 ? email.DisplaySender : strings.NotificationNewMessageTitle;
                    line2 = result.Address ?? key;
                }
                else
                {
                    title = strings.NotificationNewMessageTitle;
                    line1 = strings.NotificationPrivateMessageBody;
                    line2 = strings.NotificationTapToOpenInbox;
                }
            }
            else
            {
                argument = BuildSummaryArgument(key);
                tag = GetSummaryTag(result.UidValidity, maxUid);
                title = string.Format(strings.Culture, strings.NotificationMultipleTitle, effectiveCount);
                if (details)
                {
                    line1 = string.Format(strings.Culture, strings.NotificationNewMessageBody,
                        latest.DisplaySender, latest.DisplaySubject);
                    line2 = result.Address ?? key;
                }
                else
                {
                    line1 = strings.NotificationPrivateMessageBody;
                    line2 = strings.NotificationTapToOpenInbox;
                }
            }
            if (string.IsNullOrEmpty(argument) || string.IsNullOrEmpty(tag)) return 0;

            try
            {
                var toast = new ToastNotification(BuildToastXml(title, line1, line2, argument))
                {
                    Group = GetGroup(key),
                    Tag = tag,
                    SuppressPopup = suppressPopup
                };
                notifier.Show(toast);
                // Keep the Windows test toast separate from actual mail submissions.
                try { Windows.Storage.ApplicationData.Current.LocalSettings.Values[LastMailToastKey] = DateTime.UtcNow.Ticks; }
                catch (Exception) { }
                PlatformDiagnostics.Step(suppressPopup
                    ? "mail toast submitted: foreground banner suppressed by preference"
                    : "mail toast submitted: banner requested");
            }
            catch (Exception ex)
            {
                DeliveryStatus.Toast(key, "Show failed");
                PlatformDiagnostics.Failure("MailNotificationService toast publication", ex);
                // Leave the batch uncommitted so the next sync retries it.
                return 0;
            }

            // Commit persistent and in-memory dedupe only after the toast was
            // actually handed to the platform.
            if (!SyncStateStore.RecordNotification(key, result.UidValidity, maxUid, effectiveCount))
                PlatformDiagnostics.Step("mail toast dedupe persistence failed; notification may replay after restart");
            DeliveryStatus.Toast(key, suppressPopup ? "Submitted (silent)" : "Submitted");
            lock (Sync)
            {
                foreach (var candidate in candidates)
                {
                    var identity = key + "|" + candidate.Id.Trim();
                    if (Seen.Add(identity)) SeenOrder.Enqueue(identity);
                }
                while (SeenOrder.Count > MaxSeenIdentities)
                    Seen.Remove(SeenOrder.Dequeue());
            }
            return 1;
        }

        internal static void DismissMessage(string accountKey, string id)
        {
            if (string.IsNullOrEmpty(accountKey) ||
                !NotificationLaunchStore.TryParseStableId(id, out var folder, out _, out _) ||
                !string.Equals(folder, "INBOX", StringComparison.OrdinalIgnoreCase)) return;
            try { ToastNotificationManager.History.Remove(GetMessageTag(id), GetGroup(accountKey)); }
            catch (Exception ex) { PlatformDiagnostics.Failure("Dismiss mail toast", ex); }
        }

        public static void ClearAccount(string accountKey)
        {
            var key = AccountStore.NormalizeKey(accountKey);
            if (key == null) return;
            try
            {
                var history = ToastNotificationManager.History;
                if (history != null) history.RemoveGroup(GetGroup(key));
            }
            catch (Exception) { /* history is best-effort on every OS build */ }
            lock (Sync)
            {
                var prefix = key + "|";
                var remove = new List<string>();
                foreach (var identity in Seen)
                    if (identity.StartsWith(prefix, StringComparison.Ordinal)) remove.Add(identity);
                foreach (var identity in remove) Seen.Remove(identity);
                var kept = new List<string>();
                foreach (var identity in SeenOrder)
                    if (!identity.StartsWith(prefix, StringComparison.Ordinal) && Seen.Contains(identity))
                        kept.Add(identity);
                SeenOrder.Clear();
                foreach (var identity in kept) SeenOrder.Enqueue(identity);
            }
        }

        /// <summary>
        /// Builds the generic toast payload with DOM text nodes only, so
        /// sender/subject/address characters are escaped by the XML layer,
        /// never by string interpolation into markup.
        /// </summary>
        internal static XmlDocument BuildToastXml(string title, string line1, string line2, string launchArgument)
        {
            var doc = new XmlDocument();
            var toast = doc.CreateElement("toast");
            toast.SetAttribute("launch", launchArgument ?? string.Empty);
            doc.AppendChild(toast);
            var visual = doc.CreateElement("visual");
            toast.AppendChild(visual);
            var binding = doc.CreateElement("binding");
            binding.SetAttribute("template", "ToastGeneric");
            visual.AppendChild(binding);
            AppendText(doc, binding, 1, title);
            AppendText(doc, binding, 2, line1);
            AppendText(doc, binding, 3, line2);
            return doc;
        }

        private static void AppendText(XmlDocument doc, XmlElement binding, int id, string value)
        {
            var text = LimitText(value, MaxTextChars);
            if (text.Length == 0) return;
            var element = doc.CreateElement("text");
            element.SetAttribute("id", id.ToString(CultureInfo.InvariantCulture));
            element.AppendChild(doc.CreateTextNode(text));
            binding.AppendChild(element);
        }

        internal static string DescribeNotificationSetting(NotificationSetting setting)
        {
            var strings = AppStrings.Current;
            switch (setting)
            {
                case NotificationSetting.DisabledForApplication: return strings.ToastBlockedApp;
                case NotificationSetting.DisabledForUser: return strings.ToastBlockedUser;
                case NotificationSetting.DisabledByGroupPolicy: return strings.ToastBlockedPolicy;
                case NotificationSetting.DisabledByManifest: return strings.ToastBlockedManifest;
                default: return strings.MailUpdatesTestError;
            }
        }

        private static MailUpdateSettings CurrentSettings()
        {
            var settings = MailUpdateSettings.Current;
            try { settings.Reload(); }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("MailNotificationService settings reload", ex);
                // Keep the last known values; notification work remains best-effort.
            }
            return settings;
        }

        private static string SanitizeTagPart(string value)
        {
            if (string.IsNullOrEmpty(value)) return "0";
            var builder = new StringBuilder();
            for (int i = 0; i < value.Length && builder.Length < 20; i++)
            {
                char c = value[i];
                if ((c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))
                    builder.Append(c);
            }
            return builder.Length == 0 ? "0" : builder.ToString();
        }

        internal static string LimitText(string value, int maxChars)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            var collapsed = CollapseWhitespace(value.Trim());
            if (maxChars <= 0) return string.Empty;
            if (collapsed.Length <= maxChars) return collapsed;
            if (char.IsHighSurrogate(collapsed[maxChars - 1])) maxChars--;
            return collapsed.Substring(0, maxChars);
        }

        private static string CollapseWhitespace(string value)
        {
            var builder = new StringBuilder(value.Length);
            bool pendingSpace = false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                // Reject XML control characters and broken UTF-16 in mail
                // headers before building a Windows toast.
                if (c <= ' ' || c == '\ufffe' || c == '\uffff' ||
                    (char.IsHighSurrogate(c) && (i + 1 == value.Length || !char.IsLowSurrogate(value[i + 1]))) ||
                    (char.IsLowSurrogate(c) && (i == 0 || !char.IsHighSurrogate(value[i - 1]))))
                {
                    pendingSpace = builder.Length > 0;
                    continue;
                }
                if (pendingSpace) { builder.Append(' '); pendingSpace = false; }
                builder.Append(c);
            }
            return builder.ToString();
        }

        private static void OnAccountSynced(MailSyncResult result) => HandleResult(result);

        /// <summary>Test-only isolation: unsubscribes and clears dedupe/foreground state.</summary>
        internal static void ResetForTests()
        {
            lock (Sync)
            {
                if (_subscribed)
                {
                    MailSyncService.AccountSynced -= OnAccountSynced;
                    _subscribed = false;
                }
                Seen.Clear();
                SeenOrder.Clear();
            }
            ForegroundOverrideForTests = null;
            appForeground = false;
        }
    }
}
