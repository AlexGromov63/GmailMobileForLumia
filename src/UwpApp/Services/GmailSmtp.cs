using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GmailMobile.Services
{
    internal sealed class SmtpResponseException : IOException
    {
        internal SmtpResponseException(string message) : base(message) { }
    }

    // The final DATA acknowledgement was lost after submission may have
    // completed. Retrying can duplicate delivery; this is not ordinary failure.
    internal sealed class SmtpDeliveryUnknownException : IOException
    {
        internal SmtpDeliveryUnknownException(Exception inner)
            : base("The SMTP delivery outcome is unknown.", inner) { }
    }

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
                throw new SmtpResponseException("Gmail SMTP: " + line);
        }

        private static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

        private static string EncodeBody(string text) => WrapBase64(Base64(text));
        private static string EncodeBytes(byte[] bytes) => WrapBase64(Convert.ToBase64String(bytes));

        private static string WrapBase64(string encoded)
        {
            const int lineLength = 76;
            if (encoded.Length <= lineLength) return encoded;

            var lines = new StringBuilder(encoded.Length + encoded.Length / lineLength * 2);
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

        private static string MediaType(string value)
        {
            if (string.IsNullOrEmpty(value)) return "application/octet-stream";
            int slash = value.IndexOf('/');
            if (slash <= 0 || slash == value.Length - 1) return "application/octet-stream";
            foreach (char c in value)
                if (!char.IsLetterOrDigit(c) && c != '+' && c != '-' && c != '.' && c != '/')
                    return "application/octet-stream";
            return value;
        }

        internal static async Task SendAsync(MailAccount account, string to, string subject, string body,
            IReadOnlyList<OutgoingAttachment> attachments = null)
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
                string headers = "From: " + account.Address + "\r\nTo: " + string.Join(",\r\n ", recipients) +
                    "\r\nDate: " + DateTime.UtcNow.ToString("ddd, dd MMM yyyy HH:mm:ss +0000", CultureInfo.InvariantCulture) +
                    "\r\nMessage-ID: <" + Guid.NewGuid().ToString("N") + "@" + account.Address.Split('@')[1] + ">" +
                    "\r\nSubject: " + Subject(subject) + "\r\nMIME-Version: 1.0\r\n";
                string textPart = "Content-Type: text/plain; charset=UTF-8\r\nContent-Transfer-Encoding: base64\r\n\r\n" + encoded;
                string mime;
                if (attachments == null || attachments.Count == 0)
                {
                    mime = headers + textPart;
                }
                else
                {
                    string boundary = "gmail-mobile-" + Guid.NewGuid().ToString("N");
                    var multipart = new StringBuilder(headers.Length + textPart.Length + 1024);
                    multipart.Append(headers).Append("Content-Type: multipart/mixed; boundary=\"")
                        .Append(boundary).Append("\"\r\n\r\n--").Append(boundary).Append("\r\n")
                        .Append(textPart);
                    foreach (var attachment in attachments)
                    {
                        if (attachment == null) continue;
                        string encodedName = Subject(attachment.Name);
                        multipart.Append("\r\n--").Append(boundary)
                            .Append("\r\nContent-Type: ").Append(MediaType(attachment.ContentType))
                            .Append("; name=\"").Append(encodedName)
                            .Append("\"\r\nContent-Transfer-Encoding: base64")
                            .Append("\r\nContent-Disposition: attachment; filename=\"").Append(encodedName)
                            .Append("\"\r\n\r\n").Append(EncodeBytes(attachment.Bytes));
                    }
                    multipart.Append("\r\n--").Append(boundary).Append("--");
                    mime = multipart.ToString();
                }
                // All body lines are Base64, so none can start with a dot.
                // Once submission of the final terminator begins, a transport
                // failure cannot prove Gmail did not accept and queue the mail.
                try
                {
                    await wire.WriteAsync(mime + "\r\n.");
                    await ExpectAsync(wire, 250);
                }
                catch (Exception ex) when (!(ex is SmtpResponseException) &&
                    !(ex is MailLoginException) &&
                    (ex is IOException || ex is OperationCanceledException || ex is ObjectDisposedException))
                {
                    throw new SmtpDeliveryUnknownException(ex);
                }
            }
        }
    }
}
