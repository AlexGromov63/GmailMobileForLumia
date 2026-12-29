using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Background;
using Windows.Foundation;
using Windows.Storage;

namespace GmailMobile.Services
{
    /// <summary>Result of the last registration attempt, for Goal E settings UI.</summary>
    public enum BackgroundSyncRegistrationStatus
    {
        /// <summary>A new TimeTrigger registration was created.</summary>
        Registered = 0,
        /// <summary>An equivalent registration already existed.</summary>
        AlreadyRegistered = 1,
        /// <summary>Background checks are disabled in settings; nothing is registered.</summary>
        Disabled = 2,
        /// <summary>Windows denied background access (user or system policy).</summary>
        Denied = 3,
        /// <summary>The platform refused the registration; the app stays usable.</summary>
        Failed = 4
    }

    /// <summary>Outcome of the last background check run.</summary>
    public enum BackgroundSyncRunStatus
    {
        Completed = 0,
        Disabled = 1,
        SignedOut = 2,
        Cancelled = 3,
        Failed = 4,
        /// <summary>The authoritative credential vault could not be read.</summary>
        ReadFailed = 5,
        Partial = 6
    }

    public sealed class BackgroundSyncStatus
    {
        internal BackgroundSyncStatus(BackgroundSyncRegistrationStatus status,
            BackgroundAccessStatus access, int intervalMinutes, string error)
        {
            Status = status;
            Access = access;
            IntervalMinutes = intervalMinutes;
            Error = error;
        }

        public BackgroundSyncRegistrationStatus Status { get; }

        /// <summary>
        /// The exact Windows access answer, so Settings can explain a user
        /// denial (<c>DeniedByUser</c>) separately from system policy.
        /// </summary>
        public BackgroundAccessStatus Access { get; }

        public bool IsRegistered =>
            Status == BackgroundSyncRegistrationStatus.Registered ||
            Status == BackgroundSyncRegistrationStatus.AlreadyRegistered;
        public bool IsDenied => Status == BackgroundSyncRegistrationStatus.Denied;
        public int IntervalMinutes { get; }
        public string Error { get; }
    }

    public sealed class BackgroundSyncStatusChangedEventArgs : EventArgs
    {
        internal BackgroundSyncStatusChangedEventArgs(BackgroundSyncStatus status)
        {
            Status = status;
        }

        public BackgroundSyncStatus Status { get; }
    }

    public sealed class BackgroundSyncRun
    {
        internal BackgroundSyncRun(BackgroundSyncRunStatus status, MailSyncRun sync, string message)
        {
            Status = status;
            Sync = sync;
            Message = message;
        }

        public BackgroundSyncRunStatus Status { get; }
        public MailSyncRun Sync { get; }
        public string Message { get; }
        public bool IsCompleted => Status == BackgroundSyncRunStatus.Completed;
    }

    /// <summary>
    /// A periodic check and an InternetAvailable recovery check. Each
    /// task has no TaskEntryPoint: Windows activates the running app through
    /// App.OnBackgroundActivated instead of a separate process. Registration,
    /// settings changes and access denial are all contained here so a denied
    /// policy can never crash the app.
    /// </summary>
    public static class BackgroundSyncService
    {
        public const string TaskName = "GmailMobile.MailCheck";
        internal const string RecoveryTaskName = "GmailMobile.InternetAvailable";

        // In-process background tasks get roughly 30 seconds of wall-clock
        // time, so the whole pass stays comfortably inside that budget;
        // MailConnection additionally bounds every individual command.
        internal const int RunTimeoutSeconds = 25;
        private const string RegisteredIntervalKey = "mail_background_registered_interval";

        private static readonly object Sync = new object();
        // Access requests and registration are serialized so overlapping launch
        // and settings-triggered calls cannot create duplicate tasks.
        private static readonly SemaphoreSlim RegistrationGate = new SemaphoreSlim(1, 1);
        private static BackgroundSyncStatus _lastStatus =
            new BackgroundSyncStatus(BackgroundSyncRegistrationStatus.Disabled,
                BackgroundAccessStatus.Unspecified, 0, null);
        private static BackgroundSyncRun _lastRun;

        public static BackgroundSyncStatus LastStatus
        {
            get { lock (Sync) { return _lastStatus; } }
        }

        public static BackgroundSyncRun LastRun
        {
            get { lock (Sync) { return _lastRun; } }
        }

        /// <summary>Raised after every registration attempt for later Settings UI.</summary>
        public static event EventHandler<BackgroundSyncStatusChangedEventArgs> StatusChanged;

        /// <summary>
        /// Brings the registration in line with the saved settings. It requests
        /// background access first and honors <c>AlwaysAllowed</c> and
        /// <c>AllowedSubjectToSystemPolicy</c>; any other value is reported as
        /// denied without registering. Calling it repeatedly is safe: an
        /// equivalent registration is reused and a changed interval/enabled
        /// value replaces the old registration exactly once.
        /// Foreground code (App launch and settings changes) calls this; it is
        /// deliberately not called from a background activation, where Windows
        /// may refuse an access request.
        /// </summary>
        public static async Task<BackgroundSyncStatus> EnsureRegisteredAsync(bool force = false)
        {
            await RegistrationGate.WaitAsync().ConfigureAwait(false);
            try
            {
                return await EnsureRegisteredCoreAsync(force).ConfigureAwait(false);
            }
            finally
            {
                RegistrationGate.Release();
            }
        }

        /// <summary>
        /// Removes the timer and internet recovery tasks. Preferences and the socket
        /// broker are independent and are not changed by this operation.
        /// </summary>
        public static async Task UnregisterAsync()
        {
            await RegistrationGate.WaitAsync().ConfigureAwait(false);
            try
            {
                RemoveRegistrations();
                int interval = MailUpdateSettings.DefaultBackgroundIntervalMinutes;
                try { interval = MailUpdateSettings.Current.BackgroundIntervalMinutes; }
                catch (Exception) { }
                Publish(BackgroundSyncRegistrationStatus.Disabled,
                    BackgroundAccessStatus.Unspecified, interval, null);
            }
            finally
            {
                RegistrationGate.Release();
            }
        }

        private static async Task<BackgroundSyncStatus> EnsureRegisteredCoreAsync(bool force)
        {
            MailUpdateSettings settings;
            try
            {
                settings = MailUpdateSettings.Current;
                settings.Reload();
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("BackgroundSyncService settings reload", ex);
                return Publish(BackgroundSyncRegistrationStatus.Failed,
                    BackgroundAccessStatus.Unspecified, 0, ex.Message);
            }

            if (!settings.BackgroundChecksEnabled || !AuthService.HasEffectiveSavedAccounts())
            {
                // A locked or temporarily unreadable vault is not a sign-out.
                // Keep existing tasks so a later activation can retry safely.
                if (settings.BackgroundChecksEnabled && AuthService.CredentialStoreUnavailable)
                    return Publish(BackgroundSyncRegistrationStatus.Failed, BackgroundAccessStatus.Unspecified,
                        settings.BackgroundIntervalMinutes, Localization.AppStrings.Current.CredentialStoreUnavailable);
                RemoveRegistrations();
                return Publish(BackgroundSyncRegistrationStatus.Disabled,
                    BackgroundAccessStatus.Unspecified, settings.BackgroundIntervalMinutes, null);
            }

            BackgroundAccessStatus access;
            try
            {
                access = await BackgroundTaskAccess.RequestAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("BackgroundSyncService.BackgroundExecutionManager.RequestAccessAsync", ex);
                return Publish(BackgroundSyncRegistrationStatus.Failed,
                    BackgroundAccessStatus.Unspecified, settings.BackgroundIntervalMinutes, ex.Message);
            }

            if (access != BackgroundAccessStatus.AlwaysAllowed &&
                access != BackgroundAccessStatus.AllowedSubjectToSystemPolicy)
            {
                RemoveRegistrations();
                return Publish(BackgroundSyncRegistrationStatus.Denied, access,
                    settings.BackgroundIntervalMinutes, access.ToString());
            }

            // A timer condition only gates a scheduled check. A separate
            // trigger can wake us when the phone gets back online.
            EnsureRecoveryRegistration(force);
            int interval = settings.BackgroundIntervalMinutes;
            var existing = FindRegistrations();
            if (existing.Count == 1 && !force && ReadRegisteredInterval() == interval &&
                !BackgroundTaskAccess.NeedsRefresh(TaskName))
                return Publish(BackgroundSyncRegistrationStatus.AlreadyRegistered, access, interval, null);

            // Clear stale or duplicate registrations before adding the one this
            // interval/enabled state requires.
            foreach (var registration in existing) Unregister(registration);

            try
            {
                var builder = new BackgroundTaskBuilder { Name = TaskName };
                // No TaskEntryPoint: this is an in-process task handled by
                // App.OnBackgroundActivated.
                builder.SetTrigger(new TimeTrigger((uint)interval, false));
                builder.AddCondition(new SystemCondition(SystemConditionType.InternetAvailable));
                builder.IsNetworkRequested = true;
                builder.Register();
                BackgroundTaskAccess.Registered(TaskName);
                WriteRegisteredInterval(interval);
                return Publish(BackgroundSyncRegistrationStatus.Registered, access, interval, null);
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("BackgroundSyncService.BackgroundTaskBuilder.Register", ex);
                WriteRegisteredInterval(0);
                return Publish(BackgroundSyncRegistrationStatus.Failed, access, interval, ex.Message);
            }
        }

        /// <summary>
        /// One background check. Reloads the saved settings first, restores
        /// accounts from the vault without any network work, and performs no
        /// network access while signed out or while background checks are
        /// disabled. Runs through the shared MailSyncService gate.
        /// </summary>
        public static Task<BackgroundSyncRun> RunBackgroundAsync(CancellationToken cancellation) =>
            RunCheckAsync(cancellation, true);

        private static async Task<BackgroundSyncRun> RunCheckAsync(CancellationToken cancellation, bool periodic)
        {
            BackgroundSyncRun PublishRun(BackgroundSyncRun result) => RecordRun(result, periodic);

            MailUpdateSettings settings;
            try
            {
                settings = MailUpdateSettings.Current;
                settings.Reload();
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("BackgroundSyncService background settings reload", ex);
                return PublishRun(new BackgroundSyncRun(BackgroundSyncRunStatus.Failed, null, ex.Message));
            }

            if (!settings.BackgroundChecksEnabled)
                return PublishRun(new BackgroundSyncRun(BackgroundSyncRunStatus.Disabled, null, null));

            try
            {
                // Vault-only: this restores credentials without touching IMAP.
                await AuthService.InitializeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("BackgroundSyncService account restore", ex);
                // A failed restore leaves the session signed out.
            }
            // A cold vault outage is retryable and distinct from a genuinely
            // empty locker. Never turn it into a misleading signed-out run.
            if (AuthService.CredentialStoreUnavailable)
                return PublishRun(new BackgroundSyncRun(BackgroundSyncRunStatus.ReadFailed,
                    null, Localization.AppStrings.Current.CredentialStoreUnavailable));
            if (!AuthService.IsAuthenticated)
                return PublishRun(new BackgroundSyncRun(BackgroundSyncRunStatus.SignedOut, null, null));

            try
            {
                var run = await MailSyncService.RequestAsync(MailSyncTrigger.Background,
                    MailSyncScope.AllAccounts, null, cancellation, periodic ? "Timer" : "Recovery").ConfigureAwait(false);
                // The shared sync may finish independently after this activation
                // was canceled. Report the caller's own cancelled wait while
                // leaving that shared operation and its coalesced followers alive.
                bool cancelled = cancellation.IsCancellationRequested || run.IsCancelled;
                bool complete = run.Scope == MailSyncScope.AllAccounts && run.Results.Count > 0 &&
                    run.Results.All(r => r.IsSuccess) &&
                    AuthService.SavedAccounts.All(a => run.ResultFor(a.Key)?.IsSuccess == true);
                return PublishRun(new BackgroundSyncRun(
                    cancelled ? BackgroundSyncRunStatus.Cancelled :
                    complete ? BackgroundSyncRunStatus.Completed : BackgroundSyncRunStatus.Partial, run, null));
            }
            catch (OperationCanceledException)
            {
                return PublishRun(new BackgroundSyncRun(BackgroundSyncRunStatus.Cancelled, null, null));
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("BackgroundSyncService mail sync", ex);
                return PublishRun(new BackgroundSyncRun(BackgroundSyncRunStatus.Failed, null, ex.Message));
            }
        }

        /// <summary>
        /// Completes one App.OnBackgroundActivated activation: takes the
        /// deferral if the caller did not, links task cancellation, runs the
        /// bounded check and always completes the deferral.
        /// </summary>
        internal static async Task RunActivationAsync(IBackgroundTaskInstance instance,
            BackgroundTaskDeferral deferral)
        {
            if (instance == null)
            {
                if (deferral != null) deferral.Complete();
                return;
            }

            if (deferral == null)
            {
                try { deferral = instance.GetDeferral(); }
                catch (Exception) { }
            }

            var cancellation = new CancellationTokenSource();
            BackgroundTaskCanceledEventHandler canceled = null;
            canceled = (sender, reason) =>
            {
                try { cancellation.Cancel(); }
                catch (Exception) { /* already disposed or cancelled */ }
            };

            try
            {
                try { instance.Canceled += canceled; }
                catch (Exception) { }
                cancellation.CancelAfter(TimeSpan.FromSeconds(RunTimeoutSeconds));
                bool periodic = instance.Task?.Name != RecoveryTaskName;
                if (periodic)
                {
                    try { ApplicationData.Current.LocalSettings.Values[LastAttemptKey] = DateTime.UtcNow.Ticks; }
                    catch (Exception) { }
                }
                var run = await RunCheckAsync(cancellation.Token, periodic).ConfigureAwait(false);
                var account = AuthService.Current;
                if ((run.IsCompleted || run.Status == BackgroundSyncRunStatus.Partial) &&
                    account != null && run.Sync?.ResultFor(account.Key)?.IsSuccess == true)
                    await InboxLiveService.RepairBackgroundConnectionAsync(TimeSpan.FromSeconds(8),
                        cancellation.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("BackgroundSyncService background activation", ex);
                // Every status is already reported through LastRun; a
                // background activation must never surface an unhandled error.
            }
            finally
            {
                try { instance.Canceled -= canceled; }
                catch (Exception) { }
                try { cancellation.Dispose(); }
                catch (Exception) { }
                if (deferral != null)
                {
                    try { deferral.Complete(); }
                    catch (Exception) { }
                }
            }
        }

        private static BackgroundSyncStatus Publish(BackgroundSyncRegistrationStatus status,
            BackgroundAccessStatus access, int interval, string error)
        {
            var value = new BackgroundSyncStatus(status, access, interval, error);
            lock (Sync) { _lastStatus = value; }
            var handler = StatusChanged;
            if (handler != null)
            {
                var args = new BackgroundSyncStatusChangedEventArgs(value);
                foreach (var subscriber in handler.GetInvocationList())
                {
                    try { ((EventHandler<BackgroundSyncStatusChangedEventArgs>)subscriber)(null, args); }
                    catch (Exception) { /* a status handler cannot fail registration */ }
                }
            }
            return value;
        }

        // The phone may terminate the background process before Settings opens.
        // Persist only the timestamp, never an address or message content.
        private const string LastTimerCheckKey = "mail_last_timer_success_utc";
        private const string LastRecoveryCheckKey = "mail_last_internet_recovery_utc";
        internal static DateTime? LastRecoveryCheckUtc => ReadTimestamp(LastRecoveryCheckKey);
        private const string LastAttemptKey = "mail_timer_attempt_utc";
        internal static DateTime? LastAttemptUtc => ReadTimestamp(LastAttemptKey);
        internal static DateTime? LastTimerCheckUtc => ReadTimestamp(LastTimerCheckKey);

        internal static DateTime? ReadTimestamp(string key)
        {
            try
            {
                object ticks;
                if (ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out ticks)
                    && ticks is long) return new DateTime((long)ticks, DateTimeKind.Utc);
            }
            catch (Exception) { }
            return null;
        }

        private static BackgroundSyncRun RecordRun(BackgroundSyncRun run, bool periodic)
        {
            if (run.IsCompleted)
            {
                var key = periodic ? LastTimerCheckKey : LastRecoveryCheckKey;
                try { ApplicationData.Current.LocalSettings.Values[key] = DateTime.UtcNow.Ticks; }
                catch (Exception) { }
            }
            lock (Sync) { _lastRun = run; }
            return run;
        }

        private static void EnsureRecoveryRegistration(bool force)
        {
            try
            {
                var existing = FindRegistrations(RecoveryTaskName);
                if (existing.Count == 1 && !force && !BackgroundTaskAccess.NeedsRefresh(RecoveryTaskName)) return;
                foreach (var registration in existing) Unregister(registration);
                var builder = new BackgroundTaskBuilder { Name = RecoveryTaskName, IsNetworkRequested = true };
                builder.SetTrigger(new SystemTrigger(SystemTriggerType.InternetAvailable, false));
                builder.Register();
                BackgroundTaskAccess.Registered(RecoveryTaskName);
            }
            catch (Exception ex)
            {
                // Older devices can reject a trigger. Keep the timer independent.
                PlatformDiagnostics.Failure("Mail internet recovery registration", ex);
            }
        }

        private static List<IBackgroundTaskRegistration> FindRegistrations(string name = TaskName)
        {
            var found = new List<IBackgroundTaskRegistration>();
            try
            {
                var all = BackgroundTaskRegistration.AllTasks;
                if (all == null) return found;
                foreach (var pair in all)
                {
                    if (pair.Value != null &&
                        string.Equals(pair.Value.Name, name, StringComparison.Ordinal))
                        found.Add(pair.Value);
                }
            }
            catch (Exception)
            {
                // The task store is unavailable; treat it as no registration.
            }
            return found;
        }

        private static void RemoveRegistrations()
        {
            foreach (var registration in FindRegistrations()) Unregister(registration);
            foreach (var registration in FindRegistrations(RecoveryTaskName)) Unregister(registration);
            WriteRegisteredInterval(0);
        }

        private static void Unregister(IBackgroundTaskRegistration registration)
        {
            try { registration.Unregister(true); }
            catch (Exception) { /* best effort; a later launch retries */ }
        }

        private static int ReadRegisteredInterval()
        {
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                if (values == null || !values.ContainsKey(RegisteredIntervalKey)) return 0;
                var raw = values[RegisteredIntervalKey];
                if (raw is int) return (int)raw;
                if (raw is string)
                {
                    int parsed;
                    if (int.TryParse((string)raw, out parsed)) return parsed;
                }
            }
            catch (Exception) { /* fall through to "unknown" */ }
            return 0;
        }

        private static void WriteRegisteredInterval(int minutes)
        {
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                if (values != null) values[RegisteredIntervalKey] = minutes;
            }
            catch (Exception) { /* registration state stays in memory */ }
        }

        /// <summary>
        /// Test-only isolation: clears the reported status. Shipping code never
        /// calls this.
        /// </summary>
        internal static void ResetForTests()
        {
            lock (Sync)
            {
                _lastStatus = new BackgroundSyncStatus(BackgroundSyncRegistrationStatus.Disabled,
                    BackgroundAccessStatus.Unspecified, 0, null);
                _lastRun = null;
            }
        }
    }
}
