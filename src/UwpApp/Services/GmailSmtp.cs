using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GmailMobile.Services
{
    internal static class GmailSmtp
    {
        private static async Task ExpectAsync(MailConnection wire, int expected)
        {
            string line;
            do
            {
                line = await wire.LineAsync();
                if (line.Length < 3) throw new IOException("Incomplete Gmail SMTP reply.");
            } while (line.Length > 3 && line[3] == '-');
            if (line.StartsWith("535")) throw new MailLoginException();
            if (!line.StartsWith(expected.ToString(CultureInfo.InvariantCulture) + " "))
                throw new IOException("Gmail SMTP: " + line);
        }

        private static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

        private static string EncodeBody(string text)
        {
            const int lineLength = 76;
            string encoded = Base64(text);
            if (encoded.Length <= lineLength) return encoded;

            var lines = new StringBuilder(encoded.Length);
            for (int start = 0; start < encoded.Length; start += lineLength)
            {
                if (start > 0) lines.Append("\r\n");
                lines.Append(encoded, start, Math.Min(lineLength, encoded.Length - start));
            }
            return lines.ToString();
        }

        private static string Subject(string text)
        {
            var result = new StringBuilder();
            for (int i = 0; i < text.Length;)
            {
                int length = Math.Min(15, text.Length - i);
                if (length > 1 && char.IsHighSurrogate(text[i + length - 1])) length--;
                if (i > 0) result.Append("\r\n ");
                result.Append("=?UTF-8?B?").Append(Base64(text.Substring(i, length))).Append("?=");
                i += length;
            }
            return result.ToString();
        }

        internal static async Task SendAsync(MailAccount account, string to, string subject, string body)
        {
            var recipients = to.Split(',', ';').Select(a => a.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (!MailConnection.IsAddress(account.Address) || recipients.Any(a => !MailConnection.IsAddress(a)))
                throw new ArgumentException("Use full email addresses separated by commas.");
            using (var wire = new MailConnection())
            {
                await wire.ConnectAsync(true);
                await ExpectAsync(wire, 220);
                await wire.WriteAsync("EHLO [127.0.0.1]");
                await ExpectAsync(wire, 250);
                await wire.WriteAsync("AUTH PLAIN " + Base64("\0" + account.Address + "\0" + account.Password));
                await ExpectAsync(wire, 235);
                await wire.WriteAsync("MAIL FROM:<" + account.Address + ">");
                await ExpectAsync(wire, 250);
                foreach (var address in recipients)
                {
                    await wire.WriteAsync("RCPT TO:<" + address + ">");
                    await ExpectAsync(wire, 250);
                }
                await wire.WriteAsync("DATA");
                await ExpectAsync(wire, 354);
                string normalized = body.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
                string encoded = EncodeBody(normalized);
                string mime = "From: " + account.Address + "\r\nTo: " + string.Join(",\r\n ", recipients) +
                    "\r\nDate: " + DateTime.UtcNow.ToString("ddd, dd MMM yyyy HH:mm:ss +0000", CultureInfo.InvariantCulture) +
                    "\r\nMessage-ID: <" + Guid.NewGuid().ToString("N") + "@" + account.Address.Split('@')[1] + ">" +
                    "\r\nSubject: " + Subject(subject) + "\r\nMIME-Version: 1.0\r\n" +
                    "Content-Type: text/plain; charset=UTF-8\r\nContent-Transfer-Encoding: base64\r\n\r\n" + encoded;
                // All body lines are Base64, so none can start with a dot.
                await wire.WriteAsync(mime + "\r\n.");
                await ExpectAsync(wire, 250);
            }
        }
    }
}
