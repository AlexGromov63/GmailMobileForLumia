using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Background;
using Windows.Foundation;
using Windows.Networking.Sockets;
using Windows.Networking.Connectivity;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System.Power;

namespace GmailMobile.Services
{
    public enum SocketBrokerRegistrationStatus
    {
        Disabled = 0,
        Registered = 1,
        AlreadyRegistered = 2,
        Denied = 3,
        Unsupported = 4,
        Failed = 5
    }

    public enum SocketBrokerActivationOutcome
    {
        None = 0,
        Ignored = 1,
        StaleDiscarded = 2,
        Disabled = 3,
        Processed = 4,
        KeepAliveRenewed = 5,
        Reconnected = 6,
        ReconnectFailed = 7,
        HandedBack = 8,
        Cancelled = 9,
        Failed = 10,
        SyncFailed = 11
    }

    public sealed class SocketBrokerStatusChangedEventArgs : EventArgs
    {
        internal SocketBrokerStatusChangedEventArgs(SocketBrokerRegistrationStatus status, string error)
        {
            Status = status;
            Error = error;
        }

        public SocketBrokerRegistrationStatus Status { get; }
        public string Error { get; }
        public bool IsAvailable => Status == SocketBrokerRegistrationStatus.Registered ||
            Status == SocketBrokerRegistrationStatus.AlreadyRegistered;
        public bool UsesFallback => !IsAvailable;
    }

    internal sealed class SocketBrokerIdleState
    {
        internal string AccountKey;
        internal string IdleTag;
        internal int Sequence;
        internal DateTime? RenewUtc;
        internal DateTime? CheckUtc;
    }

    internal sealed class SocketBrokerReclaimResult
    {
        internal StreamSocket Socket;
        internal SocketActivityInformation Information;
        internal string SocketId;
        internal string AccountKey;
        internal string IdleTag;
        internal int Sequence;
        internal DateTime? RenewUtc;
        internal DateTime? CheckUtc;
        internal int DiscardedStale;
        internal int DiscardedDuplicates;
    }

    /// <summary>
    /// Optional Windows socket-broker enhancement for the active account. It
    /// registers one in-process SocketActivityTrigger task (no TaskEntryPoint,
    /// IsNetworkRequested=true), enables ownership transfer before Connect,
    /// transfers at most one IDLE socket on suspension, and reclaims stale or
    /// matching sockets on resume/activation. Every unsupported, denied or
    /// broken broker path degrades cleanly to foreground IDLE and the existing
    /// independent TimeTrigger.
    /// </summary>
    internal static class SocketBrokerService
    {
        public const string TaskName = "GmailMobile.SocketBroker";

        internal const string OwnershipSocketIdKey = "mail_socket_broker_socket_id";
        internal const string OwnershipAccountKeyKey = "mail_socket_broker_account_key";
        internal const string FailureTimeKey = "mail_socket_broker_failure_utc";
        private const string HandoffStatusKey = "mail_socket_handoff_status";
        private const string WakeStatusKey = "mail_socket_last_wake_status";
        internal static string LastHandoffStatus => ReadStatus(HandoffStatusKey);
        internal static string LastWakeStatus => ReadStatus(WakeStatusKey);

        private static string ReadStatus(string key)
        {
            try
            {
                object value;
                if (ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out value))
                    return value as string;
            }
            catch (Exception) { }
            return null;
        }

        private static void RecordWakeStatus(SocketActivityTriggerReason reason, string stage)
        {
            try { ApplicationData.Current.LocalSettings.Values[WakeStatusKey] = reason + " / " + stage; }
            catch (Exception) { }
        }

        // Diagnostic codes only. Do not persist exception text, mail or account data.
        internal static void RecordHandoff(string stage, Exception error = null)
        {
            try
            {
                ApplicationData.Current.LocalSettings.Values[HandoffStatusKey] = stage +
                    (error == null ? "" : " 0x" + error.HResult.ToString("X8"));
            }
            catch (Exception) { }
        }

        private const string TransferTimeKey = "mail_socket_transfer_utc";
        private const string ActivityTimeKey = "mail_socket_activity_utc";
        internal static DateTime? LastTransferUtc => BackgroundSyncService.ReadTimestamp(TransferTimeKey);
        internal static DateTime? LastActivityUtc => BackgroundSyncService.ReadTimestamp(ActivityTimeKey);

        private static void RecordTime(string key)
        {
            try { ApplicationData.Current.LocalSettings.Values[key] = DateTime.UtcNow.Ticks; }
            catch (Exception) { }
        }

        private const string FailureLatchKey = "mail_socket_broker_failure_latch";
        private const string FailureStatusKey = "mail_socket_broker_failure_status";
        private const string FailureReasonKey = "mail_socket_broker_failure_reason";
        private const string FailureEnvironmentKey = "mail_socket_broker_failure_environment";
        private const string ContextPrefix = "GMIDLE2\n";

        private static readonly object Sync = new object();
        private static SemaphoreSlim RegistrationGate = new SemaphoreSlim(1, 1);
        private static SemaphoreSlim OwnershipGate = new SemaphoreSlim(1, 1);
        private static readonly HashSet<string> ClaimedSocketIds =
            new HashSet<string>(StringComparer.Ordinal);

        private static bool registered;
        private static bool brokerReady;
        private static Guid taskId;
        private static SocketBrokerRegistrationStatus lastStatus = SocketBrokerRegistrationStatus.Disabled;
        private static string lastError;
        private static bool wakeFromLowPowerSupported;
        private static SocketActivityConnectedStandbyAction? lastStandbyAction;
        private static string brokeredSocketId;
        private static string brokeredAccountKey;
        private static int transferCount;
        private static int discardedSocketCount;
        private static int reclaimCount;
        private static int activationCount;

        // Last activation diagnostics for tests/Settings status only.
        private static SocketActivityTriggerReason lastActivationReason = SocketActivityTriggerReason.None;
        private static SocketBrokerActivationOutcome lastActivationOutcome = SocketBrokerActivationOutcome.None;

        public static SocketBrokerRegistrationStatus LastStatus
        {
            get { lock (Sync) { return lastStatus; } }
        }
        public static string LastError
        {
            get { lock (Sync) { return lastError; } }
        }
        internal static bool IsRegistered
        {
            get { lock (Sync) { return registered; } }
        }
        internal static bool IsBrokerReady
        {
            get { lock (Sync) { return brokerReady && registered && taskId != Guid.Empty; } }
        }
        internal static Guid TaskId
        {
            get { lock (Sync) { return taskId; } }
        }
        internal static bool WakeFromLowPowerSupported
        {
            get { lock (Sync) { return wakeFromLowPowerSupported; } }
        }
        internal static SocketActivityConnectedStandbyAction? LastStandbyAction
        {
            get { lock (Sync) { return lastStandbyAction; } }
        }
        internal static string BrokeredSocketId
        {
            get { lock (Sync) { return brokeredSocketId; } }
        }
        internal static string BrokeredAccountKey
        {
            get { lock (Sync) { return brokeredAccountKey; } }
        }
        internal static int TransferCount
        {
            get { lock (Sync) { return transferCount; } }
        }
        internal static int DiscardedSocketCount
        {
            get { lock (Sync) { return discardedSocketCount; } }
        }
        internal static int ReclaimCount
        {
            get { lock (Sync) { return reclaimCount; } }
        }
        internal static int ActivationCount
        {
            get { lock (Sync) { return activationCount; } }
        }
        internal static SocketBrokerActivationOutcome LastActivationOutcome
        {
            get { lock (Sync) { return lastActivationOutcome; } }
        }
        internal static SocketActivityTriggerReason LastActivationReason
        {
            get { lock (Sync) { return lastActivationReason; } }
        }

        /// <summary>One availability/fallback stream consumed by Settings.</summary>
        public static event EventHandler<SocketBrokerStatusChangedEventArgs> StatusChanged;

        internal static async Task<SocketBrokerRegistrationStatus> EnsureRegisteredAsync(bool force = false)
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

        private static async Task<SocketBrokerRegistrationStatus> EnsureRegisteredCoreAsync(bool force)
        {
            try { MailUpdateSettings.Current.Reload(); }
            catch (Exception) { }

            if (!MailUpdateSettings.Current.LiveConnectionEnabled || !AuthService.IsAuthenticated)
            {
                InvalidateCore(null, unregisterTask: true);
                return PublishStatus(SocketBrokerRegistrationStatus.Disabled, null);
            }

            SocketBrokerRegistrationStatus latchedStatus;
            string latchedError;
            bool environmentRecoverable;
            bool latched = ReadFailureLatch(out latchedStatus, out latchedError,
                out environmentRecoverable);
            if (force) ResetFailureLatch();
            else if (latched)
            {
                // Limit repeated attempts within one startup, but let a later
                // launch/resume recover from transient OS errors and old latches.
                var failedAt = BackgroundSyncService.ReadTimestamp(FailureTimeKey);
                var elapsed = failedAt.HasValue ? DateTime.UtcNow - failedAt.Value : TimeSpan.MaxValue;
                if (!environmentRecoverable && elapsed >= TimeSpan.Zero && elapsed < TimeSpan.FromMinutes(1))
                    return PublishStatus(latchedStatus, latchedError);
                ResetFailureLatch();
            }

            SocketBrokerRegistrationStatus environmentStatus;
            string environmentError;
            // Registration is local. A temporary outage or battery saver must
            // not remove the task needed to repair IDLE after connectivity returns.
            if (!CheckSocketSupport(out environmentStatus, out environmentError))
            {
                DisableAfterFailure(new InvalidOperationException(environmentError), environmentStatus);
                return LastStatus;
            }

            BackgroundAccessStatus access;
            try
            {
                access = await BackgroundTaskAccess.RequestAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                DisableAfterFailure(ex, SocketBrokerRegistrationStatus.Failed);
                return LastStatus;
            }
            if (access != BackgroundAccessStatus.AlwaysAllowed &&
                access != BackgroundAccessStatus.AllowedSubjectToSystemPolicy)
            {
                InvalidateCore(null, unregisterTask: true);
                return PublishStatus(SocketBrokerRegistrationStatus.Denied, access.ToString());
            }

            var existing = FindRegistrations();
            bool updated = existing.Count > 0 && BackgroundTaskAccess.NeedsRefresh(TaskName);
            if (existing.Count > 0 && !force && !updated)
            {
                var current = existing[0];
                bool already = IsRegistered && TaskId == current.TaskId;
                for (int i = 1; i < existing.Count; i++) Unregister(existing[i]);
                AdoptExisting(current, WakeFromLowPowerSupported);
                return already
                    ? PublishStatus(SocketBrokerRegistrationStatus.AlreadyRegistered, null)
                    : PublishStatus(SocketBrokerRegistrationStatus.Registered, null);
            }

            if (updated) DiscardAllBrokeredSockets();
            foreach (var registration in existing) Unregister(registration);

            try
            {
                var trigger = new SocketActivityTrigger();
                var builder = new BackgroundTaskBuilder { Name = TaskName };
                // No TaskEntryPoint: App.OnBackgroundActivated routes
                // SocketActivityTriggerDetails into this service in-process.
                builder.SetTrigger(trigger);
                builder.IsNetworkRequested = true;
                var registration = builder.Register();
                BackgroundTaskAccess.Registered(TaskName);
                lock (Sync)
                {
                    registered = true;
                    brokerReady = true;
                    taskId = registration.TaskId;
                    wakeFromLowPowerSupported = trigger.IsWakeFromLowPowerSupported;
                    lastError = null;
                }
                return PublishStatus(SocketBrokerRegistrationStatus.Registered, null);
            }
            catch (Exception ex)
            {
                DisableAfterFailure(ex, SocketBrokerRegistrationStatus.Failed);
                return LastStatus;
            }
        }

        // Adopts an existing OS registration after a new app instance starts.
        private static void AdoptExisting(IBackgroundTaskRegistration current,
            bool wakeProperty)
        {
            lock (Sync)
            {
                registered = true;
                brokerReady = true;
                taskId = current.TaskId;
                wakeFromLowPowerSupported = wakeProperty;
                lastError = null;
            }
        }

        private static SocketBrokerRegistrationStatus PublishStatus(SocketBrokerRegistrationStatus status, string error)
        {
            lock (Sync)
            {
                lastStatus = status;
                lastError = error;
            }
            var handler = StatusChanged;
            if (handler != null)
            {
                var args = new SocketBrokerStatusChangedEventArgs(status, error);
                foreach (var subscriber in handler.GetInvocationList())
                {
                    try { ((EventHandler<SocketBrokerStatusChangedEventArgs>)subscriber)(null, args); }
                    catch (Exception) { /* Settings cannot fail broker lifecycle. */ }
                }
            }
            return status;
        }

        private static bool CheckSocketSupport(out SocketBrokerRegistrationStatus status, out string error)
        {
            status = SocketBrokerRegistrationStatus.Failed;
            error = null;
            try
            {
                var trigger = new SocketActivityTrigger();
                bool wake = trigger.IsWakeFromLowPowerSupported;
                lock (Sync) { wakeFromLowPowerSupported = wake; }
                // No low-power wake still permits socket delivery while awake.
                // The independent periodic check covers sleep when Windows allows it.
            }
            catch (Exception ex)
            {
                status = SocketBrokerRegistrationStatus.Unsupported;
                error = ex.Message;
                return false;
            }

            return true;
        }

        private static bool CheckEnvironment(out SocketBrokerRegistrationStatus status, out string error)
        {
            if (!CheckSocketSupport(out status, out error)) return false;
            try
            {
                if (PowerManager.EnergySaverStatus == EnergySaverStatus.On)
                {
                    error = "Battery saver is on.";
                    return false;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }

            try
            {
                var profile = NetworkInformation.GetInternetConnectionProfile();
                if (profile == null || profile.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.InternetAccess)
                {
                    error = "Internet access is unavailable.";
                    return false;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            return true;
        }

        private static bool ReadFailureLatch(out SocketBrokerRegistrationStatus status,
            out string error, out bool environmentRecoverable)
        {
            status = SocketBrokerRegistrationStatus.Failed;
            error = null;
            environmentRecoverable = false;
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                object raw;
                if (values == null || !values.TryGetValue(FailureLatchKey, out raw) || !(raw is bool) || !(bool)raw)
                    return false;
                object rawStatus;
                if (values.TryGetValue(FailureStatusKey, out rawStatus) && rawStatus is int)
                    status = (SocketBrokerRegistrationStatus)(int)rawStatus;
                object rawError;
                if (values.TryGetValue(FailureReasonKey, out rawError)) error = rawError as string;
                object rawEnvironment;
                if (values.TryGetValue(FailureEnvironmentKey, out rawEnvironment) && rawEnvironment is bool)
                    environmentRecoverable = (bool)rawEnvironment;
                return true;
            }
            catch (Exception) { return false; }
        }

        private static void SetFailureLatch(SocketBrokerRegistrationStatus status, string error,
            bool environmentRecoverable)
        {
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                RecordTime(FailureTimeKey);
                values[FailureLatchKey] = true;
                values[FailureStatusKey] = (int)status;
                values[FailureReasonKey] = error ?? string.Empty;
                values[FailureEnvironmentKey] = environmentRecoverable;
            }
            catch (Exception) { /* in-memory disablement still applies */ }
        }

        // A settings retry or the end of the cooldown clears the failure.
        internal static void ResetFailureLatch()
        {
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                values.Remove(FailureTimeKey);
                values.Remove(FailureLatchKey);
                values.Remove(FailureStatusKey);
                values.Remove(FailureReasonKey);
                values.Remove(FailureEnvironmentKey);
            }
            catch (Exception) { }
        }

        private static bool TryReadPersistedOwnership(out string socketId, out string accountKey)
        {
            socketId = null;
            accountKey = null;
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                object rawId, rawKey;
                if (values == null || !values.TryGetValue(OwnershipSocketIdKey, out rawId) ||
                    !values.TryGetValue(OwnershipAccountKeyKey, out rawKey)) return false;
                socketId = rawId as string;
                accountKey = AccountStore.NormalizeKey(rawKey as string);
                if (string.IsNullOrEmpty(socketId) || accountKey == null)
                {
                    socketId = null;
                    accountKey = null;
                    return false;
                }
                lock (Sync)
                {
                    brokeredSocketId = socketId;
                    brokeredAccountKey = accountKey;
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        private static bool PersistOwnership(string socketId, string accountKey)
        {
            if (string.IsNullOrEmpty(socketId) || AccountStore.NormalizeKey(accountKey) == null) return false;
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                values[OwnershipSocketIdKey] = socketId;
                values[OwnershipAccountKeyKey] = AccountStore.NormalizeKey(accountKey);
                lock (Sync)
                {
                    brokeredSocketId = socketId;
                    brokeredAccountKey = accountKey;
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        private static void ClearPersistedOwnership(string socketId = null)
        {
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                object existing;
                if (socketId == null || (values.TryGetValue(OwnershipSocketIdKey, out existing) &&
                    string.Equals(existing as string, socketId, StringComparison.Ordinal)))
                {
                    values.Remove(OwnershipSocketIdKey);
                    values.Remove(OwnershipAccountKeyKey);
                }
            }
            catch (Exception) { }
            lock (Sync)
            {
                if (socketId == null || string.Equals(brokeredSocketId, socketId, StringComparison.Ordinal))
                {
                    brokeredSocketId = null;
                    brokeredAccountKey = null;
                }
            }
        }

        private static List<IBackgroundTaskRegistration> FindRegistrations()
        {
            var found = new List<IBackgroundTaskRegistration>();
            try
            {
                var all = BackgroundTaskRegistration.AllTasks;
                if (all == null) return found;
                foreach (var pair in all)
                {
                    if (pair.Value != null &&
                        string.Equals(pair.Value.Name, TaskName, StringComparison.Ordinal))
                        found.Add(pair.Value);
                }
            }
            catch (Exception) { }
            return found;
        }

        private static void Unregister(IBackgroundTaskRegistration registration)
        {
            try { registration?.Unregister(true); }
            catch (Exception) { }
        }

        private static void UnregisterOwnRegistrations()
        {
            var own = FindRegistrations();
            for (int i = 0; i < own.Count; i++) Unregister(own[i]);
        }

        private static void InvalidateCore(string reason, bool unregisterTask)
        {
            DiscardAllBrokeredSockets();
            if (unregisterTask) UnregisterOwnRegistrations();
            lock (Sync)
            {
                registered = false;
                brokerReady = false;
                taskId = Guid.Empty;
                brokeredSocketId = null;
                brokeredAccountKey = null;
                lastStandbyAction = null;
                if (reason != null) lastError = reason;
            }
        }

        internal static async Task InvalidateAsync(string reason = null, bool unregisterTask = true)
        {
            await RegistrationGate.WaitAsync().ConfigureAwait(false);
            try
            {
                InvalidateCore(reason, unregisterTask);
                PublishStatus(unregisterTask ? SocketBrokerRegistrationStatus.Disabled : LastStatus, reason);
            }
            finally
            {
                RegistrationGate.Release();
            }
        }

        // Synchronous variant for auth/settings callbacks: closes and discards
        // any brokered socket for the old account and unregisters only this
        // broker task, never the independent TimeTrigger.
        internal static void InvalidateForLifecycle(string reason, bool unregisterTask)
        {
            RegistrationGate.Wait();
            try
            {
                InvalidateCore(reason, unregisterTask);
                PublishStatus(unregisterTask ? SocketBrokerRegistrationStatus.Disabled : LastStatus, reason);
            }
            finally
            {
                RegistrationGate.Release();
            }
        }

        internal static Task WaitForOwnershipAsync(CancellationToken cancellation)
        {
            return OwnershipGate.WaitAsync(cancellation);
        }

        internal static void ReleaseOwnership()
        {
            OwnershipGate.Release();
        }

        internal static bool CanHandBack(string socketId)
        {
            if (string.IsNullOrEmpty(socketId)) return true; // a new reconnect, not broker-claimed
            lock (Sync) { return ClaimedSocketIds.Contains(socketId); }
        }

        internal static void ReleaseClaim(string socketId)
        {
            if (string.IsNullOrEmpty(socketId)) return;
            lock (Sync) { ClaimedSocketIds.Remove(socketId); }
        }

        private static void DiscardAllBrokeredSockets()
        {
            OwnershipGate.Wait();
            try { DiscardAllBrokeredSocketsCore(); }
            finally { OwnershipGate.Release(); }
            ClearPersistedOwnership();
        }

        private static void DiscardAllBrokeredSocketsCore()
        {
            foreach (var pair in SnapshotAllSockets())
            {
                var info = pair.Value;
                if (info == null) continue;
                if (!TryGetKind(info, out SocketActivityKind kind)) continue;
                if (kind != SocketActivityKind.StreamSocket) continue;
                string id = SafeInfoId(info) ?? pair.Key;
                StreamSocket socket = null;
                try { socket = info.StreamSocket; }
                catch (Exception) { }
                ReleaseClaim(id);
                if (socket == null) continue;
                try { socket.Dispose(); }
                catch (Exception) { }
                lock (Sync) { discardedSocketCount++; }
            }
        }

        private static List<KeyValuePair<string, SocketActivityInformation>> SnapshotAllSockets()
        {
            var list = new List<KeyValuePair<string, SocketActivityInformation>>();
            try
            {
                var all = SocketActivityInformation.AllSockets;
                if (all == null) return list;
                foreach (var pair in all) list.Add(pair);
            }
            catch (Exception) { }
            return list;
        }

        private static bool TryGetKind(SocketActivityInformation info, out SocketActivityKind kind)
        {
            kind = SocketActivityKind.None;
            try
            {
                kind = info.SocketKind;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static bool CanRepairConnection()
        {
            if (!MailUpdateSettings.Current.LiveConnectionEnabled ||
                !CheckEnvironment(out _, out _)) return false;
            var tasks = FindRegistrations();
            if (tasks.Count != 1 || BackgroundTaskAccess.NeedsRefresh(TaskName) ||
                SnapshotAllSockets().Count != 0) return false;
            lock (Sync)
            {
                if (ClaimedSocketIds.Count != 0) return false;
                AdoptExisting(tasks[0], wakeFromLowPowerSupported);
                return true;
            }
        }

        internal static bool CanConnectNow()
        {
            if (CheckEnvironment(out var status, out _)) return true;
            // Keep the registered trigger across short network and power
            // changes. The next successful timer check can reuse it.
            RecordHandoff("Unavailable." + status);
            return false;
        }

        internal static bool TryEnableTransferOwnership(StreamSocket socket)
        {
            if (!CanConnectNow()) return false;

            Guid id;
            lock (Sync)
            {
                if (!registered || !brokerReady || taskId == Guid.Empty || socket == null) return false;
                id = taskId;
            }

            if (!WakeFromLowPowerSupported)
            {
                try
                {
                    socket.EnableTransferOwnership(id, SocketActivityConnectedStandbyAction.DoNotWake);
                    lock (Sync) { lastStandbyAction = SocketActivityConnectedStandbyAction.DoNotWake; }
                    return true;
                }
                catch (Exception ex)
                {
                    DisableAfterFailure(ex, SocketBrokerRegistrationStatus.Unsupported);
                    return false;
                }
            }

            try
            {
                socket.EnableTransferOwnership(id, SocketActivityConnectedStandbyAction.Wake);
                lock (Sync) { lastStandbyAction = SocketActivityConnectedStandbyAction.Wake; }
                return true;
            }
            catch (Exception wakeError)
            {
                // Connected standby wake is commonly unsupported (0x80070490)
                // on devices without AOAC; the same socket broker works without
                // low-power wake via DoNotWake when the platform allows it.
                try
                {
                    socket.EnableTransferOwnership(id, SocketActivityConnectedStandbyAction.DoNotWake);
                    lock (Sync)
                    {
                        lastStandbyAction = SocketActivityConnectedStandbyAction.DoNotWake;
                        lastError = wakeError.Message;
                    }
                    return true;
                }
                catch (Exception doNotWakeError)
                {
                    DisableAfterFailure(doNotWakeError, SocketBrokerRegistrationStatus.Unsupported);
                    return false;
                }
            }
        }

        private static void DisableAfterFailure(Exception error, SocketBrokerRegistrationStatus status,
            bool environmentRecoverable = false)
        {
            string message = error == null ? null : error.Message;
            UnregisterOwnRegistrations();
            DiscardAllBrokeredSockets();
            lock (Sync)
            {
                registered = false;
                brokerReady = false;
                taskId = Guid.Empty;
                brokeredSocketId = null;
                brokeredAccountKey = null;
                lastStandbyAction = null;
            }
            RecordHandoff("Broker." + status, error);
            SetFailureLatch(status, message, environmentRecoverable);
            PublishStatus(status, message);
        }

        internal static SocketActivityContext CreateContext(string accountKey)
        {
            // Test/adoption fixtures model the first IDLE command after the
            // three-command connect sequence. Production transfers always pass
            // their actual fresh tag and sequence explicitly.
            return CreateContext(accountKey, "A4", 4);
        }

        internal static SocketActivityContext CreateContext(string accountKey,
            string idleTag, int sequence, DateTime? renewUtc = null, DateTime? checkUtc = null)
        {
            string key = AccountStore.NormalizeKey(accountKey);
            if (key == null || !IsExactIdleTag(idleTag, sequence)) return null;
            string value = ContextPrefix + key + "\n" + idleTag + "\n" +
                sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (renewUtc.HasValue)
                value += "\n" + renewUtc.Value.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "\n" + (checkUtc?.Ticks ?? 0L).ToString(System.Globalization.CultureInfo.InvariantCulture);
            using (var writer = new DataWriter())
            {
                writer.WriteBytes(Encoding.UTF8.GetBytes(value));
                return new SocketActivityContext(writer.DetachBuffer());
            }
        }

        private static bool IsExactIdleTag(string tag, int sequence)
        {
            if (sequence <= 0 || string.IsNullOrEmpty(tag) || tag.Length < 2 || tag[0] != 'A') return false;
            for (int i = 1; i < tag.Length; i++)
                if (tag[i] < '0' || tag[i] > '9') return false;
            int parsed;
            if (!int.TryParse(tag.Substring(1), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out parsed)) return false;
            return parsed == sequence && string.Equals(tag, "A" + parsed.ToString(
                System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }

        private static bool TryReadIdleContext(SocketActivityContext context, out SocketBrokerIdleState state)
        {
            state = null;
            if (context == null) return false;
            try
            {
                var buffer = context.Data;
                if (buffer == null) return false;
                int length = checked((int)buffer.Length);
                if (length <= 0 || length > 4096) return false;
                var bytes = new byte[length];
                using (var reader = DataReader.FromBuffer(buffer))
                    reader.ReadBytes(bytes);
                string value = Encoding.UTF8.GetString(bytes, 0, bytes.Length);
                if (!value.StartsWith(ContextPrefix, StringComparison.Ordinal)) return false;
                string[] parts = value.Substring(ContextPrefix.Length).Split('\n');
                // Existing sockets have only the account, IDLE tag and sequence.
                if (parts.Length != 3 && parts.Length != 5) return false;
                long renew = 0, check = 0;
                if (parts.Length == 5 && (!long.TryParse(parts[3], out renew) || renew <= 0 ||
                    !long.TryParse(parts[4], out check) || check < 0)) return false;
                string key = AccountStore.NormalizeKey(parts[0]);
                int sequence;
                if (key == null || !int.TryParse(parts[2], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out sequence) ||
                    !IsExactIdleTag(parts[1], sequence)) return false;
                state = new SocketBrokerIdleState
                {
                    AccountKey = key,
                    IdleTag = parts[1],
                    Sequence = sequence,
                    RenewUtc = renew == 0 ? (DateTime?)null : new DateTime(renew, DateTimeKind.Utc),
                    CheckUtc = check == 0 ? (DateTime?)null : new DateTime(check, DateTimeKind.Utc)
                };
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static string ReadContext(SocketActivityContext context)
        {
            SocketBrokerIdleState state;
            return TryReadIdleContext(context, out state) ? state.AccountKey : null;
        }

        // Suspension handoff: CancelIOAsync first, make sure the brokered socket
        // is not accessed after success, and attach a unique id plus an
        // IDLE context with the original renewal deadline across ordinary wakes.
        internal static async Task<bool> TransferOwnershipAsync(StreamSocket socket, string accountKey,
            TimeSpan keepAlive, CancellationToken cancellation, string idleTag = null, int sequence = 0,
            string returningId = null, bool ioCancelled = false, bool checkPending = false,
            DateTime? renewUtc = null, DateTime? checkUtc = null)
        {
            if (socket == null || !IsExactIdleTag(idleTag, sequence)) return false;
            string key = AccountStore.NormalizeKey(accountKey);
            var current = AuthService.Current;
            if (key == null || current == null || current.Key != key ||
                !MailUpdateSettings.Current.LiveConnectionEnabled)
                return false;

            // A connected TLS socket can already be receiving mail while
            // Windows still reports the network profile as unavailable. Only
            // gate opening a replacement connection on the network snapshot.
            string socketId = returningId ?? ("gmail-idle-" + Guid.NewGuid().ToString("N"));
            Exception failure = null;
            try
            {
                await OwnershipGate.WaitAsync(cancellation).ConfigureAwait(false);
                try
                {
                    lock (Sync)
                    {
                        if (!registered || !brokerReady || taskId == Guid.Empty)
                            throw new InvalidOperationException("Socket broker is unavailable.");
                    }
                    if (!ioCancelled)
                        await socket.CancelIOAsync().AsTask(cancellation).ConfigureAwait(false);
                    cancellation.ThrowIfCancellationRequested();
                    if (AuthService.Current?.Key != key || !MailUpdateSettings.Current.LiveConnectionEnabled)
                        return false;
                    if (returningId == null && (InboxLiveService.IsAppActive ||
                        (TryReadPersistedOwnership(out string existing, out _) &&
                         SnapshotAllSockets().Exists(pair => pair.Key == existing)))) return false;

                    var now = InboxLiveService.Options.UtcNow();
                    if (renewUtc.HasValue && renewUtc.Value - now < keepAlive)
                    {
                        keepAlive = renewUtc.Value - now;
                        if (keepAlive < TimeSpan.FromMinutes(1)) keepAlive = TimeSpan.FromMinutes(1);
                    }
                    // If the OS stops us during the separate mail fetch, check
                    // its durable result at the next early renewal.
                    if (checkPending)
                    {
                        checkUtc = DateTime.UtcNow;
                        if (keepAlive > TimeSpan.FromMinutes(1)) keepAlive = TimeSpan.FromMinutes(1);
                    }
                    var due = now + keepAlive;
                    if (renewUtc.HasValue && renewUtc.Value < due) due = renewUtc.Value;
                    var context = CreateContext(key, idleTag, sequence, due, checkUtc);
                    if (context == null) throw new IOException("Invalid IDLE transfer state.");
                    // A failed metadata write must never leave a live socket
                    // stranded in Windows with no matching ownership record.
                    if (!PersistOwnership(socketId, key))
                        throw new IOException("Could not persist socket ownership.");
                    try { socket.TransferOwnership(socketId, context, keepAlive); }
                    catch
                    {
                        ClearPersistedOwnership(socketId);
                        throw;
                    }
                    if (returningId == null)
                    {
                        RecordTime(TransferTimeKey);
                        RecordHandoff("OK");
                    }
                    lock (Sync)
                    {
                        if (returningId != null) ClaimedSocketIds.Remove(returningId);
                        transferCount++;
                        lastError = null;
                    }
                    return true;
                }
                finally
                {
                    OwnershipGate.Release();
                }
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            // RO_E_CLOSED describes this connection, not the task registration.
            // Keep the task alive so the caller can replace the socket immediately.
            if (IsClosedSocket(failure))
            {
                ClearPersistedOwnership(socketId);
                RecordHandoff(returningId == null ? "TransferClosed" : "ReturnClosed", failure);
                return false;
            }
            ClearPersistedOwnership(socketId);
            // A transfer can fail on a single socket during Wi-Fi/cellular
            // transition. Keep the task so the next connection can use it.
            RecordHandoff(returningId == null ? "TransferFailed" : "ReturnFailed", failure);
            PlatformDiagnostics.Failure("Socket transfer", failure);
            return false;
        }

        private static bool IsClosedSocket(Exception error)
        {
            for (var ex = error; ex != null; ex = ex.InnerException)
                if (ex is ObjectDisposedException || ex.HResult == unchecked((int)0x80000013)) return true;
            return false;
        }

        internal static SocketBrokerReclaimResult ReclaimForActiveAccount()
        {
            OwnershipGate.Wait();
            try
            {
                bool disabled;
                return ReclaimCore(null, out disabled);
            }
            finally
            {
                OwnershipGate.Release();
            }
        }

        // Caller holds OwnershipGate. expectedSocketId is non-null for a wake;
        // null selects the one persisted record for resume/reconcile.
        private static SocketBrokerReclaimResult ReclaimCore(string expectedSocketId, out bool disabled,
            SocketActivityInformation triggerInfo = null)
        {
            var result = new SocketBrokerReclaimResult();
            var current = AuthService.Current;
            string activeKey = current == null ? null : current.Key;
            bool enabled = false;
            try { enabled = MailUpdateSettings.Current.LiveConnectionEnabled; }
            catch (Exception) { }
            disabled = !enabled || activeKey == null;

            string persistedId, persistedKey;
            bool hasPersisted = TryReadPersistedOwnership(out persistedId, out persistedKey);
            Guid currentTaskId;
            lock (Sync) { currentTaskId = taskId; }

            // A wake owns only its trigger socket. A delayed event for an old
            // connection must never claim or discard a newer registration.
            var candidates = SnapshotAllSockets();
            if (expectedSocketId != null)
            {
                candidates.RemoveAll(pair => !string.Equals(pair.Key, expectedSocketId, StringComparison.Ordinal));
                if (candidates.Count == 0 && triggerInfo != null && hasPersisted && persistedId == expectedSocketId)
                    candidates.Add(new KeyValuePair<string, SocketActivityInformation>(expectedSocketId, triggerInfo));
            }
            foreach (var pair in candidates)
            {
                var info = pair.Value;
                if (info == null) continue;
                if (!TryGetKind(info, out SocketActivityKind kind)) continue;
                if (kind != SocketActivityKind.StreamSocket) continue;
                string socketId = SafeInfoId(info) ?? pair.Key;
                SocketBrokerIdleState protocol = null;
                try { TryReadIdleContext(info.Context, out protocol); }
                catch (Exception) { protocol = null; }
                bool sameAccount = enabled && activeKey != null && protocol != null &&
                    string.Equals(protocol.AccountKey, activeKey, StringComparison.Ordinal);
                Guid infoTaskId = Guid.Empty;
                try { infoTaskId = info.TaskId; }
                catch (Exception) { }

                lock (Sync) { reclaimCount++; }
                bool alreadyClaimed;
                lock (Sync) { alreadyClaimed = ClaimedSocketIds.Contains(socketId); }
                if (alreadyClaimed)
                {
                    // Another activation owns this exact socket. Never dispose
                    // its reader from a duplicate wake or resume pass.
                    if (sameAccount) result.DiscardedDuplicates++;
                    continue;
                }

                // TaskId validation: after app updates, the background task gets a new
                // TaskId but the OS still returns sockets from the old registration.
                // Accept sockets with matching protocol context (account key + idle tag)
                // regardless of TaskId, since the context is unique to our app.
                // We still validate against the persisted ownership record for the
                // resume/reconcile path (expectedSocketId == null).
                bool taskIdMatches = currentTaskId != Guid.Empty && infoTaskId == currentTaskId;
                bool valid = !disabled && hasPersisted && result.Socket == null &&
                    string.Equals(socketId, persistedId, StringComparison.Ordinal) &&
                    string.Equals(protocol == null ? null : protocol.AccountKey, persistedKey, StringComparison.Ordinal) &&
                    string.Equals(persistedKey, activeKey, StringComparison.Ordinal) &&
                    (taskIdMatches || protocol != null) && // Accept if protocol context validates
                    (expectedSocketId == null || string.Equals(socketId, expectedSocketId, StringComparison.Ordinal));

                StreamSocket socket = null;
                try { socket = info.StreamSocket; }
                catch (Exception) { }
                if (socket == null)
                {
                    if (valid && expectedSocketId != null)
                    {
                        // A validated wake can outlive its underlying WinRT socket.
                        result.AccountKey = protocol.AccountKey;
                        result.SocketId = socketId;
                    }
                    if (valid) ClearPersistedOwnership(socketId);
                    continue;
                }

                if (!valid)
                {
                    try { socket.Dispose(); }
                    catch (Exception) { }
                    lock (Sync) { discardedSocketCount++; }
                    ClearPersistedOwnership(socketId);
                    if (sameAccount) result.DiscardedDuplicates++;
                    else result.DiscardedStale++;
                    continue;
                }

                lock (Sync) { ClaimedSocketIds.Add(socketId); }
                result.Socket = socket;
                result.Information = info;
                result.SocketId = socketId;
                result.AccountKey = protocol.AccountKey;
                result.IdleTag = protocol.IdleTag;
                result.Sequence = protocol.Sequence;
                result.RenewUtc = protocol.RenewUtc;
                result.CheckUtc = protocol.CheckUtc;
                // Reclaim transfers ownership back to this process. A later
                // TransferOwnershipAsync persists the record again after transfer.
                ClearPersistedOwnership(socketId);
            }

            if (result.Socket == null) ClearPersistedOwnership(expectedSocketId);
            return result;
        }

        internal static async Task RunActivationAsync(IBackgroundTaskInstance instance,
            BackgroundTaskDeferral deferral, SocketActivityTriggerDetails details)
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
                catch (Exception) { }
            };
            try
            {
                try { instance.Canceled += canceled; }
                catch (Exception) { }
                var options = InboxLiveService.Options;
                if (options.ActivationTimeout > TimeSpan.Zero)
                    cancellation.CancelAfter(options.ActivationTimeout);
                // Include cold startup in the deferral deadline. A task can
                // be cancelled while the phone is still restoring the account.
                AdoptActivationTask(instance.Task);
                await AuthService.InitializeAsync().ConfigureAwait(false);
                if (AuthService.CredentialStoreUnavailable && !AuthService.IsAuthenticated)
                {
                    await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
                    await AuthService.InitializeAsync().ConfigureAwait(false);
                }
                MailUpdateSettings.Current.Reload();
                cancellation.Token.ThrowIfCancellationRequested();
                await RunActivationCoreAsync(details, cancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                PublishActivation(details, SocketBrokerActivationOutcome.Cancelled);
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("SocketBrokerService activation", ex);
                lock (Sync) { lastError = ex.Message; }
                PublishActivation(details, SocketBrokerActivationOutcome.Failed);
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

        private static void AdoptActivationTask(IBackgroundTaskRegistration task)
        {
            if (task == null) return;
            lock (Sync)
            {
                if (!registered || taskId == Guid.Empty)
                {
                    taskId = task.TaskId;
                    registered = true;
                    brokerReady = true;
                }
            }
        }

        private static void PublishActivation(SocketActivityTriggerDetails details,
            SocketBrokerActivationOutcome outcome)
        {
            var reason = details == null ? SocketActivityTriggerReason.None : details.Reason;
            RecordWakeStatus(reason, outcome.ToString());
            lock (Sync)
            {
                activationCount++;
                lastActivationReason = reason;
                lastActivationOutcome = outcome;
            }
        }

        private static async Task RunActivationCoreAsync(
            SocketActivityTriggerDetails details, CancellationToken cancellation)
        {
            if (details == null)
            {
                PublishActivation(null, SocketBrokerActivationOutcome.Ignored);
                return;
            }
            var reason = details.Reason;
            switch (reason)
            {
                case SocketActivityTriggerReason.SocketActivity:
                case SocketActivityTriggerReason.KeepAliveTimerExpired:
                case SocketActivityTriggerReason.SocketClosed:
                    if (reason == SocketActivityTriggerReason.SocketActivity) RecordTime(ActivityTimeKey);
                    RecordWakeStatus(reason, "Started");
                    await HandleWakeAsync(details, cancellation).ConfigureAwait(false);
                    break;
                case SocketActivityTriggerReason.ConnectionAccepted:
                case SocketActivityTriggerReason.None:
                default:
                    PublishActivation(details, SocketBrokerActivationOutcome.Ignored);
                    break;
            }
        }

        private static bool TryClaimTriggerSocket(SocketActivityTriggerDetails details,
            out SocketBrokerReclaimResult claim, out SocketBrokerActivationOutcome failure)
        {
            claim = null;
            failure = SocketBrokerActivationOutcome.StaleDiscarded;
            SocketActivityInformation triggerInfo = null;
            try { triggerInfo = details == null ? null : details.SocketInformation; }
            catch (Exception) { return false; }
            string expectedId = SafeInfoId(triggerInfo);
            if (triggerInfo == null || string.IsNullOrEmpty(expectedId)) return false;

            OwnershipGate.Wait();
            try
            {
                bool disabled;
                claim = ReclaimCore(expectedId, out disabled, triggerInfo);
                if (claim.Socket != null || claim.AccountKey != null) return true;
                failure = disabled ? SocketBrokerActivationOutcome.Disabled : failure;
                return false;
            }
            finally
            {
                OwnershipGate.Release();
            }
        }

        private static async Task HandleWakeAsync(SocketActivityTriggerDetails details,
            CancellationToken cancellation)
        {
            SocketBrokerReclaimResult claim;
            SocketBrokerActivationOutcome failure;
            if (!TryClaimTriggerSocket(details, out claim, out failure))
            {
                PublishActivation(details, failure);
                return;
            }

            var current = AuthService.Current;
            GmailIdleSession session = null;
            bool needSync = details.Reason == SocketActivityTriggerReason.SocketActivity;
            bool returnedToBroker = false;
            try
            {
                if (current == null || current.Key != claim.AccountKey)
                {
                    DisposeQuietly(claim.Socket);
                    PublishActivation(details, SocketBrokerActivationOutcome.StaleDiscarded);
                    return;
                }
                if (claim.Socket == null || details.Reason == SocketActivityTriggerReason.SocketClosed)
                {
                    DisposeQuietly(claim.Socket);
                    lock (Sync) { discardedSocketCount++; }
                }
                else
                {
                    session = AttachClaimedSession(current, claim, cancellation);
                    bool renewal = details.Reason == SocketActivityTriggerReason.KeepAliveTimerExpired;
                    if (!renewal)
                        needSync = await session.ProcessAvailableAsync(cancellation).ConfigureAwait(false);
                    // Continuous traffic must not postpone IDLE renewal forever.
                    var renewUtc = claim.RenewUtc ?? InboxLiveService.Options.UtcNow().AddMinutes(1);
                    if (renewal || renewUtc <= InboxLiveService.Options.UtcNow())
                    {
                        renewal = true;
                        await session.RenewIdleForBrokerAsync(cancellation).ConfigureAwait(false);
                        needSync |= session.ConsumePendingActivity();
                    }
                    bool retry = false;
                    if (renewal)
                    {
                        var saved = SyncStateStore.Load(current.Key);
                        // An EXISTS can beat visibility on the independent
                        // SEARCH connection. Verify a successful but empty
                        // check once as well as a failed/interrupted one.
                        retry = claim.CheckUtc.HasValue &&
                            (saved.LastSuccessfulSyncUtc < claim.CheckUtc.Value || saved.LastNewMessageCount == 0);
                        // A quiet or half-open connection may have delivered
                        // no wake. Reconcile only if no recent check covered it.
                        retry |= saved.NotificationRetryUid > 0 ||
                            InboxLiveService.Options.UtcNow() - saved.LastSuccessfulSyncUtc >=
                            InboxLiveService.Options.BrokerKeepAlive;
                    }

                    if (InboxLiveService.IsForegroundActiveFor(current.Key) &&
                        await InboxLiveService.TryHandBackSessionAsync(session, current.Key, cancellation)
                            .ConfigureAwait(false))
                    {
                        session = null; // Foreground now owns the reader.
                        await FinishWakeAsync(details, current.Key, needSync || retry,
                            SocketBrokerActivationOutcome.HandedBack, cancellation).ConfigureAwait(false);
                        return;
                    }

                    var tag = session.IdleTag;
                    int sequence = session.IdleSequence;
                    var raw = session.DetachSocket();
                    if (raw != null)
                    {
                        RecordWakeStatus(details.Reason, "ReturningSocket");
                        returnedToBroker = await TransferOwnershipAsync(raw, current.Key,
                            InboxLiveService.Options.BrokerKeepAlive, cancellation,
                            tag, sequence, claim.SocketId, checkPending: needSync,
                            renewUtc: renewal ? (DateTime?)null : renewUtc,
                            checkUtc: renewal ? null : claim.CheckUtc).ConfigureAwait(false);
                        if (returnedToBroker)
                        {
                            // Return the reader before the independent mail fetch.
                            // The next wake may arrive while that fetch is running.
                            await FinishWakeAsync(details, current.Key, needSync || retry,
                                renewal ? SocketBrokerActivationOutcome.KeepAliveRenewed :
                                SocketBrokerActivationOutcome.Processed, cancellation).ConfigureAwait(false);
                            return;
                        }
                        DisposeQuietly(raw);
                    }
                }
            }
            catch (Exception ex) when (!returnedToBroker && !cancellation.IsCancellationRequested &&
                (IsClosedSocket(ex) || ex is IOException || ex is System.Runtime.InteropServices.COMException ||
                 ex is OperationCanceledException))
            {
                PlatformDiagnostics.Failure("SocketBrokerService wake", ex);
                if (session != null) needSync |= session.ConsumePendingActivity();
            }
            finally
            {
                session?.Dispose();
                // Successful return released the claim under OwnershipGate. A
                // later activation may already own the same ID.
                if (!returnedToBroker) ReleaseClaim(claim.SocketId);
            }

            // Even if the socket died before EXISTS could be read, use the
            // independent sync connection to check the arrival that woke us.
            cancellation.ThrowIfCancellationRequested();
            if (needSync) await SyncAfterWakeAsync(claim.AccountKey, cancellation).ConfigureAwait(false);
            RecordWakeStatus(details.Reason, "Reconnecting");
            await ReconnectAfterWakeAsync(claim.AccountKey, details, cancellation).ConfigureAwait(false);
        }

        private static async Task FinishWakeAsync(SocketActivityTriggerDetails details, string key,
            bool check, SocketBrokerActivationOutcome outcome, CancellationToken cancellation)
        {
            if (check)
            {
                RecordWakeStatus(details.Reason, "CheckingMail");
                if (!await SyncAfterWakeAsync(key, cancellation, retryTransient: true).ConfigureAwait(false))
                    outcome = SocketBrokerActivationOutcome.SyncFailed;
            }
            PublishActivation(details, outcome);
        }

        private static async Task<bool> SyncAfterWakeAsync(string key, CancellationToken cancellation,
            bool retryTransient = false)
        {
            try
            {
                var run = await MailSyncService.RequestAsync(MailSyncTrigger.Background,
                    MailSyncScope.ActiveOnly, key, cancellation).ConfigureAwait(false);
                var result = run.ResultFor(key);
                // Once the listener is safe, a transient fetch failure gets
                // one retry inside this activation. Never delay reconnecting
                // a dead listener or extend the Windows deferral deadline.
                if (retryTransient && result?.IsRecoverable == true && !run.IsCancelled &&
                    MailUpdateSettings.Current.LiveConnectionEnabled && CheckEnvironment(out _, out _))
                {
                    await Task.Delay(1000, cancellation).ConfigureAwait(false);
                    if (AuthService.Current?.Key != key || !MailUpdateSettings.Current.LiveConnectionEnabled)
                        return false;
                    run = await MailSyncService.RequestAsync(MailSyncTrigger.Background,
                        MailSyncScope.ActiveOnly, key, cancellation).ConfigureAwait(false);
                    result = run.ResultFor(key);
                }
                return result?.IsSuccess == true;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { PlatformDiagnostics.Failure("Socket broker catch-up", ex); return false; }
        }

        private static async Task ReconnectAfterWakeAsync(string accountKey,
            SocketActivityTriggerDetails details, CancellationToken cancellation)
        {
            if (!IsBrokerReady || !MailUpdateSettings.Current.LiveConnectionEnabled || !CanConnectNow())
            {
                PublishActivation(details, SocketBrokerActivationOutcome.Failed);
                return;
            }
            var current = AuthService.Current;
            if (current == null || current.Key != accountKey)
            {
                PublishActivation(details, SocketBrokerActivationOutcome.StaleDiscarded);
                return;
            }

            // At most one bounded reconnect attempt; after that the normal
            // TimeTrigger/foreground path owns delivery.
            GmailIdleSession replacement = null;
            try
            {
                replacement = new GmailIdleSession(current, cancellation, InboxLiveService.Options,
                    TryEnableTransferOwnership);
                bool supportsIdle = await replacement.ConnectAsync(cancellation).ConfigureAwait(false);
                if (!supportsIdle)
                {
                    replacement.Dispose();
                    PublishActivation(details, SocketBrokerActivationOutcome.ReconnectFailed);
                    return;
                }
                await replacement.EnterIdleForBrokerAsync(cancellation).ConfigureAwait(false);
                // SELECT already includes arrivals during disconnection. Gmail
                // need not announce them again after the new IDLE starts.
                bool check = replacement.ConsumePendingActivity() || replacement.NeedsCatchUp(current.Key);
                if (InboxLiveService.IsForegroundActiveFor(current.Key))
                {
                    if (await InboxLiveService.TryHandBackSessionAsync(replacement, current.Key, cancellation)
                        .ConfigureAwait(false))
                    {
                        replacement = null;
                        await FinishWakeAsync(details, current.Key, check,
                            SocketBrokerActivationOutcome.HandedBack, cancellation).ConfigureAwait(false);
                        return;
                    }
                }
                string transferTag = replacement.IdleTag;
                int transferSequence = replacement.IdleSequence;
                var raw = replacement.DetachSocket();
                replacement.Dispose();
                if (raw == null)
                {
                    PublishActivation(details, SocketBrokerActivationOutcome.ReconnectFailed);
                    return;
                }
                bool transferred = await TransferOwnershipAsync(raw, current.Key,
                    InboxLiveService.Options.BrokerKeepAlive, cancellation,
                    transferTag, transferSequence, checkPending: check).ConfigureAwait(false);
                if (!transferred) DisposeQuietly(raw);
                await FinishWakeAsync(details, current.Key, check, transferred
                    ? SocketBrokerActivationOutcome.Reconnected
                    : SocketBrokerActivationOutcome.ReconnectFailed, cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                replacement?.Dispose();
                PublishActivation(details, SocketBrokerActivationOutcome.Cancelled);
            }
            catch (ObjectDisposedException)
            {
                replacement?.Dispose();
                PublishActivation(details, SocketBrokerActivationOutcome.Cancelled);
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("SocketBrokerService socket reconnect", ex);
                replacement?.Dispose();
                PublishActivation(details, SocketBrokerActivationOutcome.ReconnectFailed);
            }
        }

        private static string SafeInfoId(SocketActivityInformation info)
        {
            if (info == null) return null;
            try { return info.Id; }
            catch (Exception) { return null; }
        }

        private static GmailIdleSession AttachClaimedSession(MailAccount account,
            SocketBrokerReclaimResult claim, CancellationToken cancellation)
        {
            try
            {
                return GmailIdleSession.AttachToBrokerSocket(account, claim.Socket, cancellation,
                    InboxLiveService.Options, claim.IdleTag, claim.Sequence, claim.SocketId, claim.RenewUtc);
            }
            catch (Exception)
            {
                DisposeQuietly(claim.Socket);
                throw;
            }
        }

        private static void DisposeQuietly(StreamSocket socket)
        {
            if (socket == null) return;
            try { socket.Dispose(); }
            catch (Exception) { }
        }

        internal static void ResetForTests(bool preservePersistedOwnership = false)
        {
            lock (Sync)
            {
                registered = false;
                brokerReady = false;
                taskId = Guid.Empty;
                lastStatus = SocketBrokerRegistrationStatus.Disabled;
                lastError = null;
                wakeFromLowPowerSupported = false;
                lastStandbyAction = null;
                brokeredSocketId = null;
                brokeredAccountKey = null;
                transferCount = 0;
                discardedSocketCount = 0;
                reclaimCount = 0;
                activationCount = 0;
                lastActivationReason = SocketActivityTriggerReason.None;
                lastActivationOutcome = SocketBrokerActivationOutcome.None;
                ClaimedSocketIds.Clear();
            }
            RegistrationGate = new SemaphoreSlim(1, 1);
            OwnershipGate = new SemaphoreSlim(1, 1);
            ResetFailureLatch();
            if (!preservePersistedOwnership) ClearPersistedOwnership();
        }
    }
}
