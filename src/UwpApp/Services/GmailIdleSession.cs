using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Networking.Sockets;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    /// <summary>
    /// Timing knobs shared by the foreground live session and the optional
    /// socket broker. Production uses the defaults; ReleaseChecks may replace
    /// an instance to avoid waiting minutes while verifying lifecycle edges.
    /// </summary>
    internal sealed class IdleLiveOptions
    {
        internal TimeSpan ReIdleInterval { get; set; } = TimeSpan.FromMinutes(25);
        internal TimeSpan DebounceInterval { get; set; } = TimeSpan.FromMilliseconds(300);
        internal TimeSpan NoIdleFallbackInterval { get; set; } = TimeSpan.FromSeconds(30);
        internal TimeSpan RecoveryInterval { get; set; } = TimeSpan.FromSeconds(30);
        internal TimeSpan ForegroundSafetyInterval { get; set; } = TimeSpan.FromSeconds(60);
        internal int[] BackoffSeconds { get; set; } = { 5, 10, 30, 60, 120 };
        internal TimeSpan StableConnectionDuration { get; set; } = TimeSpan.FromSeconds(60);
        // A shorter renewal limits how long a silent mobile connection can
        // mask arrivals. Windows still decides when to run the task.
        internal TimeSpan BrokerKeepAlive { get; set; } = TimeSpan.FromMinutes(10);
        internal TimeSpan BrokerRenewTimeout { get; set; } = TimeSpan.FromSeconds(5);
        internal TimeSpan ActivationTimeout { get; set; } = TimeSpan.FromSeconds(20);
        internal TimeSpan SuspensionTimeout { get; set; } = TimeSpan.FromSeconds(2);
        internal TimeSpan BrokerDrainTimeout { get; set; } = TimeSpan.FromMilliseconds(200);
        internal TimeSpan PendingTrafficSyncTimeout { get; set; } = TimeSpan.FromSeconds(2);
        internal Func<TimeSpan, CancellationToken, Task> BackoffDelayAsync { get; set; } =
            (delay, token) => Task.Delay(delay, token);
        internal Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;
    }

    internal sealed class GmailIdleBrokerTransfer
    {
        internal StreamSocket Socket;
        internal bool PendingActivity;
        internal bool HasBufferedPartial;
        internal TimeSpan? KeepAlive;
        internal bool IoCancelled;
        internal string IdleTag;
        internal int Sequence;
    }

    /// <summary>
    /// One authenticated foreground IMAP IDLE session. It shares the existing
    /// TLS/login validation and speaks just enough IMAP to enter IDLE, read
    /// untagged mailbox changes and re-IDLE every 25 minutes. It never
    /// publishes notifications itself; activity is surfaced for the shared
    /// MailSyncService gate.
    /// </summary>
    internal sealed class GmailIdleSession : IDisposable
    {
        private readonly MailAccount account;
        private readonly CancellationToken lifetime;
        private readonly IdleLiveOptions options;
        private readonly Func<StreamSocket, bool> prepareSocketForBroker;
        private readonly object stateLock = new object();

        private MailConnection wire;
        private int sequence;
        private string validity;
        private int exists;
        private readonly HashSet<string> capabilities =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string idleTag;
        private bool inIdle;
        private bool brokerPrepared;
        private bool disposed;
        private volatile bool suspendRequested;
        private CancellationTokenSource idleWaitCts;
        private TaskCompletionSource<bool> idleStopped;
        private bool idleLoopStarted;
        private DateTime? idleStartedUtc;
        private DateTime? adoptedRenewUtc;
        private int activityCount;
        private int consumedActivityCount;

        internal GmailIdleSession(MailAccount account, CancellationToken cancellation,
            IdleLiveOptions options = null, Func<StreamSocket, bool> prepareSocketForBroker = null)
        {
            this.account = account;
            this.lifetime = cancellation;
            this.options = options ?? new IdleLiveOptions();
            this.prepareSocketForBroker = prepareSocketForBroker;
            wire = new MailConnection(cancellation);
        }

        private GmailIdleSession(MailAccount account, StreamSocket adoptedSocket, CancellationToken cancellation,
            IdleLiveOptions options, string adoptedIdleTag, int adoptedSequence, string adoptedSocketId)
        {
            if (string.IsNullOrEmpty(adoptedIdleTag) || adoptedSequence <= 0)
                throw new ArgumentException("The broker must preserve the outstanding IDLE tag and sequence.");
            this.account = account;
            this.lifetime = cancellation;
            this.options = options ?? new IdleLiveOptions();
            wire = new MailConnection(adoptedSocket, cancellation);
            idleTag = adoptedIdleTag;
            sequence = adoptedSequence;
            BrokerSocketId = adoptedSocketId;
            inIdle = true;
            brokerPrepared = true;
            SupportsIdle = true;
            ConnectedUtc = this.options.UtcNow();
        }

        internal void RebindLifetime(CancellationToken cancellation)
        {
            try { wire?.UpdateLifetime(cancellation); }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("GmailIdleSession lifetime rebind", ex);
            }
        }

        internal MailAccount Account => account;
        internal bool SupportsIdle { get; private set; }
        internal long SelectedUidNext { get; private set; }
        internal string SelectedUidValidity => validity;
        internal bool IsInIdle => inIdle;
        internal bool IsBrokerPrepared => brokerPrepared;
        internal bool HasCapability(string capability) => capabilities.Contains(capability);
        internal int ActivityCount => Volatile.Read(ref activityCount);
        internal string IdleTag => idleTag;
        internal int IdleSequence => sequence;
        internal string BrokerSocketId { get; private set; }
        internal DateTime ConnectedUtc { get; private set; }

        // Returns true when mirror activity was parsed since the last
        // foreground sync or broker handoff consumed it. Used so suspension can
        // hand pending mailbox traffic to MailSyncService before transfer and
        // a background activation does not duplicate an already-requested sync.
        internal bool ConsumePendingActivity()
        {
            int current = ActivityCount;
            int previous = Interlocked.Exchange(ref consumedActivityCount, current);
            return current > previous;
        }

        internal bool NeedsCatchUp(string key)
        {
            var saved = SyncStateStore.Load(key);
            return !saved.IsBaselineInitialized ||
                (saved.NotificationRetryUid > 0 && MailUpdateSettings.Current.NotificationsEnabled) ||
                (SelectedUidValidity != null && saved.UidValidity != SelectedUidValidity) ||
                (SelectedUidNext > 0 && saved.HighWaterUid < SelectedUidNext - 1);
        }

        internal event EventHandler MailboxActivity;

        internal static GmailIdleSession AttachToBrokerSocket(MailAccount account, StreamSocket socket,
            CancellationToken cancellation, IdleLiveOptions options, string adoptedIdleTag, int adoptedSequence,
            string adoptedSocketId = null, DateTime? renewUtc = null)
        {
            // Ownership was already enabled before the original ConnectAsync;
            // a reclaimed socket must not be re-enabled or touched outside the
            // broker/reclaim path. The exact outstanding tag is protocol state,
            // not a hint: DONE must match it and later tags must stay unique.
            return new GmailIdleSession(account, socket, cancellation, options,
                adoptedIdleTag, adoptedSequence, adoptedSocketId)
            {
                adoptedRenewUtc = renewUtc
            };
        }

        internal async Task<bool> ConnectAsync(CancellationToken cancellation = default(CancellationToken),
            Action<string> progress = null)
        {
            cancellation.ThrowIfCancellationRequested();
            progress?.Invoke("Connect");
            await wire.ConnectAsync(false, socket =>
            {
                if (prepareSocketForBroker == null) return;
                try { brokerPrepared = prepareSocketForBroker(socket); }
                catch (Exception) { brokerPrepared = false; }
            }).ConfigureAwait(false);

            progress?.Invoke("Greeting");
            string greeting = await wire.LineAsync().ConfigureAwait(false);
            if (!greeting.StartsWith("* OK", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Gmail IMAP unavailable.");

            GmailImap.ValidateCredentials(account);
            cancellation.ThrowIfCancellationRequested();
            progress?.Invoke("Login");
            await SendCommandAsync("LOGIN \"" + account.Address + "\" \"" + account.Password + "\"",
                null, 65536, true).ConfigureAwait(false);

            cancellation.ThrowIfCancellationRequested();
            progress?.Invoke("Capability");
            capabilities.Clear();
            await SendCommandAsync("CAPABILITY", line =>
            {
                if (!line.StartsWith("* CAPABILITY ", StringComparison.OrdinalIgnoreCase)) return;
                string[] tokens = line.Substring(13).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < tokens.Length; i++) capabilities.Add(tokens[i]);
            }, 65536, false).ConfigureAwait(false);
            SupportsIdle = capabilities.Contains("IDLE");

            cancellation.ThrowIfCancellationRequested();
            progress?.Invoke("Select");
            await SendCommandAsync("SELECT \"INBOX\"", line =>
            {
                var existsMatch = Regex.Match(line, @"^\* (\d+) EXISTS\b", RegexOptions.IgnoreCase);
                if (existsMatch.Success)
                    exists = int.Parse(existsMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                var uid = Regex.Match(line, @"\[UIDVALIDITY (\d+)\]", RegexOptions.IgnoreCase);
                if (uid.Success) validity = uid.Groups[1].Value;
                var next = Regex.Match(line, @"\[UIDNEXT (\d+)\]", RegexOptions.IgnoreCase);
                if (next.Success && long.TryParse(next.Groups[1].Value, NumberStyles.None,
                    CultureInfo.InvariantCulture, out long parsed)) SelectedUidNext = parsed;
            }, 65536, false).ConfigureAwait(false);
            if (validity == null) throw new IOException("Gmail did not identify the mailbox.");
            ConnectedUtc = options.UtcNow();
            return SupportsIdle;
        }

        private string NextTag() => "A" + (++sequence).ToString(CultureInfo.InvariantCulture);

        private async Task SendCommandAsync(string command, Action<string> receive, int maxLine, bool login)
        {
            string tag = NextTag();
            await wire.WriteAsync(tag + " " + command).ConfigureAwait(false);
            while (true)
            {
                string line = await wire.LineAsync(maxLine).ConfigureAwait(false);
                if (line.StartsWith(tag + " ", StringComparison.Ordinal))
                {
                    if (line.StartsWith(tag + " OK", StringComparison.OrdinalIgnoreCase)) return;
                    if (login && GmailImap.IsCredentialRejection(line, tag))
                        throw new MailLoginException();
                    throw new IOException("Gmail refused " + command.Split(' ')[0] + ". Check the mailbox and try again.");
                }
                if (!line.StartsWith("* ") || line.StartsWith("* BYE", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Gmail ended the IMAP session.");
                var literal = Regex.Match(line, @"\{(\d+)\}$");
                if (literal.Success)
                {
                    if (!int.TryParse(literal.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int size) ||
                        size < 0 || size > MaxLiteralBytes)
                        throw new IOException("Gmail response literal too large.");
                    await wire.ReadAsync(size).ConfigureAwait(false);
                    line += await wire.LineAsync().ConfigureAwait(false);
                }
                receive?.Invoke(line);
            }
        }

        private async Task<string> ReadLineTimedAsync(CancellationToken cancellation, TimeSpan timeout)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                if (timeout > TimeSpan.Zero) linked.CancelAfter(timeout);
                return await wire.LineUntimedAsync(linked.Token).ConfigureAwait(false);
            }
        }

        private async Task StartIdleAsync(CancellationToken cancellation)
        {
            idleTag = NextTag();
            await wire.WriteAsync(idleTag + " IDLE").ConfigureAwait(false);
            while (true)
            {
                string line = await ReadLineTimedAsync(cancellation, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
                if (line.StartsWith("+", StringComparison.Ordinal))
                {
                    idleStartedUtc = options.UtcNow();
                    adoptedRenewUtc = null;
                    inIdle = true;
                    return;
                }
                if (line.StartsWith("* BYE", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Gmail ended the IMAP session.");
                if (line.StartsWith(idleTag + " ", StringComparison.Ordinal))
                {
                    if (line.StartsWith(idleTag + " OK", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Gmail did not enter IDLE.");
                    throw new IOException("Gmail refused IDLE.");
                }
                if (line.StartsWith("* ", StringComparison.Ordinal))
                {
                    ProcessUntaggedLine(line);
                    await ConsumeLiteralAsync(line, cancellation).ConfigureAwait(false);
                }
            }
        }

        private async Task DoneAndAwaitCompletionAsync(CancellationToken cancellation)
        {
            string outstandingTag = idleTag;
            if (string.IsNullOrEmpty(outstandingTag) || !inIdle)
                throw new IOException("The exact outstanding IDLE tag is unavailable.");

            await wire.WriteAsync("DONE").ConfigureAwait(false);
            inIdle = false;
            while (true)
            {
                string line = await ReadLineTimedAsync(cancellation, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
                if (line.StartsWith("* BYE", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Gmail ended the IMAP session.");
                if (line.StartsWith("* ", StringComparison.Ordinal))
                {
                    ProcessUntaggedLine(line);
                    await ConsumeLiteralAsync(line, cancellation).ConfigureAwait(false);
                    continue;
                }
                if (!line.StartsWith(outstandingTag + " ", StringComparison.Ordinal))
                    throw new IOException("Gmail completed a different IMAP command.");

                idleTag = null;
                if (line.StartsWith(outstandingTag + " OK", StringComparison.OrdinalIgnoreCase)) return;
                throw new IOException("Gmail refused IDLE termination.");
            }
        }

        private const int MaxLiteralBytes = 64 * 1024 * 1024;

        private async Task ConsumeLiteralAsync(string line, CancellationToken cancellation)
        {
            var literal = Regex.Match(line, @"\{(\d+)\}$");
            if (!literal.Success) return;
            if (!int.TryParse(literal.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int size) ||
                size < 0 || size > MaxLiteralBytes)
                throw new IOException("Gmail response literal too large.");
            await wire.ReadAsync(size).ConfigureAwait(false);
            await ReadLineTimedAsync(cancellation, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        }

        private void ProcessUntaggedLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            if (line.StartsWith("* BYE", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Gmail ended the IMAP session.");
            if (!line.StartsWith("* ", StringComparison.Ordinal)) return;

            bool mailboxChanged =
                Regex.IsMatch(line, @"^\* \d+ EXISTS\b", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(line, @"^\* \d+ FETCH\b", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(line, @"^\* \d+ EXPUNGE\b", RegexOptions.IgnoreCase);
            if (mailboxChanged) RaiseActivity();
        }

        private void RaiseActivity()
        {
            Interlocked.Increment(ref activityCount);
            var handler = MailboxActivity;
            if (handler == null) return;
            foreach (var subscriber in handler.GetInvocationList())
            {
                try { ((EventHandler)subscriber)(this, EventArgs.Empty); }
                catch (OperationCanceledException) { }
                catch (ObjectDisposedException) { }
                catch (Exception ex)
                {
                    PlatformDiagnostics.Failure("GmailIdleSession mailbox activity listener", ex);
                    // A listener cannot stop the IDLE read loop.
                }
            }
        }

        // Long-running healthy IDLE read: no ordinary 60 second command
        // timeout. A timer requests a clean DONE/tagged-completion/re-IDLE;
        // cancellation or a closed socket ends the read.
        internal async Task RunIdleAsync(CancellationToken runToken, bool alreadyInIdle = false)
        {
            if (!SupportsIdle && !alreadyInIdle)
                throw new InvalidOperationException("Gmail did not advertise IDLE.");
            var stopped = new TaskCompletionSource<bool>();
            lock (stateLock)
            {
                idleStopped = stopped;
                idleLoopStarted = true;
            }
            try
            {
                if (alreadyInIdle)
                {
                    if (string.IsNullOrEmpty(idleTag))
                        throw new IOException("The reclaimed IDLE tag was not preserved.");
                    inIdle = true;
                }
                else
                {
                    await StartIdleAsync(runToken).ConfigureAwait(false);
                }

                while (true)
                {
                    if (suspendRequested) return;
                    runToken.ThrowIfCancellationRequested();
                    bool reIdle = false;
                    // Link both runToken and the re-IDLE timeout so cancellation propagates properly
                    using (var wait = CancellationTokenSource.CreateLinkedTokenSource(runToken))
                    {
                        lock (stateLock)
                        {
                            if (suspendRequested) return;
                            idleWaitCts = wait;
                        }
                        // Reclaim does not restart Gmail's IDLE clock. A
                        // socket already near expiry must renew on schedule.
                        TimeSpan interval = options.ReIdleInterval;
                        if (adoptedRenewUtc.HasValue)
                        {
                            var remaining = adoptedRenewUtc.Value - options.UtcNow();
                            if (remaining < TimeSpan.FromSeconds(1)) remaining = TimeSpan.FromSeconds(1);
                            if (remaining < interval) interval = remaining;
                        }
                        if (interval > TimeSpan.Zero) wait.CancelAfter(interval);
                        try
                        {
                            while (true)
                            {
                                string line = await wire.LineUntimedAsync(wait.Token).ConfigureAwait(false);
                                if (line.StartsWith("* BYE", StringComparison.OrdinalIgnoreCase))
                                    throw new IOException("Gmail ended the IMAP session.");
                                if (line.StartsWith("* ", StringComparison.Ordinal))
                                {
                                    ProcessUntaggedLine(line);
                                    await ConsumeLiteralAsync(line, wait.Token).ConfigureAwait(false);
                                }
                                else
                                {
                                    throw new IOException("Unexpected tagged response during IDLE.");
                                }
                                if (suspendRequested) return;
                            }
                        }
                        catch (OperationCanceledException) when (suspendRequested)
                        {
                            // The handoff owns CancelIOAsync. Do not start a
                            // second cancellation or attach a new reader.
                            return;
                        }
                        catch (Exception ex) when (suspendRequested &&
                            (ex is IOException || ex.HResult == unchecked((int)0x800703E3) ||
                             ex.HResult == unchecked((int)0x80004004)))
                        {
                            // WinRT may surface ERROR_OPERATION_ABORTED or E_ABORT.
                            return;
                        }
                        catch (OperationCanceledException) when (!runToken.IsCancellationRequested && !suspendRequested)
                        {
                            reIdle = true;
                            await wire.CancelPendingIoAsync().ConfigureAwait(false);
                            wire.ResetInputAfterCancel();
                        }
                        finally
                        {
                            lock (stateLock)
                            {
                                if (ReferenceEquals(idleWaitCts, wait)) idleWaitCts = null;
                            }
                        }
                    }
                    if (suspendRequested) return;
                    if (reIdle)
                    {
                        await DoneAndAwaitCompletionAsync(runToken).ConfigureAwait(false);
                        await StartIdleAsync(runToken).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                lock (stateLock)
                {
                    idleLoopStarted = false;
                    idleStopped?.TrySetResult(true);
                }
            }
        }

        // Reads whatever complete IDLE lines are already available, then stops
        // at the per-activation drain deadline. Returns true when mailbox
        // activity was parsed.
        internal async Task<bool> ProcessAvailableAsync(CancellationToken cancellation)
        {
            if (!inIdle) return false;
            await DrainBrokerResponsesAsync(cancellation).ConfigureAwait(false);
            return ConsumePendingActivity();
        }

        private async Task DrainBrokerResponsesAsync(CancellationToken cancellation)
        {
            using (var drain = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                if (options.BrokerDrainTimeout > TimeSpan.Zero) drain.CancelAfter(options.BrokerDrainTimeout);
                try
                {
                    // Drain this packet only. A second pending read and cancel
                    // on every wake can invalidate an otherwise healthy socket.
                    do
                    {
                        string line = await wire.LineUntimedAsync(drain.Token).ConfigureAwait(false);
                        if (!line.StartsWith("* ", StringComparison.Ordinal))
                            throw new IOException("Unexpected tagged response during IDLE.");
                        ProcessUntaggedLine(line);
                        await ConsumeLiteralAsync(line, drain.Token).ConfigureAwait(false);
                    } while (wire.HasBufferedBytes);
                }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                {
                    // A wake without a complete response is ambiguous.
                    // Check mail even if cancellation consumed EXISTS.
                    RaiseActivity();
                    if (wire.HasIncompleteLine)
                        throw new IOException("Incomplete Gmail response during socket wake.");
                    await wire.CancelPendingIoAsync().ConfigureAwait(false);
                    wire.ResetInputAfterCancel();
                }
            }
        }

        internal async Task RenewIdleForBrokerAsync(CancellationToken cancellation)
        {
            if (!inIdle) throw new InvalidOperationException("Socket is not in IDLE.");
            // A dead TCP connection can absorb DONE without replying.
            // Reserve part of the activation for opening a replacement.
            using (var renewal = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                if (options.BrokerRenewTimeout > TimeSpan.Zero) renewal.CancelAfter(options.BrokerRenewTimeout);
                wire.UpdateLifetime(renewal.Token);
                await DoneAndAwaitCompletionAsync(renewal.Token).ConfigureAwait(false);
                await EnterIdleForBrokerAsync(renewal.Token).ConfigureAwait(false);
                wire.UpdateLifetime(cancellation);
            }
        }

        internal async Task EnterIdleForBrokerAsync(CancellationToken cancellation)
        {
            if (!SupportsIdle) throw new InvalidOperationException("Gmail did not advertise IDLE.");
            await StartIdleAsync(cancellation).ConfigureAwait(false);
            // Gmail can put the first EXISTS in the same TLS record as the
            // continuation. Detaching with unread bytes would lose the wake.
            if (wire.HasBufferedBytes)
                await DrainBrokerResponsesAsync(cancellation).ConfigureAwait(false);
        }

        internal async Task<GmailIdleBrokerTransfer> PrepareForBrokerTransferAsync(CancellationToken cancellation)
        {
            if (!inIdle || !brokerPrepared || wire == null || string.IsNullOrEmpty(idleTag)) return null;
            Task stopped = null;
            lock (stateLock)
            {
                suspendRequested = true;
                if (idleLoopStarted) stopped = idleStopped?.Task;
            }
            SocketBrokerService.RecordHandoff("CancelRead");
            // Stop the WinRT socket first. Cancelling DataReader.LoadAsync
            // independently while CancelIOAsync runs races the TLS transport.
            await wire.CancelForTransferAsync(cancellation).ConfigureAwait(false);
            if (stopped != null)
            {
                lock (stateLock)
                {
                    // A read can start just as CancelIOAsync completes.
                    try { idleWaitCts?.Cancel(); }
                    catch (ObjectDisposedException) { }
                }
                // If the bounded suspension deadline expires before the read
                // loop acknowledges the cancel, do not release the socket
                // concurrently with a still-running reader.
                SocketBrokerService.RecordHandoff("StopReader");
                await WithCancellation(stopped, cancellation).ConfigureAwait(false);
            }
            if (wire.HasIncompleteLine)
                return new GmailIdleBrokerTransfer { HasBufferedPartial = true, PendingActivity = true };
            while (wire.TryReadBufferedLine(out string line))
                ProcessUntaggedLine(line);
            bool pending = ConsumePendingActivity();
            if (wire.HasBufferedBytes)
            {
                // A split line could be EXISTS. Replace the socket and check mail.
                return new GmailIdleBrokerTransfer { HasBufferedPartial = true, PendingActivity = true };
            }

            // The foreground reader already has a confirmed IDLE. Preserve
            // that command and shorten the broker timer instead of waiting for
            // DONE and another Gmail round trip while Windows is suspending us.
            TimeSpan keepAlive = options.BrokerKeepAlive;
            if (stopped != null && inIdle)
            {
                var age = idleStartedUtc.HasValue ? options.UtcNow() - idleStartedUtc.Value : TimeSpan.MaxValue;
                var remaining = age >= TimeSpan.Zero && age < TimeSpan.FromMinutes(26)
                    ? TimeSpan.FromMinutes(27) - age : TimeSpan.FromMinutes(1);
                if (remaining < keepAlive) keepAlive = remaining;
            }
            else
            {
                wire.ResetInputAfterCancel();
                await DoneAndAwaitCompletionAsync(cancellation).ConfigureAwait(false);
                await StartIdleAsync(cancellation).ConfigureAwait(false);
                pending |= ConsumePendingActivity();
                if (wire.HasBufferedBytes)
                    return new GmailIdleBrokerTransfer { HasBufferedPartial = true, PendingActivity = pending };
                await wire.CancelForTransferAsync(cancellation).ConfigureAwait(false);
            }

            string transferredTag = idleTag;
            int transferredSequence = sequence;
            var socket = wire.ReleaseSocket();
            if (socket == null) return null;
            wire.Dispose(); // Releases wrapper/CTS state, never the detached socket.
            wire = null;
            inIdle = false;
            return new GmailIdleBrokerTransfer
            {
                Socket = socket,
                IoCancelled = true,
                KeepAlive = keepAlive,
                PendingActivity = pending,
                IdleTag = transferredTag,
                Sequence = transferredSequence
            };
        }

        // Reads already-available lines and returns the raw socket for a
        // background activation to return to the broker or hand to the live
        // service. No protocol write is needed while the session stays IDLE.
        internal StreamSocket DetachSocket()
        {
            if (wire == null) return null;
            if (wire.HasBufferedBytes)
            {
                // A partially consumed line cannot survive a new DataReader;
                // closing is safer than handing back a desynchronized socket.
                wire.Dispose();
                wire = null;
                inIdle = false;
                suspendRequested = true;
                return null;
            }
            var socket = wire.ReleaseSocket();
            if (socket == null) return null;
            wire.Dispose();
            wire = null;
            inIdle = false;
            suspendRequested = true;
            return socket;
        }

        public void Dispose()
        {
            lock (stateLock)
            {
                if (disposed) return;
                disposed = true;
                try { idleWaitCts?.Cancel(); }
                catch (Exception) { }
            }
            // A late continuation after a forced close must see a closed
            // connection, never a null reference. Transfer detaches separately.
            try { wire?.Dispose(); }
            catch (Exception) { }
        }

        internal static async Task WithCancellation(Task task, CancellationToken cancellation)
        {
            if (task == null || task.IsCompleted)
            {
                if (task != null) await task.ConfigureAwait(false);
                return;
            }
            var cancel = new TaskCompletionSource<bool>();
            using (cancellation.Register(() => cancel.TrySetResult(true)))
            {
                var completed = await Task.WhenAny(task, cancel.Task).ConfigureAwait(false);
                if (completed == task)
                {
                    await task.ConfigureAwait(false);
                    return;
                }
                throw new OperationCanceledException(cancellation);
            }
        }
    }
}
