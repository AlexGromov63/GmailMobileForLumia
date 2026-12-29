using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GmailMobile.Localization;
using GmailMobile.Models;
using Windows.UI.Core;

namespace GmailMobile.Services
{
    /// <summary>Which source asked for the synchronization.</summary>
    public enum MailSyncTrigger
    {
        Foreground = 0,
        Background = 1
    }

    /// <summary>Which saved accounts one synchronization pass may touch.</summary>
    public enum MailSyncScope
    {
        ActiveOnly = 0,
        AllAccounts = 1
    }

    /// <summary>
    /// Password-free outcome of one INBOX synchronization for Goal D. NewMessages
    /// is always empty for a baseline/reset run and on failure.
    /// </summary>
    public sealed class MailSyncResult
    {
        internal static readonly IReadOnlyList<Email> NoMessages = new System.Collections.ObjectModel.ReadOnlyCollection<Email>(new Email[0]);

        internal MailSyncResult(MailSyncTrigger trigger, string accountKey, string address)
            : this(AccountStore.Find(address), trigger, accountKey, address) { }

        internal MailSyncResult(MailAccount account, MailSyncTrigger trigger, string accountKey, string address)
        {
            Account = account;
            Trigger = trigger;
            AccountKey = accountKey;
            Address = address;
            NewMessages = NoMessages;
            CompletedUtc = DateTime.UtcNow;
        }

        public MailSyncTrigger Trigger { get; }
        public string AccountKey { get; }
        public string Address { get; }
        // Internal exact snapshot used only to revalidate publication. It is
        // never serialized or exposed through the public result surface.
        internal MailAccount Account { get; }

        /// <summary>INBOX UIDVALIDITY reported by STATUS.</summary>
        public string UidValidity { get; internal set; }

        /// <summary>STATUS UIDNEXT (next UID Gmail will assign).</summary>
        public long UidNext { get; internal set; }

        /// <summary>STATUS UNSEEN count for INBOX.</summary>
        public int UnreadCount { get; internal set; }

        /// <summary>
        /// New messages after the stored high-water mark, newest 25 at most, in
        /// Gmail's ascending UID order with folder:UIDVALIDITY:UID identities.
        /// </summary>
        public IReadOnlyList<Email> NewMessages { get; internal set; }

        /// <summary>Total new UIDs seen; can exceed NewMessages.Count.</summary>
        public int NewMessageCount { get; internal set; }

        /// <summary>Fresh arrivals, excluding retries of previously discovered notifications.</summary>
        public bool HasNewArrivals { get; internal set; }

        /// <summary>True when this run established a baseline and reported no history.</summary>
        public bool IsBaseline { get; internal set; }

        internal string Stage { get; set; } = "IMAP";
        public bool IsSuccess { get; internal set; }

        /// <summary>Gmail rejected the credentials; the account was removed.</summary>
        public bool IsRejected { get; internal set; }

        /// <summary>Offline/timeout/server failure; state was not advanced and a later run retries.</summary>
        public bool IsRecoverable { get; internal set; }

        public string Error { get; internal set; }
        public DateTime CompletedUtc { get; internal set; }
        public bool HasNewMessages => NewMessages.Count > 0;
    }

    /// <summary>One synchronization pass requested through the shared gate.</summary>
    public sealed class MailSyncRun
    {
        internal MailSyncRun(MailSyncTrigger trigger, MailSyncScope scope, string accountKey,
            IReadOnlyList<MailSyncResult> results, bool cancelled, bool hasForegroundRequest)
        {
            Trigger = trigger;
            Scope = scope;
            AccountKey = accountKey;
            Results = results;
            IsCancelled = cancelled;
            HasForegroundRequest = hasForegroundRequest;
        }

        public MailSyncTrigger Trigger { get; }
        public MailSyncScope Scope { get; }

        /// <summary>
        /// True when at least one coalesced caller requested foreground delivery.
        /// Trigger intentionally remains Background when provenance was merged.
        /// </summary>
        public bool HasForegroundRequest { get; }

        /// <summary>The captured active-account key for ActiveOnly, otherwise null.</summary>
        public string AccountKey { get; }
        public IReadOnlyList<MailSyncResult> Results { get; }
        public bool IsCancelled { get; }

        public bool HasNewMessages
        {
            get
            {
                for (int i = 0; i < Results.Count; i++)
                    if (Results[i].HasNewMessages) return true;
                return false;
            }
        }

        public MailSyncResult ResultFor(string accountKey)
        {
            var key = AccountStore.NormalizeKey(accountKey);
            if (key == null) return null;
            for (int i = 0; i < Results.Count; i++)
                if (string.Equals(Results[i].AccountKey, key, StringComparison.Ordinal))
                    return Results[i];
            return null;
        }
    }

    public sealed class MailSyncCompletedEventArgs : EventArgs
    {
        internal MailSyncCompletedEventArgs(MailSyncRun run)
        {
            Run = run;
        }

        public MailSyncRun Run { get; }
    }

    /// <summary>
    /// Coalesces worker-thread sync completions onto a dispatcher captured by
    /// App on its UI thread. Account changes invalidate posted work logically;
    /// CoreDispatcher has no cancellation API, so an obsolete callback drains
    /// without touching the page. The final active-account check also protects
    /// against a switch that raced event delivery.
    /// </summary>
    internal sealed class InboxChangeDispatcher
    {
        private readonly object Sync = new object();
        private readonly Action<string> deliver;
        private readonly Action<string, Exception> reportFailure;
        private CoreDispatcher dispatcher;
        private bool scheduled;
        private bool paused;
        private long nextScheduleId;
        private long accountGeneration;
        private long pendingAccountGeneration;
        private string pendingAccountKey;

        internal InboxChangeDispatcher(Action<string> deliver,
            Action<string, Exception> reportFailure)
        {
            this.deliver = deliver ?? throw new ArgumentNullException(nameof(deliver));
            this.reportFailure = reportFailure;
        }

        internal void CaptureDispatcher(CoreDispatcher value)
        {
            if (value == null) return;
            lock (Sync) { dispatcher = value; }
        }

        internal void InvalidateAccount()
        {
            lock (Sync)
            {
                accountGeneration++;
                pendingAccountKey = null;
            }
        }

        // A background pass may finish either side of window restoration.
        // Merged foreground passes already use InboxChanged.
        internal void OnBackgroundSyncCompleted(object sender, MailSyncCompletedEventArgs args)
        {
            var run = args?.Run;
            if (run == null || run.HasForegroundRequest) return;
            var key = AuthService.Current?.Key;
            var result = key == null ? null : run.ResultFor(key);
            if (result != null && result.IsSuccess && result.HasNewArrivals)
                Notify(key);
        }

        internal void Pause()
        {
            lock (Sync)
            {
                paused = true;
                // Keep the pending account, but retire any posted UI callback.
                scheduled = false;
            }
        }

        // The first foreground callback consumes the pause. A background task
        // can advance the stored UID without leaving this window a queued event,
        // so the visible mailbox always gets one chance to reconcile.
        internal void Resume(Action<bool> refreshMailbox)
        {
            string key;
            lock (Sync)
            {
                if (!paused) return;
                paused = false;
                key = pendingAccountGeneration == accountGeneration ? pendingAccountKey : null;
                pendingAccountKey = null;
            }

            // Already on the UI thread. Do not depend on the dispatcher from
            // before suspension still accepting callbacks.
            refreshMailbox(key != null && IsCurrentAccount(key));
        }

        internal void Notify(string accountKey)
        {
            string key = AccountStore.NormalizeKey(accountKey);
            if (key == null || !IsCurrentAccount(key)) return;

            CoreDispatcher target;
            long scheduleId;
            lock (Sync)
            {
                if (paused)
                {
                    pendingAccountGeneration = accountGeneration;
                    pendingAccountKey = key;
                    return;
                }
                target = dispatcher;
                if (target == null) return;
                if (scheduled)
                {
                    // One posted callback represents every completion up to its
                    // drain. After an account switch it may be reused only for
                    // the new generation, never for the invalidated account.
                    if (pendingAccountGeneration == accountGeneration &&
                        string.Equals(pendingAccountKey, key, StringComparison.Ordinal))
                        return;
                    pendingAccountGeneration = accountGeneration;
                    pendingAccountKey = key;
                    return;
                }

                scheduled = true;
                scheduleId = ++nextScheduleId;
                pendingAccountGeneration = accountGeneration;
                pendingAccountKey = key;
            }

            try
            {
                if (target.HasThreadAccess)
                {
                    Deliver(scheduleId);
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                AbortSchedule(scheduleId);
                return;
            }
            catch (ObjectDisposedException)
            {
                // Dispatcher/application shutdown is an expected event lifetime.
                AbortSchedule(scheduleId);
                return;
            }
            catch (Exception ex)
            {
                if (AbortSchedule(scheduleId)) ReportFailure("inbox dispatcher access", ex);
                return;
            }
            ScheduleAsync(target, scheduleId);
        }

        private async void ScheduleAsync(CoreDispatcher target, long scheduleId)
        {
            try
            {
                await target.RunAsync(CoreDispatcherPriority.Normal,
                    () => Deliver(scheduleId));
            }
            catch (OperationCanceledException)
            {
                AbortSchedule(scheduleId);
            }
            catch (ObjectDisposedException)
            {
                // A dispatcher can be disposed while the application is closing.
                AbortSchedule(scheduleId);
            }
            catch (Exception ex)
            {
                if (AbortSchedule(scheduleId)) ReportFailure("inbox UI dispatch", ex);
            }
        }

        private bool AbortSchedule(long scheduleId)
        {
            lock (Sync)
            {
                if (!scheduled || scheduleId != nextScheduleId) return false;
                scheduled = false;
                pendingAccountKey = null;
                return true;
            }
        }

        private void Deliver(long scheduleId)
        {
            string key;
            lock (Sync)
            {
                if (!scheduled || scheduleId != nextScheduleId) return;
                key = pendingAccountKey;
                long eventGeneration = pendingAccountGeneration;
                scheduled = false;
                pendingAccountKey = null;
                if (key == null || eventGeneration != accountGeneration) return;
            }

            // Do not repopulate an old account even if its callback was already
            // queued before AuthChanged invalidated the generation.
            if (!IsCurrentAccount(key)) return;
            try { deliver(key); }
            catch (OperationCanceledException) { /* account/page teardown */ }
            catch (ObjectDisposedException)
            {
                // The page or account teardown raced this callback; disposal is
                // an expected event lifetime, not a reconciliation failure.
            }
            catch (Exception ex) { ReportFailure("visible inbox reconciliation", ex); }
        }

        private static bool IsCurrentAccount(string key)
        {
            var current = AuthService.Current;
            return current != null && string.Equals(current.Key, key, StringComparison.Ordinal);
        }

        private void ReportFailure(string area, Exception error)
        {
            try { reportFailure?.Invoke(area, error); }
            catch (Exception) { /* diagnostics cannot fail event delivery */ }
        }
    }

    /// <summary>
    /// Incremental INBOX synchronization shared by foreground, TimeTrigger and
    /// broker delivery. One static gate serializes all passes and queues at most
    /// one coalesced follow-up. A caller's token cancels only that caller's wait:
    /// the shared operation always has an independent lifetime, so a suspended
    /// foreground waiter cannot starve a later broker request.
    /// </summary>
    public static class MailSyncService
    {
        public const int MaxNewMessages = 25;

        private sealed class SyncRequest
        {
            internal MailSyncTrigger Trigger;
            internal MailSyncScope Scope;
            internal string ScheduleSource;
            internal bool IncludesLive;
            internal string AccountKey;
            private List<CancellationToken> foregroundTokens;
            private List<CancellationToken> backgroundTokens;

            internal SyncRequest(MailSyncTrigger trigger, MailSyncScope scope, string accountKey,
                CancellationToken callerCancellation)
            {
                Trigger = trigger;
                Scope = scope;
                IncludesLive = scope == MailSyncScope.ActiveOnly;
                AccountKey = accountKey;
                if (trigger == MailSyncTrigger.Foreground)
                {
                    foregroundTokens = new List<CancellationToken>(1);
                    foregroundTokens.Add(callerCancellation);
                }
                else
                {
                    backgroundTokens = new List<CancellationToken>(1);
                    backgroundTokens.Add(callerCancellation);
                }
            }

            // Timer and socket activations can share the same queued check.
            // Expiring one deferral must not cancel another live caller's work.
            internal CancellationTokenRegistration[] ObserveBackgroundCancellation(
                CancellationTokenSource work, bool hasForegroundRequest)
            {
                if (hasForegroundRequest || backgroundTokens == null ||
                    backgroundTokens.Exists(token => !token.CanBeCanceled))
                    return new CancellationTokenRegistration[0];

                int remaining = backgroundTokens.Count;
                var registrations = new CancellationTokenRegistration[remaining];
                for (int i = 0; i < registrations.Length; i++)
                {
                    registrations[i] = backgroundTokens[i].Register(() =>
                    {
                        if (Interlocked.Decrement(ref remaining) == 0) work.Cancel();
                    });
                }
                return registrations;
            }

            // A foreground trigger whose only caller already cancelled its wait
            // must not promote a queued background follow-up into a foreground
            // UI reconciliation. Shared work still runs, but its provenance
            // reflects callers that were still waiting when the pass began.
            internal bool HasForegroundRequest
            {
                get
                {
                    if (foregroundTokens == null) return false;
                    for (int i = 0; i < foregroundTokens.Count; i++)
                        if (!foregroundTokens[i].IsCancellationRequested) return true;
                    return false;
                }
            }

            internal void Merge(SyncRequest later)
            {
                if (later == null) return;
                IncludesLive |= later.IncludesLive;
                ScheduleSource = ScheduleSource ?? later.ScheduleSource;
                if (later.foregroundTokens != null)
                {
                    if (foregroundTokens == null)
                        foregroundTokens = new List<CancellationToken>(later.foregroundTokens.Count);
                    foregroundTokens.AddRange(later.foregroundTokens);
                }
                if (later.backgroundTokens != null)
                {
                    if (backgroundTokens == null)
                        backgroundTokens = new List<CancellationToken>(later.backgroundTokens.Count);
                    backgroundTokens.AddRange(later.backgroundTokens);
                }
                if (Trigger == MailSyncTrigger.Background || later.Trigger == MailSyncTrigger.Background)
                    Trigger = MailSyncTrigger.Background;

                if (Scope == MailSyncScope.AllAccounts || later.Scope == MailSyncScope.AllAccounts)
                {
                    Scope = MailSyncScope.AllAccounts;
                    AccountKey = null;
                    return;
                }

                // An account switch must not promote two live/broker requests
                // into an all-account reload. The obsolete account's runtime is
                // already cancelled; the one follow-up belongs to the active
                // account and both waiters observe that shared result. A late
                // request from the old account must never replace the binding
                // of the newly active account (or any newer pending binding).
                if (!string.Equals(AccountKey, later.AccountKey, StringComparison.Ordinal))
                {
                    var current = AuthService.Current;
                    string currentKey = current == null ? null : current.Key;
                    if (currentKey != null &&
                        string.Equals(later.AccountKey, currentKey, StringComparison.Ordinal))
                        AccountKey = later.AccountKey;
                    else if (currentKey != null &&
                        string.Equals(AccountKey, currentKey, StringComparison.Ordinal))
                    {
                        // Keep the active account's binding.
                    }
                    // Otherwise keep the existing pending binding: a late
                    // request for an inactive account must not replace it.
                }
            }
        }

        private static readonly object GateSync = new object();
        private static Task<MailSyncRun> _activeRun;
        private static bool _hasPending;
        private static SyncRequest _pendingRequest;
        private static TaskCompletionSource<MailSyncRun> _pendingCompletion;

        // Deliver each account before waiting on a potentially slow next
        // account. The full pass still drives the tile and mailbox events.
        internal static event Action<MailSyncResult> AccountSynced;

        /// <summary>Raised once per actual pass, outside the gate, for Goal D.</summary>
        public static event EventHandler<MailSyncCompletedEventArgs> SyncCompleted;

        /// <summary>
        /// Raised after a successful pass requested by at least one foreground
        /// caller so the visible mailbox can reconcile dirty categories. A
        /// background-only pass never raises it; merged background provenance
        /// no longer suppresses a real foreground request.
        /// </summary>
        public static event EventHandler<MailSyncCompletedEventArgs> InboxChanged;

        /// <summary>
        /// Manual checks retain the original all-account behavior. Live callers
        /// use the explicit ActiveOnly overload below.
        /// </summary>
        public static Task<MailSyncRun> RequestAsync(MailSyncTrigger trigger, CancellationToken cancellation)
        {
            return RequestAsync(trigger, MailSyncScope.AllAccounts, null, cancellation);
        }

        internal static Task<MailSyncRun> RequestAsync(MailSyncTrigger trigger, MailSyncScope scope,
            string accountKey, CancellationToken cancellation, string scheduleSource = null)
        {
            string capturedKey = null;
            if (scope == MailSyncScope.ActiveOnly)
            {
                capturedKey = AccountStore.NormalizeKey(accountKey);
                if (capturedKey == null)
                {
                    var current = AuthService.Current;
                    capturedKey = current == null ? null : current.Key;
                }
            }

            var request = new SyncRequest(trigger, scope, capturedKey, cancellation) { ScheduleSource = scheduleSource };
            Task<MailSyncRun> shared;
            lock (GateSync)
            {
                if (_activeRun == null)
                {
                    var completion = new TaskCompletionSource<MailSyncRun>();
                    _activeRun = completion.Task;
                    // Assigned before the driver starts, so a synchronously
                    // completed run still clears the gate correctly.
                    _ = DriveAsync(completion, request);
                    shared = completion.Task;
                }
                else
                {
                    if (!_hasPending)
                    {
                        _hasPending = true;
                        _pendingRequest = request;
                        _pendingCompletion = new TaskCompletionSource<MailSyncRun>();
                    }
                    else
                    {
                        _pendingRequest.Merge(request);
                    }
                    shared = _pendingCompletion.Task;
                }
            }
            return WaitForCallerAsync(shared, cancellation);
        }

        private static Task<MailSyncRun> WaitForCallerAsync(Task<MailSyncRun> shared,
            CancellationToken cancellation)
        {
            if (!cancellation.CanBeCanceled || shared.IsCompleted) return shared;
            return WaitForCallerCancellationAsync(shared, cancellation);
        }

        private static async Task<MailSyncRun> WaitForCallerCancellationAsync(Task<MailSyncRun> shared,
            CancellationToken cancellation)
        {
            var cancelled = new TaskCompletionSource<bool>();
            using (cancellation.Register(() => cancelled.TrySetResult(true)))
            {
                var completed = await Task.WhenAny(shared, cancelled.Task).ConfigureAwait(false);
                if (completed == shared) return await shared.ConfigureAwait(false);
                throw new OperationCanceledException(cancellation);
            }
        }

        private static async Task DriveAsync(TaskCompletionSource<MailSyncRun> completion,
            SyncRequest initial)
        {
            MailSyncRun last = null;
            Exception initialError = null;
            try
            {
                last = await RunAsync(initial).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                initialError = ex;
            }

            while (true)
            {
                SyncRequest next;
                TaskCompletionSource<MailSyncRun> nextCompletion;
                lock (GateSync)
                {
                    if (!_hasPending)
                    {
                        _activeRun = null;
                        break;
                    }
                    _hasPending = false;
                    next = _pendingRequest;
                    _pendingRequest = null;
                    nextCompletion = _pendingCompletion;
                    _pendingCompletion = null;
                }

                try
                {
                    last = await RunAsync(next).ConfigureAwait(false);
                    nextCompletion.TrySetResult(last);
                }
                catch (Exception ex)
                {
                    nextCompletion.TrySetException(ex);
                }
            }

            // Preserve the original drained-pass contract: the initial waiter
            // observes the latest completed follow-up, while its token never
            // controls any of those shared operations.
            if (initialError != null) completion.TrySetException(initialError);
            else completion.TrySetResult(last);
        }

        private static async Task<MailSyncRun> RunAsync(SyncRequest request)
        {
            bool hasForegroundRequest = request.HasForegroundRequest;
            List<MailAccount> ordered;
            MailAccount capturedActive = null;
            long capturedGeneration = 0;
            if (request.Scope == MailSyncScope.ActiveOnly)
            {
                capturedActive = AuthService.Current;
                if (capturedActive != null &&
                    AccountStore.IsTombstoned(capturedActive.Address, capturedActive.Password))
                    capturedActive = null;
                if (capturedActive == null || request.AccountKey == null ||
                    !string.Equals(capturedActive.Key, request.AccountKey, StringComparison.Ordinal))
                {
                    var discarded = new MailSyncRun(request.Trigger, request.Scope, request.AccountKey,
                        new System.Collections.ObjectModel.ReadOnlyCollection<MailSyncResult>(new MailSyncResult[0]),
                        true, hasForegroundRequest);
                    RaiseSyncCompleted(discarded);
                    return discarded;
                }
                capturedGeneration = AuthService.Generation;
                ordered = new List<MailAccount>(1) { capturedActive };
            }
            else
            {
                try { ordered = OrderAccounts(AuthService.GetAllAccounts()); }
                catch (Exception) { ordered = new List<MailAccount>(); }
            }

            bool rotate = request.ScheduleSource != null && !request.IncludesLive && !hasForegroundRequest;
            if (rotate) ordered = DeliveryStatus.Schedule(ordered);
            string source = request.ScheduleSource ?? (request.IncludesLive ? "Live" : request.Trigger.ToString());
            var results = new List<MailSyncResult>(ordered.Count);
            bool cancelled = false;
            using (var work = new CancellationTokenSource())
            {
                var registrations = request.ObserveBackgroundCancellation(work, hasForegroundRequest);
                EventHandler<AuthChangedEventArgs> invalidate = null;
                if (request.Scope == MailSyncScope.ActiveOnly)
                {
                    invalidate = (sender, args) =>
                    {
                        if (AuthService.Generation != capturedGeneration ||
                            !IsCapturedAccountCurrent(capturedActive))
                        {
                            try { work.Cancel(); } catch (ObjectDisposedException) { }
                        }
                    };
                    AuthService.AuthChanged += invalidate;
                }
                try
                {
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        if (request.Scope == MailSyncScope.ActiveOnly &&
                            (AuthService.Generation != capturedGeneration ||
                             !IsCapturedAccountCurrent(capturedActive)))
                        {
                            cancelled = true;
                            break;
                        }

                        MailSyncResult result;
                        try
                        {
                            work.Token.ThrowIfCancellationRequested();
                            DeliveryStatus.Start(ordered[i].Key, source, rotate && i == 0 && ordered.Count > 1);
                            result = await SyncAccountAsync(ordered[i], request.Trigger, work.Token)
                                .ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            cancelled = true;
                            break;
                        }
                        // A captured account removed during its network pass is
                        // skipped without stopping the remaining saved accounts.
                        if (result == null) continue;

                        if (request.Scope == MailSyncScope.ActiveOnly && !result.IsRejected &&
                            !IsCapturedAccountCurrent(capturedActive))
                        {
                            results.Clear();
                            cancelled = true;
                            break;
                        }
                        DeliveryStatus.Finish(result, source);
                        results.Add(result);
                        try { AccountSynced?.Invoke(result); }
                        catch (Exception ex) { PlatformDiagnostics.Failure("Mail sync account listener", ex); }
                    }
                }
                finally
                {
                    if (invalidate != null) AuthService.AuthChanged -= invalidate;
                    foreach (var registration in registrations) registration.Dispose();
                }
            }

            var run = new MailSyncRun(request.Trigger, request.Scope, request.AccountKey,
                new System.Collections.ObjectModel.ReadOnlyCollection<MailSyncResult>(results.ToArray()),
                cancelled, hasForegroundRequest);
            RaiseSyncCompleted(run);
            RaiseInboxChanged(run);
            return run;
        }

        private static bool IsCapturedAccountCurrent(MailAccount captured)
        {
            if (captured == null) return false;
            var current = AuthService.Current;
            return current != null && string.Equals(current.Key, captured.Key, StringComparison.Ordinal);
        }

        private static bool IsAccountCurrent(MailAccount account)
        {
            if (account == null) return false;
            var current = AuthService.Current;
            return current != null && string.Equals(current.Key, account.Key, StringComparison.Ordinal);
        }

        // The active account goes first (its data is what the user is looking
        // at), then every other saved account in deterministic address order.
        private static List<MailAccount> OrderAccounts(IReadOnlyList<MailAccount> accounts)
        {
            var ordered = new List<MailAccount>(accounts == null ? 0 : accounts.Count + 1);
            var current = AuthService.Current;
            // GetAllAccounts filters exact-credential tombstones. Do not undo
            // that protection by appending a tombstoned Current as a fallback.
            if (current != null && AccountStore.IsTombstoned(current.Address, current.Password))
                current = null;
            bool found = false;
            if (accounts != null)
            {
                for (int i = 0; i < accounts.Count; i++)
                {
                    if (current != null && accounts[i].Key == current.Key)
                    {
                        ordered.Add(accounts[i]);
                        found = true;
                        break;
                    }
                }
            }
            if (current != null && !found) ordered.Add(current);
            if (accounts == null) return ordered;
            for (int i = 0; i < accounts.Count; i++)
            {
                if (current != null && accounts[i].Key == current.Key) continue;
                ordered.Add(accounts[i]);
            }
            return ordered;
        }

        private static async Task<MailSyncResult> SyncAccountAsync(MailAccount account,
            MailSyncTrigger trigger, CancellationToken cancellation)
        {
            if (!AuthService.IsAccountUsable(account)) return null;
            var result = new MailSyncResult(account, trigger, account.Key, account.Address);
            var read = SyncStateStore.Read(account.Key, out var state);
            if (read == SyncReadStatus.Unavailable || read == SyncReadStatus.Invalid)
            {
                result.IsRecoverable = true;
                result.Error = read == SyncReadStatus.Invalid ? AppStrings.Current.RepairExplanation :
                    AppStrings.Current.SyncReadFailed;
                result.Stage = read.ToString();
                return result;
            }
            var expectedUidValidity = state.IsBaselineInitialized ? state.UidValidity : null;
            long afterUid = state.IsBaselineInitialized ? state.HighWaterUid : 0;
            if (state.IsBaselineInitialized && state.NotificationRetryUid > 0 &&
                string.Equals(state.NotificationRetryUidValidity, state.UidValidity, StringComparison.Ordinal))
                afterUid = Math.Min(afterUid, state.NotificationRetryUid - 1);

            InboxSyncSnapshot snapshot;
            try
            {
                // The shared gate must not stay occupied for a full 60-second
                // command timeout after the foreground window disappears.
                using (var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    budget.CancelAfter(TimeSpan.FromSeconds(15));
                    using (var imap = new GmailImap(budget.Token))
                        snapshot = await imap.SyncInboxAsync(account, expectedUidValidity, afterUid,
                            MaxNewMessages).ConfigureAwait(false);
                }
            }
            catch (MailLoginException)
            {
                // One rejected account must not stop the remaining accounts.
                AuthService.Reject(account);
                result.IsRejected = true;
                result.Error = AppStrings.Current.SignInRejected;
                result.CompletedUtc = DateTime.UtcNow;
                return result;
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                // A per-account deadline must not cancel other saved accounts.
                result.IsRecoverable = true;
                result.Stage = "Timeout";
                result.Error = "The Gmail check timed out.";
                result.CompletedUtc = DateTime.UtcNow;
                return result;
            }
            catch (OperationCanceledException) { throw; }
            catch (ObjectDisposedException ex) when (!IsAccountCurrent(account))
            {
                // Teardown raced an account switch: contain the disposed
                // connection as cancellation instead of a sync failure.
                throw new OperationCanceledException("The active account changed.", ex);
            }
            catch (Exception ex)
            {
                // Offline, timeout, TLS or server errors are recoverable: the
                // stored high-water mark is untouched, so the next run retries.
                if (ex is ImapConnectionException) result.Stage = "IMAP connect 0x" + ex.HResult.ToString("X8");
                PlatformDiagnostics.Failure("MailSyncService sync", ex);
                result.IsRecoverable = true;
                result.Error = ex.Message;
                result.CompletedUtc = DateTime.UtcNow;
                return result;
            }

            if (!AuthService.IsAccountUsable(account)) return null;
            bool baseline = snapshot.IsBaseline || string.IsNullOrEmpty(expectedUidValidity) ||
                !string.Equals(expectedUidValidity, snapshot.UidValidity, StringComparison.Ordinal);
            if (baseline && snapshot.UidNext <= 0)
            {
                // Without UIDNEXT no safe high-water mark exists, so retrying the
                // baseline later is better than re-reporting the whole mailbox.
                result.IsRecoverable = true;
                result.Error = "Gmail did not report UIDNEXT.";
                result.UidValidity = snapshot.UidValidity;
                result.UnreadCount = snapshot.UnreadCount;
                return result;
            }

            result.UidValidity = snapshot.UidValidity;
            result.UidNext = snapshot.UidNext;
            result.UnreadCount = snapshot.UnreadCount;
            result.IsBaseline = baseline;
            result.NewMessageCount = baseline ? 0 : snapshot.NewMessageCount;
            result.HasNewArrivals = !baseline && snapshot.HighestFetchedUid > state.HighWaterUid;
            result.NewMessages = baseline
                ? MailSyncResult.NoMessages
                : new System.Collections.ObjectModel.ReadOnlyCollection<Email>(snapshot.NewMessages);

            long highWater;
            if (baseline)
            {
                highWater = snapshot.UidNext > 0 ? snapshot.UidNext - 1 : 0;
            }
            else
            {
                // On an incremental pass only fetched/processed UIDs may move
                // the high-water mark. Advancing to UIDNEXT-1 here would skip
                // arrivals observed between EXAMINE and STATUS.
                highWater = state.HighWaterUid;
                if (snapshot.HighestFetchedUid > highWater)
                    highWater = snapshot.HighestFetchedUid;
            }

            // Suspension can interrupt either a foreground or background
            // check between saving the mailbox and submitting its toast.
            // Persist both cursors together so the next check can replay it.
            long retryUid = baseline ? 0 : state.NotificationRetryUid;
            // A different Gmail connection can briefly return an empty SEARCH.
            // Confirm the absence once before dropping an undelivered batch.
            if (!MailUpdateSettings.Current.NotificationsEnabled ||
                (snapshot.NewMessageCount == 0 && state.LastNewMessageCount == 0))
                retryUid = 0;
            else if (result.HasNewArrivals && retryUid == 0)
                retryUid = snapshot.FirstMatchedUid; // SEARCH includes arrivals outside the preview page.

            var next = new SyncState
            {
                AccountKey = account.Key,
                UidValidity = snapshot.UidValidity,
                HighWaterUid = highWater,
                UnreadCount = snapshot.UnreadCount,
                LastSuccessfulSyncUtc = DateTime.UtcNow,
                IsBaselineInitialized = true,
                LastNewMessageCount = baseline ? 0 : snapshot.NewMessageCount,
                // A baseline never reports history, so notification dedupe
                // starts at the new high-water mark. A validity change resets it
                // with the rest of the record.
                NotifiedUidValidity = snapshot.UidValidity,
                LastNotifiedUid = baseline ? highWater : state.LastNotifiedUid,
                LastNotificationUtc = baseline ? default(DateTime) : state.LastNotificationUtc,
                NotificationRetryUid = retryUid,
                NotificationRetryUidValidity = retryUid > 0 ? snapshot.UidValidity : null
            };
            bool stateSaved;
            lock (AccountStore.SyncRoot)
            {
                // Removal uses this same gate and purges only after changing
                // auth state. Therefore a stale pass either saves before that
                // purge or fails this exact-credential check and saves nothing.
                if (!AuthService.IsAccountUsable(account)) return null;
                stateSaved = SyncStateStore.Save(next);
            }
            if (!stateSaved)
            {
                // A failed state write is recoverable: the previous stored
                // state remains the source of truth and the next run retries.
                result.IsSuccess = false;
                result.IsRecoverable = true;
                result.IsBaseline = false;
                result.NewMessages = MailSyncResult.NoMessages;
                result.NewMessageCount = 0;
                result.Stage = "Save";
                result.Error = "Could not save synchronization state.";
                result.CompletedUtc = DateTime.UtcNow;
                return result;
            }

            result.Stage = !baseline ? "OK" : string.IsNullOrEmpty(expectedUidValidity) ?
                "First sync" : expectedUidValidity != snapshot.UidValidity ? "UIDVALIDITY reset" : "UIDNEXT reset";
            result.IsSuccess = true;
            result.CompletedUtc = DateTime.UtcNow;
            PlatformDiagnostics.Step("mail sync completed: trigger=" + trigger +
                "; baseline=" + baseline + "; unread=" + snapshot.UnreadCount +
                "; new UIDs=" + (baseline ? 0 : snapshot.NewMessageCount) +
                "; fetched previews=" + (baseline ? 0 : snapshot.NewMessages.Length));
            return result;
        }

        private static void RaiseSyncCompleted(MailSyncRun run)
        {
            var handler = SyncCompleted;
            if (handler == null) return;
            var args = new MailSyncCompletedEventArgs(run);
            foreach (var subscriber in handler.GetInvocationList())
            {
                try { ((EventHandler<MailSyncCompletedEventArgs>)subscriber)(null, args); }
                catch (OperationCanceledException) { /* subscriber lifetime ended */ }
                catch (ObjectDisposedException) { /* page/window teardown */ }
                catch (Exception ex)
                {
                    PlatformDiagnostics.Failure("MailSyncService.SyncCompleted subscriber", ex);
                }
            }
        }

        // Background-only work never touches the visible page. A coalesced pass
        // keeps Background in Run.Trigger for result consumers, but must still
        // reconcile when any merged caller was a foreground IDLE/broker request.
        private static void RaiseInboxChanged(MailSyncRun run)
        {
            if (!run.HasForegroundRequest) return;
            bool anySuccess = false;
            for (int i = 0; i < run.Results.Count; i++)
            {
                if (run.Results[i].IsSuccess) { anySuccess = true; break; }
            }
            if (!anySuccess) return;

            var handler = InboxChanged;
            if (handler == null) return;
            var args = new MailSyncCompletedEventArgs(run);
            foreach (var subscriber in handler.GetInvocationList())
            {
                try { ((EventHandler<MailSyncCompletedEventArgs>)subscriber)(null, args); }
                catch (OperationCanceledException) { /* subscriber lifetime ended */ }
                catch (ObjectDisposedException) { /* page/window teardown */ }
                catch (Exception ex)
                {
                    PlatformDiagnostics.Failure("MailSyncService.InboxChanged subscriber", ex);
                }
            }
        }
    }
}
