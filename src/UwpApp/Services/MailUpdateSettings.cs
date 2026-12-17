using System;
using System.Collections.Generic;
using System.ComponentModel;
using Windows.Storage;

namespace GmailMobile.Services
{
    /// <summary>
    /// Persisted preferences for live mail delivery, background checks and
    /// new-mail notifications. The page and later background/notification agents
    /// read the same singleton, so a change made in Settings is visible
    /// immediately without a restart.
    /// </summary>
    public sealed class MailUpdateSettings : INotifyPropertyChanged
    {
        public const int DefaultBackgroundIntervalMinutes = 15;
        public const int MinimumBackgroundIntervalMinutes = 15;

        private const string BackgroundChecksKey = "mail_update_background_checks";
        private const string BackgroundIntervalKey = "mail_update_interval_minutes";
        private const string LiveConnectionKey = "mail_update_live_connection";
        private const string NotificationsKey = "mail_update_notifications";
        private const string NotifyWhileForegroundKey = "mail_update_notify_foreground";
        private const string ShowMessageDetailsKey = "mail_update_message_details";

        /// <summary>
        /// The only intervals the app offers. Anything else falls back to 15 minutes.
        /// </summary>
        public static IReadOnlyList<int> AllowedIntervals { get; } =
            new System.Collections.ObjectModel.ReadOnlyCollection<int>(new[] { 15, 30, 60 });

        // Type initialization is managed-only. In particular, do not evaluate
        // ApplicationData.Current from a static field initializer: App used to
        // touch this singleton from its pre-XAML constructor, turning a shell/
        // app-container failure into TypeInitializationException and a stowed
        // process exit. The first actual settings consumer loads persisted
        // values after the safe startup/delivery boundary.
        private static readonly object CurrentGate = new object();
        private static MailUpdateSettings current;

        public static MailUpdateSettings Current
        {
            get
            {
                lock (CurrentGate)
                {
                    if (current == null)
                    {
                        var created = new MailUpdateSettings();
                        created.Reload();
                        current = created;
                    }
                    return current;
                }
            }
        }

        private bool _backgroundChecksEnabled;
        private int _backgroundIntervalMinutes;
        private bool _liveConnectionEnabled;
        private bool _notificationsEnabled;
        private bool _notifyWhileForeground;
        private bool _showMessageDetails;

        private MailUpdateSettings()
        {
            // Managed defaults only; persisted state is loaded by Current's
            // first-use boundary or an explicit Reload, never by .cctor.
            _backgroundChecksEnabled = true;
            _backgroundIntervalMinutes = DefaultBackgroundIntervalMinutes;
            _liveConnectionEnabled = true;
            _notificationsEnabled = true;
            _notifyWhileForeground = false;
            _showMessageDetails = true;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>
        /// Raised after any value was changed and persisted. A single event keeps
        /// it easy for a background agent to refresh everything it depends on.
        /// </summary>
        public event EventHandler SettingsChanged;

        public bool BackgroundChecksEnabled
        {
            get { return _backgroundChecksEnabled; }
            set
            {
                if (_backgroundChecksEnabled == value) return;
                _backgroundChecksEnabled = value;
                TryWrite(BackgroundChecksKey, value);
                Raise(nameof(BackgroundChecksEnabled));
            }
        }

        /// <summary>
        /// How often Windows is asked to run the fallback background check.
        /// Invalid values are normalized to <see cref="DefaultBackgroundIntervalMinutes"/>.
        /// </summary>
        public int BackgroundIntervalMinutes
        {
            get { return _backgroundIntervalMinutes; }
            set
            {
                int normalized = IsAllowedInterval(value) ? value : DefaultBackgroundIntervalMinutes;
                if (_backgroundIntervalMinutes == normalized) return;
                _backgroundIntervalMinutes = normalized;
                TryWrite(BackgroundIntervalKey, normalized);
                Raise(nameof(BackgroundIntervalMinutes));
            }
        }

        /// <summary>
        /// Independent master for the live delivery layers: the foreground IMAP
        /// IDLE connection and, when supported, the brokered socket wake. It does
        /// not affect <see cref="BackgroundChecksEnabled"/>, which controls only
        /// the periodic fallback checks.
        /// </summary>
        public bool LiveConnectionEnabled
        {
            get { return _liveConnectionEnabled; }
            set
            {
                if (_liveConnectionEnabled == value) return;
                _liveConnectionEnabled = value;
                TryWrite(LiveConnectionKey, value);
                Raise(nameof(LiveConnectionEnabled));
            }
        }

        public bool NotificationsEnabled
        {
            get { return _notificationsEnabled; }
            set
            {
                if (_notificationsEnabled == value) return;
                _notificationsEnabled = value;
                TryWrite(NotificationsKey, value);
                Raise(nameof(NotificationsEnabled));
            }
        }

        /// <summary>
        /// Off by default: new mail is already visible while the app is open.
        /// </summary>
        public bool NotifyWhileForeground
        {
            get { return _notifyWhileForeground; }
            set
            {
                if (_notifyWhileForeground == value) return;
                _notifyWhileForeground = value;
                TryWrite(NotifyWhileForegroundKey, value);
                Raise(nameof(NotifyWhileForeground));
            }
        }

        /// <summary>
        /// Sender/subject details in notifications and on the Live Tile.
        /// </summary>
        public bool ShowMessageDetails
        {
            get { return _showMessageDetails; }
            set
            {
                if (_showMessageDetails == value) return;
                _showMessageDetails = value;
                TryWrite(ShowMessageDetailsKey, value);
                Raise(nameof(ShowMessageDetails));
            }
        }

        public static bool IsAllowedInterval(int minutes) =>
            minutes == 15 || minutes == 30 || minutes == 60;

        /// <summary>
        /// Position of an interval in <see cref="AllowedIntervals"/>, or 0 when the
        /// value is not offered (it should already have been normalized to 15).
        /// </summary>
        public static int IntervalIndex(int minutes)
        {
            for (int index = 0; index < AllowedIntervals.Count; index++)
                if (AllowedIntervals[index] == minutes) return index;
            return 0;
        }

        /// <summary>
        /// Re-reads every value from local settings. Useful for a background agent
        /// that starts after the page saved a preference.
        /// </summary>
        public void Reload()
        {
            bool backgroundChecks = ReadBool(BackgroundChecksKey, true);
            int interval = ReadInterval();
            bool liveConnection = ReadBool(LiveConnectionKey, true);
            bool notifications = ReadBool(NotificationsKey, true);
            bool notifyForeground = ReadBool(NotifyWhileForegroundKey, false);
            bool messageDetails = ReadBool(ShowMessageDetailsKey, true);

            if (_backgroundChecksEnabled != backgroundChecks)
            {
                _backgroundChecksEnabled = backgroundChecks;
                Raise(nameof(BackgroundChecksEnabled));
            }
            if (_backgroundIntervalMinutes != interval)
            {
                _backgroundIntervalMinutes = interval;
                Raise(nameof(BackgroundIntervalMinutes));
            }
            if (_liveConnectionEnabled != liveConnection)
            {
                _liveConnectionEnabled = liveConnection;
                Raise(nameof(LiveConnectionEnabled));
            }
            if (_notificationsEnabled != notifications)
            {
                _notificationsEnabled = notifications;
                Raise(nameof(NotificationsEnabled));
            }
            if (_notifyWhileForeground != notifyForeground)
            {
                _notifyWhileForeground = notifyForeground;
                Raise(nameof(NotifyWhileForeground));
            }
            if (_showMessageDetails != messageDetails)
            {
                _showMessageDetails = messageDetails;
                Raise(nameof(ShowMessageDetails));
            }
        }

        private static int ReadInterval()
        {
            object raw;
            if (!TryRead(BackgroundIntervalKey, out raw)) return DefaultBackgroundIntervalMinutes;
            if (raw is int) return IsAllowedInterval((int)raw) ? (int)raw : DefaultBackgroundIntervalMinutes;
            if (raw is string)
            {
                int parsed;
                if (int.TryParse((string)raw, out parsed) && IsAllowedInterval(parsed)) return parsed;
            }
            return DefaultBackgroundIntervalMinutes;
        }

        private static bool ReadBool(string key, bool fallback)
        {
            object raw;
            if (!TryRead(key, out raw)) return fallback;
            return raw is bool ? (bool)raw : fallback;
        }

        private static bool TryRead(string key, out object value)
        {
            value = null;
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                if (values == null || !values.ContainsKey(key)) return false;
                value = values[key];
                return value != null;
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("MailUpdateSettings.ApplicationData read: " + key, ex);
                // Local settings can be unavailable in design-time hosts or when
                // the app container is restricted; defaults keep the app usable.
                return false;
            }
        }

        private static void TryWrite(string key, object value)
        {
            try
            {
                ApplicationData.Current.LocalSettings.Values[key] = value;
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("MailUpdateSettings.ApplicationData write: " + key, ex);
                // The in-memory value still applies for this session.
            }
        }

        private void Raise(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
