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

    // IMAP literal sizes count bytes. Never let a text reader prefetch a MIME body.
    internal sealed class MailConnection : IDisposable
    {
        private readonly StreamSocket socket = new StreamSocket();
        private readonly CancellationTokenSource timeout;

        internal MailConnection(CancellationToken cancellation = default(CancellationToken))
        {
            timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        }
        private readonly byte[] buffer = new byte[16384];
        private DataReader input;
        private Stream output;
        private int position, end;

        internal static bool IsAddress(string address) =>
            address != null && address.Length <= 254 &&
            Regex.IsMatch(address, @"\A[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\z");

        internal async Task ConnectAsync(bool smtp)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            await socket.ConnectAsync(new HostName(smtp ? "smtp.gmail.com" : "imap.gmail.com"),
                smtp ? "465" : "993", SocketProtectionLevel.Tls12).AsTask(timeout.Token);
            input = new DataReader(socket.InputStream) { InputStreamOptions = InputStreamOptions.Partial };
            output = socket.OutputStream.AsStreamForWrite();
        }

        internal async Task WriteAsync(string line)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            byte[] data = Encoding.UTF8.GetBytes(line + "\r\n");
            await output.WriteAsync(data, 0, data.Length, timeout.Token);
            await output.FlushAsync(timeout.Token);
        }

        private async Task FillAsync()
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            position = 0;
            end = (int)await input.LoadAsync((uint)buffer.Length).AsTask(timeout.Token);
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

        internal async Task<byte[]> ReadAsync(int size)
        {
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

        public void Dispose()
        {
            timeout.Dispose();
            input?.Dispose();
            output?.Dispose();
            socket.Dispose();
        }
    }
}
