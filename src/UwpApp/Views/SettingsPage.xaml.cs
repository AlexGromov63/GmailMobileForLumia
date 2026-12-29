using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Notifications;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using GmailMobile.Localization;
using GmailMobile.Services;

namespace GmailMobile.Views
{
    public sealed partial class SettingsPage : Page
    {
        // Guards the Toggled/SelectionChanged handlers while the page pushes saved
        // values into the controls, so opening Settings never rewrites settings.
        private bool _isApplyingMailUpdateSettings;

        private bool _isTestingNotification;
        private bool _isClearingCache;
        private bool _isClearConfirmOpen;
        private int _cacheSizeVersion;
        private bool _hasCacheSize;
        private bool _cacheSizeUnavailable;
        private long _lastCacheSizeBytes;
        private CancellationTokenSource _releaseCheck;
        private GitHubRelease _release;
        private bool _checkedRelease;
        private Version _installedVersion;

        public SettingsPage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            var package = Windows.ApplicationModel.Package.Current.Id.Version;
            _installedVersion = new Version(package.Major, package.Minor, package.Build, package.Revision);
            RefreshReleaseLabels();
            EnglishRadio.IsChecked = !AppStrings.Current.IsRussian;
            RussianRadio.IsChecked = AppStrings.Current.IsRussian;
            ApplyMailUpdateSettings();
            ShowDeliveryTools(false);
            DeliveryReport.Visibility = Visibility.Collapsed;
            UpdateRepairButton();
#if DEBUG
            MailUpdatesBrokerStatusText.Visibility = Visibility.Visible;
            BackgroundSyncService.StatusChanged -= OnTimerStatusChanged;
            SocketBrokerService.StatusChanged -= OnBrokerStatusChanged;
            BackgroundSyncService.StatusChanged += OnTimerStatusChanged;
            SocketBrokerService.StatusChanged += OnBrokerStatusChanged;
            AppStrings.Current.LanguageChanged -= OnBrokerLanguageChanged;
            AppStrings.Current.LanguageChanged += OnBrokerLanguageChanged;
            RefreshBrokerStatus();
#endif
            UpdateClearCacheButtonState();
            _ = RefreshCacheSizeAsync();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            var pending = _releaseCheck;
            _releaseCheck = null;
            pending?.Cancel();
#if DEBUG
            BackgroundSyncService.StatusChanged -= OnTimerStatusChanged;
            SocketBrokerService.StatusChanged -= OnBrokerStatusChanged;
            AppStrings.Current.LanguageChanged -= OnBrokerLanguageChanged;
#endif
            base.OnNavigatedFrom(e);
        }

        private async void CheckRelease_Click(object sender, RoutedEventArgs e)
        {
            if (_releaseCheck != null) return;
            using (var check = new CancellationTokenSource())
            {
                _releaseCheck = check;
                _release = null;
                _checkedRelease = false;
                RefreshReleaseLabels();
                try
                {
                    var result = await GitHubRelease.CheckAsync(check.Token);
                    if (_releaseCheck == check) _release = result;
                }
                catch (Exception)
                {
                    // Offline, API throttling, timeout and invalid metadata all leave the
                    // public releases link available. Leaving Settings cancels silently.
                }
                finally
                {
                    if (_releaseCheck == check)
                    {
                        _releaseCheck = null;
                        _checkedRelease = true;
                        RefreshReleaseLabels();
                    }
                }
            }
        }

        private void RefreshReleaseLabels()
        {
            var text = AppStrings.Current;
            InstalledVersionText.Text = string.Format(text.Culture, text.InstalledVersion, _installedVersion);
            CheckReleaseButton.IsEnabled = _releaseCheck == null;
            bool newer = _release != null && _release.Version > _installedVersion;
            DownloadReleaseButton.NavigateUri = newer ? _release.DownloadUri : null;
            DownloadReleaseButton.Visibility = newer ? Visibility.Visible : Visibility.Collapsed;
            ReleaseStatusText.Text = _releaseCheck != null ? text.CheckingRelease :
                !_checkedRelease ? "" :
                _release == null ? text.ReleaseUnavailable :
                newer ? string.Format(text.Culture, text.ReleaseAvailable, _release.Version) : text.ReleaseCurrent;
            ReleaseStatusText.Visibility = ReleaseStatusText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

#if DEBUG
        private void OnTimerStatusChanged(object sender, BackgroundSyncStatusChangedEventArgs e)
        {
            try { _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, RefreshBrokerStatus); }
            catch (Exception) { }
        }

        private void OnBrokerStatusChanged(object sender, SocketBrokerStatusChangedEventArgs e)
        {
            try { _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, RefreshBrokerStatus); }
            catch (Exception) { }
        }

        private void OnBrokerLanguageChanged(object sender, EventArgs e)
        {
            RefreshBrokerStatus();
        }

        private void RefreshBrokerStatus()
        {
            if (MailUpdatesBrokerStatusText == null) return;
            var strings = AppStrings.Current;
            var status = SocketBrokerService.LastStatus;
            bool available = SocketBrokerService.IsRegistered &&
                (status == SocketBrokerRegistrationStatus.Registered ||
                 status == SocketBrokerRegistrationStatus.AlreadyRegistered);
            bool canWake = available && SocketBrokerService.WakeFromLowPowerSupported &&
                SocketBrokerService.LastStandbyAction != Windows.Networking.Sockets.SocketActivityConnectedStandbyAction.DoNotWake;
            var timer = BackgroundSyncService.LastStatus;
            string checks;
            if (!MailUpdateSettings.Current.BackgroundChecksEnabled) checks = strings.TimerOff;
            else if (timer.IsDenied) checks = strings.TimerDenied + " (" + timer.Access + ")";
            else if (timer.IsRegistered) checks = string.Format(strings.Culture, strings.TimerRegistered, timer.IntervalMinutes);
            else checks = strings.TimerMissing + " (" + timer.Status + ")";
            if (timer.IsRegistered) checks += "\n" + strings.BackgroundAccess + " · " + timer.Access;
            var lastCheck = BackgroundSyncService.LastTimerCheckUtc;
            if (timer.IsRegistered && lastCheck.HasValue)
                checks += "\n" + string.Format(strings.Culture, strings.LastTimerCheck, lastCheck.Value.ToLocalTime());
            var attempt = BackgroundSyncService.LastAttemptUtc;
            if (timer.IsRegistered && attempt.HasValue && (!lastCheck.HasValue || lastCheck.Value < attempt.Value))
                checks += "\n" + string.Format(strings.Culture, strings.TimerIncomplete, attempt.Value.ToLocalTime());
            var recovery = BackgroundSyncService.LastRecoveryCheckUtc;
            if (MailUpdateSettings.Current.BackgroundChecksEnabled)
                checks += "\n" + string.Format(strings.Culture, strings.LastRecoveryCheck,
                    recovery.HasValue ? recovery.Value.ToLocalTime().ToString("g", strings.Culture) : strings.SocketNever);
            var handoff = SocketBrokerService.LastTransferUtc;
            var wake = SocketBrokerService.LastActivityUtc;
            checks += "\n" + strings.SocketLiveState + " · " + InboxLiveService.State + " / " + status;
            checks += "\n" + string.Format(strings.Culture, strings.LastSocketTransfer,
                handoff.HasValue ? handoff.Value.ToLocalTime().ToString("g", strings.Culture) : strings.SocketNever);
            checks += "\n" + strings.SocketHandoffStatus + " · " +
                (SocketBrokerService.LastHandoffStatus ?? strings.SocketNever);
            checks += "\n" + string.Format(strings.Culture, strings.LastSocketActivity,
                wake.HasValue ? wake.Value.ToLocalTime().ToString("g", strings.Culture) : strings.SocketNever);
            checks += "\n" + strings.SocketWakeStatus + " · " +
                (SocketBrokerService.LastWakeStatus ?? strings.SocketNever);
            var toast = MailNotificationService.LastMailToastUtc;
            checks += "\n" + string.Format(strings.Culture, strings.LastMailToast,
                toast.HasValue ? toast.Value.ToLocalTime().ToString("g", strings.Culture) : strings.SocketNever);
            MailUpdatesBrokerStatusText.Text = (canWake ? strings.MailUpdatesBrokerAvailable :
                available ? strings.BrokerAwakeOnly : strings.MailUpdatesBrokerFallback) + "\n" + checks;
        }
#endif

        private void UpdateRepairButton()
        {
            var current = AuthService.Current;
            RepairButton.Visibility = current != null &&
                SyncStateStore.Read(current.Key, out _) == SyncReadStatus.Invalid
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowDeliveryTools(bool show)
        {
            DeliveryToolsPanel.Visibility = CloseTools.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            OpenTools.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        }

        private void DeliveryTools_Click(object sender, RoutedEventArgs e)
        {
            if (DeliveryToolsPanel.Visibility == Visibility.Visible) ShowDeliveryTools(false);
            else DeliveryCheck_Click(sender, e);
        }

        private void DeliveryCheck_Click(object sender, RoutedEventArgs e)
        {
            ShowDeliveryTools(true);
            var strings = AppStrings.Current;
            var text = new System.Text.StringBuilder(strings.DeliveryNote);
            text.AppendLine().Append(strings.SocketHandoffStatus).Append(" · ")
                .Append(SocketBrokerService.LastHandoffStatus ?? strings.SocketNever);
            text.AppendLine().Append(strings.SocketWakeStatus).Append(" · ")
                .Append(SocketBrokerService.LastWakeStatus ?? strings.SocketNever);
            try { text.AppendLine().Append("Windows · ").Append(ToastNotificationManager.CreateToastNotifier().Setting); }
            catch (Exception) { text.Append("—"); }
            int slot = 0;
            foreach (var account in AuthService.SavedAccounts)
            {
                text.AppendLine().AppendLine().AppendFormat(strings.Culture, strings.DeliverySlot, ++slot)
                    .AppendLine(account.IsCurrent ? " *" : "").Append(DeliveryStatus.Describe(account.Key));
            }
            DeliveryReport.Text = text.ToString();
            DeliveryReport.Visibility = Visibility.Visible;
            UpdateRepairButton();
        }

        private async void RepairButton_Click(object sender, RoutedEventArgs e)
        {
            var current = AuthService.Current;
            if (current == null) return;
            var strings = AppStrings.Current;
            RepairButton.IsEnabled = false;
            try
            {
                var dialog = new ContentDialog
                {
                    Title = strings.RepairSync,
                    Content = new TextBlock { Text = strings.RepairExplanation, TextWrapping = TextWrapping.Wrap },
                    PrimaryButtonText = strings.RepairSync,
                    CloseButtonText = strings.Cancel,
                    DefaultButton = ContentDialogButton.Close
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
                lock (AccountStore.SyncRoot)
                {
                    if (!ReferenceEquals(current, AuthService.Current)) return;
                    if (!SyncStateStore.RepairInvalid(current.Key))
                    {
                        ShowDeliveryTools(true);
                        DeliveryReport.Text = strings.SyncReadFailed;
                        DeliveryReport.Visibility = Visibility.Visible;
                        return;
                    }
                }
                await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, MailSyncScope.ActiveOnly,
                    current.Key, System.Threading.CancellationToken.None);
                DeliveryCheck_Click(sender, e);
            }
            catch (Exception ex)
            {
                Services.PlatformDiagnostics.Failure("Sync repair", ex);
                ShowDeliveryTools(true);
                DeliveryReport.Text = strings.SyncReadFailed;
                DeliveryReport.Visibility = Visibility.Visible;
            }
            finally { RepairButton.IsEnabled = true; UpdateRepairButton(); }
        }

        private void TestNotificationButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isTestingNotification) return;
            _isTestingNotification = true;
            TestNotificationButton.IsEnabled = false;

            var strings = AppStrings.Current;
            try
            {
                var notifier = ToastNotificationManager.CreateToastNotifier();
                if (notifier == null)
                {
                    ShowTestNotificationStatus(strings.MailUpdatesTestError, true);
                }
                else if (notifier.Setting != NotificationSetting.Enabled)
                {
                    var setting = notifier.Setting;
                    PlatformDiagnostics.Step("test toast blocked: " + setting);
                    ShowTestNotificationStatus(MailNotificationService.DescribeNotificationSetting(setting), true);
                }
                else
                {
                    var xml = MailNotificationService.BuildToastXml(
                        strings.MailUpdatesTestButton,
                        strings.MailUpdatesTestDescription,
                        strings.NotificationTapToOpenInbox,
                        string.Empty);
                    if (ReferenceEquals(sender, DelayedTestButton))
                    {
                        const string tag = "mail-delay-test";
                        foreach (var pending in notifier.GetScheduledToastNotifications())
                            if (pending.Tag == tag) notifier.RemoveFromSchedule(pending);
                        notifier.AddToSchedule(new ScheduledToastNotification(xml, DateTimeOffset.Now.AddSeconds(30))
                        { Tag = tag });
                        ShowTestNotificationStatus(strings.DelayedTestSent, false);
                        return;
                    }
                    var toast = new ToastNotification(xml)
                    {
                        Tag = "gmail-mobile-test",
                        Group = "gmail-mobile-test",
                        SuppressPopup = false
                    };
                    notifier.Show(toast);
                    ShowTestNotificationStatus(strings.MailUpdatesTestSent, false);
                }
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("Settings test notification", ex);
                ShowTestNotificationStatus(strings.MailUpdatesTestError, true);
            }
            finally
            {
                _isTestingNotification = false;
                TestNotificationButton.IsEnabled = true;
            }
        }

        private void ShowTestNotificationStatus(string message, bool failed)
        {
            if (TestNotificationStatusText == null || string.IsNullOrEmpty(message)) return;
            // ThemeResource resolves through the application theme dictionaries;
            // Page.Resources only contains this page's local entries.
            TestNotificationStatusText.Text = failed ? string.Empty : message;
            TestNotificationStatusText.Visibility = failed ? Visibility.Collapsed : Visibility.Visible;
            TestNotificationErrorText.Text = failed ? message : string.Empty;
            TestNotificationErrorText.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        }

        private void EnglishRadio_Click(object sender, RoutedEventArgs e)
        {
            AppStrings.Current.SetLanguage("en");
            RefreshReleaseLabels();
            if (DeliveryToolsPanel.Visibility == Visibility.Visible) DeliveryCheck_Click(sender, e);
            RefreshCacheSizeLabel();
            UpdateClearCacheButtonState();
        }

        private void RussianRadio_Click(object sender, RoutedEventArgs e)
        {
            AppStrings.Current.SetLanguage("ru");
            RefreshReleaseLabels();
            if (DeliveryToolsPanel.Visibility == Visibility.Visible) DeliveryCheck_Click(sender, e);
            RefreshCacheSizeLabel();
            UpdateClearCacheButtonState();
        }

        private void ApplyMailUpdateSettings()
        {
            var settings = MailUpdateSettings.Current;
            _isApplyingMailUpdateSettings = true;
            try
            {
                BackgroundChecksToggle.IsOn = settings.BackgroundChecksEnabled;
                BackgroundIntervalBox.SelectedIndex =
                    MailUpdateSettings.IntervalIndex(settings.BackgroundIntervalMinutes);
                LiveConnectionToggle.IsOn = settings.LiveConnectionEnabled;
                NotificationsToggle.IsOn = settings.NotificationsEnabled;
                NotifyWhileForegroundToggle.IsOn = settings.NotifyWhileForeground;
                MessageDetailsToggle.IsOn = settings.ShowMessageDetails;
                UpdateMailUpdateControlStates();
            }
            finally
            {
                _isApplyingMailUpdateSettings = false;
            }
        }

        private void UpdateMailUpdateControlStates()
        {
            BackgroundIntervalBox.IsEnabled = BackgroundChecksToggle.IsOn;
            NotifyWhileForegroundToggle.IsEnabled = NotificationsToggle.IsOn;
        }

        private void BackgroundChecksToggle_Toggled(object sender, RoutedEventArgs e)
        {
            UpdateMailUpdateControlStates();
            if (_isApplyingMailUpdateSettings) return;
            MailUpdateSettings.Current.BackgroundChecksEnabled = BackgroundChecksToggle.IsOn;
        }

        private void BackgroundIntervalBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isApplyingMailUpdateSettings) return;
            int index = BackgroundIntervalBox.SelectedIndex;
            if (index < 0 || index >= MailUpdateSettings.AllowedIntervals.Count) return;
            MailUpdateSettings.Current.BackgroundIntervalMinutes = MailUpdateSettings.AllowedIntervals[index];
        }

        private void LiveConnectionToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isApplyingMailUpdateSettings) return;
            if (LiveConnectionToggle.IsOn) SocketBrokerService.ResetFailureLatch();
            MailUpdateSettings.Current.LiveConnectionEnabled = LiveConnectionToggle.IsOn;
#if DEBUG
            RefreshBrokerStatus();
#endif
        }

        private void NotificationsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            UpdateMailUpdateControlStates();
            if (_isApplyingMailUpdateSettings) return;
            MailUpdateSettings.Current.NotificationsEnabled = NotificationsToggle.IsOn;
        }

        private void NotifyWhileForegroundToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isApplyingMailUpdateSettings) return;
            MailUpdateSettings.Current.NotifyWhileForeground = NotifyWhileForegroundToggle.IsOn;
        }

        private void MessageDetailsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isApplyingMailUpdateSettings) return;
            MailUpdateSettings.Current.ShowMessageDetails = MessageDetailsToggle.IsOn;
        }

        private async Task RefreshCacheSizeAsync()
        {
            int version = ++_cacheSizeVersion;
            _hasCacheSize = false;
            _cacheSizeUnavailable = false;
            _lastCacheSizeBytes = 0;
            try
            {
                RefreshCacheSizeLabel();
                long bytes = await MessageCacheService.GetCacheSizeAsync();
                if (version != _cacheSizeVersion) return;
                _lastCacheSizeBytes = bytes < 0 ? 0 : bytes;
                _hasCacheSize = true;
                _cacheSizeUnavailable = false;
                RefreshCacheSizeLabel();
            }
            catch (Exception)
            {
                if (version != _cacheSizeVersion) return;
                _hasCacheSize = false;
                _cacheSizeUnavailable = true;
                try { RefreshCacheSizeLabel(); }
                catch (Exception) { }
            }
        }

        private void RefreshCacheSizeLabel()
        {
            if (CacheSizeValueText == null) return;
            var strings = AppStrings.Current;
            if (_hasCacheSize)
                CacheSizeValueText.Text = FormatCacheSize(_lastCacheSizeBytes, strings);
            else if (_cacheSizeUnavailable)
                CacheSizeValueText.Text = strings.StorageUnavailable;
            else
                CacheSizeValueText.Text = strings.StorageCalculating;
        }

        private static string FormatCacheSize(long bytes, AppStrings strings)
        {
            if (bytes < 0) bytes = 0;
            const long kibibyte = 1024L;
            const long mebibyte = 1024L * 1024L;
            if (bytes >= mebibyte)
            {
                double mebibytes = bytes / (double)mebibyte;
                return string.Format(strings.Culture, "{0:0.0} {1}", mebibytes, strings.StorageMiB);
            }
            if (bytes == 0)
                return string.Format(strings.Culture, "0 {0}", strings.StorageKiB);
            double kibibytes = Math.Ceiling(bytes / (double)kibibyte);
            return string.Format(strings.Culture, "{0:0} {1}", kibibytes, strings.StorageKiB);
        }

        private async void ClearCacheButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isClearingCache || _isClearConfirmOpen) return;
            _isClearConfirmOpen = true;

            bool confirmed = false;
            bool confirmFailed = false;
            try
            {
                UpdateClearCacheButtonState();
                confirmed = await ConfirmClearCacheAsync();
            }
            catch (Exception)
            {
                confirmFailed = true;
            }
            finally
            {
                _isClearConfirmOpen = false;
                try { UpdateClearCacheButtonState(); }
                catch (Exception) { }
            }

            if (confirmFailed)
            {
                try { ShowClearConfirmFailed(); }
                catch (Exception) { }
                return;
            }
            if (!confirmed) return;

            try
            {
                await ClearCachedMailAsync();
            }
            catch (Exception)
            {
                _isClearingCache = false;
                try { UpdateClearCacheButtonState(); }
                catch (Exception) { }
                try { ShowClearCacheError(); }
                catch (Exception) { }
            }
        }

        private static async Task<bool> ConfirmClearCacheAsync()
        {
            var strings = AppStrings.Current;
            var message = new TextBlock
            {
                Text = strings.StorageClearConfirmMessage,
                TextWrapping = TextWrapping.Wrap
            };
            var dialog = new ContentDialog
            {
                Title = strings.StorageClearConfirmTitle,
                Content = message,
                PrimaryButtonText = strings.StorageClearConfirmAction,
                CloseButtonText = strings.Cancel,
                DefaultButton = ContentDialogButton.Close
            };
            ContentDialogResult result = await dialog.ShowAsync();
            return result == ContentDialogResult.Primary;
        }

        private async Task ClearCachedMailAsync()
        {
            _isClearingCache = true;
            // Cancel any size request started before the clear so it cannot
            // publish a stale value afterwards.
            _cacheSizeVersion++;
            HideClearCacheStatus();
            UpdateClearCacheButtonState();

            bool fullMessageCacheCleared = false;
            bool previewCacheCleared = false;
            try
            {
                try
                {
                    fullMessageCacheCleared = await MessageCacheService.ClearAllAsync();
                }
                catch (Exception)
                {
                    fullMessageCacheCleared = false;
                }
                try
                {
                    previewCacheCleared = await PreviewCacheService.ClearAllAsync();
                }
                catch (Exception)
                {
                    previewCacheCleared = false;
                }
            }
            catch (Exception)
            {
                fullMessageCacheCleared = false;
                previewCacheCleared = false;
            }
            finally
            {
                try { await RefreshCacheSizeAsync(); }
                catch (Exception) { }
                try
                {
                    if (fullMessageCacheCleared && previewCacheCleared) ShowClearCacheSuccess();
                    else ShowClearCacheError();
                }
                catch (Exception) { }
                _isClearingCache = false;
                try { UpdateClearCacheButtonState(); }
                catch (Exception) { }
            }
        }

        private void UpdateClearCacheButtonState()
        {
            if (ClearCacheButton == null) return;
            bool busy = _isClearingCache;
            ClearCacheButton.IsEnabled = !busy && !_isClearConfirmOpen;
            ClearCacheProgressRing.IsActive = busy;
            ClearCacheProgressRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            ClearCacheButtonLabel.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
            ClearCacheBusyLabel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            var strings = AppStrings.Current;
            AutomationProperties.SetName(
                ClearCacheButton,
                busy ? strings.StorageClearing : strings.StorageClearButton);
        }

        private void HideClearCacheStatus()
        {
            if (ClearCacheSuccessText != null) ClearCacheSuccessText.Visibility = Visibility.Collapsed;
            if (ClearCacheErrorText != null) ClearCacheErrorText.Visibility = Visibility.Collapsed;
            if (ClearCacheConfirmFailedText != null) ClearCacheConfirmFailedText.Visibility = Visibility.Collapsed;
        }

        private void ShowClearCacheSuccess()
        {
            HideClearCacheStatus();
            if (ClearCacheSuccessText != null) ClearCacheSuccessText.Visibility = Visibility.Visible;
        }

        private void ShowClearCacheError()
        {
            HideClearCacheStatus();
            if (ClearCacheErrorText != null) ClearCacheErrorText.Visibility = Visibility.Visible;
        }

        private void ShowClearConfirmFailed()
        {
            HideClearCacheStatus();
            if (ClearCacheConfirmFailedText != null) ClearCacheConfirmFailedText.Visibility = Visibility.Visible;
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack) Frame.GoBack();
        }
    }
}
