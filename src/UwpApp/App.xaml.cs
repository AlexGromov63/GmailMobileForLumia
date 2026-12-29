using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace GmailMobile
{
    sealed partial class App : Application
    {
        public App()
        {
            StartupTrace.Step("App constructor entered");
            StartupTrace.InstallTaskObserver();
            // Managed UnhandledException logging is installed in every
            // configuration. It only records the failure; Handled is left
            // unchanged so a core failure still terminates visibly.
            // DesktopDiagnostic enables both Output and persistent logging.
            this.UnhandledException += OnUnhandledExceptionForDiagnostics;
            StartupTrace.Step("registering code-page provider");
            // Enable windows-1251/koi8-r/iso-8859-x decoding on UWP.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            StartupTrace.Step("loading application XAML");
            this.InitializeComponent();
            StartupTrace.Step("application XAML loaded");
            this.Suspending += OnSuspending;
            this.EnteredBackground += OnEnteredBackground;
            this.LeavingBackground += OnLeavingBackground;

            // Optional Goal D/E wiring (live/notification/tile/settings) is
            // deliberately NOT performed here. The constructor is a platform
            // user callback that runs before any frame or window exists; an
            // exception escaping it has no managed observer and terminates the
            // process as a stowed exception (0xC000027C) before any XAML UI,
            // which is exactly the observed DesktopDiagnostic startup failure.
            // The same idempotent, individually contained wiring runs from the
            // delivery-start path after safe XAML/frame setup (and from
            // background activation) instead; see
            // EnsureOptionalServicesInitialized().
        }

        private Task startupCleanup;

        // Optional Goal D/E service wiring, installed exactly once per process.
        private static bool optionalServicesInitialized;
        private static readonly object optionalServicesGate = new object();
        private static readonly Services.InboxChangeDispatcher InboxChanges =
            new Services.InboxChangeDispatcher(NotifyVisibleInbox, StartupTrace.Failure);

        /// <summary>
        /// Idempotent optional-service wiring: foreground sync reconciliation,
        /// settings-driven background re-registration, live IDLE lifecycle,
        /// toasts and the Live Tile. Runs from the delivery-start path (after
        /// safe XAML/frame setup) and from background activation, never from
        /// the App constructor. Every step is individually contained: one
        /// unsupported or failing shell/notification API degrades only that
        /// layer and never prevents core startup or the remaining layers.
        /// </summary>
        private static void EnsureOptionalServicesInitialized()
        {
            lock (optionalServicesGate)
            {
                if (optionalServicesInitialized) return;
                optionalServicesInitialized = true;
            }
            StartupTrace.Step("optional service wiring begin");
            // Queue arrivals for the cached mailbox while the window is hidden.
            // A cold launch loads its first page normally.
            SafeSubscribe("MailSyncService.InboxChanged", delegate
            {
                Services.MailSyncService.InboxChanged += OnInboxChanged;
                Services.MailSyncService.SyncCompleted += InboxChanges.OnBackgroundSyncCompleted;
            });
            // Account switches invalidate queued UI work logically so a late
            // event can never repopulate the previous account's mailbox.
            SafeSubscribe("AuthService.AuthChanged (inbox dispatch)", delegate
            {
                Services.AuthService.AuthChanged += OnAuthChangedForInbox;
            });
            // Registration follows saved preferences while a window exists.
            SafeSubscribe("MailUpdateSettings.SettingsChanged", delegate
            {
                Services.MailUpdateSettings.Current.SettingsChanged += OnSettingsChangedForBackground;
            });
            // Goal E: foreground IMAP IDLE follows auth/settings and app
            // lifecycle. The socket broker is a progressive enhancement.
            SafeSubscribe("InboxLiveService.Initialize", delegate
            {
                Services.InboxLiveService.Initialize();
            });
            // Goal D: toasts and the Live Tile consume every sync pass from
            // this single subscription point, including a cold background
            // activation that never ran OnLaunched. Both are idempotent.
            SafeSubscribe("MailNotificationService.EnsureSubscribed", delegate
            {
                Services.MailNotificationService.EnsureSubscribed();
            });
            SafeSubscribe("LiveTileService.EnsureSubscribed", delegate
            {
                Services.LiveTileService.EnsureSubscribed();
            });
            StartupTrace.Step("optional service wiring complete");
        }

        // One optional subscription attempt. A failure is logged with full
        // detail (type/message/HRESULT/inner exceptions/stack) and never
        // propagated, so the remaining optional layers and core startup
        // continue regardless of which layer failed.
        private static void SafeSubscribe(string what, Action subscribe)
        {
            try
            {
                subscribe();
            }
            catch (Exception ex)
            {
                StartupTrace.Failure("optional wiring: " + what, ex);
            }
        }

        // Every discarded task gets an observer: a fault is recorded with full
        // detail and marked observed, so an optional-layer failure can never
        // escalate into an unobserved stowed-exception process crash, while
        // core failures are still surfaced by UnhandledException.
        private static void Observe(Task task, string what)
        {
            if (task == null) return;
            task.ContinueWith(t => StartupTrace.Failure(what, t.Exception),
                TaskContinuationOptions.OnlyOnFaulted);
        }

        // One delivery startup per session: the periodic timer re-ensure and
        // the foreground live/broker layer are started by whichever path runs
        // first (normal launch or a cold/warm toast activation) and reused by
        // every later caller, so no activation path duplicates the TimeTrigger
        // registration or starts a second live runtime.
        private readonly object deliveryGate = new object();
        private Task deliveryStartup;

        protected override async void OnLaunched(LaunchActivatedEventArgs e)
        {
            CaptureInboxDispatcher();
            StartupTrace.Step("OnLaunched entered");
            Frame rootFrame = await EnsureStartupReadyAsync();
            StartupTrace.Step("root frame ready");
            StartupTrace.Step("temporary file cleanup complete");

            if (rootFrame.Content == null)
            {
                StartupTrace.Step("navigating to MainPage");
                if (!rootFrame.Navigate(typeof(Views.MainPage), e.Arguments))
                    throw new InvalidOperationException("Failed to create initial page.");
            }

            Window.Current.Activate();

            // Same shared, idempotent delivery startup as toast activation:
            // timer re-ensure plus the foreground live/broker layer for the
            // whole session. Registration never delays startup and every
            // failure is contained by the services; the observer records any
            // escaped fault instead of leaving it unobserved.
            Observe(EnsureDeliveryStartedAsync(), "delivery startup (launch)");
        }

        // Shared by OnLaunched and toast activation: a cold toast tap may
        // reach OnActivated without OnLaunched ever running, so frame
        // creation and the pre-navigation cleanup live here exactly once.
        // Repeated activation reuses the same cleanup task and never
        // deletes the current reader's files.
        private async Task<Frame> EnsureStartupReadyAsync()
        {
            Frame rootFrame = EnsureRootFrame();
            Window.Current.Activate();
            CaptureNotificationVisibility();
            // Window activation guarantees the foreground dispatcher exists;
            // capture it before any worker-thread sync can complete.
            CaptureInboxDispatcher();
            // A warm launch or toast can reuse the existing mailbox.
            if (Window.Current.Visible) ResumeInbox();
            if (startupCleanup == null) startupCleanup = CleanupStartupFilesAsync();
            await startupCleanup;
            return rootFrame;
        }

        // Idempotent for the whole session: the first caller starts both the
        // timer re-ensure and the foreground live/broker layer; every later
        // caller (warm toast activation, repeated activation) reuses the same
        // task instead of registering or starting a second runtime.
        private Task EnsureDeliveryStartedAsync()
        {
            lock (deliveryGate)
            {
                if (deliveryStartup == null) deliveryStartup = StartDeliveryAsync();
                return deliveryStartup;
            }
        }

        private static async Task StartDeliveryAsync()
        {
            // Optional Goal D/E wiring runs here instead of the App constructor:
            // after safe XAML/frame setup, exactly once per process, and
            // individually contained so an unsupported shell/notification API
            // degrades only that layer while TimeTrigger/core mail continue.
            EnsureOptionalServicesInitialized();
            StartupTrace.Step("delivery startup: timer re-ensure and live layer");

            // Both layers start concurrently and independently: a slow or
            // denied access request can never delay the foreground live/broker
            // layer, and a live failure can never skip timer registration.
            Task timer = EnsureTimerRegisteredAsync();
            Task live = StartLiveLayerAsync();
            await Task.WhenAll(timer, live).ConfigureAwait(false);

            // Timer layer: registration follows the saved preferences and is
            // requested in the background so it never delays startup. A denied
            // or failed registration leaves the app usable.
            async Task EnsureTimerRegisteredAsync()
            {
                try
                {
                    await Services.BackgroundSyncService.EnsureRegisteredAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    StartupTrace.Failure("delivery startup: TimeTrigger registration", ex);
                    // The live layer is independent of the timer.
                }
            }

            // Foreground IDLE/broker starts only for an authenticated active
            // account with live connection enabled; failures stay contained.
            async Task StartLiveLayerAsync()
            {
                try
                {
                    await Services.InboxLiveService.StartAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    StartupTrace.Failure("delivery startup: live/broker layer", ex);
                    // Live delivery is progressive; the timer fallback still runs.
                }
            }
        }

        // Toast activation, cold and warm. The router validates accounts and
        // launch previews; this host only owns the Frame. Navigation happens
        // here, on the UI thread that received the activation.
        protected override void OnActivated(IActivatedEventArgs args)
        {
            CaptureInboxDispatcher();
            var toastArgs = args as ToastNotificationActivatedEventArgs;
            if (toastArgs == null) return;
            // EnsureStartupReadyAsync creates/activates the frame synchronously
            // before its cleanup await. Only after that safe XAML/frame boundary
            // may the shared delivery path touch optional shell/live services.
            Observe(EnsureStartupReadyAsync(), "toast activation frame startup");
            Observe(EnsureDeliveryStartedAsync(), "delivery startup (toast activation)");
            Observe(Services.ActivationRouter.HandleAsync(toastArgs, new ToastNavigator(this)),
                "toast activation routing");
            Window.Current.Activate();
        }

        private sealed class ToastNavigator : Services.IToastActivationNavigator
        {
            private static readonly SemaphoreSlim NavigationGate = new SemaphoreSlim(1, 1);
            private readonly App _app;
            private readonly CoreDispatcher _dispatcher;

            internal ToastNavigator(App app)
            {
                _app = app;
                _dispatcher = CoreWindow.GetForCurrentThread()?.Dispatcher;
            }

            public Task<bool> ShowInboxAsync(string accountKey)
            {
                return RunOnDispatcherAsync(() => ShowInboxCoreAsync(accountKey));
            }

            public Task<bool> ShowMessageAsync(string accountKey, Models.Email email)
            {
                return RunOnDispatcherAsync(() => ShowMessageCoreAsync(accountKey, email));
            }

            private async Task<bool> RunOnDispatcherAsync(Func<Task<bool>> navigation)
            {
                if (_dispatcher == null) return false;
                if (_dispatcher.HasThreadAccess) return await RunSerializedAsync(navigation);
                Task<bool> pending = null;
                await _dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    // Starting the operation here also captures the UI context
                    // for its cleanup/frame awaits; no accidental worker-thread
                    // navigation is left to router continuation scheduling.
                    pending = RunSerializedAsync(navigation);
                });
                return pending != null && await pending.ConfigureAwait(false);
            }

            private static async Task<bool> RunSerializedAsync(Func<Task<bool>> navigation)
            {
                await NavigationGate.WaitAsync();
                try { return await navigation(); }
                finally { NavigationGate.Release(); }
            }

            private static bool IsTargetAccountCurrent(string accountKey)
            {
                if (accountKey == null) return true;
                var current = Services.AuthService.Current;
                return current != null && string.Equals(current.Key,
                    Services.AccountStore.NormalizeKey(accountKey), StringComparison.Ordinal);
            }

            private async Task<bool> ShowInboxCoreAsync(string accountKey)
            {
                try
                {
                    if (IsBusyPage()) return false;
                    Frame frame = await _app.EnsureStartupReadyAsync();
                    if (!IsTargetAccountCurrent(accountKey)) return false;
                    var main = frame.Content as Views.MainPage;
                    if (main == null)
                    {
                        if (!frame.Navigate(typeof(Views.MainPage), null)) return false;
                        main = frame.Content as Views.MainPage;
                    }
                    if (main == null || !main.TryShowInbox(accountKey)) return false;
                    // A toast starts a fresh target-account INBOX root. Back can
                    // never resurrect an earlier reader or another account page.
                    frame.BackStack.Clear();
                    frame.ForwardStack.Clear();
                    return true;
                }
                catch (Exception ex)
                {
                    StartupTrace.Failure("toast activation: show inbox", ex);
                    return false;
                }
            }

            private async Task<bool> ShowMessageCoreAsync(string accountKey, Models.Email email)
            {
                try
                {
                    if (email == null) return false;
                    if (!await ShowInboxCoreAsync(accountKey)) return false;
                    if (!IsTargetAccountCurrent(accountKey)) return false;
                    Frame frame = Window.Current.Content as Frame;
                    if (frame == null || !(frame.Content is Views.MainPage)) return false;
                    return frame.Navigate(typeof(Views.EmailDetailPage),
                        new Models.EmailOpenRequest(accountKey, email));
                }
                catch (Exception ex)
                {
                    StartupTrace.Failure("toast activation: show message", ex);
                    return false;
                }
            }

            // A toast tap must not tear down a send or delete already running.
            private bool IsBusyPage()
            {
                var current = Window.Current.Content as Frame;
                if (current == null) return false;
                if (current.Content is Views.ComposeEmailPage compose && compose.IsSending) return true;
                if (current.Content is Views.EmailDetailPage detail && detail.IsDeleting) return true;
                return false;
            }
        }

        // In-process background activation: there is no TaskEntryPoint and no
        // separate process. The deferral is taken synchronously before any
        // asynchronous work so the check can finish even if the app is
        // terminating; the service always completes it.
        protected override void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            StartupTrace.Step("background activation entered");
            // A process started for a background task never runs OnLaunched, so
            // the optional Goal D/E wiring is installed here as well and sync
            // results still reach notifications/tile. Idempotent.
            EnsureOptionalServicesInitialized();
            if (args == null || args.TaskInstance == null) return;

            Windows.ApplicationModel.Background.BackgroundTaskDeferral deferral = null;
            try { deferral = args.TaskInstance.GetDeferral(); }
            catch (Exception) { /* the service obtains it again if needed */ }

            Windows.Networking.Sockets.SocketActivityTriggerDetails socketDetails = null;
            try
            {
                socketDetails = args.TaskInstance.TriggerDetails as
                    Windows.Networking.Sockets.SocketActivityTriggerDetails;
            }
            catch (Exception) { /* non-socket activations keep the existing route */ }

            if (socketDetails != null)
            {
                Observe(Services.SocketBrokerService.RunActivationAsync(
                    args.TaskInstance, deferral, socketDetails), "socket broker activation");
                return;
            }

            Observe(Services.BackgroundSyncService.RunActivationAsync(args.TaskInstance, deferral),
                "background sync activation");
        }

        private static void OnSettingsChangedForBackground(object sender, EventArgs e)
        {
            try
            {
                // CoreWindow is null in a background activation, so a background
                // settings reload can never raise the consent prompt from there.
                var coreWindow = CoreWindow.GetForCurrentThread();
                if (coreWindow == null) return;
                var dispatcher = coreWindow.Dispatcher;
                if (dispatcher == null) return;
                _ = dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    // Interval/enabled changes replace the task exactly once;
                    // unrelated preferences settle on "already registered".
                    // The delegate itself is contained: an exception escaping a
                    // RunAsync callback would surface only as an unobserved
                    // WinRT async failure (a stowed-exception candidate).
                    try
                    {
                        Observe(Services.BackgroundSyncService.EnsureRegisteredAsync(),
                            "background re-ensure after settings change");
                    }
                    catch (Exception ex)
                    {
                        StartupTrace.Failure("background re-ensure after settings change", ex);
                    }
                });
            }
            catch (Exception ex)
            {
                StartupTrace.Failure("background settings-change dispatch", ex);
                // A background activation has no window; the next launch
                // brings the registration in line with the saved settings.
            }
        }

        // Capture the foreground window's dispatcher on the UI thread before
        // any worker-thread sync can complete. CoreWindow.GetForCurrentThread()
        // returns null on a background sync/IDLE thread, so the event handler
        // must never discover the dispatcher from the worker itself.
        private static void CaptureInboxDispatcher()
        {
            try
            {
                var dispatcher = CoreWindow.GetForCurrentThread()?.Dispatcher;
                if (dispatcher != null) InboxChanges.CaptureDispatcher(dispatcher);
            }
            catch (OperationCanceledException) { /* window teardown */ }
            catch (ObjectDisposedException) { /* window teardown */ }
            catch (Exception ex)
            {
                StartupTrace.Failure("inbox UI dispatcher capture", ex);
                // A later launch/resume lifecycle entry retries the capture.
            }
        }

        private static void OnAuthChangedForInbox(object sender, Services.AuthChangedEventArgs args)
        {
            try
            {
                InboxChanges.InvalidateAccount();
            }
            catch (OperationCanceledException) { /* account teardown */ }
            catch (ObjectDisposedException) { /* account teardown */ }
            catch (Exception ex)
            {
                StartupTrace.Failure("inbox dispatcher account invalidation", ex);
            }
        }

        // MailSyncService raises InboxChanged on its worker thread. Resolve the
        // account that actually produced the successful foreground run, then
        // hand the event to the dispatcher captured on the UI thread. The
        // dispatcher coalesces repeated events, marshals to UI when needed and
        // rejects late events from an account that is no longer active.
        private static void OnInboxChanged(object sender, Services.MailSyncCompletedEventArgs e)
        {
            try
            {
                string accountKey = InboxAccountKey(e == null ? null : e.Run);
                if (accountKey == null) return;
                InboxChanges.Notify(accountKey);
            }
            catch (OperationCanceledException) { /* account/page teardown */ }
            catch (ObjectDisposedException) { /* account/page teardown */ }
            catch (Exception ex)
            {
                StartupTrace.Failure("visible inbox change dispatch", ex);
                // Background activation has no Window; the mailbox reconciles
                // on the next foreground refresh instead.
            }
        }

        private static string InboxAccountKey(Services.MailSyncRun run)
        {
            var current = Services.AuthService.Current;
            if (current == null) return null;
            if (run == null) return current.Key;
            if (!string.IsNullOrEmpty(run.AccountKey))
            {
                var activeResult = run.ResultFor(run.AccountKey);
                return activeResult != null && activeResult.IsSuccess ? run.AccountKey : null;
            }
            // All-account foreground runs (merged triggers) may reconcile the
            // visible mailbox only when the current active account itself
            // completed successfully.
            var result = run.ResultFor(current.Key);
            return result != null && result.IsSuccess ? current.Key : null;
        }

        private static void NotifyVisibleInbox(string accountKey)
        {
            try
            {
                string key = Services.AccountStore.NormalizeKey(accountKey);
                var current = Services.AuthService.Current;
                if (key == null || current == null ||
                    !string.Equals(current.Key, key, StringComparison.Ordinal)) return;
                var window = Window.Current;
                Views.MainPage mainPage = null;
                if (window?.Content is Frame rootFrame)
                    mainPage = rootFrame.Content as Views.MainPage;
                // Reader/Settings may own the frame while NavigationCacheMode
                // keeps the mailbox alive. Update that cached instance only;
                // never reach into the currently visible page's controls.
                if (mainPage == null) mainPage = Views.MainPage.ActiveInstance;
                if (mainPage != null) mainPage.NotifyInboxChanged();
            }
            catch (OperationCanceledException) { /* page/account teardown */ }
            catch (ObjectDisposedException) { /* page/account teardown */ }
            catch (Exception ex)
            {
                StartupTrace.Failure("visible inbox reconciliation", ex);
                // A page being torn down must not fail the sync pass.
            }
        }

        private static async Task CleanupStartupFilesAsync()
        {
            // Reader cleanup remains mandatory before navigation so a new reader
            // can never have its active files removed by stale startup work.
            await Services.MessageDocument.CleanupTemporaryFilesAsync();
            // Full-message maintenance is independent and bounded. Leases protect
            // any later active replay if maintenance continues after navigation.
            Task cacheCleanup = Services.MessageCacheService.CleanupTempFilesAsync();
            await Task.WhenAny(cacheCleanup, Task.Delay(1000));
        }

        private Frame EnsureRootFrame()
        {
            Frame rootFrame = Window.Current.Content as Frame;
            if (rootFrame == null)
            {
                rootFrame = new Frame();
                rootFrame.NavigationFailed += OnNavigationFailed;
                rootFrame.Navigated += OnFrameNavigated;
                Window.Current.Content = rootFrame;

                // Windows 10 Mobile hardware/on-screen Back button support.
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            return rootFrame;
        }

        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            if (e.Handled) return;
            if (Window.Current.Content is Frame shell && shell.Content is Views.MainPage main && main.CloseSearch())
            {
                e.Handled = true;
                return;
            }
            if (Window.Current.Content is Frame rootFrame && rootFrame.CanGoBack)
            {
                e.Handled = true;
                // Do not detach the success handler during a mail mutation.
                if (rootFrame.Content is Views.ComposeEmailPage compose && compose.IsSending) return;
                if (rootFrame.Content is Views.EmailDetailPage detail && detail.IsDeleting) return;
                rootFrame.GoBack();
            }
        }

        private void OnFrameNavigated(object sender, NavigationEventArgs e)
        {
            var frame = (Frame)sender;
            SystemNavigationManager.GetForCurrentView().AppViewBackButtonVisibility = frame.CanGoBack
                ? AppViewBackButtonVisibility.Visible
                : AppViewBackButtonVisibility.Collapsed;
        }

        private void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            // Preserve the XAML/page-construction error instead of replacing
            // it with a generic navigation message and losing its call stack.
            throw new InvalidOperationException("Failed to load page " + e.SourcePageType.FullName, e.Exception);
        }

        // Installed in every configuration. Logging only — Handled is left
        // unchanged, so core mailbox failures still terminate visibly instead
        // of being hidden.
        private void OnUnhandledExceptionForDiagnostics(object sender,
            Windows.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            try
            {
                StartupTrace.WriteLine("GmailMobile unhandled exception: " +
                    (e == null ? "<null event args>" : e.Message));
                Exception ex = e == null ? null : e.Exception;
                if (ex == null) return;
                StartupTrace.WriteLine("GmailMobile unhandled exception: type=" +
                    ex.GetType().FullName + ", HRESULT=0x" + ex.HResult.ToString("X8") +
                    ", Handled=" + e.Handled);
                // Complete exception text includes nested errors and full stacks.
                StartupTrace.WriteLine(ex.ToString());
                for (Exception inner = ex.InnerException; inner != null; inner = inner.InnerException)
                {
                    StartupTrace.WriteLine("GmailMobile unhandled exception inner: " +
                        inner.GetType().FullName + ", HRESULT=0x" + inner.HResult.ToString("X8") +
                        ": " + inner.Message);
                    StartupTrace.WriteLine(inner.StackTrace ?? "<no stack>");
                }
            }
            catch (Exception)
            {
                // The diagnostic handler must never become the failure itself.
            }
        }

        // DesktopDiagnostic defines DEBUG and DESKTOP_DIAGNOSTIC while keeping
        // Release optimization and CoreCLR. PlatformDiagnostics therefore emits
        // Debug.WriteLine breadcrumbs in VS Output and mirrors them to
        // LocalState\TempState\startup-diag.log, which survives a constructor-
        // time process exit. Release/.NET Native logging behavior is unchanged.
        // These wrappers only log; they never mark an exception handled.
        private static class StartupTrace
        {
            internal static void Step(string message)
            {
                Services.PlatformDiagnostics.Step(message);
            }

            internal static void Failure(string what, Exception ex)
            {
                Services.PlatformDiagnostics.Failure(what, ex);
            }

            internal static void WriteLine(string message)
            {
                Services.PlatformDiagnostics.WriteLine(message);
            }

            internal static void InstallTaskObserver()
            {
#if DEBUG || DESKTOP_DIAGNOSTIC
                Services.PlatformDiagnostics.InstallTaskObserver();
#endif
            }
        }

        private Window notificationWindow;

        private void CaptureNotificationVisibility()
        {
            try
            {
                var window = Window.Current;
                if (!ReferenceEquals(notificationWindow, window))
                {
                    if (notificationWindow != null)
                        notificationWindow.VisibilityChanged -= OnNotificationVisibilityChanged;
                    notificationWindow = window;
                    if (notificationWindow != null)
                        notificationWindow.VisibilityChanged += OnNotificationVisibilityChanged;
                }
                Services.MailNotificationService.SetAppForeground(window != null && window.Visible);
            }
            catch (Exception ex)
            {
                Services.MailNotificationService.SetAppForeground(false);
                StartupTrace.Failure("notification visibility capture", ex);
            }
        }

        private void OnNotificationVisibilityChanged(object sender, VisibilityChangedEventArgs e)
        {
            Services.MailNotificationService.SetAppForeground(e.Visible);
            // A short minimize may change visibility without suspension.
            if (e.Visible) ResumeInbox();
            else InboxChanges.Pause();
        }

        private static void ResumeInbox()
        {
            try
            {
                CaptureInboxDispatcher();
                InboxChanges.Resume(receivedMail =>
                {
                    var frame = Window.Current?.Content as Frame;
                    var mainPage = frame?.Content as Views.MainPage ?? Views.MainPage.ActiveInstance;
                    mainPage?.RefreshOnReturn(receivedMail);
                });
            }
            catch (Exception ex) { StartupTrace.Failure("mailbox resume", ex); }
        }

        private bool resumeDeliveryWhenVisible;
        private Task mailHandoff;
        private bool earlyHandoff;

        private Task BeginMailHandoff(bool early, TimeSpan? budget = null)
        {
            if (mailHandoff != null)
            {
                if (!early && earlyHandoff && mailHandoff.IsCompleted && budget.HasValue &&
                    Services.SocketBrokerService.LastHandoffStatus != "OK")
                {
                    // A failed minimize handoff gets one more chance on suspension.
                    mailHandoff = Services.InboxLiveService.RepairBackgroundConnectionAsync(budget.Value,
                        CancellationToken.None);
                    Observe(mailHandoff, "suspension socket recovery");
                }
                if (!early) earlyHandoff = false;
                return mailHandoff;
            }
            earlyHandoff = early;
            resumeDeliveryWhenVisible = deliveryStartup != null;
            mailHandoff = Services.InboxLiveService.SuspendAsync(early, budget);
            Observe(mailHandoff, "live suspension");
            return mailHandoff;
        }

        // Minimize can precede suspension by several seconds. Let Windows
        // monitor an established socket immediately. If registration or IDLE
        // is still starting, leave the live reader running until suspension.
        private async void OnEnteredBackground(object sender, EnteredBackgroundEventArgs e)
        {
            InboxChanges.Pause();
            Services.MailNotificationService.SetAppForeground(false);
            if (mailHandoff != null)
            {
                resumeDeliveryWhenVisible = deliveryStartup != null;
                return;
            }
            if (deliveryStartup == null ||
                !Services.SocketBrokerService.IsBrokerReady ||
                (Services.InboxLiveService.CurrentSession?.IsInIdle != true &&
                 Services.InboxLiveService.State != Services.InboxLiveConnectionState.Backoff)) return;
            var deferral = e.GetDeferral();
            try
            {
                await BeginMailHandoff(true);
            }
            catch (Exception ex) { StartupTrace.Failure("early mail handoff", ex); }
            finally { deferral.Complete(); }
        }

        // Resuming can precede a background socket activation. Reclaiming
        // there races the wake handler, and the window may not exist yet.
        private void OnLeavingBackground(object sender, object e)
        {
            // The list uses its own IMAP connection. Never hold it up behind
            // a slow handoff or a new IDLE registration.
            ResumeInbox();
            if (!resumeDeliveryWhenVisible) return;
            resumeDeliveryWhenVisible = false;
            Observe(ResumeVisibleMailAsync(mailHandoff), "visible mail resume");
        }

        private async Task ResumeVisibleMailAsync(Task handoff)
        {
            if (handoff != null)
            {
                try { await handoff; }
                catch (Exception ex) { StartupTrace.Failure("mail handoff before resume", ex); }
                if (!ReferenceEquals(mailHandoff, handoff) || resumeDeliveryWhenVisible) return;
                mailHandoff = null;
            }
            CaptureNotificationVisibility();
            CaptureInboxDispatcher();
            // Background permission may have changed while the app was away.
            Observe(Services.BackgroundSyncService.EnsureRegisteredAsync(), "timer resume");
            // Reclaim a brokered IDLE socket (if any) and resume foreground IDLE.
            Observe(Services.InboxLiveService.ResumeAsync(), "live resume");
        }

        private async void OnSuspending(object sender, SuspendingEventArgs e)
        {
            InboxChanges.Pause();
            Services.MailNotificationService.SetAppForeground(false);
            resumeDeliveryWhenVisible = deliveryStartup != null;
            var deferral = e.SuspendingOperation.GetDeferral();
            try
            {
                // Reserve time to finish the deferral. Save UI state while the
                // network handoff runs, including a replacement TLS connection.
                var deadline = e.SuspendingOperation.Deadline - TimeSpan.FromMilliseconds(500);
                var budget = deadline - DateTimeOffset.UtcNow;
                if (budget < TimeSpan.Zero) budget = TimeSpan.Zero;
                if (budget > TimeSpan.FromSeconds(8)) budget = TimeSpan.FromSeconds(8);
                Task liveSuspend = deliveryStartup == null ? Task.CompletedTask : BeginMailHandoff(false, budget);

                if (Window.Current?.Content is Frame rootFrame)
                {
                    // Persist the compose draft so it survives suspension/termination.
                    if (rootFrame.Content is Views.ComposeEmailPage composePage)
                        await composePage.SaveDraftAsync();

                    // Flush first-page metadata and the stable scroll anchor using
                    // the existing deferral. A slow/full cache volume must not hold
                    // suspension indefinitely; cache writes remain best-effort.
                    var mainPage = rootFrame.Content as Views.MainPage ?? Views.MainPage.ActiveInstance;
                    if (mainPage != null)
                    {
                        Task flush = mainPage.FlushPreviewCacheAsync();
                        await Task.WhenAny(flush, Task.Delay(1000));
                    }
                }
                var remaining = deadline - DateTimeOffset.UtcNow;
                if (!liveSuspend.IsCompleted && remaining > TimeSpan.Zero)
                    await Task.WhenAny(liveSuspend, Task.Delay(remaining < budget ? remaining : budget));
            }
            catch (Exception ex) { StartupTrace.Failure("suspension", ex); }
            finally
            {
                deferral.Complete();
            }
        }
    }
}
