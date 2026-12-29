// Local substitutes only. This file is never included in the UWP application.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace System
{
    internal static class AsyncSubstitutes
    {
        private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<object, Action> Cancelers =
            new global::System.Runtime.CompilerServices.ConditionalWeakTable<object, Action>();

        private static readonly object CancelerSync = new object();

        public static void RegisterCancellation(object task, Action cancel)
        {
            if (task == null || cancel == null) return;
            lock (CancelerSync)
            {
                Cancelers.Remove(task);
                Cancelers.Add(task, cancel);
            }
        }

        internal static Task WaitWithCancel(Task task, CancellationToken token)
        {
            if (task == null) return Task.CompletedTask;
            Action cancel;
            if (token.CanBeCanceled && Cancelers.TryGetValue(task, out cancel))
                return WaitWithCancelCore(task, token, cancel);
            return task.WaitAsync(token);
        }

        internal static Task<T> WaitWithCancel<T>(Task<T> task, CancellationToken token)
        {
            Action cancel;
            if (token.CanBeCanceled && Cancelers.TryGetValue(task, out cancel))
                return WaitWithCancelCore(task, token, cancel);
            return task.WaitAsync(token);
        }

        private static async Task WaitWithCancelCore(Task task, CancellationToken token, Action cancel)
        {
            using (token.Register(cancel))
            {
                await task.WaitAsync(token).ConfigureAwait(false);
            }
        }

        private static async Task<T> WaitWithCancelCore<T>(Task<T> task, CancellationToken token, Action cancel)
        {
            using (token.Register(cancel))
            {
                return await task.WaitAsync(token).ConfigureAwait(false);
            }
        }
    }

    // Only the fake WinRT IAsyncAction/IAsyncOperation types expose .AsTask().
    // Real .NET Task/Task<T> (including OpenStreamForRead/WriteAsync) must not.
    public static class WindowsRuntimeAsyncExtensions
    {
        public static Task AsTask(this global::Windows.Foundation.IAsyncAction action) =>
            action.Task ?? Task.CompletedTask;
        public static Task<T> AsTask<T>(this global::Windows.Foundation.IAsyncOperation<T> operation) =>
            operation.Task;
        public static Task AsTask(this global::Windows.Foundation.IAsyncAction action, CancellationToken token) =>
            AsyncSubstitutes.WaitWithCancel(action.Task, token);
        public static Task<T> AsTask<T>(this global::Windows.Foundation.IAsyncOperation<T> operation, CancellationToken token) =>
            AsyncSubstitutes.WaitWithCancel(operation.Task, token);
        public static global::System.Runtime.CompilerServices.TaskAwaiter GetAwaiter(this global::Windows.Foundation.IAsyncAction action) =>
            (action.Task ?? Task.CompletedTask).GetAwaiter();
        public static global::System.Runtime.CompilerServices.TaskAwaiter<T> GetAwaiter<T>(this global::Windows.Foundation.IAsyncOperation<T> operation) =>
            operation.Task.GetAwaiter();
    }
}
namespace System.IO
{
    // Test-only interactive network stream. Reads block until the test appends
    // bytes, ends the stream, or cancels; this models a healthy long-lived IMAP
    // IDLE read without depending on wall-clock timeouts.
    public sealed class ScriptedStream : Stream
    {
        private sealed class Waiter
        {
            public byte[] Buffer;
            public int Offset;
            public int Count;
            public readonly TaskCompletionSource<int> Completion =
                new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            public CancellationTokenRegistration Registration;
            public bool Done;
        }

        private readonly object sync = new object();
        private readonly Queue<byte> data = new Queue<byte>();
        private readonly List<Waiter> waiters = new List<Waiter>();
        private bool ended;
        private bool disposed;

        public ScriptedStream(string initial = "")
        {
            Append(initial);
        }

        public int ReadCallCount { get; private set; }

        public void Append(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            AppendBytes(global::System.Text.Encoding.UTF8.GetBytes(text));
        }

        public void AppendBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return;
            lock (sync)
            {
                if (disposed) throw new ObjectDisposedException(nameof(ScriptedStream));
                for (int i = 0; i < bytes.Length; i++) data.Enqueue(bytes[i]);
                PumpLocked();
            }
        }

        public void End()
        {
            lock (sync)
            {
                ended = true;
                PumpLocked();
            }
        }

        private void PumpLocked()
        {
            for (int i = 0; i < waiters.Count;)
            {
                var waiter = waiters[i];
                if (waiter.Done) { waiters.RemoveAt(i); continue; }
                if (data.Count > 0)
                {
                    int count = Math.Min(waiter.Count, data.Count);
                    for (int n = 0; n < count; n++)
                        waiter.Buffer[waiter.Offset + n] = data.Dequeue();
                    waiter.Done = true;
                    waiters.RemoveAt(i);
                    waiter.Completion.TrySetResult(count);
                    continue;
                }
                if (ended || disposed)
                {
                    waiter.Done = true;
                    waiters.RemoveAt(i);
                    waiter.Completion.TrySetResult(0);
                    continue;
                }
                i++;
            }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count,
            CancellationToken cancellationToken)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            if (offset < 0 || count < 0 || offset + count > buffer.Length)
                throw new ArgumentOutOfRangeException(nameof(count));
            if (count == 0) return Task.FromResult(0);
            lock (sync) ReadCallCount++;
            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled<int>(cancellationToken);

            Waiter waiter;
            lock (sync)
            {
                if (data.Count > 0)
                {
                    int n = Math.Min(count, data.Count);
                    for (int i = 0; i < n; i++) buffer[offset + i] = data.Dequeue();
                    return Task.FromResult(n);
                }
                if (ended || disposed) return Task.FromResult(0);
                waiter = new Waiter
                {
                    Buffer = buffer,
                    Offset = offset,
                    Count = count
                };
                waiters.Add(waiter);
            }

            if (cancellationToken.CanBeCanceled)
            {
                waiter.Registration = cancellationToken.Register(() =>
                {
                    lock (sync)
                    {
                        if (waiter.Done) return;
                        waiter.Done = true;
                        waiters.Remove(waiter);
                        waiter.Completion.TrySetCanceled();
                    }
                });
                lock (sync)
                {
                    if (waiter.Done)
                    {
                        try { waiter.Registration.Dispose(); }
                        catch (Exception) { }
                    }
                }
            }
            return waiter.Completion.Task;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            lock (sync)
            {
                if (data.Count > 0)
                {
                    int n = Math.Min(count, data.Count);
                    for (int i = 0; i < n; i++) buffer[offset + i] = data.Dequeue();
                    return n;
                }
                return 0;
            }
        }

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
        public override void Flush() { }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (sync)
                {
                    disposed = true;
                    PumpLocked();
                }
            }
            base.Dispose(disposing);
        }
    }
}
namespace System.IO
{
    internal static class StreamSubstitutes
    {
        internal static int DisposedWriteStreams;

        private sealed class WriteStreamWrapper : Stream
        {
            private readonly Stream inner;
            private bool disposed;
            internal WriteStreamWrapper(Stream inner) { this.inner = inner; }
            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => !disposed;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { if (disposed) throw new ObjectDisposedException(nameof(WriteStreamWrapper)); inner.Flush(); }
            public override Task FlushAsync(CancellationToken cancellationToken)
            { if (disposed) throw new ObjectDisposedException(nameof(WriteStreamWrapper)); return inner.FlushAsync(cancellationToken); }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count)
            { if (disposed) throw new ObjectDisposedException(nameof(WriteStreamWrapper)); inner.Write(buffer, offset, count); }
            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            { if (disposed) throw new ObjectDisposedException(nameof(WriteStreamWrapper)); return inner.WriteAsync(buffer, offset, count, cancellationToken); }
            protected override void Dispose(bool disposing)
            {
                if (disposing && !disposed) { disposed = true; DisposedWriteStreams++; }
                // WinRT's managed wrapper is disposed without disposing the raw
                // StreamSocket whose ownership was transferred.
                base.Dispose(disposing);
            }
        }

        public static Stream AsStreamForWrite(this Stream stream) => new WriteStreamWrapper(stream);
        public static async Task<Stream> OpenStreamForReadAsync(this global::Windows.Storage.StorageFile file)
        {
            var hook = global::Windows.Storage.StorageFile.BeforeOpenReadAsync;
            if (hook != null) await hook(file);
            return new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        public static Task<Stream> OpenStreamForWriteAsync(this global::Windows.Storage.StorageFile file) =>
            Task.FromResult<Stream>(new FileStream(file.Path, FileMode.Create, FileAccess.Write, FileShare.None));
    }
}
namespace Windows.Networking
{
    public sealed class HostName { public HostName(string value) { } }
}
namespace Windows.Networking.Connectivity
{
    public enum NetworkConnectivityLevel { None, LocalAccess, ConstrainedInternetAccess, InternetAccess }
    public sealed class ConnectionProfile
    {
        private readonly NetworkConnectivityLevel level;
        internal ConnectionProfile(NetworkConnectivityLevel level) { this.level = level; }
        public NetworkConnectivityLevel GetNetworkConnectivityLevel() => level;
    }
    public static class NetworkInformation
    {
        public static NetworkConnectivityLevel ConnectivityLevel = NetworkConnectivityLevel.InternetAccess;
        public static bool HasConnectionProfile = true;
        public static ConnectionProfile GetInternetConnectionProfile() => HasConnectionProfile
            ? new ConnectionProfile(ConnectivityLevel) : null;
        public static void ResetForTests()
        {
            ConnectivityLevel = NetworkConnectivityLevel.InternetAccess;
            HasConnectionProfile = true;
        }
    }
}
namespace Windows.Networking.Sockets
{
    public enum SocketProtectionLevel { Tls12 }

    public enum SocketActivityConnectedStandbyAction
    {
        DoNotWake = 0,
        Wake = 1
    }

    public enum SocketActivityKind
    {
        None = 0,
        StreamSocketListener = 1,
        DatagramSocket = 2,
        StreamSocket = 3
    }

    public enum SocketActivityTriggerReason
    {
        None = 0,
        SocketActivity = 1,
        ConnectionAccepted = 2,
        KeepAliveTimerExpired = 3,
        SocketClosed = 4
    }

    public sealed class SocketActivityContext
    {
        public SocketActivityContext(Windows.Storage.Streams.IBuffer data) { Data = data; }
        public Windows.Storage.Streams.IBuffer Data { get; }
    }

    public sealed class SocketActivityInformation
    {
        private static readonly Dictionary<string, SocketActivityInformation> Sockets =
            new Dictionary<string, SocketActivityInformation>(StringComparer.Ordinal);

        public static IReadOnlyDictionary<string, SocketActivityInformation> AllSockets => Sockets;

        public string Id { get; internal set; }
        public Guid TaskId { get; internal set; }
        public SocketActivityKind SocketKind { get; internal set; }
        public SocketActivityContext Context { get; internal set; }

        public Windows.Networking.Sockets.StreamSocket StreamSocket
        {
            get
            {
                lock (Sockets)
                {
                    if (Id != null) Sockets.Remove(Id);
                    if (RawSocket != null) RawSocket.MarkReclaimed();
                    return RawSocket;
                }
            }
        }

        public object DatagramSocket => null;
        public object StreamSocketListener => null;
        internal StreamSocket RawSocket;

        internal static void Publish(StreamSocket socket, string id, Guid taskId,
            SocketActivityContext context)
        {
            if (socket == null || string.IsNullOrEmpty(id)) return;
            lock (Sockets)
            {
                var keys = new List<string>();
                foreach (var pair in Sockets)
                    if (ReferenceEquals(pair.Value.RawSocket, socket)) keys.Add(pair.Key);
                for (int i = 0; i < keys.Count; i++) Sockets.Remove(keys[i]);
                Sockets[id] = new SocketActivityInformation
                {
                    Id = id,
                    TaskId = taskId,
                    SocketKind = SocketActivityKind.StreamSocket,
                    Context = context,
                    RawSocket = socket
                };
            }
        }

        public static SocketActivityInformation AddForTests(string id, Guid taskId,
            SocketActivityKind kind, SocketActivityContext context, StreamSocket socket)
        {
            var info = new SocketActivityInformation
            {
                Id = id,
                TaskId = taskId,
                SocketKind = kind,
                Context = context,
                RawSocket = socket
            };
            if (!string.IsNullOrEmpty(id))
            {
                lock (Sockets) Sockets[id] = info;
            }
            return info;
        }

        internal static void RemoveSocket(StreamSocket socket)
        {
            if (socket == null) return;
            lock (Sockets)
            {
                var keys = new List<string>();
                foreach (var pair in Sockets)
                    if (ReferenceEquals(pair.Value.RawSocket, socket)) keys.Add(pair.Key);
                for (int i = 0; i < keys.Count; i++) Sockets.Remove(keys[i]);
            }
        }

        public static void ResetForTests()
        {
            lock (Sockets) Sockets.Clear();
        }
    }

    public sealed class SocketActivityTriggerDetails
    {
        public SocketActivityTriggerDetails(SocketActivityTriggerReason reason,
            SocketActivityInformation socketInformation)
        {
            Reason = reason;
            SocketInformation = socketInformation;
        }
        public SocketActivityTriggerReason Reason { get; }
        public SocketActivityInformation SocketInformation { get; }
    }

    public sealed class StreamSocket : IDisposable
    {
        public static readonly Queue<byte[]> Replies = new Queue<byte[]>();
        public static readonly Queue<Stream> ScriptedInputs = new Queue<Stream>();
        public static readonly List<StreamSocket> Connections = new List<StreamSocket>();
        public static int DelayMilliseconds;
        public static Func<StreamSocket, Task> ConnectedAsync;

        // Broker failure injection for ReleaseChecks.
        public static bool RejectWakeStandby;
        public static bool RejectDoNotWakeStandby;
        public static bool ThrowOnEnableTransferOwnership;
        public static bool ThrowOnTransferOwnership;
        public static int WakeEnableAttempts;
        public static int DoNotWakeEnableAttempts;
        public static int TransferOwnershipAttempts;
        public static int CancelledBeforeTransferFailures;

        public Stream InputStream { get; private set; }
        public Stream OutputStream { get; } = new MemoryStream();
        public string Written { get; private set; }
        public string CurrentWritten =>
            global::System.Text.Encoding.UTF8.GetString(((MemoryStream)OutputStream).ToArray());
        public bool IsDisposed { get; private set; }
        public bool Connected { get; private set; }
        public bool OwnershipEnabled { get; private set; }
        public Guid OwnershipTaskId { get; private set; }
        public SocketActivityConnectedStandbyAction? OwnershipAction { get; private set; }
        public readonly List<SocketActivityConnectedStandbyAction> OwnershipActions =
            new List<SocketActivityConnectedStandbyAction>();
        public int CancelIOCount;
        public int TransferCount;
        public string LastTransferId { get; private set; }
        public SocketActivityContext LastTransferContext { get; private set; }
        public TimeSpan LastTransferKeepAlive { get; private set; }
        public bool TransferredWithoutCancel { get; private set; }
        public bool IsOwnedByBroker { get; private set; }
        public int PostTransferAccesses;

        private async Task ConnectCoreAsync()
        {
            if (DelayMilliseconds > 0) await Task.Delay(DelayMilliseconds);
            if (IsDisposed) throw new ObjectDisposedException(nameof(StreamSocket));
            if (ScriptedInputs.Count > 0) InputStream = ScriptedInputs.Dequeue();
            else InputStream = new MemoryStream(Replies.Dequeue());
            Connected = true;
            Connections.Add(this);
            var hook = ConnectedAsync;
            if (hook != null) await hook(this);
        }

        public global::Windows.Foundation.IAsyncAction ConnectAsync(Windows.Networking.HostName name, string port,
            SocketProtectionLevel protection)
        {
            if (IsOwnedByBroker) PostTransferAccesses++;
            return new global::Windows.Foundation.AsyncAction(ConnectCoreAsync());
        }

        public void EnableTransferOwnership(Guid taskId,
            SocketActivityConnectedStandbyAction standbyAction)
        {
            if (Connected)
                throw new InvalidOperationException(
                    "EnableTransferOwnership must be called before ConnectAsync.");
            if (ThrowOnEnableTransferOwnership)
                throw new global::System.Runtime.InteropServices.COMException(
                    "Simulated EnableTransferOwnership failure", unchecked((int)0x80070490));
            if (standbyAction == SocketActivityConnectedStandbyAction.Wake)
            {
                WakeEnableAttempts++;
                if (RejectWakeStandby)
                    throw new global::System.Runtime.InteropServices.COMException(
                        "Wake from low power unsupported", unchecked((int)0x80070490));
            }
            else
            {
                DoNotWakeEnableAttempts++;
                if (RejectDoNotWakeStandby)
                    throw new global::System.Runtime.InteropServices.COMException(
                        "Connected standby transfer unsupported", unchecked((int)0x80070490));
            }
            OwnershipEnabled = true;
            OwnershipTaskId = taskId;
            OwnershipAction = standbyAction;
            OwnershipActions.Add(standbyAction);
        }

        public void DisableTransferOwnership()
        {
            OwnershipEnabled = false;
        }

        public Task CancelIoCompletion = Task.CompletedTask;
        public global::Windows.Foundation.IAsyncAction CancelIOAsync()
        {
            if (IsOwnedByBroker) PostTransferAccesses++;
            CancelIOCount++;
            return new global::Windows.Foundation.AsyncAction(CancelIoCompletion);
        }

        public void TransferOwnership(string socketId)
        {
            TransferOwnershipCore(socketId, null, TimeSpan.Zero);
        }

        public void TransferOwnership(string socketId, SocketActivityContext context,
            TimeSpan expiration)
        {
            TransferOwnershipCore(socketId, context, expiration);
        }

        public bool ClosedOnTransfer;
        private void TransferOwnershipCore(string socketId, SocketActivityContext context,
            TimeSpan expiration)
        {
            TransferOwnershipAttempts++;
            if (ClosedOnTransfer)
                throw new global::System.Runtime.InteropServices.COMException(
                    "Closed WinRT socket", unchecked((int)0x80000013));
            if (IsOwnedByBroker) PostTransferAccesses++;
            if (IsDisposed) throw new ObjectDisposedException(nameof(StreamSocket));
            if (ThrowOnTransferOwnership)
                throw new global::System.Runtime.InteropServices.COMException(
                    "Simulated TransferOwnership failure", unchecked((int)0x80070490));
            if (!OwnershipEnabled)
                throw new InvalidOperationException("EnableTransferOwnership was not called before connect.");
            if (CancelIOCount == 0) TransferredWithoutCancel = true;
            TransferCount++;
            LastTransferId = socketId;
            LastTransferContext = context;
            LastTransferKeepAlive = expiration;
            IsOwnedByBroker = true;
            SocketActivityInformation.Publish(this, socketId, OwnershipTaskId, context);
        }

        internal void MarkReclaimed()
        {
            IsOwnedByBroker = false;
        }

        public void Dispose()
        {
            if (IsDisposed) return;
            if (IsOwnedByBroker) PostTransferAccesses++;
            IsDisposed = true;
            IsOwnedByBroker = false;
            SocketActivityInformation.RemoveSocket(this);
            Written = global::System.Text.Encoding.UTF8.GetString(((MemoryStream)OutputStream).ToArray());
            InputStream?.Dispose(); OutputStream.Dispose();
        }

        public static void ResetOwnershipForTests()
        {
            RejectWakeStandby = false;
            RejectDoNotWakeStandby = false;
            ThrowOnEnableTransferOwnership = false;
            ThrowOnTransferOwnership = false;
            WakeEnableAttempts = 0;
            DoNotWakeEnableAttempts = 0;
            TransferOwnershipAttempts = 0;
            CancelledBeforeTransferFailures = 0;
            ScriptedInputs.Clear();
            SocketActivityInformation.ResetForTests();
        }
    }
}
namespace Windows.Storage.Streams
{
    public enum InputStreamOptions { Partial }

    public interface IBuffer { uint Length { get; } }

    internal sealed class BufferImpl : IBuffer
    {
        internal readonly byte[] Bytes;
        internal BufferImpl(byte[] bytes) { Bytes = bytes ?? new byte[0]; }
        public uint Length => (uint)Bytes.Length;
    }

    public sealed class DataWriter : IDisposable
    {
        private readonly global::System.IO.Stream target;
        private readonly MemoryStream pending = new MemoryStream();
        private bool detached, disposed;

        public DataWriter() { }
        public DataWriter(Stream output) { target = output; }
        public global::Windows.Foundation.IAsyncOperation<bool> FlushAsync()
        {
            target?.Flush();
            return new global::Windows.Foundation.AsyncOperation<bool>(Task.FromResult(true));
        }
        public DataWriter(IOutputStream output) { target = output?.Stream; }

        public void WriteBytes(byte[] value)
        {
            if (value != null && value.Length > 0) pending.Write(value, 0, value.Length);
        }

        public global::Windows.Foundation.IAsyncOperation<uint> StoreAsync()
        {
            if (disposed) throw new ObjectDisposedException(nameof(DataWriter));
            uint written = (uint)pending.Length;
            if (target != null && pending.Length > 0)
            {
                byte[] bytes = pending.ToArray();
                target.Write(bytes, 0, bytes.Length);
                target.Flush();
            }
            pending.SetLength(0);
            return new global::Windows.Foundation.AsyncOperation<uint>(Task.FromResult(written));
        }

        public IBuffer DetachBuffer()
        {
            var bytes = pending.ToArray();
            return new BufferImpl(bytes);
        }

        // Mirrors WinRT: a detached writer leaves its target stream open.
        public void DetachStream() { detached = true; }

        public static int DisposeCount;
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            DisposeCount++;
            pending.Dispose();
            if (detached) return;
            try { target?.Dispose(); }
            catch (Exception) { }
        }
    }

    public sealed class DataReader : IDisposable
    {
        private readonly Stream source;
        private readonly byte[] bufferBytes;
        private int bufferOffset;
        private byte[] pending;
        private CancellationTokenSource activeRead;
        private bool detached, disposed;

        public DataReader(Stream source) { this.source = source; }
        private DataReader(IBuffer buffer)
        {
            bufferBytes = ((BufferImpl)buffer).Bytes;
        }
        public static DataReader FromBuffer(IBuffer buffer) =>
            new DataReader(buffer ?? new BufferImpl(new byte[0]));
        public InputStreamOptions InputStreamOptions { get; set; }

        public global::Windows.Foundation.IAsyncOperation<uint> LoadAsync(uint count)
        {
            if (disposed) throw new ObjectDisposedException(nameof(DataReader));
            if (bufferBytes != null) throw new InvalidOperationException("Buffer readers use ReadBytes.");
            try { activeRead?.Dispose(); }
            catch (Exception) { }
            var cts = new CancellationTokenSource();
            activeRead = cts;
            var task = LoadCoreAsync(count, cts.Token);
            int owner = 0;
            AsyncSubstitutes.RegisterCancellation(task, () =>
            {
                if (Interlocked.Exchange(ref owner, 1) == 0)
                {
                    try { cts.Cancel(); }
                    catch (Exception) { }
                }
            });
            return new global::Windows.Foundation.AsyncOperation<uint>(task);
        }

        private async Task<uint> LoadCoreAsync(uint count, CancellationToken token)
        {
            if (count == 0) { pending = new byte[0]; return 0; }
            var request = new byte[count];
            int read = await source.ReadAsync(request, 0, request.Length, token).ConfigureAwait(false);
            if (read <= 0)
            {
                pending = new byte[0];
                return 0;
            }
            if (read == request.Length)
            {
                pending = request;
            }
            else
            {
                pending = new byte[read];
                Buffer.BlockCopy(request, 0, pending, 0, read);
            }
            return (uint)read;
        }

        public void ReadBytes(byte[] bytes)
        {
            if (bytes == null) return;
            if (bufferBytes != null)
            {
                int copy = Math.Min(bytes.Length, bufferBytes.Length - bufferOffset);
                if (copy > 0) Buffer.BlockCopy(bufferBytes, bufferOffset, bytes, 0, copy);
                bufferOffset += copy;
                return;
            }
            int length = Math.Min(bytes.Length, pending == null ? 0 : pending.Length);
            if (length > 0) Buffer.BlockCopy(pending, 0, bytes, 0, length);
        }

        // Mirrors WinRT ownership: only a detached reader leaves the socket's
        // input stream open when the reader is disposed.
        public void DetachStream() { detached = true; }

        public static int DisposeCount;
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            DisposeCount++;
            try { activeRead?.Cancel(); }
            catch (Exception) { }
            try { activeRead?.Dispose(); }
            catch (Exception) { }
            activeRead = null;
            if (!detached) source?.Dispose();
        }
    }
}
namespace Windows.Security.Credentials
{
    public sealed class PasswordCredential
    {
        public string Resource, UserName, Password;
        public PasswordCredential(string resource, string userName, string password)
        { Resource = resource; UserName = userName; Password = password; }
        public void RetrievePassword()
        {
            var fail = PasswordVault.RetrievePasswordFailure;
            if (fail != null && fail(this))
                throw new UnauthorizedAccessException("Simulated PasswordVault.RetrievePassword failure");
        }
    }
    public sealed class PasswordVault
    {
        public static readonly List<PasswordCredential> Entries = new List<PasswordCredential>();
        // Optional failure injection: return true to make Remove throw like the
        // real vault does when a credential cannot be deleted.
        public static Func<PasswordCredential, bool> RemoveFailure;
        // Optional failure injections for ReleaseChecks: an authoritative
        // RetrieveAll outage (any exception other than the empty-locker
        // HRESULT 0x80070490) and per-entry secret retrieval failures where
        // the credential name stays readable.
        public static Func<Exception> RetrieveAllFailure;
        public static Func<PasswordCredential, bool> RetrievePasswordFailure;
        public IReadOnlyList<PasswordCredential> RetrieveAll()
        {
            var fail = RetrieveAllFailure;
            if (fail != null)
            {
                Exception error = fail();
                if (error != null) throw error;
            }
            if (Entries.Count == 0) throw new global::System.Runtime.InteropServices.COMException("Empty vault", unchecked((int)0x80070490));
            return Entries.ToArray();
        }
        public void Add(PasswordCredential value)
        {
            if (value == null) return;
            for (int i = 0; i < Entries.Count; i++)
            {
                if (string.Equals(Entries[i].Resource, value.Resource, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Entries[i].UserName, value.UserName, StringComparison.OrdinalIgnoreCase))
                {
                    Entries[i] = value;
                    return;
                }
            }
            Entries.Add(value);
        }
        public void Remove(PasswordCredential value)
        {
            if (value == null) return;
            var fail = RemoveFailure;
            if (fail != null && fail(value)) throw new UnauthorizedAccessException("Simulated PasswordVault.Remove failure");
            // Model the supplied credential instance, not every entry sharing
            // its resource/user name. Primary and legacy duplicates must be
            // removed (and can fail) independently by the production loops.
            for (int i = Entries.Count - 1; i >= 0; i--)
                if (ReferenceEquals(Entries[i], value)) Entries.RemoveAt(i);
        }
    }
}
namespace Windows.UI.Xaml.Controls
{
    public class Pivot : FrameworkElement
    {
        internal readonly Dictionary<string, DependencyObject> Parts = new Dictionary<string, DependencyObject>();
        protected DependencyObject GetTemplateChild(string name) =>
            Parts.TryGetValue(name, out var part) ? part : null;
        protected virtual void OnApplyTemplate() { }
        internal void ApplyTemplate() => OnApplyTemplate();
    }
    public class Grid : FrameworkElement
    {
        public static int GetRow(FrameworkElement element) => element.Row;
        public List<RowDefinition> RowDefinitions { get; } = new List<RowDefinition>();
    }
    public class RowDefinition
    {
        public double MinHeight { get; set; }
        public double MaxHeight { get; set; } = double.PositiveInfinity;
    }
    public enum ContentDialogResult { None, Primary }
    public enum ContentDialogButton { None, Primary, Secondary, Close }
    // Not sealed: SignInDialog derives from ContentDialog in the app, so the
    // substitute must allow the same derivation to share its dialog rule.
    public class ContentDialog
    {
        public static ContentDialogResult NextResult = ContentDialogResult.None;
        public static ContentDialog LastShown;
        public object Title { get; set; }
        public object Content { get; set; }
        public string PrimaryButtonText { get; set; }
        public string CloseButtonText { get; set; }
        public ContentDialogButton DefaultButton { get; set; }
        public object DataContext { get; set; }

        // UWP shows at most one ContentDialog: a second ShowAsync while
        // another is still open throws. HoldNextShow models the open window
        // of the next ShowAsync (the app awaiting it, including the async
        // Hide() closure); ReleaseShow completes that ShowAsync.
        private static bool HoldArmed;
        private static TaskCompletionSource<ContentDialogResult> Held;
        private static ContentDialogResult HeldResult;
        public static void HoldNextShow() { HoldArmed = true; }
        public static void ReleaseShow()
        {
            var held = Held;
            Held = null;
            if (held != null) held.TrySetResult(HeldResult);
        }
        public static void ResetShow() { HoldArmed = false; Held = null; }

        public void Hide()
        {
            // Hide only starts closure on UWP; a held ShowAsync completes
            // when the test releases it. Nothing else to model here.
        }

        internal Task<ContentDialogResult> ShowAsyncCore(ContentDialogResult result)
        {
            if (Held != null)
                throw new InvalidOperationException("A ContentDialog is already open");
            LastShown = this;
            if (HoldArmed)
            {
                HoldArmed = false;
                HeldResult = result;
                Held = new TaskCompletionSource<ContentDialogResult>();
                return Held.Task;
            }
            return Task.FromResult(result);
        }

        public Task<ContentDialogResult> ShowAsync() => ShowAsyncCore(NextResult);
    }
    public sealed class ItemClickEventArgs : EventArgs { public object ClickedItem { get; set; } }
    public enum Symbol { ReportHacked, Mail, Send, Edit, Delete, People, Tag, Important, Message }
}
namespace GmailMobile.Views
{
    // Like the real dialog, the sign-in prompt is a ContentDialog: it shares
    // the substitute's one-open-dialog rule so a nested ShowAsync cannot hide
    // behind the AccountDialog closure.
    public sealed class SignInDialog : Windows.UI.Xaml.Controls.ContentDialog
    {
        public static string NextAddress = "me@example.com", NextSecret = "abcdefghijklmnop";
        public static new Windows.UI.Xaml.Controls.ContentDialogResult NextResult =
            Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
        public static int ShowCount;
        public string Address => NextAddress;
        public string Secret => NextSecret;
        public void ClearSecret() { }
        public new Task<Windows.UI.Xaml.Controls.ContentDialogResult> ShowAsync()
        {
            var task = ShowAsyncCore(NextResult); // throws while another dialog is open
            ShowCount++;
            return task;
        }
    }

    // Test-side part of AccountDialog standing in for the XAML compiler's
    // generated .g.cs: the named control field, its event wiring, and tap
    // drivers that reach the private handlers exactly like a user tap would.
    public sealed partial class AccountDialog
    {
        private readonly Windows.UI.Xaml.Controls.ListView AccountList =
            new Windows.UI.Xaml.Controls.ListView();

        private void InitializeComponent()
        {
            AccountList.ItemClick += AccountList_ItemClick;
        }

        internal void SimulateAccountTap(GmailMobile.Services.SavedAccountSummary account) =>
            AccountList_ItemClick(this,
                new Windows.UI.Xaml.Controls.ItemClickEventArgs { ClickedItem = account });

        internal void SimulateAddTap() =>
            AddAccountButton_Click(this, new Windows.UI.Xaml.RoutedEventArgs());

        internal void SimulateSignOutTap() =>
            SignOutButton_Click(this, new Windows.UI.Xaml.RoutedEventArgs());
    }
}
namespace Windows.UI
{
    public struct Color { public static Color FromArgb(byte a, byte r, byte g, byte b) => new Color(); }
}
namespace Windows.UI.Xaml.Media
{
    public class Brush { }
    public class SolidColorBrush : Brush { public SolidColorBrush(Windows.UI.Color color) { } }
}
namespace Windows.System.UserProfile
{
    public static class GlobalizationPreferences { public static IReadOnlyList<string> Languages => new[] { "en-US" }; }
}
namespace Windows.Storage
{
    public enum NameCollisionOption { ReplaceExisting, GenerateUniqueName }
    public enum CreationCollisionOption { ReplaceExisting, GenerateUniqueName, OpenIfExists, FailIfExists }
    public enum FileAccessMode { Read, ReadWrite }
    public interface IStorageItem { string Path { get; } global::Windows.Foundation.IAsyncAction DeleteAsync(); }
    public sealed class ApplicationData
    {
        public static ApplicationData Current { get; } = new ApplicationData();
        public StorageFolder TemporaryFolder { get; } = new StorageFolder(global::System.IO.Path.Combine(global::System.IO.Path.GetTempPath(), "gmail-release-checks-" + Guid.NewGuid().ToString("N")));
        public StorageFolder LocalFolder => TemporaryFolder;
        public StorageFolder LocalCacheFolder { get; }
        public ApplicationDataContainer LocalSettings { get; } = new ApplicationDataContainer();
        public ApplicationData()
        {
            LocalCacheFolder = new StorageFolder(global::System.IO.Path.Combine(TemporaryFolder.Path, "local-cache"));
        }
    }
    public sealed class SettingsValues : Dictionary<string, object>
    {
        public new object this[string key]
        {
            get
            {
                if (ApplicationDataContainer.FailReads || (ApplicationDataContainer.FailCursorReads && key.StartsWith("mail_sync_state_")))
                    throw new IOException("Simulated LocalSettings read failure");
                return base[key];
            }
            set
            {
                if (ApplicationDataContainer.FailWrites)
                    throw new IOException("Simulated LocalSettings write failure");
                base[key] = value;
            }
        }
        public new bool ContainsKey(string key)
        {
            if (ApplicationDataContainer.FailReads || (ApplicationDataContainer.FailCursorReads && key.StartsWith("mail_sync_state_")))
                throw new IOException("Simulated LocalSettings read failure");
            return base.ContainsKey(key);
        }
    }
    public sealed class ApplicationDataContainer
    {
        public static bool FailWrites;
        public static bool FailReads;
        public static bool FailCursorReads;
        public SettingsValues Values { get; } = new SettingsValues();
    }
    public sealed class BasicProperties { public DateTimeOffset DateModified { get; set; } public ulong Size { get; set; } }
    public sealed class StorageFolder : IStorageItem
    {
        public static Func<Task> BeforeGetFilesAsync;
        public static Action BeforePathAccess;
        private readonly string path;
        public string Path
        {
            get
            {
                BeforePathAccess?.Invoke();
                return path;
            }
        }
        public string Name => global::System.IO.Path.GetFileName(Path);
        public StorageFolder(string path) { this.path = path; Directory.CreateDirectory(path); }
        public global::Windows.Foundation.IAsyncOperation<StorageFolder> CreateFolderAsync(string name) =>
            new global::Windows.Foundation.AsyncOperation<StorageFolder>(
                Task.FromResult(new StorageFolder(global::System.IO.Path.Combine(Path, name))));
        public global::Windows.Foundation.IAsyncOperation<IReadOnlyList<StorageFolder>> GetFoldersAsync() =>
            new global::Windows.Foundation.AsyncOperation<IReadOnlyList<StorageFolder>>(
                Task.FromResult<IReadOnlyList<StorageFolder>>(Directory.GetDirectories(Path).Select(p => new StorageFolder(p)).ToArray()));
        public global::Windows.Foundation.IAsyncOperation<StorageFile> CreateFileAsync(string name, CreationCollisionOption option)
        {
            string path = global::System.IO.Path.Combine(Path, name);
            if (option == CreationCollisionOption.GenerateUniqueName && File.Exists(path))
                path = global::System.IO.Path.Combine(Path, global::System.IO.Path.GetFileNameWithoutExtension(name) + "-" + Guid.NewGuid().ToString("N") + global::System.IO.Path.GetExtension(name));
            if (option == CreationCollisionOption.FailIfExists && File.Exists(path)) throw new IOException("File exists");
            if (option == CreationCollisionOption.ReplaceExisting || !File.Exists(path))
                using (File.Create(path)) { }
            return new global::Windows.Foundation.AsyncOperation<StorageFile>(Task.FromResult(new StorageFile(path)));
        }
        public global::Windows.Foundation.IAsyncOperation<IStorageItem> TryGetItemAsync(string name)
        {
            string path = global::System.IO.Path.Combine(Path, name);
            return new global::Windows.Foundation.AsyncOperation<IStorageItem>(
                Task.FromResult<IStorageItem>(File.Exists(path) ? new StorageFile(path) : null));
        }
        public global::Windows.Foundation.IAsyncOperation<StorageFile> GetFileAsync(string name)
        {
            string path = global::System.IO.Path.Combine(Path, name);
            if (!File.Exists(path)) throw new FileNotFoundException("File not found", path);
            return new global::Windows.Foundation.AsyncOperation<StorageFile>(Task.FromResult(new StorageFile(path)));
        }
        public global::Windows.Foundation.IAsyncOperation<IReadOnlyList<StorageFile>> GetFilesAsync() =>
            new global::Windows.Foundation.AsyncOperation<IReadOnlyList<StorageFile>>(GetFilesCoreAsync());
        private async Task<IReadOnlyList<StorageFile>> GetFilesCoreAsync()
        {
            var hook = BeforeGetFilesAsync;
            if (hook != null) await hook();
            return Directory.GetFiles(Path).Select(path => new StorageFile(path)).ToArray();
        }
        public global::Windows.Foundation.IAsyncOperation<BasicProperties> GetBasicPropertiesAsync() =>
            new global::Windows.Foundation.AsyncOperation<BasicProperties>(
                Task.FromResult(new BasicProperties
                {
                    DateModified = Directory.GetLastWriteTimeUtc(Path),
                    Size = (ulong)new FileInfo(Path).Length
                }));
        public static Func<StorageFolder, Task> BeforeDeleteAsync;
        public global::Windows.Foundation.IAsyncAction DeleteAsync() =>
            new global::Windows.Foundation.AsyncAction(DeleteCoreAsync());
        private async Task DeleteCoreAsync()
        {
            var hook = BeforeDeleteAsync;
            if (hook != null) await hook(this);
            Directory.Delete(Path, true);
        }
    }
    public sealed class StorageFile : IStorageItem
    {
        public string Path { get; }
        public string Name => global::System.IO.Path.GetFileName(Path);
        public string ContentType { get; set; } = "application/octet-stream";
        // Test-only failure injection. Failure happens before replacement, as a
        // real atomic StorageFile operation must leave the destination intact.
        public static bool FailCopyAndReplace;
        public static Func<StorageFile, Task> BeforeOpenReadAsync;
        public static Func<StorageFile, Task> BeforeCopyAndReplaceAsync;
        public static Func<StorageFile, Task> BeforeDeleteAsync;
        public static Func<StorageFile, ulong?> SizeOverride;
        public StorageFile(string path) { Path = path; }
        public static global::Windows.Foundation.IAsyncOperation<StorageFile> GetFileFromPathAsync(string path) =>
            new global::Windows.Foundation.AsyncOperation<StorageFile>(Task.FromResult(new StorageFile(path)));
        public global::Windows.Foundation.IAsyncOperation<Windows.Storage.Streams.IRandomAccessStream> OpenAsync(FileAccessMode accessMode) =>
            new global::Windows.Foundation.AsyncOperation<Windows.Storage.Streams.IRandomAccessStream>(
                Task.FromResult<Windows.Storage.Streams.IRandomAccessStream>(
                    new Windows.Storage.Streams.FileRandomAccessStream(Path)));
        public global::Windows.Foundation.IAsyncAction CopyAndReplaceAsync(StorageFile target) =>
            new global::Windows.Foundation.AsyncAction(CopyAndReplaceCoreAsync(target));
        private async Task CopyAndReplaceCoreAsync(StorageFile target)
        {
            var hook = BeforeCopyAndReplaceAsync;
            if (hook != null) await hook(this);
            if (FailCopyAndReplace) throw new IOException("Simulated atomic replacement failure");
            // WinRT CopyAndReplaceAsync copies the source; unlike File.Move it
            // leaves the temporary source for the caller to delete.
            File.Copy(Path, target.Path, true);
        }
        public global::Windows.Foundation.IAsyncOperation<StorageFile> CopyAsync(StorageFolder folder, string name, NameCollisionOption option)
        {
            string target = global::System.IO.Path.Combine(folder.Path, name); File.Copy(Path, target);
            return new global::Windows.Foundation.AsyncOperation<StorageFile>(Task.FromResult(new StorageFile(target)));
        }
        public global::Windows.Foundation.IAsyncAction DeleteAsync() =>
            new global::Windows.Foundation.AsyncAction(DeleteCoreAsync());
        private async Task DeleteCoreAsync()
        {
            var hook = BeforeDeleteAsync;
            if (hook != null) await hook(this);
            File.Delete(Path);
        }
        public global::Windows.Foundation.IAsyncOperation<BasicProperties> GetBasicPropertiesAsync()
        {
            ulong? overridden = SizeOverride?.Invoke(this);
            ulong size = overridden ?? (ulong)new FileInfo(Path).Length;
            return new global::Windows.Foundation.AsyncOperation<BasicProperties>(
                Task.FromResult(new BasicProperties
                {
                    DateModified = File.GetLastWriteTimeUtc(Path),
                    Size = size
                }));
        }
    }
}
namespace Windows.Storage.Pickers
{
    public sealed class FileSavePicker
    {
        public string SuggestedFileName { get; set; }
        public Dictionary<string, IEnumerable<string>> FileTypeChoices { get; } = new Dictionary<string, IEnumerable<string>>();
        public global::Windows.Foundation.IAsyncOperation<Windows.Storage.StorageFile> PickSaveFileAsync() =>
            new global::Windows.Foundation.AsyncOperation<Windows.Storage.StorageFile>(
                Task.FromResult<Windows.Storage.StorageFile>(null));
    }
}
namespace Windows.System.Power
{
    public enum EnergySaverStatus { Disabled, Off, On }
    public static class PowerManager
    {
        public static EnergySaverStatus EnergySaverStatus { get; set; } = EnergySaverStatus.Off;
        public static void ResetForTests() { EnergySaverStatus = EnergySaverStatus.Off; }
    }
}
namespace Windows.System
{
    public sealed class LauncherOptions { public bool TreatAsUntrusted { get; set; } }
    public static class Launcher
    {
        public static global::Windows.Foundation.IAsyncOperation<bool> LaunchFileAsync(Windows.Storage.StorageFile file, LauncherOptions options) =>
            new global::Windows.Foundation.AsyncOperation<bool>(Task.FromResult(false));
        public static global::Windows.Foundation.IAsyncOperation<bool> LaunchUriAsync(Uri uri) =>
            new global::Windows.Foundation.AsyncOperation<bool>(Task.FromResult(true));
    }
}
namespace Windows.UI
{
    // Only the parts of XAML that the body presenter touches are modelled, so
    // the presenter is compiled for real instead of being syntax-parsed only.
    public static class Colors { public static Color Gray => new Color(); }
}
namespace Windows.UI.Text
{
    public enum FontStyle { Normal, Oblique, Italic }
    public enum TextDecorations { None, Underline, Strikethrough }
    public struct FontWeight { }
    public static class FontWeights
    {
        public static FontWeight Normal => new FontWeight();
        public static FontWeight SemiBold => new FontWeight();
    }
}
namespace Windows.UI.Core
{
    public enum CoreDispatcherPriority { Normal }
    public sealed class CoreDispatcher
    {
        private readonly Queue<Action> pending = new Queue<Action>();
        public bool HasThreadAccess { get; set; } = true;
        // When set, RunAsync queues the callback until Drain so tests can
        // model a background event marshalling to a busy foreground thread.
        public bool DeferRunAsync { get; set; }
        public int RunAsyncCount { get; private set; }
        public int PendingCount { get { return pending.Count; } }
        public Task RunAsync(CoreDispatcherPriority priority, Action action)
        {
            RunAsyncCount++;
            if (DeferRunAsync)
            {
                pending.Enqueue(action);
                return Task.CompletedTask;
            }
            action();
            return Task.CompletedTask;
        }
        public void Drain()
        {
            while (pending.Count > 0)
            {
                Action next = pending.Dequeue();
                next();
            }
        }
        public void ResetForTests()
        {
            HasThreadAccess = true;
            DeferRunAsync = false;
            RunAsyncCount = 0;
            pending.Clear();
        }
    }
    public sealed class CoreWindow
    {
        private static readonly CoreWindow CurrentWindow = new CoreWindow();
        public static bool ReturnNullForCurrentThread { get; set; }
        public CoreDispatcher Dispatcher { get; } = new CoreDispatcher();
        public static CoreWindow GetForCurrentThread() =>
            ReturnNullForCurrentThread ? null : CurrentWindow;
        public static void ResetForTests()
        {
            ReturnNullForCurrentThread = false;
            CurrentWindow.Dispatcher.ResetForTests();
        }
    }
}
namespace Windows.UI.Xaml
{
    public delegate void RoutedEventHandler(object sender, RoutedEventArgs e);
    public class RoutedEventArgs : EventArgs { }
    public class DependencyObject { }
    public class UIElement : DependencyObject { }
    public enum Visibility { Visible, Collapsed }
    public enum HorizontalAlignment { Left, Center, Right, Stretch }
    public class FrameworkElement : UIElement
    {
        public bool IsHitTestVisible { get; set; } = true;
        public double MinHeight { get; set; }
        internal int Row { get; set; }
        public Visibility Visibility { get; set; }
        public HorizontalAlignment HorizontalAlignment { get; set; }
        public double MaxHeight { get; set; }
#pragma warning disable 67
        public event RoutedEventHandler Unloaded;
        public event RoutedEventHandler Loaded;
        internal void RaiseLoaded() { Loaded?.Invoke(this, new RoutedEventArgs()); }
#pragma warning restore 67
        public Thickness Margin { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
    }
    public struct Thickness
    {
        public Thickness(double uniform) { }
        public Thickness(double left, double top, double right, double bottom) { }
    }
    public enum LineStackingStrategy { BlockLineHeight, MaxHeight }
    public enum TextWrapping { NoWrap, Wrap, WrapWholeWords }
    public class ResourceDictionary
    {
        private readonly Dictionary<object, object> values = new Dictionary<object, object>();
        public bool ContainsKey(object key) => values.ContainsKey(key);
        public object this[object key] { get => values[key]; set => values[key] = value; }
    }
    public class Application
    {
        public static Application Current { get; } = new Application();
        public ResourceDictionary Resources { get; } = new ResourceDictionary();
    }
}
namespace Windows.UI.Xaml.Media
{
    public class FontFamily { public string Source { get; } public FontFamily(string familyName) { Source = familyName; } }

    // Minimal native-tree stand-in. Null children and one-shot failures model
    // Pivot layout/recycling between GetChildrenCount and GetChild.
    public static class VisualTreeHelper
    {
        private static readonly Dictionary<Windows.UI.Xaml.DependencyObject, Windows.UI.Xaml.DependencyObject[]> Children =
            new Dictionary<Windows.UI.Xaml.DependencyObject, Windows.UI.Xaml.DependencyObject[]>();
        private static readonly HashSet<Windows.UI.Xaml.DependencyObject> Detached =
            new HashSet<Windows.UI.Xaml.DependencyObject>();
        internal static Exception NextChildrenCountFailure;
        internal static Exception NextGetChildFailure;

        internal static void SetChildren(Windows.UI.Xaml.DependencyObject root,
            params Windows.UI.Xaml.DependencyObject[] children)
        {
            Children[root] = children ?? new Windows.UI.Xaml.DependencyObject[0];
        }

        internal static void MarkDetached(Windows.UI.Xaml.DependencyObject root) => Detached.Add(root);

        public static int GetChildrenCount(Windows.UI.Xaml.DependencyObject root)
        {
            if (root == null) throw new NullReferenceException("Null native visual root");
            Exception failure = NextChildrenCountFailure;
            NextChildrenCountFailure = null;
            if (failure != null) throw failure;
            if (Detached.Contains(root)) throw new InvalidOperationException("Detached native visual");
            return Children.TryGetValue(root, out Windows.UI.Xaml.DependencyObject[] children) ? children.Length : 0;
        }

        public static Windows.UI.Xaml.DependencyObject GetChild(Windows.UI.Xaml.DependencyObject root, int index)
        {
            if (root == null) throw new NullReferenceException("Null native visual root");
            Exception failure = NextGetChildFailure;
            NextGetChildFailure = null;
            if (failure != null) throw failure;
            if (Detached.Contains(root)) throw new ArgumentException("Detached native visual");
            return Children[root][index];
        }

        internal static void ResetForTests()
        {
            Children.Clear();
            Detached.Clear();
            NextChildrenCountFailure = null;
            NextGetChildFailure = null;
        }
    }
}
namespace Windows.UI.Xaml.Controls
{
    public enum ScrollIntoViewAlignment { Default, Leading }

    public class ScrollViewer : Windows.UI.Xaml.FrameworkElement
    {
        internal Exception ChangeViewFailure;
        internal bool ChangeViewResult = true;
        internal int ChangeViewCalls;
        internal double? LastVerticalOffset;
        // The real UWP projection takes double? offsets and float? zoom; the
        // float? zoom is exactly what the managed callers must convert to.
        public bool ChangeView(double? horizontalOffset, double? verticalOffset,
            float? zoomFactor, bool disableAnimation)
        {
            ChangeViewCalls++;
            LastVerticalOffset = verticalOffset;
            var failure = ChangeViewFailure;
            if (failure != null) throw failure;
            return ChangeViewResult;
        }
    }

    public class ListView : Windows.UI.Xaml.FrameworkElement
    {
        internal Exception ScrollIntoViewFailure;
        internal int ScrollIntoViewCalls;
        public object ItemsSource { get; set; }
#pragma warning disable 67
        public event global::System.EventHandler<ItemClickEventArgs> ItemClick;
#pragma warning restore 67
        public void ScrollIntoView(object item, ScrollIntoViewAlignment alignment)
        {
            ScrollIntoViewCalls++;
            var failure = ScrollIntoViewFailure;
            if (failure != null) throw failure;
        }
    }

    public class UIElementCollection : global::System.Collections.Generic.IEnumerable<Windows.UI.Xaml.UIElement>
    {
        private readonly global::System.Collections.Generic.List<Windows.UI.Xaml.UIElement> items = new global::System.Collections.Generic.List<Windows.UI.Xaml.UIElement>();
        public void Add(Windows.UI.Xaml.UIElement element) => items.Add(element);
        public int Count => items.Count;
        public Windows.UI.Xaml.UIElement this[int index] => items[index];
        public global::System.Collections.Generic.IEnumerator<Windows.UI.Xaml.UIElement> GetEnumerator() => items.GetEnumerator();
        global::System.Collections.IEnumerator global::System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }
    public class StackPanel : Windows.UI.Xaml.FrameworkElement
    {
        public UIElementCollection Children { get; } = new UIElementCollection();
    }
    public class Border : Windows.UI.Xaml.FrameworkElement
    {
        public Windows.UI.Xaml.Media.Brush Background { get; set; }
        public Windows.UI.Xaml.Media.Brush BorderBrush { get; set; }
        public Thickness BorderThickness { get; set; }
        public Thickness Padding { get; set; }
        public Windows.UI.Xaml.UIElement Child { get; set; }
    }
    public class TextBlock : Windows.UI.Xaml.FrameworkElement
    {
        public string Text { get; set; }
        public double FontSize { get; set; }
        public double LineHeight { get; set; }
        public Windows.UI.Xaml.LineStackingStrategy LineStackingStrategy { get; set; }
        public Windows.UI.Xaml.TextWrapping TextWrapping { get; set; }
        public bool IsTextSelectionEnabled { get; set; }
        public Windows.UI.Xaml.Media.Brush Foreground { get; set; }
        public Windows.UI.Xaml.Documents.InlineCollection Inlines { get; } = new Windows.UI.Xaml.Documents.InlineCollection();
    }
}
namespace Windows.UI.Xaml.Documents
{
    public class Inline : Windows.UI.Xaml.DependencyObject { }
    public class InlineCollection : global::System.Collections.Generic.IEnumerable<Inline>
    {
        private readonly global::System.Collections.Generic.List<Inline> items = new global::System.Collections.Generic.List<Inline>();
        public void Add(Inline inline) => items.Add(inline);
        public int Count => items.Count;
        public Inline this[int index] => items[index];
        public global::System.Collections.Generic.IEnumerator<Inline> GetEnumerator() => items.GetEnumerator();
        global::System.Collections.IEnumerator global::System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }
    public class Run : Inline
    {
        public string Text { get; set; }
        public Windows.UI.Xaml.Media.Brush Foreground { get; set; }
        public Windows.UI.Text.FontWeight FontWeight { get; set; }
        public Windows.UI.Text.FontStyle FontStyle { get; set; }
        public Windows.UI.Text.TextDecorations TextDecorations { get; set; }
        public double FontSize { get; set; }
        public Windows.UI.Xaml.Media.FontFamily FontFamily { get; set; }
    }
    public class Hyperlink : Inline
    {
        public Windows.UI.Xaml.Media.Brush Foreground { get; set; }
        public Windows.UI.Text.TextDecorations TextDecorations { get; set; }
        public InlineCollection Inlines { get; } = new InlineCollection();
        // Modelled as a real event; the check program never raises it.
#pragma warning disable 67
        public event Windows.UI.Xaml.RoutedEventHandler Click;
#pragma warning restore 67
    }
}

namespace Windows.UI.Xaml.Media { public enum Stretch { Uniform } }
namespace Windows.UI.Xaml.Media.Imaging
{
    public class BitmapImage
    {
        public int DecodePixelWidth { get; set; }
        public int DecodePixelHeight { get; set; }
        public global::System.Uri UriSource { get; set; }
    }
}
namespace Windows.UI.Xaml.Controls
{
    public class Image : Windows.UI.Xaml.FrameworkElement
    {
        public Windows.UI.Xaml.Media.Stretch Stretch { get; set; }
        public Windows.UI.Xaml.Media.Imaging.BitmapImage Source { get; set; }
#pragma warning disable 67
        public event Windows.UI.Xaml.RoutedEventHandler ImageOpened;
        public event Windows.UI.Xaml.RoutedEventHandler ImageFailed;
#pragma warning restore 67
    }
}

namespace Windows.Foundation
{
    public delegate void TypedEventHandler<TSender, TResult>(TSender sender, TResult args);

    public interface IAsyncOperation<T> { global::System.Threading.Tasks.Task<T> Task { get; } }
    public interface IAsyncAction { global::System.Threading.Tasks.Task Task { get; } }
    internal sealed class AsyncOperation<T> : IAsyncOperation<T>
    {
        public global::System.Threading.Tasks.Task<T> Task { get; }
        internal AsyncOperation(global::System.Threading.Tasks.Task<T> task) { Task = task; }
    }
    internal sealed class AsyncAction : IAsyncAction
    {
        public global::System.Threading.Tasks.Task Task { get; }
        internal AsyncAction(global::System.Threading.Tasks.Task task) { Task = task; }
    }
}
namespace Windows.Storage.Streams
{
    public interface IInputStream { global::System.IO.Stream Stream { get; } }
    public interface IOutputStream { global::System.IO.Stream Stream { get; } }

    // Mirrors the real projection: IRandomAccessStream does not itself derive
    // from IInputStream, so resolver code must call GetInputStreamAt just as
    // it has to on Windows.
    // Real WinRT projects IClosable as IDisposable, so resolver code can
    // dispose the opened stream.
    public interface IRandomAccessStream : IDisposable
    {
        ulong Position { get; }
        ulong Size { get; }
        void Seek(ulong position);
        IInputStream GetInputStreamAt(ulong position);
    }

    // Managed wrapper produced by Stream.AsInputStream; reader resources must
    // never be this type because WinRT cannot marshal it.
    internal sealed class InputStream : IInputStream
    {
        public global::System.IO.Stream Stream { get; }
        internal InputStream(global::System.IO.Stream stream) { Stream = stream; }
    }

    internal sealed class RandomAccessStreamView : IInputStream
    {
        private readonly byte[] bytes;
        private readonly int offset;

        internal RandomAccessStreamView(byte[] bytes, int offset)
        {
            this.bytes = bytes ?? new byte[0];
            this.offset = Math.Min(Math.Max(0, offset), this.bytes.Length);
        }

        public global::System.IO.Stream Stream =>
            new global::System.IO.MemoryStream(bytes, offset, bytes.Length - offset, false);
    }

    internal sealed class FileStreamView : IInputStream
    {
        private readonly global::System.IO.FileStream file;

        internal FileStreamView(global::System.IO.FileStream file, ulong position)
        {
            this.file = file;
            file.Position = Math.Min((long)position, file.Length);
        }

        public global::System.IO.Stream Stream => file;
    }

    public sealed class InMemoryRandomAccessStream : IRandomAccessStream, IInputStream, IOutputStream, IDisposable
    {
        private readonly global::System.IO.MemoryStream buffer = new global::System.IO.MemoryStream();
        private bool disposed;

        public global::System.IO.Stream Stream
        {
            get
            {
                if (disposed) throw new ObjectDisposedException(nameof(InMemoryRandomAccessStream));
                return buffer;
            }
        }

        public ulong Position => (ulong)buffer.Position;
        public ulong Size => (ulong)buffer.Length;

        public void Seek(ulong position)
        {
            if (disposed) throw new ObjectDisposedException(nameof(InMemoryRandomAccessStream));
            buffer.Position = (long)position;
        }

        public IInputStream GetInputStreamAt(ulong position)
        {
            if (disposed) throw new ObjectDisposedException(nameof(InMemoryRandomAccessStream));
            return new RandomAccessStreamView(buffer.ToArray(), (int)position);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            buffer.Dispose();
        }
    }

    // File-backed native stream returned by StorageFile.OpenAsync.
    public sealed class FileRandomAccessStream : IRandomAccessStream, IInputStream, IOutputStream, IDisposable
    {
        private readonly global::System.IO.FileStream file;

        internal FileRandomAccessStream(string path)
        {
            file = new global::System.IO.FileStream(path, global::System.IO.FileMode.Open,
                global::System.IO.FileAccess.Read, global::System.IO.FileShare.Read);
        }

        public global::System.IO.Stream Stream => file;
        public ulong Position => (ulong)file.Position;
        public ulong Size => (ulong)file.Length;
        public void Seek(ulong position) => file.Position = (long)position;
        public IInputStream GetInputStreamAt(ulong position) => new FileStreamView(file, position);
        public void Dispose() => file.Dispose();
    }
}
namespace System
{
    public static class ReaderAsyncExtensions
    {
        public static global::Windows.Foundation.IAsyncOperation<T> AsAsyncOperation<T>(this global::System.Threading.Tasks.Task<T> task) =>
            new global::Windows.Foundation.AsyncOperation<T>(task);
    }
}
namespace System.IO
{
    public static class ReaderStreamExtensions
    {
        public static global::Windows.Storage.Streams.IInputStream AsInputStream(this Stream stream) => new global::Windows.Storage.Streams.InputStream(stream);
    }
}
namespace Windows.Web
{
    public interface IUriToStreamResolver
    {
        Windows.Foundation.IAsyncOperation<Windows.Storage.Streams.IInputStream> UriToStreamAsync(global::System.Uri uri);
    }
}
namespace Windows.UI.Xaml.Controls
{
    public sealed class WebViewSettings { public bool IsJavaScriptEnabled { get; set; } = true; }
    public sealed class WebViewNavigationStartingEventArgs : EventArgs
    {
        public global::System.Uri Uri { get; set; }
        public bool Cancel { get; set; }
    }
    public sealed class WebViewDOMContentLoadedEventArgs : EventArgs { public global::System.Uri Uri { get; set; } }
    public sealed class WebViewNavigationCompletedEventArgs : EventArgs { public bool IsSuccess { get; set; } public global::System.Uri Uri { get; set; } }
    public sealed class WebViewNewWindowRequestedEventArgs : EventArgs
    {
        public global::System.Uri Uri { get; set; }
        public bool Handled { get; set; }
    }
    public sealed class WebViewUnsupportedUriSchemeIdentifiedEventArgs : EventArgs
    {
        public global::System.Uri Uri { get; set; }
        public bool Handled { get; set; }
    }
    public sealed class WebViewPermissionRequest { public void Deny() { } }
    public sealed class WebViewPermissionRequestedEventArgs : EventArgs
    {
        public WebViewPermissionRequest PermissionRequest { get; } = new WebViewPermissionRequest();
    }
    public sealed class WebView : Windows.UI.Xaml.FrameworkElement
    {
        public WebViewSettings Settings { get; } = new WebViewSettings();
        public global::System.Uri DocumentUri { get; private set; }
        public bool Stopped { get; private set; }
        public event Action<WebView, WebViewNavigationStartingEventArgs> NavigationStarting;
#pragma warning disable 67
        public event Action<WebView, WebViewNavigationCompletedEventArgs> NavigationCompleted;
        public event Action<WebView, WebViewDOMContentLoadedEventArgs> DOMContentLoaded;
        internal void RaiseDomLoaded(global::System.Uri uri = null) => DOMContentLoaded?.Invoke(this, new WebViewDOMContentLoadedEventArgs { Uri = uri ?? DocumentUri });
        public event Action<WebView, WebViewNavigationStartingEventArgs> FrameNavigationStarting;
        public event Action<WebView, WebViewNewWindowRequestedEventArgs> NewWindowRequested;
        public event Action<WebView, WebViewUnsupportedUriSchemeIdentifiedEventArgs> UnsupportedUriSchemeIdentified;
        public event Action<WebView, WebViewPermissionRequestedEventArgs> PermissionRequested;
#pragma warning restore 67
        public global::System.Uri BuildLocalStreamUri(string key, string path) => new global::System.Uri("ms-local-stream://reader_" + key + path);
        public void NavigateToLocalStreamUri(global::System.Uri uri, Windows.Web.IUriToStreamResolver resolver) { DocumentUri = uri; }
        public void NavigateToString(string content) { }
        public void Stop() { Stopped = true; }
        internal bool AllowsNavigation(global::System.Uri uri)
        {
            var args = new WebViewNavigationStartingEventArgs { Uri = uri };
            NavigationStarting?.Invoke(this, args);
            return !args.Cancel;
        }
    }
}

namespace Windows.UI.Xaml
{
    public sealed class DispatcherTimer
    {
        public global::System.TimeSpan Interval { get; set; }
#pragma warning disable 67
        public event global::System.EventHandler<object> Tick;
#pragma warning restore 67
        internal bool Running { get; private set; }
        public void Start() { Running = true; }
        public void Stop() { Running = false; }
        internal void RaiseTick() => Tick?.Invoke(this, EventArgs.Empty);
    }
}

namespace Windows.ApplicationModel
{
    public sealed class Package
    {
        public static Package Current { get; } = new Package();
        public PackageId Id { get; } = new PackageId();
    }

    public sealed class PackageId
    {
        public string FullName { get; set; } = "GmailMobile_1.1.0.0_x86__test";
    }
}

namespace Windows.ApplicationModel.Background
{
    // Minimal, observable stand-in for the UWP background-task surface used by
    // BackgroundSyncService. Registration is in-memory; tests inspect the
    // builder/registration objects and can force access denial or cancellation.
    public enum BackgroundAccessStatus
    {
        Unspecified = 0,
        AlwaysAllowed = 1,
        AllowedWithAlwaysOn = 1,
        AllowedSubjectToSystemPolicy = 2,
        DeniedByUser = 3,
        DeniedBySystemPolicy = 4,
        Denied = 5
    }

    public static class BackgroundExecutionManager
    {
        public static BackgroundAccessStatus NextStatus = BackgroundAccessStatus.AlwaysAllowed;
        public static int RequestCount;
        public static global::Windows.Foundation.IAsyncOperation<BackgroundAccessStatus> RequestAccessAsync()
        {
            RequestCount++;
            return new global::Windows.Foundation.AsyncOperation<BackgroundAccessStatus>(
                Task.FromResult(NextStatus));
        }
        public static int RemoveCount;
        public static void RemoveAccess() { RemoveCount++; }
        public static void ResetForTests()
        {
            RemoveCount = 0;
            NextStatus = BackgroundAccessStatus.AlwaysAllowed;
            RequestCount = 0;
        }
    }

    public interface IBackgroundTrigger { }

    public interface IBackgroundCondition { }

    public sealed class TimeTrigger : IBackgroundTrigger
    {
        public TimeTrigger(uint freshnessTime, bool oneShot)
        {
            FreshnessTime = freshnessTime;
            OneShot = oneShot;
        }
        public uint FreshnessTime { get; }
        public bool OneShot { get; }
    }

    public enum SystemTriggerType { InternetAvailable = 6 }

    public sealed class SystemTrigger : IBackgroundTrigger
    {
        public SystemTrigger(SystemTriggerType triggerType, bool oneShot)
        {
            TriggerType = triggerType;
            OneShot = oneShot;
        }
        public SystemTriggerType TriggerType { get; }
        public bool OneShot { get; }
    }

    public sealed class SocketActivityTrigger : IBackgroundTrigger
    {
        public static bool WakeFromLowPowerDefault = true;
        public bool IsWakeFromLowPowerSupported => WakeFromLowPowerDefault;
        public static void ResetForTests() { WakeFromLowPowerDefault = true; }
    }

    public enum SystemConditionType
    {
        Invalid = 0,
        UserPresent = 1,
        UserNotPresent = 2,
        InternetAvailable = 3,
        InternetNotAvailable = 4,
        SessionConnected = 5,
        SessionDisconnected = 6,
        FreeNetworkAvailable = 7,
        FreeNetworkNotAvailable = 8,
        BackgroundWorkCostNotHigh = 9
    }

    public sealed class SystemCondition : IBackgroundCondition
    {
        public SystemCondition(SystemConditionType conditionType) { ConditionType = conditionType; }
        public SystemConditionType ConditionType { get; }
    }

    public interface IBackgroundTaskRegistration
    {
        string Name { get; }
        Guid TaskId { get; }
        void Unregister(bool cancelTask);
    }

    public sealed class BackgroundTaskRegistration : IBackgroundTaskRegistration
    {
        private static readonly Dictionary<Guid, IBackgroundTaskRegistration> Registrations =
            new Dictionary<Guid, IBackgroundTaskRegistration>();

        public static IReadOnlyDictionary<Guid, IBackgroundTaskRegistration> AllTasks => Registrations;

        public string Name { get; internal set; }
        public Guid TaskId { get; } = Guid.NewGuid();
        // Substitute-only inspection helpers; shipping code does not read them.
        public IBackgroundTrigger Trigger { get; internal set; }
        public bool IsNetworkRequested { get; internal set; }
        public IReadOnlyList<IBackgroundCondition> Conditions { get; internal set; } = new IBackgroundCondition[0];
        public bool IsUnregistered { get; private set; }

        public void Unregister(bool cancelTask)
        {
            IsUnregistered = true;
            Registrations.Remove(TaskId);
        }

        internal static void Add(BackgroundTaskRegistration registration)
        {
            Registrations[registration.TaskId] = registration;
        }

        public static void ResetForTests()
        {
            Registrations.Clear();
            BackgroundTaskBuilder.Created.Clear();
            BackgroundTaskBuilder.RejectInternetTrigger = false;
        }
    }

    public sealed class BackgroundTaskBuilder
    {
        public static readonly List<BackgroundTaskBuilder> Created = new List<BackgroundTaskBuilder>();

        public static bool RejectInternetTrigger;
        public BackgroundTaskBuilder() { Created.Add(this); }

        public string Name { get; set; }
        public string TaskEntryPoint { get; set; }
        public bool IsNetworkRequested { get; set; }
        public IBackgroundTrigger Trigger { get; private set; }
        public List<IBackgroundCondition> Conditions { get; } = new List<IBackgroundCondition>();

        public void SetTrigger(IBackgroundTrigger trigger) { Trigger = trigger; }
        public void AddCondition(IBackgroundCondition condition) { Conditions.Add(condition); }

        public BackgroundTaskRegistration Register()
        {
            if (string.IsNullOrEmpty(Name)) throw new ArgumentException("A task name is required.");
            if (RejectInternetTrigger && Trigger is SystemTrigger) throw new NotSupportedException();
            var registration = new BackgroundTaskRegistration
            {
                Name = Name,
                Trigger = Trigger,
                IsNetworkRequested = IsNetworkRequested,
                Conditions = Conditions.ToArray()
            };
            BackgroundTaskRegistration.Add(registration);
            return registration;
        }
    }

    public sealed class BackgroundTaskDeferral
    {
        public bool IsCompleted { get; private set; }
        public int CompleteCount { get; private set; }
        public void Complete()
        {
            IsCompleted = true;
            CompleteCount++;
        }
    }

    public enum BackgroundTaskCancellationReason
    {
        Abort = 0,
        Terminating = 1,
        LoggingOff = 2,
        ServicingUpdate = 3,
        IdleTask = 4,
        Uninstall = 5,
        ConditionLoss = 6,
        SystemRequest = 7,
        EnergySaver = 8,
        SystemShutdown = 9
    }

    public sealed class BackgroundTaskCanceledEventArgs : EventArgs
    {
        public IBackgroundTaskInstance TaskInstance { get; set; }
        public BackgroundTaskCancellationReason Reason { get; set; }
    }

    // UWP delegate for Canceled event
    public delegate void BackgroundTaskCanceledEventHandler(IBackgroundTaskInstance sender, BackgroundTaskCancellationReason reason);

    public interface IBackgroundTaskInstance
    {
        Guid InstanceId { get; }
        BackgroundTaskRegistration Task { get; }
        object TriggerDetails { get; }
        uint Progress { get; set; }
        uint SuspendedCount { get; }
#pragma warning disable 67
        event BackgroundTaskCanceledEventHandler Canceled;
#pragma warning restore 67
        BackgroundTaskDeferral GetDeferral();
    }
}

namespace Windows.Data.Xml.Dom
{
    // DOM substitute backed by System.Xml so escaping/parse behaviour matches
    // the real XmlDocument for the text-node cases the services produce.
    public class XmlNode
    {
        internal global::System.Xml.XmlNode Inner;
        internal XmlNode(global::System.Xml.XmlNode inner) { Inner = inner; }
        public XmlNode AppendChild(XmlNode child) { Inner.AppendChild(child.Inner); return child; }
        public void SetAttribute(string name, string value) { ((global::System.Xml.XmlElement)Inner).SetAttribute(name, value); }
    }
    public sealed class XmlText : XmlNode { internal XmlText(global::System.Xml.XmlText text) : base(text) { } }
    public sealed class XmlElement : XmlNode { internal XmlElement(global::System.Xml.XmlElement element) : base(element) { } }
    public sealed class XmlDocument
    {
        private readonly global::System.Xml.XmlDocument inner = new global::System.Xml.XmlDocument();
        public XmlElement CreateElement(string tag) => new XmlElement(inner.CreateElement(tag));
        public XmlText CreateTextNode(string text) => new XmlText(inner.CreateTextNode(text));
        public XmlNode AppendChild(XmlNode child) { inner.AppendChild(child.Inner); return child; }
        public XmlElement DocumentElement => inner.DocumentElement == null ? null : new XmlElement(inner.DocumentElement);
        public string GetXml() => inner.OuterXml;
    }
}

namespace Windows.UI.Notifications
{
    public enum NotificationSetting { Enabled = 0, DisabledForApplication = 1, DisabledForUser = 2, DisabledByGroupPolicy = 3, DisabledByManifest = 4 }

    public sealed class ToastNotification
    {
        public ToastNotification(Windows.Data.Xml.Dom.XmlDocument content) { Content = content; }
        public Windows.Data.Xml.Dom.XmlDocument Content { get; }
        public string Tag { get; set; }
        public string Group { get; set; }
        public bool SuppressPopup { get; set; }
    }

    public sealed class ToastNotifier
    {
        public static readonly List<ToastNotification> Shown = new List<ToastNotification>();
        public static NotificationSetting NextSetting = NotificationSetting.Enabled;
        public static bool ThrowOnShow;
        public NotificationSetting Setting => NextSetting;
        public void Show(ToastNotification toast)
        {
            if (ThrowOnShow) throw new IOException("Simulated toast Show failure");
            if (toast != null) Shown.Add(toast);
        }
        public static void ResetForTests()
        {
            Shown.Clear();
            NextSetting = NotificationSetting.Enabled;
            ThrowOnShow = false;
        }
    }

    public sealed class ToastNotificationHistory
    {
        public static readonly List<string> RemovedGroups = new List<string>();
        public void Remove(string tag) { ToastNotifier.Shown.RemoveAll(t => t.Tag == tag); }
        public void Remove(string tag, string group) { ToastNotifier.Shown.RemoveAll(t => t.Tag == tag && t.Group == group); }
        public void RemoveGroup(string group)
        {
            RemovedGroups.Add(group);
            ToastNotifier.Shown.RemoveAll(t => t.Group == group);
        }
        public void Clear() { ToastNotifier.Shown.Clear(); }
        public static void ResetForTests() { RemovedGroups.Clear(); }
    }

    public static class ToastNotificationManager
    {
        private static readonly ToastNotifier NotifierInstance = new ToastNotifier();
        private static readonly ToastNotificationHistory HistoryInstance = new ToastNotificationHistory();
        public static ToastNotifier CreateToastNotifier() => NotifierInstance;
        public static ToastNotifier CreateToastNotifier(string applicationId) => NotifierInstance;
        public static ToastNotificationHistory History => HistoryInstance;
        public static void ResetForTests() { ToastNotifier.ResetForTests(); ToastNotificationHistory.ResetForTests(); }
    }

    public sealed class TileNotification
    {
        public string Tag { get; set; }
        public TileNotification(Windows.Data.Xml.Dom.XmlDocument content) { Content = content; }
        public Windows.Data.Xml.Dom.XmlDocument Content { get; }
    }

    public sealed class TileUpdater
    {
        public readonly List<TileNotification> Shown = new List<TileNotification>();
        public int ClearCount;
        public bool NotificationQueueEnabled;
        public void EnableNotificationQueue(bool enable) { NotificationQueueEnabled = enable; }
        public int UpdateCount;
        public void Update(TileNotification notification)
        {
            if (notification == null) return;
            UpdateCount++;
            if (!NotificationQueueEnabled) Shown.Clear();
            int slot = Shown.FindIndex(item => item.Tag == notification.Tag);
            if (slot >= 0) Shown[slot] = notification;
            else Shown.Add(notification);
            if (Shown.Count > 5) Shown.RemoveAt(0);
        }
        public void Clear() { ClearCount++; Shown.Clear(); }
        public void ResetForTests() { Shown.Clear(); ClearCount = 0; UpdateCount = 0; NotificationQueueEnabled = false; }
    }

    public static class TileUpdateManager
    {
        public static TileUpdater Updater { get; } = new TileUpdater();
        public static TileUpdater CreateTileUpdaterForApplication() => Updater;
        public static TileUpdater CreateTileUpdaterForId(string applicationId) => Updater;
        public static void ResetForTests() { Updater.ResetForTests(); }
    }

    public sealed class BadgeNotification
    {
        public BadgeNotification(Windows.Data.Xml.Dom.XmlDocument content) { Content = content; }
        public Windows.Data.Xml.Dom.XmlDocument Content { get; }
    }

    public sealed class BadgeUpdater
    {
        public readonly List<BadgeNotification> Shown = new List<BadgeNotification>();
        public int ClearCount;
        public void Update(BadgeNotification notification) { if (notification != null) Shown.Add(notification); }
        public void Clear() { ClearCount++; Shown.Clear(); }
        public void ResetForTests() { Shown.Clear(); ClearCount = 0; }
    }

    public static class BadgeUpdateManager
    {
        public static BadgeUpdater Updater { get; } = new BadgeUpdater();
        public static BadgeUpdater CreateBadgeUpdaterForApplication() => Updater;
        public static BadgeUpdater CreateBadgeUpdaterForId(string applicationId) => Updater;
        public static void ResetForTests() { Updater.ResetForTests(); }
    }
}

namespace Windows.UI.Xaml
{
    public sealed class Window
    {
        public static Window Current { get; set; }
        public bool Visible { get; set; }
        public object Content { get; set; }
        public void Activate() { Visible = true; }
    }
}

namespace Windows.ApplicationModel.Activation
{
    public interface IActivatedEventArgs { }

    public sealed class ToastNotificationActivatedEventArgs : EventArgs, IActivatedEventArgs
    {
        public ToastNotificationActivatedEventArgs(string argument) { Argument = argument; }
        public string Argument { get; set; }
    }
}
