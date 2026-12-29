using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage.Streams;
using Windows.Networking;
using Windows.Networking.Sockets;
using GmailMobile.Localization;

namespace GmailMobile.Services
{
    internal sealed class MailLoginException : Exception
    {
        internal MailLoginException() : base(AppStrings.Current.SignInRefused) { }
    }

    // Only a transient failure opening IMAP can schedule a mailbox retry.
    // Never retry credential rejection, certificate errors or SMTP submission here.
    internal sealed class ImapConnectionException : IOException
    {
        internal ImapConnectionException(Exception cause)
            : base(AppStrings.Current.ImapUnreachable, cause)
        {
            HResult = cause.HResult;
        }

        internal static bool IsTransient(int code)
        {
            switch (unchecked((uint)code))
            {
                case 0x800704C9: // ERROR_CONNECTION_REFUSED (WinRT)
                case 0x8007274D: // WSAECONNREFUSED
                case 0x8007274C: // WSAETIMEDOUT
                case 0x80072743: // WSAENETUNREACH
                case 0x80072AF9: // WSAHOST_NOT_FOUND
                    return true;
                default:
                    return false;
            }
        }
    }

    // IMAP literal sizes count bytes. Never let a text reader prefetch a MIME body.
    internal sealed class MailConnection : IDisposable
    {
        private readonly StreamSocket socket;
        private CancellationToken lifetime;
        private CancellationTokenSource timeout;

        internal MailConnection(CancellationToken cancellation = default(CancellationToken))
        {
            socket = new StreamSocket();
            lifetime = cancellation;
            timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        }

        // Adopts a socket whose ownership was reclaimed from the socket broker.
        // The original socket still has its TLS session and broker binding.
        internal MailConnection(StreamSocket existingSocket, CancellationToken cancellation = default(CancellationToken))
        {
            socket = existingSocket ?? throw new ArgumentNullException(nameof(existingSocket));
            lifetime = cancellation;
            timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            InitStreams(true);
        }

        // Replaces the lifetime/command cancellation link when a brokered
        // socket session is handed from a completed background activation to
        // the foreground live runtime. Call only between operations, with no
        // pending I/O on this wrapper.
        internal void UpdateLifetime(CancellationToken cancellation)
        {
            lifetime = cancellation;
            var previous = timeout;
            timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            try { previous?.Dispose(); }
            catch (Exception) { }
        }
        private readonly byte[] buffer = new byte[16384];
        private DataReader input;
        private Stream output;
        private DataWriter idleWriter;
        private int position, end;
        private bool released;
        private bool disposed;

        internal static bool IsAddress(string address) =>
            address != null && address.Length <= 254 &&
            Regex.IsMatch(address, @"\A[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\z");

        private void InitStreams(bool detachable)
        {
            input = new DataReader(socket.InputStream) { InputStreamOptions = InputStreamOptions.Partial };
            // The broker must inherit both halves of the TLS connection.
            if (detachable) idleWriter = new DataWriter(socket.OutputStream);
            else output = socket.OutputStream.AsStreamForWrite();
        }

        private void ArmTimeout()
        {
            // CancelAfter is permanent. Each new socket operation needs a fresh
            // linked source because a healthy untimed IDLE read can outlive the
            // ordinary command timeout that preceded it.
            var previous = timeout;
            timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            try { previous?.Dispose(); }
            catch (Exception) { }
        }

        internal async Task ConnectAsync(bool smtp, Action<StreamSocket> beforeConnect = null)
        {
            beforeConnect?.Invoke(socket);
            ArmTimeout();
            // Bound just the IMAP handshake. Commands and attachment transfers
            // retain their existing budgets and IDLE retains its untimed read.
            if (!smtp) timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                await socket.ConnectAsync(new HostName(smtp ? "smtp.gmail.com" : "imap.gmail.com"),
                    smtp ? "465" : "993", SocketProtectionLevel.Tls12).AsTask(timeout.Token);
            }
            catch (OperationCanceledException ex) when (!smtp && !lifetime.IsCancellationRequested &&
                timeout.IsCancellationRequested)
            {
                throw new ImapConnectionException(ex);
            }
            catch (Exception ex) when (!smtp && !lifetime.IsCancellationRequested &&
                ImapConnectionException.IsTransient(ex.HResult))
            {
                throw new ImapConnectionException(ex);
            }
            InitStreams(beforeConnect != null);
        }

        internal async Task WriteAsync(string line)
        {
            if (released || disposed) throw new ObjectDisposedException(nameof(MailConnection));
            ArmTimeout();
            byte[] data = Encoding.UTF8.GetBytes(line + "\r\n");
            if (idleWriter != null)
            {
                idleWriter.WriteBytes(data);
                if (await idleWriter.StoreAsync().AsTask(timeout.Token) != (uint)data.Length ||
                    !await idleWriter.FlushAsync().AsTask(timeout.Token))
                    throw new IOException("Incomplete IMAP command write.");
                return;
            }
            await output.WriteAsync(data, 0, data.Length, timeout.Token);
            await output.FlushAsync(timeout.Token);
        }

        // Writes a raw SMTP DATA fragment without appending a command CRLF.
        // Callers can stream MIME in bounded pieces and flush once after the
        // complete message instead of allocating one giant UTF-8 byte array.
        internal async Task WriteRawAsync(byte[] data, int offset, int count, bool flush = false)
        {
            if (released || disposed) throw new ObjectDisposedException(nameof(MailConnection));
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (offset < 0 || count < 0 || offset > data.Length - count)
                throw new ArgumentOutOfRangeException();
            ArmTimeout();
            await output.WriteAsync(data, offset, count, timeout.Token);
            if (flush) await output.FlushAsync(timeout.Token);
        }

        internal Task WriteRawAsync(string text, bool flush = false)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            byte[] data = Encoding.UTF8.GetBytes(text);
            return WriteRawAsync(data, 0, data.Length, flush);
        }

        internal async Task FlushAsync()
        {
            if (released || disposed) throw new ObjectDisposedException(nameof(MailConnection));
            ArmTimeout();
            await output.FlushAsync(timeout.Token);
        }

        private async Task FillAsync()
        {
            ArmTimeout();
            int loaded = (int)await input.LoadAsync((uint)buffer.Length).AsTask(timeout.Token);
            position = 0;
            end = loaded;
            if (end == buffer.Length) input.ReadBytes(buffer);
            else if (end > 0)
            {
                var partial = new byte[end];
                input.ReadBytes(partial);
                System.Buffer.BlockCopy(partial, 0, buffer, 0, end);
            }
            if (end == 0) throw new IOException("Gmail closed the connection.");
        }

        // Healthy IDLE waits are governed by cancellation, the server and the
        // socket lifecycle rather than the ordinary 60 second command timeout.
        private async Task FillUntimedAsync(CancellationToken cancellation)
        {
            int loaded;
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime, cancellation))
            {
                loaded = (int)await input.LoadAsync((uint)buffer.Length).AsTask(linked.Token);
            }
            position = 0;
            end = loaded;
            if (end == buffer.Length) input.ReadBytes(buffer);
            else if (end > 0)
            {
                var partial = new byte[end];
                input.ReadBytes(partial);
                System.Buffer.BlockCopy(partial, 0, buffer, 0, end);
            }
            if (end == 0) throw new IOException("Gmail closed the connection.");
        }

        internal async Task<string> LineAsync(int maxLength = 65536)
        {
            if (released || disposed) throw new ObjectDisposedException(nameof(MailConnection));
            var line = new StringBuilder();
            while (true)
            {
                if (position == end) await FillAsync();
                byte b = buffer[position++];
                if (b == 10) return line.ToString().TrimEnd('\r');
                if (line.Length >= maxLength) throw new IOException("Gmail response line too long.");
                line.Append((char)b);
            }
        }

        // Streams one response line in bounded chunks. SEARCH responses can
        // contain every UID in a large mailbox and must not be materialized as
        // one multi-megabyte string merely to retain a single page of IDs.
        internal async Task StreamLineAsync(Action<string> receive)
        {
            if (receive == null) throw new ArgumentNullException(nameof(receive));
            var chunk = new char[4096];
            int count = 0;
            while (true)
            {
                if (position == end) await FillAsync();
                byte b = buffer[position++];
                if (b == 10)
                {
                    if (count > 0) receive(new string(chunk, 0, count));
                    return;
                }
                chunk[count++] = (char)b;
                if (count != chunk.Length) continue;
                receive(new string(chunk, 0, count));
                count = 0;
            }
        }

        internal bool HasIncompleteLine { get; private set; }

        internal async Task<string> LineUntimedAsync(CancellationToken cancellation, int maxLength = 65536)
        {
            if (released || disposed) throw new ObjectDisposedException(nameof(MailConnection));
            var line = new StringBuilder();
            while (true)
            {
                if (position == end)
                {
                    HasIncompleteLine = line.Length > 0;
                    await FillUntimedAsync(cancellation);
                    HasIncompleteLine = false;
                }
                byte b = buffer[position++];
                if (b == 10) return line.ToString().TrimEnd('\r');
                if (line.Length >= maxLength) throw new IOException("Gmail response line too long.");
                line.Append((char)b);
            }
        }

        // Parses a complete line already present in the receive buffer without
        // issuing another read. Used to drain pending traffic before brokering.
        internal bool TryReadBufferedLine(out string line, int maxLength = 65536)
        {
            line = null;
            if (position >= end) return false;
            var text = new StringBuilder();
            int cursor = position;
            while (cursor < end)
            {
                byte b = buffer[cursor++];
                if (b == 10)
                {
                    position = cursor;
                    line = text.ToString().TrimEnd('\r');
                    return true;
                }
                if (text.Length >= maxLength) throw new IOException("Gmail response line too long.");
                text.Append((char)b);
            }
            return false;
        }

        internal bool HasBufferedBytes => position < end;

        internal async Task<byte[]> ReadAsync(int size)
        {
            if (released || disposed) throw new ObjectDisposedException(nameof(MailConnection));
            if (size < 0 || size > 4194304) throw new IOException("Message part too large.");
            var result = new byte[size];
            int offset = 0;
            while (offset < size)
            {
                if (position == end) await FillAsync();
                int count = Math.Min(end - position, size - offset);
                System.Buffer.BlockCopy(buffer, position, result, offset, count);
                position += count;
                offset += count;
            }
            return result;
        }

        internal Task CancelForTransferAsync(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            return socket.CancelIOAsync().AsTask(cancellation);
        }

        internal async Task CancelPendingIoAsync()
        {
            if (released || disposed) return;
            try { await socket.CancelIOAsync(); }
            catch (Exception) { /* already closed or cancelled */ }
        }

        // Cancels a pending WinRT read and gives the connection a fresh
        // DataReader on the same underlying input stream. Already-buffered
        // complete lines remain available through TryReadBufferedLine.
        internal void ResetInputAfterCancel()
        {
            if (released || disposed) return;
            try
            {
                // DataReader otherwise owns and closes its input stream. Detach
                // before disposal so the same socket remains usable for DONE,
                // re-IDLE, or a later broker handoff.
                input?.DetachStream();
                input?.Dispose();
            }
            catch (Exception) { }
            input = new DataReader(socket.InputStream) { InputStreamOptions = InputStreamOptions.Partial };
        }

        // Transfers raw socket ownership to the caller (the socket broker).
        // Disposing this wrapper afterwards must not close the socket.
        internal StreamSocket ReleaseSocket()
        {
            if (released) return null;

            // Fail the transfer if either stream cannot be detached. Disposing
            // an attached wrapper can close the socket before Windows owns it.
            if (output != null) throw new InvalidOperationException("Socket was not prepared for transfer.");
            input?.DetachStream();
            idleWriter?.DetachStream();
            input?.Dispose();
            idleWriter?.Dispose();
            idleWriter = null;
            try { timeout?.Dispose(); }
            catch (Exception) { }
            input = null;
            output = null;
            released = true;
            return socket;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { timeout.Dispose(); }
            catch (Exception) { }
            if (released)
            {
                input?.Dispose();
                output?.Dispose();
                return;
            }
            try { input?.Dispose(); }
            catch (Exception) { }
            try { idleWriter?.Dispose(); }
            catch (Exception) { }
            try { output?.Dispose(); }
            catch (Exception) { }
            try { socket.Dispose(); }
            catch (Exception) { }
        }
    }
}
