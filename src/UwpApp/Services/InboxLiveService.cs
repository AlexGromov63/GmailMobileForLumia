using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Networking.Sockets;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    public enum InboxLiveConnectionState
    {
        Stopped = 0,
        Connecting = 1,
        Idle = 2,
        NoIdleFallback = 3,
        Backoff = 4,
        Suspended = 5
    }

    /// <summary>
    /// Owns the single foreground IMAP IDLE session for the active account and
    /// adapts it to app/auth/settings lifecycle. Mailbox activity is debounced
    /// and then handed to the existing MailSyncService gate, which remains the
    /// only path that updates state, previews, notifications and the tile.
    /// Optional socket-broker ownership is handed off on suspension and
    /// reclaimed on resume; every broker limitation leaves foreground IDLE and
    /// the independent TimeTrigger working.
    /// </summary>
    internal static class InboxLiveService
    {
        private sealed class LiveRuntime
        {
            internal readonly MailAccount Account;
            internal readonly string AccountKey;
            internal readonly int Generation;
            internal readonly CancellationTokenSource Cancellation =
                new CancellationTokenSource();
            internal readonly CancellationTokenSource ActivityCancellation;
            internal readonly CancellationToken RuntimeToken;
            internal readonly CancellationToken ActivityToken;

            internal Task LoopTask;
            internal GmailIdleSession Session;
            internal GmailIdleSession InitialSession;
            internal StreamSocket InitialSocket;
            internal string InitialSocketId;
            internal string InitialIdleTag;
            internal int InitialSequence;
            internal DateTime? InitialRenewUtc;
            internal bool Stopped;
            internal bool Suspending;
            internal bool PendingActivity;
            internal bool DebounceWorkerRunning;
            internal bool SyncNeedsRetry;
            internal DateTime LastReconciledUtc;
            internal Task RecoveryTask;
            internal TaskCompletionSource<bool> SuspendGate;
            internal int ConsecutiveFailures;
            internal CancellationTokenSource ReconnectDelay;

            internal LiveRuntime(MailAccount account, int generation)
            {
                Account = account;
                AccountKey = account.Key;
                Generation = generation;
                LastReconciledUtc = Options.UtcNow();
                RuntimeToken = Cancellation.Token;
                ActivityCancellation = CancellationTokenSource.CreateLinkedTokenSource(RuntimeToken);
                ActivityToken = ActivityCancellation.Token;
            }
        }

        internal static IdleLiveOptions Options { get; set; } = new IdleLiveOptions();

        private static readonly object Sync = new object();
        private static SemaphoreSlim ReconcileGate = new SemaphoreSlim(1, 1);
        private static bool initialized;
        private static bool appActive;
        private static bool suspended;
        private static LiveRuntime current;
        private static int generationCounter;
        private static InboxLiveConnectionState state = InboxLiveConnectionState.Stopped;

        private static EventHandler<AuthChangedEventArgs> authHandler;
        private static EventHandler settingsHandler;

        private static string lastError;
        private static string lastSyncError;
        private static TimeSpan lastReconnectDelay;
        private static string currentAccountKey;
        private static int generation;
        private static int startCount;
        private static int stopCount;
        private static int accountSwitchCount;
        private static int reconnectAttempts;
        private static int activityEvents;
        private static int syncRequests;
        private static int fallbackSyncRequests;
        private static int handBackCount;
        private static int noIdleSessions;

        internal static bool IsInitialized
        {
            get { lock (Sync) { return initialized; } }
        }
        internal static bool IsAppActive
        {
            get { lock (Sync) { return appActive && !suspended; } }
        }
        internal static InboxLiveConnectionState State
        {
            get { lock (Sync) { return state; } }
        }
        internal static string CurrentAccountKey
        {
            get { lock (Sync) { return currentAccountKey; } }
        }
        internal static GmailIdleSession CurrentSession
        {
            get { lock (Sync) { return current == null ? null : current.Session; } }
        }
        internal static int Generation
        {
            get { lock (Sync) { return generation; } }
        }
        internal static int StartCount
        {
            get { lock (Sync) { return startCount; } }
        }
        internal static int StopCount
        {
            get { lock (Sync) { return stopCount; } }
        }
        internal static int AccountSwitchCount
        {
            get { lock (Sync) { return accountSwitchCount; } }
        }
        internal static int ReconnectAttempts
        {
            get { lock (Sync) { return reconnectAttempts; } }
        }
        internal static int ActivityEvents
        {
            get { lock (Sync) { return activityEvents; } }
        }
        internal static int SyncRequestCount
        {
            get { lock (Sync) { return syncRequests; } }
        }
        internal static int FallbackSyncRequestCount
        {
            get { lock (Sync) { return fallbackSyncRequests; } }
        }
        internal static int HandBackCount
        {
            get { lock (Sync) { return handBackCount; } }
        }
        internal static int NoIdleSessionCount
        {
            get { lock (Sync) { return noIdleSessions; } }
        }
        internal static TimeSpan LastReconnectDelay
        {
            get { lock (Sync) { return lastReconnectDelay; } }
        }
        internal static string LastError
        {
            get { lock (Sync) { return lastError; } }
        }
        internal static string LastSyncError
        {
            get { lock (Sync) { return lastSyncError; } }
        }

        internal static void Initialize()
        {
            lock (Sync)
            {
                if (initialized) return;
                authHandler = OnAuthChanged;
                settingsHandler = OnSettingsChanged;
                AuthService.AuthChanged += authHandler;
                MailUpdateSettings.Current.SettingsChanged += settingsHandler;
                initialized = true;
                suspended = true;
                appActive = false;
            }
        }

        internal static bool IsForegroundActiveFor(string accountKey)
        {
            var key = AccountStore.NormalizeKey(accountKey);
            if (key == null) return false;
            lock (Sync)
            {
                return initialized && appActive && !suspended &&
                    current != null && !current.Stopped &&
                    string.Equals(current.AccountKey, key, StringComparison.Ordinal);
            }
        }

        internal static async Task StartAsync()
        {
            Initialize();
            lock (Sync)
            {
                appActive = true;
                suspended = false;
            }
            await ReconcileAsync().ConfigureAwait(false);
        }

        internal static async Task ResumeAsync()
        {
            Initialize();
            lock (Sync)
            {
                appActive = true;
                suspended = false;
            }
            await ReconcileAsync().ConfigureAwait(false);
        }

        private static async Task ReconcileAsync()
        {
            await ReconcileGate.WaitAsync().ConfigureAwait(false);
            try
            {
                bool active;
                lock (Sync) { active = initialized && appActive && !suspended; }
                if (!active) return;

                try { await AuthService.InitializeAsync().ConfigureAwait(false); }
                catch (Exception ex)
                {
                    PlatformDiagnostics.Failure("InboxLiveService account restore", ex);
                    // A failed vault restore leaves the session signed out.
                }

                MailUpdateSettings settings;
                try
                {
                    settings = MailUpdateSettings.Current;
                    settings.Reload();
                }
                catch (Exception ex)
                {
                    PlatformDiagnostics.Failure("InboxLiveService settings reload", ex);
                    lock (Sync) { lastError = ex.Message; }
                    StopCurrentRuntime("Settings unavailable");
                    return;
                }

                lock (Sync) { active = initialized && appActive && !suspended; }
                if (!active) return;

                if (!settings.LiveConnectionEnabled || !AuthService.IsAuthenticated)
                {
                    if (settings.LiveConnectionEnabled && AuthService.CredentialStoreUnavailable) return;
                    StopCurrentRuntime("Signed out or live connection disabled");
                    SocketBrokerService.InvalidateForLifecycle(
                        settings.LiveConnectionEnabled ? "Signed out" : "Live connection disabled", true);
                    return;
                }

                var account = AuthService.Current;
                if (account == null) return;
                string accountKey = account.Key;

                bool previousDifferent;
                lock (Sync)
                {
                    previousDifferent = currentAccountKey != null &&
                        !string.Equals(currentAccountKey, accountKey, StringComparison.Ordinal);
                }
                if (previousDifferent)
                {
                    StopCurrentRuntime("Account changed");
                    SocketBrokerService.InvalidateForLifecycle("Account changed", true);
                    lock (Sync)
                    {
                        if (currentAccountKey != null &&
                            !string.Equals(currentAccountKey, accountKey, StringComparison.Ordinal))
                            accountSwitchCount++;
                    }
                }

                // Broker registration is a progressive enhancement: denial,
                // unsupported low-power wake or registration failure must never
                // stop foreground IDLE.
                try
                {
                    await SocketBrokerService.EnsureRegisteredAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
                catch (ObjectDisposedException) { }
                catch (Exception ex)
                {
                    PlatformDiagnostics.Failure("InboxLiveService broker registration", ex);
                }

                // Revalidate everything after the registration await. A
                // suspend, account switch or settings change may have happened
                // while access was being requested.
                bool appActiveNow;
                lock (Sync) { appActiveNow = initialized && appActive && !suspended; }
                // Suspension owns its own brokered-socket handoff; a reconcile
                // continuation must not discard or invalidate it.
                if (!appActiveNow) return;

                bool stillAllowed = false;
                try
                {
                    MailUpdateSettings.Current.Reload();
                    stillAllowed = MailUpdateSettings.Current.LiveConnectionEnabled;
                }
                catch (OperationCanceledException) { }
                catch (ObjectDisposedException) { }
                catch (Exception ex)
                {
                    PlatformDiagnostics.Failure("InboxLiveService settings recheck", ex);
                }
                if (!stillAllowed)
                {
                    StopCurrentRuntime("Live connection disabled");
                    SocketBrokerService.InvalidateForLifecycle("Live connection disabled", true);
                    return;
                }

                var currentAccount = AuthService.Current;
                if (currentAccount == null)
                {
                    StopCurrentRuntime("Signed out");
                    SocketBrokerService.InvalidateForLifecycle("Signed out", true);
                    return;
                }
                if (currentAccount.Key != accountKey)
                    return;

                bool alreadyActiveSameAccount;
                lock (Sync)
                {
                    alreadyActiveSameAccount = current != null && !current.Stopped &&
                        string.Equals(current.AccountKey, accountKey, StringComparison.Ordinal);
                }

                var reclaimed = SocketBrokerService.ReclaimForActiveAccount();

                if (alreadyActiveSameAccount)
                {
                    // A foreground runtime already has the one allowed live
                    // session; a duplicate brokered socket is stale for this
                    // account and must not create a second session.
                    DiscardReclaimed(reclaimed);
                    return;
                }

                // On resume/relaunch the brokered socket for this same active
                // account is preserved and reclaimed above, never invalidated.
                bool startAllowed;
                lock (Sync)
                {
                    startAllowed = initialized && appActive && !suspended &&
                        current == null;
                }
                if (!startAllowed || AuthService.Current == null ||
                    AuthService.Current.Key != accountKey)
                {
                    DiscardReclaimed(reclaimed);
                    return;
                }

                if (!StartRuntime(account, null, reclaimed))
                {
                    DiscardReclaimed(reclaimed);
                    return;
                }
                if (reclaimed != null) SocketBrokerService.ReleaseClaim(reclaimed.SocketId);
            }
            catch (OperationCanceledException) { /* account/settings lifecycle */ }
            catch (ObjectDisposedException) { /* disposed during account switch */ }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("InboxLiveService reconcile", ex);
                lock (Sync) { lastError = ex.Message; }
            }
            finally
            {
                ReconcileGate.Release();
            }
        }

        private static bool StartRuntime(MailAccount account, GmailIdleSession initialSession,
            SocketBrokerReclaimResult reclaimed)
        {
            LiveRuntime rt;
            lock (Sync)
            {
                // Revalidate the active account under the same lock that
                // installs the runtime so an account switch racing the final
                // reconcile check can never start an inactive IDLE session.
                var active = AuthService.Current;
                if (account == null || active == null ||
                    !string.Equals(active.Key, account.Key, StringComparison.Ordinal) ||
                    !initialized || !appActive || suspended || current != null)
                    return false;
                rt = new LiveRuntime(account, ++generationCounter)
                {
                    InitialSession = initialSession,
                    InitialSocket = reclaimed == null ? null : reclaimed.Socket,
                    InitialSocketId = reclaimed == null ? null : reclaimed.SocketId,
                    InitialIdleTag = reclaimed == null ? null : reclaimed.IdleTag,
                    InitialSequence = reclaimed == null ? 0 : reclaimed.Sequence,
                    InitialRenewUtc = reclaimed?.RenewUtc,
                    SyncNeedsRetry = reclaimed?.CheckUtc != null
                };
                generation = rt.Generation;
                currentAccountKey = rt.AccountKey;
                current = rt;
                state = initialSession != null
                    ? InboxLiveConnectionState.Idle
                    : InboxLiveConnectionState.Connecting;
                startCount++;
                rt.LoopTask = Task.Run(() => RunRuntimeAsync(rt));
            }
            return true;
        }

        private static void DiscardReclaimed(SocketBrokerReclaimResult reclaimed)
        {
            if (reclaimed == null) return;
            if (reclaimed.Socket != null)
            {
                try { reclaimed.Socket.Dispose(); }
                catch (Exception) { }
            }
            SocketBrokerService.ReleaseClaim(reclaimed.SocketId);
        }

        // The loop normally closes its own session in finally. Give the
        // WinRT read time to acknowledge cancellation before disposing its
        // DataReader. A stalled driver must still release the old socket.
        internal static async Task CloseSessionAfterLoopAsync(GmailIdleSession session, Task loop)
        {
            if (loop != null && !loop.IsCompleted)
                await Task.WhenAny(loop, Task.Delay(500)).ConfigureAwait(false);
            session?.Dispose();
        }

        private static void StopCurrentRuntime(string reason)
        {
            LiveRuntime old;
            GmailIdleSession session = null;
            GmailIdleSession initialSession = null;
            StreamSocket initialSocket = null;
            lock (Sync)
            {
                old = current;
                if (old == null)
                {
                    if (state != InboxLiveConnectionState.Stopped)
                        state = InboxLiveConnectionState.Stopped;
                    return;
                }
                current = null;
                old.Stopped = true;
                stopCount++;
                if (reason != null) lastError = reason;
                try { old.ActivityCancellation.Cancel(); }
                catch (Exception) { }
                try { old.Cancellation.Cancel(); }
                catch (Exception) { }
                session = old.Session;
                old.Session = null;
                initialSession = old.InitialSession;
                old.InitialSession = null;
                initialSocket = old.InitialSocket;
                old.InitialSocket = null;
                if (old.SuspendGate != null)
                {
                    try { old.SuspendGate.TrySetResult(true); }
                    catch (Exception) { }
                }
                state = InboxLiveConnectionState.Stopped;
            }
            if (session != null)
                _ = CloseSessionAfterLoopAsync(session, old.LoopTask);
            if (initialSession != null && !ReferenceEquals(initialSession, session))
            {
                try { initialSession.Dispose(); }
                catch (Exception) { }
            }
            if (initialSocket != null)
            {
                try { initialSocket.Dispose(); }
                catch (Exception) { }
            }
        }

        private static bool IsCurrentActiveAccount(string accountKey)
        {
            string key = AccountStore.NormalizeKey(accountKey);
            var current = AuthService.Current;
            return key != null && current != null &&
                string.Equals(current.Key, key, StringComparison.Ordinal);
        }

        // A successful mailbox fetch proves that IMAP is reachable again.
        // Interrupt only the current retry delay, never the session lifetime.
        internal static void MailboxReachable(MailAccount account)
        {
            CancellationTokenSource delay;
            lock (Sync)
            {
                if (current == null || current.Stopped || current.Suspending || suspended ||
                    !appActive || !ReferenceEquals(current.Account, account)) return;
                delay = current.ReconnectDelay;
            }
            try { delay?.Cancel(); }
            catch (ObjectDisposedException) { } // The timer won the race.
        }

        private static bool CanRun(LiveRuntime rt)
        {
            if (rt == null || rt.Stopped) return false;
            var account = AuthService.Current;
            if (account == null || account.Key != rt.AccountKey) return false;
            bool enabled = false;
            try { enabled = MailUpdateSettings.Current.LiveConnectionEnabled; }
            catch (Exception) { }
            if (!enabled) return false;
            lock (Sync)
            {
                return initialized && appActive && !suspended &&
                    ReferenceEquals(current, rt) && !rt.Stopped && !rt.Suspending;
            }
        }

        private static async Task RunRuntimeAsync(LiveRuntime rt)
        {
            var cancellation = rt.RuntimeToken;
            try
            {
                // Establish history before subscribing to arrivals. Otherwise the
                // first actual new message becomes the baseline and loses its toast.
                try
                {
                    if (!SyncStateStore.Load(rt.AccountKey).IsBaselineInitialized)
                        await ReconcileMailboxAsync(rt, cancellation).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    lock (Sync) { rt.SyncNeedsRetry = true; }
                    PlatformDiagnostics.Failure("InboxLiveService initial baseline", ex);
                }
                rt.RecoveryTask = RunRecoveryAsync(rt, cancellation);
                while (!cancellation.IsCancellationRequested)
                {
                    if (!CanRun(rt)) break;

                    GmailIdleSession session = null;
                    EventHandler activityHandler = (sender, args) => ScheduleActivity(rt);
                    bool attachedActivity = false;
                    System.Diagnostics.Stopwatch connected = null;
                    try
                    {
                        bool adopted = false;
                        lock (Sync)
                        {
                            if (rt.Stopped || rt.Suspending) break;
                            if (rt.InitialSession != null)
                            {
                                session = rt.InitialSession;
                                rt.InitialSession = null;
                                adopted = true;
                            }
                            else if (rt.InitialSocket != null)
                            {
                                var socket = rt.InitialSocket;
                                rt.InitialSocket = null;
                                try
                                {
                                    session = GmailIdleSession.AttachToBrokerSocket(
                                        rt.Account, socket, cancellation, Options,
                                        rt.InitialIdleTag, rt.InitialSequence, rt.InitialSocketId, rt.InitialRenewUtc);
                                }
                                catch (Exception)
                                {
                                    try { socket.Dispose(); }
                                    catch (Exception) { }
                                    throw;
                                }
                                adopted = true;
                            }
                        }

                        if (session != null)
                        {
                            session.RebindLifetime(cancellation);
                            lock (Sync)
                            {
                                if (rt.Stopped || rt.Suspending)
                                {
                                    session.Dispose();
                                    break;
                                }
                                rt.Session = session;
                                state = InboxLiveConnectionState.Idle;
                            }
                        }
                        else
                        {
                            session = new GmailIdleSession(rt.Account, cancellation, Options,
                                SocketBrokerService.TryEnableTransferOwnership);
                            lock (Sync)
                            {
                                if (rt.Stopped || rt.Suspending)
                                {
                                    session.Dispose();
                                    break;
                                }
                                rt.Session = session;
                                state = InboxLiveConnectionState.Connecting;
                            }

                            bool supportsIdle = await session.ConnectAsync(cancellation)
                                .ConfigureAwait(false);
                            if (!supportsIdle)
                            {
                                lock (Sync)
                                {
                                    noIdleSessions++;
                                    state = InboxLiveConnectionState.NoIdleFallback;
                                }
                                await RunNoIdleFallbackAsync(rt, cancellation)
                                    .ConfigureAwait(false);
                                // Return to the outer loop so a fresh CAPABILITY
                                // check runs next time; never send IDLE without it.
                                continue;
                            }
                            lock (Sync)
                            {
                                if (rt.Stopped || rt.Suspending) break;
                                state = InboxLiveConnectionState.Idle;
                            }
                        }

                        lock (Sync) { lastError = null; }
                        session.MailboxActivity += activityHandler;
                        attachedActivity = true;
                        // SELECT reports arrivals that occurred while disconnected;
                        // Gmail need not repeat them as a new EXISTS during IDLE.
                        bool catchUp = rt.SyncNeedsRetry || session.NeedsCatchUp(rt.AccountKey);
                        PlatformDiagnostics.Step("mail live: IDLE connected; catch-up=" + catchUp);
                        if (catchUp) ScheduleActivity(rt);
                        connected = System.Diagnostics.Stopwatch.StartNew();
                        await session.RunIdleAsync(cancellation, adopted).ConfigureAwait(false);

                        Task gateWait = null;
                        lock (Sync)
                        {
                            if (rt.SuspendGate != null) gateWait = rt.SuspendGate.Task;
                        }
                        if (gateWait != null)
                            await gateWait.ConfigureAwait(false);

                        if (cancellation.IsCancellationRequested) break;
                        bool suspendingNow;
                        lock (Sync) { suspendingNow = rt.Suspending; }
                        if (suspendingNow) break;
                        throw new IOException("Gmail IDLE session ended.");
                    }
                    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (MailLoginException ex)
                    {
                        lock (Sync) { lastError = ex.Message; }
                        PlatformDiagnostics.Failure("InboxLiveService sign-in", ex);
                        try { AuthService.Reject(rt.Account); }
                        catch (Exception) { }
                        break;
                    }
                    catch (Exception ex)
                    {
                        bool stoppedOrSuspending;
                        lock (Sync)
                        {
                            stoppedOrSuspending = rt.Stopped || rt.Suspending ||
                                cancellation.IsCancellationRequested;
                            if (!stoppedOrSuspending) lastError = ex.Message;
                        }
                        if (stoppedOrSuspending) break;
                        if (!CanRun(rt)) break;
                        PlatformDiagnostics.Failure("InboxLiveService live session", ex);
                        connected?.Stop();
                    }
                    finally
                    {
                        if (session != null)
                        {
                            if (attachedActivity) session.MailboxActivity -= activityHandler;
                            lock (Sync)
                            {
                                if (ReferenceEquals(rt.Session, session)) rt.Session = null;
                            }
                            try { session.Dispose(); }
                            catch (Exception) { }
                        }
                    }

                    // Only a recoverable failure reaches here. The failed
                    // listener must be closed before entering backoff, so
                    // suspension cannot hand a dead socket to Windows.
                    await WaitBeforeReconnectAsync(rt, connected, cancellation).ConfigureAwait(false);
                }
            }
            finally
            {
                GmailIdleSession leftoverSession = null;
                StreamSocket leftoverSocket = null;
                lock (Sync)
                {
                    leftoverSession = rt.InitialSession;
                    rt.InitialSession = null;
                    leftoverSocket = rt.InitialSocket;
                    rt.InitialSocket = null;
                    rt.Stopped = true;
                    if (ReferenceEquals(current, rt))
                    {
                        current = null;
                        state = InboxLiveConnectionState.Stopped;
                        stopCount++;
                    }
                    if (rt.SuspendGate != null)
                    {
                        try { rt.SuspendGate.TrySetResult(true); }
                        catch (Exception) { }
                    }
                }
                if (leftoverSession != null)
                {
                    try { leftoverSession.Dispose(); }
                    catch (Exception) { }
                }
                if (leftoverSocket != null)
                {
                    try { leftoverSocket.Dispose(); }
                    catch (Exception) { }
                }
                try { rt.Cancellation.Cancel(); }
                catch (Exception) { }
                if (rt.RecoveryTask != null)
                {
                    try { await rt.RecoveryTask.ConfigureAwait(false); }
                    catch (OperationCanceledException) { }
                }
                try { rt.ActivityCancellation.Dispose(); }
                catch (Exception) { }
                try { rt.Cancellation.Dispose(); }
                catch (Exception) { }
            }
        }

        // Recover failed syncs and reconcile a silent foreground session at a
        // bounded interval. A half-open socket can look Idle while never delivering
        // an event. This safety check stops with the foreground runtime.
        private static async Task RunRecoveryAsync(LiveRuntime rt, CancellationToken cancellation)
        {
            try
            {
                while (CanRun(rt))
                {
                    var interval = Options.RecoveryInterval;
                    if (interval <= TimeSpan.Zero) interval = TimeSpan.FromSeconds(30);
                    await Task.Delay(interval, cancellation).ConfigureAwait(false);
                    if (!CanRun(rt)) return;
                    bool needed;
                    lock (Sync)
                    {
                        bool overdue = Options.ForegroundSafetyInterval > TimeSpan.Zero &&
                            Options.UtcNow() - rt.LastReconciledUtc >= Options.ForegroundSafetyInterval;
                        needed = state != InboxLiveConnectionState.NoIdleFallback &&
                            (rt.SyncNeedsRetry || state == InboxLiveConnectionState.Backoff || overdue);
                        PlatformDiagnostics.Step("mail live: state=" + state + "; retry=" + rt.SyncNeedsRetry +
                            "; safety-due=" + overdue + "; sync-requests=" + syncRequests);
                    }
                    if (needed) ScheduleActivity(rt);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("InboxLiveService recovery", ex);
            }
        }

        private static async Task ReconcileMailboxAsync(LiveRuntime rt, CancellationToken cancellation)
        {
            if (!CanRun(rt)) return;
            lock (Sync) { rt.SyncNeedsRetry = true; }
            var run = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground,
                MailSyncScope.ActiveOnly, rt.AccountKey, cancellation).ConfigureAwait(false);
            bool success = run != null && !run.IsCancelled;
            if (success)
            {
                success = false;
                foreach (var result in run.Results)
                    if (result.AccountKey == rt.AccountKey && result.IsSuccess) success = true;
            }
            lock (Sync)
            {
                rt.SyncNeedsRetry = !success;
                if (success)
                {
                    lastSyncError = null;
                    rt.LastReconciledUtc = Options.UtcNow();
                }
            }
            PlatformDiagnostics.Step("mail live: sync completed; success=" + success);
        }

        private static async Task WaitBeforeReconnectAsync(LiveRuntime rt,
            System.Diagnostics.Stopwatch connected, CancellationToken cancellation)
        {
            using (var retry = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                TimeSpan delay;
                lock (Sync)
                {
                    if (rt.Stopped || rt.Suspending || !ReferenceEquals(current, rt) ||
                        cancellation.IsCancellationRequested) return;
                    // Count only time connected. A timer running during backoff
                    // could incorrectly reset the next retry after a short session.
                    if (connected != null && connected.Elapsed >= Options.StableConnectionDuration)
                        rt.ConsecutiveFailures = 0;
                    int[] backoff = Options.BackoffSeconds;
                    if (backoff == null || backoff.Length == 0)
                        backoff = new[] { 5, 10, 30, 60, 120 };
                    int index = Math.Min(rt.ConsecutiveFailures, backoff.Length - 1);
                    delay = TimeSpan.FromSeconds(backoff[index]);
                    rt.ConsecutiveFailures++;
                    reconnectAttempts++;
                    lastReconnectDelay = delay;
                    rt.ReconnectDelay = retry;
                    state = InboxLiveConnectionState.Backoff;
                }
                try
                {
                    var backoffHook = Options.BackoffDelayAsync;
                    if (backoffHook != null)
                        await backoffHook(delay, retry.Token).ConfigureAwait(false);
                    else
                        await Task.Delay(delay, retry.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (retry.IsCancellationRequested)
                {
                    // A mailbox fetch succeeded or the runtime stopped.
                    // The loop rechecks ownership before opening a socket.
                }
                finally
                {
                    lock (Sync) { rt.ReconnectDelay = null; }
                }
            }
        }

        private static async Task RunNoIdleFallbackAsync(LiveRuntime rt,
            CancellationToken cancellation)
        {
            TimeSpan interval = Options.NoIdleFallbackInterval;
            if (interval <= TimeSpan.Zero) interval = TimeSpan.FromMilliseconds(10);
            if (interval > TimeSpan.Zero)
                await Task.Delay(interval, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            if (!CanRun(rt)) return;

            lock (Sync)
            {
                fallbackSyncRequests++;
                state = InboxLiveConnectionState.NoIdleFallback;
            }
            try
            {
                await ReconcileMailboxAsync(rt, cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                throw;
            }
            catch (ObjectDisposedException) when (!CanRun(rt)) { }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("InboxLiveService fallback sync", ex);
                lock (Sync) { lastSyncError = ex.Message; }
            }
        }

        private static void ScheduleActivity(LiveRuntime rt)
        {
            lock (Sync)
            {
                if (rt == null || rt.Stopped || rt.Suspending ||
                    !ReferenceEquals(current, rt) ||
                    rt.Cancellation.IsCancellationRequested)
                {
                    return;
                }
                rt.PendingActivity = true;
                activityEvents++;
                if (rt.DebounceWorkerRunning) return;
                rt.DebounceWorkerRunning = true;
            }
            _ = DebounceLoopAsync(rt);
        }

        private static async Task DebounceLoopAsync(LiveRuntime rt)
        {
            var cancellation = rt.RuntimeToken;
            var activityToken = rt.ActivityToken;
            GmailIdleSession activeSession = null;
            try
            {
                while (true)
                {
                    bool hasPending;
                    lock (Sync)
                    {
                        if (rt.Stopped || rt.Suspending ||
                            cancellation.IsCancellationRequested || activityToken.IsCancellationRequested)
                        {
                            rt.PendingActivity = false;
                            return;
                        }
                        hasPending = rt.PendingActivity;
                    }
                    if (!hasPending) break;

                    try
                    {
                        TimeSpan interval = Options.DebounceInterval;
                        if (interval > TimeSpan.Zero)
                            await Task.Delay(interval, activityToken).ConfigureAwait(false);
                        else
                            await Task.Yield();
                    }
                    catch (OperationCanceledException)
                    {
                        lock (Sync)
                        {
                            rt.PendingActivity = false;
                        }
                        return;
                    }

                    lock (Sync)
                    {
                        if (rt.Stopped || rt.Suspending ||
                            cancellation.IsCancellationRequested || activityToken.IsCancellationRequested)
                        {
                            rt.PendingActivity = false;
                            return;
                        }
                        if (!rt.PendingActivity)
                        {
                            return;
                        }
                        rt.PendingActivity = false;
                        syncRequests++;
                        activeSession = rt.Session;
                    }

                    if (!CanRun(rt)) break;
                    try
                    {
                        try { activeSession?.ConsumePendingActivity(); }
                        catch (Exception) { }
                        await ReconcileMailboxAsync(rt, activityToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        if (cancellation.IsCancellationRequested || activityToken.IsCancellationRequested)
                            break;
                    }
                    catch (ObjectDisposedException) when (!CanRun(rt)) { break; }
                    catch (Exception ex)
                    {
                        if (!CanRun(rt)) break;
                        PlatformDiagnostics.Failure("InboxLiveService live sync", ex);
                        lock (Sync) { lastSyncError = ex.Message; }
                    }
                }
            }
            finally
            {
                bool restart;
                lock (Sync)
                {
                    restart = rt.PendingActivity && !rt.Stopped && !rt.Suspending &&
                        !cancellation.IsCancellationRequested && !activityToken.IsCancellationRequested;
                    rt.DebounceWorkerRunning = restart;
                }
                if (restart) _ = DebounceLoopAsync(rt);
            }
        }

        private static int handoffsInProgress;

        // A timer wake can restore the listener after a failed transfer or a
        // disconnected wake. Never request background access from this path.
        internal static async Task RepairBackgroundConnectionAsync(TimeSpan budget, CancellationToken cancellation)
        {
            if (budget <= TimeSpan.Zero || cancellation.IsCancellationRequested || IsAppActive ||
                Interlocked.CompareExchange(ref handoffsInProgress, 1, 0) != 0) return;
            try
            {
                var account = AuthService.Current;
                if (account == null || !MailUpdateSettings.Current.LiveConnectionEnabled ||
                    !SocketBrokerService.CanRepairConnection()) return;
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    limit.CancelAfter(budget);
                    try
                    {
                        var transfer = await OpenSuspensionSocketAsync(account, limit.Token).ConfigureAwait(false);
                        if (transfer?.Socket == null)
                        {
                            SocketBrokerService.RecordHandoff("ReconnectUnavailable");
                            return;
                        }
                        if (await TrySuspendTransferAsync(transfer, account.Key, limit.Token).ConfigureAwait(false)
                            && transfer.PendingActivity)
                            await RunPendingTrafficSyncAsync(account.Key, limit.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        SocketBrokerService.RecordHandoff("Timeout." + SocketBrokerService.LastHandoffStatus);
                    }
                }
            }
            catch (Exception ex)
            {
                SocketBrokerService.RecordHandoff("ReconnectFailed", ex);
                PlatformDiagnostics.Failure("InboxLiveService background repair", ex);
            }
            finally { Interlocked.Decrement(ref handoffsInProgress); }
        }

        internal static async Task SuspendAsync(bool early = false, TimeSpan? budget = null)
        {
            LiveRuntime rt;
            bool pending;
            lock (Sync)
            {
                if (suspended && current == null) return;
                appActive = false;
                suspended = true;
                rt = current;
                current = null;
                if (rt == null)
                {
                    SocketBrokerService.RecordHandoff("NoSession");
                    state = InboxLiveConnectionState.Suspended;
                    return;
                }
                // A foreground request may have consumed EXISTS just before
                // its wait was cancelled. Carry it across the lifecycle boundary.
                Interlocked.Increment(ref handoffsInProgress);
                pending = rt.PendingActivity || rt.DebounceWorkerRunning || rt.SyncNeedsRetry;
                rt.Suspending = true;
                if (rt.SuspendGate == null)
                    rt.SuspendGate = new TaskCompletionSource<bool>();
                try { rt.ActivityCancellation.Cancel(); }
                catch (Exception) { }
                state = InboxLiveConnectionState.Suspended;
            }

            var suspendCts = new CancellationTokenSource();
            if (Options.SuspensionTimeout > TimeSpan.Zero)
                suspendCts.CancelAfter(budget ?? (early ? TimeSpan.FromSeconds(6) : Options.SuspensionTimeout));

            GmailIdleSession session;
            lock (Sync)
            {
                session = rt.Session;
                if (session == null && rt.InitialSession != null)
                {
                    session = rt.InitialSession;
                    rt.InitialSession = null;
                }
            }
            StreamSocket leftoverSocket = null;
            lock (Sync)
            {
                leftoverSocket = rt.InitialSocket;
                rt.InitialSocket = null;
            }
            if (leftoverSocket != null)
            {
                try { leftoverSocket.Dispose(); }
                catch (Exception) { }
            }

            try
            {
                SocketBrokerService.RecordHandoff("Preparing");
                GmailIdleBrokerTransfer transfer = null;
                if (session != null)
                {
                    try
                    {
                        // Reserve time for a replacement connection if Windows
                        // stalls while cancelling a pending TLS read.
                        using (var stop = CancellationTokenSource.CreateLinkedTokenSource(suspendCts.Token))
                        {
                            stop.CancelAfter(TimeSpan.FromMilliseconds(750));
                            transfer = await session.PrepareForBrokerTransferAsync(stop.Token)
                                .ConfigureAwait(false);
                        }
                    }
                    catch (OperationCanceledException) when (suspendCts.IsCancellationRequested) { throw; }
                    catch (OperationCanceledException)
                    {
                        // Never transfer a socket with an unconfirmed reader stop.
                        session.Dispose();
                        SocketBrokerService.RecordHandoff("ReaderTimeout");
                    }
                    catch (Exception ex)
                    {
                        SocketBrokerService.RecordHandoff("PrepareFailed", ex);
                        PlatformDiagnostics.Failure("InboxLiveService suspension transfer prepare", ex);
                        lock (Sync) { lastError = ex.Message; }
                    }
                }

                pending |= transfer != null && transfer.PendingActivity;
                if (transfer != null) transfer.PendingActivity = pending;
                bool sent = await TrySuspendTransferAsync(transfer, rt.AccountKey, suspendCts.Token)
                    .ConfigureAwait(false);
                // Replace a missing or closed connection once, sharing the
                // original deadline. A registration failure is not retryable here.
                if (!sent && !SocketBrokerService.IsBrokerReady)
                {
                    if (SocketBrokerService.LastHandoffStatus == "Preparing")
                        SocketBrokerService.RecordHandoff("Unavailable." + SocketBrokerService.LastStatus);
                }
                else if (!sent && !suspendCts.IsCancellationRequested && IsCurrentActiveAccount(rt.AccountKey) &&
                    MailUpdateSettings.Current.LiveConnectionEnabled && !IsAppActive && SocketBrokerService.CanConnectNow())
                {
                    SocketBrokerService.RecordHandoff("Reconnecting");
                    try
                    {
                        transfer = await OpenSuspensionSocketAsync(rt.Account, suspendCts.Token).ConfigureAwait(false);
                        if (transfer != null)
                        {
                            pending |= transfer.PendingActivity;
                            transfer.PendingActivity = pending;
                        }
                        if (transfer?.Socket == null)
                            SocketBrokerService.RecordHandoff("ReconnectUnavailable");
                        else
                            await TrySuspendTransferAsync(transfer, rt.AccountKey, suspendCts.Token).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (!suspendCts.IsCancellationRequested)
                    {
                        SocketBrokerService.RecordHandoff("ReconnectFailed", ex);
                        PlatformDiagnostics.Failure("InboxLiveService suspension reconnect", ex);
                    }
                }
                if (pending)
                    await RunPendingTrafficSyncAsync(rt.AccountKey, suspendCts.Token).ConfigureAwait(false);
                if (suspendCts.IsCancellationRequested && SocketBrokerService.LastHandoffStatus != "OK")
                    SocketBrokerService.RecordHandoff("Timeout." + SocketBrokerService.LastHandoffStatus);
            }
            catch (OperationCanceledException) { SocketBrokerService.RecordHandoff("Timeout." + SocketBrokerService.LastHandoffStatus); }
            catch (Exception ex)
            {
                SocketBrokerService.RecordHandoff("Failed", ex);
                PlatformDiagnostics.Failure("InboxLiveService suspension", ex);
                lock (Sync) { lastError = ex.Message; }
            }
            finally
            {
                Interlocked.Decrement(ref handoffsInProgress);
                try { suspendCts.Dispose(); }
                catch (Exception) { }

                lock (Sync)
                {
                    try { rt.ActivityCancellation.Cancel(); }
                    catch (Exception) { }
                    try { rt.Cancellation.Cancel(); }
                    catch (Exception) { }
                    if (rt.SuspendGate != null)
                    {
                        try { rt.SuspendGate.TrySetResult(true); }
                        catch (Exception) { }
                    }
                }

                await CloseSessionAfterLoopAsync(session, rt.LoopTask).ConfigureAwait(false);
            }
        }

        private static async Task<bool> TrySuspendTransferAsync(GmailIdleBrokerTransfer transfer,
            string accountKey, CancellationToken cancellation)
        {
            if (transfer?.Socket == null) return false;
            bool sent = false;
            try
            {
                cancellation.ThrowIfCancellationRequested();
                if (IsAppActive) return false;
                SocketBrokerService.RecordHandoff("Transferring");
                sent = await SocketBrokerService.TransferOwnershipAsync(transfer.Socket, accountKey,
                    transfer.KeepAlive ?? Options.BrokerKeepAlive, cancellation, transfer.IdleTag,
                    transfer.Sequence, ioCancelled: transfer.IoCancelled,
                    checkPending: transfer.PendingActivity).ConfigureAwait(false);
                if (!sent) cancellation.ThrowIfCancellationRequested();
                if (!sent && SocketBrokerService.LastHandoffStatus == "Transferring")
                    SocketBrokerService.RecordHandoff("TransferFailed");
                return sent;
            }
            finally
            {
                if (!sent)
                {
                    try { transfer.Socket.Dispose(); }
                    catch (Exception) { }
                }
            }
        }

        // A single replacement attempt shares the original suspension deadline.
        private static async Task<GmailIdleBrokerTransfer> OpenSuspensionSocketAsync(
            MailAccount account, CancellationToken cancellation)
        {
            using (var replacement = new GmailIdleSession(account, cancellation, Options,
                SocketBrokerService.TryEnableTransferOwnership))
            {
                if (!await replacement.ConnectAsync(cancellation,
                    stage => SocketBrokerService.RecordHandoff("Reconnecting." + stage)).ConfigureAwait(false) ||
                    !replacement.IsBrokerPrepared) return null;
                SocketBrokerService.RecordHandoff("Reconnecting.Idle");
                await replacement.EnterIdleForBrokerAsync(cancellation).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                var result = new GmailIdleBrokerTransfer
                {
                    IdleTag = replacement.IdleTag,
                    Sequence = replacement.IdleSequence,
                    PendingActivity = replacement.ConsumePendingActivity() || replacement.NeedsCatchUp(account.Key)
                };
                result.Socket = replacement.DetachSocket();
                return result;
            }
        }

        private static async Task RunPendingTrafficSyncAsync(string accountKey, CancellationToken overall)
        {
            var cts = CancellationTokenSource.CreateLinkedTokenSource(overall);
            if (Options.PendingTrafficSyncTimeout > TimeSpan.Zero)
                cts.CancelAfter(Options.PendingTrafficSyncTimeout);
            try
            {
                await MailSyncService.RequestAsync(MailSyncTrigger.Background,
                    MailSyncScope.ActiveOnly, accountKey, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) when (!IsCurrentActiveAccount(accountKey)) { }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("InboxLiveService pending traffic sync", ex);
                lock (Sync) { lastSyncError = ex.Message; }
            }
            finally
            {
                try { cts.Dispose(); }
                catch (Exception) { }
            }
        }

        // A foreground socket-activity wake already reclaimed and processed the
        // brokered session in SocketBrokerService. Hand that live protocol
        // session to the exactly-one foreground runtime without reconnecting.
        internal static async Task<bool> TryHandBackSessionAsync(GmailIdleSession session,
            string accountKey, CancellationToken cancellation)
        {
            if (session == null) return false;
            var key = AccountStore.NormalizeKey(accountKey);
            if (key == null) return false;

            // Every path uses ReconcileGate -> broker OwnershipGate order.
            // Resume/reclaim therefore cannot install or dispose a runtime while
            // this handback is replacing it.
            await ReconcileGate.WaitAsync(cancellation).ConfigureAwait(false);
            bool ownershipEntered = false;
            try
            {
                await SocketBrokerService.WaitForOwnershipAsync(cancellation).ConfigureAwait(false);
                ownershipEntered = true;
                if (!SocketBrokerService.CanHandBack(session.BrokerSocketId)) return false;

                LiveRuntime oldRuntime = null;
                GmailIdleSession oldSession = null;
                GmailIdleSession oldInitialSession = null;
                StreamSocket oldInitialSocket = null;
                LiveRuntime replacement = null;
                var account = AuthService.Current;
                if (account == null || account.Key != key) return false;

                bool enabled = false;
                try { enabled = MailUpdateSettings.Current.LiveConnectionEnabled; }
                catch (Exception) { }
                if (!enabled) return false;

                lock (Sync)
                {
                    if (!initialized || !appActive || suspended ||
                        current == null || current.Stopped || current.Suspending ||
                        !string.Equals(current.AccountKey, key, StringComparison.Ordinal))
                    {
                        return false;
                    }

                    oldRuntime = current;
                    oldRuntime.Stopped = true;
                    try { oldRuntime.ActivityCancellation.Cancel(); }
                    catch (Exception) { }
                    try { oldRuntime.Cancellation.Cancel(); }
                    catch (Exception) { }
                    oldSession = oldRuntime.Session;
                    oldRuntime.Session = null;
                    oldInitialSession = oldRuntime.InitialSession;
                    oldRuntime.InitialSession = null;
                    oldInitialSocket = oldRuntime.InitialSocket;
                    oldRuntime.InitialSocket = null;
                    if (oldRuntime.SuspendGate != null)
                    {
                        try { oldRuntime.SuspendGate.TrySetResult(true); }
                        catch (Exception) { }
                    }

                    replacement = new LiveRuntime(account, ++generationCounter)
                    {
                        InitialSession = session
                    };
                    generation = replacement.Generation;
                    currentAccountKey = replacement.AccountKey;
                    current = replacement;
                    state = InboxLiveConnectionState.Idle;
                    startCount++;
                    handBackCount++;
                    session.RebindLifetime(replacement.Cancellation.Token);
                    replacement.LoopTask = Task.Run(() => RunRuntimeAsync(replacement));
                }

                if (oldSession != null && !ReferenceEquals(oldSession, session))
                    _ = CloseSessionAfterLoopAsync(oldSession, oldRuntime.LoopTask);
                if (oldInitialSession != null && !ReferenceEquals(oldInitialSession, session) &&
                    !ReferenceEquals(oldInitialSession, oldSession))
                {
                    try { oldInitialSession.Dispose(); }
                    catch (Exception) { }
                }
                if (oldInitialSocket != null)
                {
                    try { oldInitialSocket.Dispose(); }
                    catch (Exception) { }
                }
                return true;
            }
            finally
            {
                if (ownershipEntered) SocketBrokerService.ReleaseOwnership();
                ReconcileGate.Release();
            }
        }

        private static void OnAuthChanged(object sender, AuthChangedEventArgs args)
        {
            bool isInitialized;
            bool active;
            bool hadPrevious;
            lock (Sync)
            {
                isInitialized = initialized;
                active = initialized && appActive && !suspended;
                hadPrevious = !string.IsNullOrWhiteSpace(args == null ? null : args.PreviousAddress);
            }
            if (!isInitialized) return;

            if (hadPrevious)
            {
                // Sign-out and account switches invalidate the old session and
                // any brokered socket even while the app is suspended; only the
                // socket broker task is unregistered, never the TimeTrigger.
                StopCurrentRuntime(args.CurrentAddress == null
                    ? "Signed out"
                    : "Account changed");
                SocketBrokerService.InvalidateForLifecycle(
                    args.CurrentAddress == null ? "Signed out" : "Account changed", true);
                lock (Sync)
                {
                    bool switched = args.CurrentAddress != null &&
                        !AccountStore.IsSameAccount(args.PreviousAddress, args.CurrentAddress);
                    if (switched) accountSwitchCount++;
                    // The old runtime/broker state is fully invalidated now;
                    // the next reconcile starts cleanly for the new account.
                    currentAccountKey = null;
                }
            }

            if (!AuthService.IsAuthenticated || !active) return;
            bool enabled = false;
            try { enabled = MailUpdateSettings.Current.LiveConnectionEnabled; }
            catch (Exception) { }
            if (!enabled) return;
            _ = ReconcileAsync();
        }

        private static void OnSettingsChanged(object sender, EventArgs args)
        {
            bool enabled = false;
            try { enabled = MailUpdateSettings.Current.LiveConnectionEnabled; }
            catch (Exception) { }
            if (!enabled)
            {
                StopCurrentRuntime("Live connection disabled");
                SocketBrokerService.InvalidateForLifecycle("Live connection disabled", true);
                return;
            }

            bool shouldReconcile;
            lock (Sync) { shouldReconcile = initialized && appActive && !suspended; }
            if (!shouldReconcile) return;
            if (AuthService.IsAuthenticated) _ = ReconcileAsync();
        }

        internal static void ResetForTests()
        {
            LiveRuntime runtime;
            GmailIdleSession session = null;
            lock (Sync)
            {
                if (initialized)
                {
                    if (authHandler != null) AuthService.AuthChanged -= authHandler;
                    if (settingsHandler != null)
                        MailUpdateSettings.Current.SettingsChanged -= settingsHandler;
                }
                initialized = false;
                authHandler = null;
                settingsHandler = null;
                appActive = false;
                suspended = true;

                runtime = current;
                current = null;
                if (runtime != null)
                {
                    runtime.Stopped = true;
                    try { runtime.ActivityCancellation.Cancel(); }
                    catch (Exception) { }
                    try { runtime.Cancellation.Cancel(); }
                    catch (Exception) { }
                    session = runtime.Session;
                    runtime.Session = null;
                    var initial = runtime.InitialSession;
                    runtime.InitialSession = null;
                    if (initial != null && !ReferenceEquals(initial, session))
                    {
                        try { initial.Dispose(); }
                        catch (Exception) { }
                    }
                    var socket = runtime.InitialSocket;
                    runtime.InitialSocket = null;
                    if (socket != null)
                    {
                        try { socket.Dispose(); }
                        catch (Exception) { }
                    }
                    if (runtime.SuspendGate != null)
                    {
                        try { runtime.SuspendGate.TrySetResult(true); }
                        catch (Exception) { }
                    }
                }
                if (session != null)
                {
                    try { session.Dispose(); }
                    catch (Exception) { }
                }

                ReconcileGate = new SemaphoreSlim(1, 1);
                Options = new IdleLiveOptions();
                state = InboxLiveConnectionState.Stopped;
                currentAccountKey = null;
                generation = 0;
                generationCounter = 0;
                startCount = 0;
                stopCount = 0;
                accountSwitchCount = 0;
                reconnectAttempts = 0;
                activityEvents = 0;
                syncRequests = 0;
                fallbackSyncRequests = 0;
                handBackCount = 0;
                noIdleSessions = 0;
                lastError = null;
                lastSyncError = null;
                lastReconnectDelay = TimeSpan.Zero;
            }
        }
    }
}
