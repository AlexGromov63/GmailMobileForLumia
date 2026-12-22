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

        // MIME parameter values use RFC 2231 encoding, not RFC 2047 encoded
        // words (which are valid in Subject but not filename/name parameters).
        // Keep a safe ASCII fallback for older clients and emit bounded extended
        // parameter continuations for Unicode-capable clients.
        private static string FileNameParameters(string parameter, string fileName)
        {
            var safe = new StringBuilder();
            string source = string.IsNullOrWhiteSpace(fileName) ? "attachment.bin" : fileName;
            foreach (char c in source)
            {
                if (safe.Length >= 96) break;
                if (c < 33 || c > 126 || c == '"' || c == '\\' || c == '/' || c == ':') safe.Append('_');
                else safe.Append(c);
            }
            if (safe.Length == 0) safe.Append("attachment.bin");

            var encodedTokens = new List<string>();
            foreach (byte value in Encoding.UTF8.GetBytes(source))
            {
                char c = (char)value;
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
                    (c >= '0' && c <= '9') || "!#$&+-.^_`|~".IndexOf(c) >= 0)
                    encodedTokens.Add(c.ToString());
                else
                    encodedTokens.Add("%" + value.ToString("X2", CultureInfo.InvariantCulture));
            }

            var result = new StringBuilder("; ").Append(parameter).Append("=\"")
                .Append(safe).Append("\"");
            int index = 0;
            var segment = new StringBuilder();
            for (int i = 0; i < encodedTokens.Count; i++)
            {
                string token = encodedTokens[i];
                if (segment.Length > 0 && segment.Length + token.Length > 42)
                {
                    AppendParameterSegment(result, parameter, index++, segment.ToString());
                    segment.Clear();
                }
                segment.Append(token);
            }
            if (segment.Length > 0 || index == 0)
                AppendParameterSegment(result, parameter, index, segment.ToString());
            return result.ToString();
        }

        private static void AppendParameterSegment(StringBuilder result, string parameter, int index, string value)
        {
            result.Append(";\r\n ").Append(parameter).Append('*')
                .Append(index.ToString(CultureInfo.InvariantCulture)).Append("*=");
            if (index == 0) result.Append("utf-8''");
            result.Append(value);
        }

        private static async Task WriteBase64Async(MailConnection wire, byte[] bytes)
        {
            const int bytesPerChunk = 57 * 1024; // 57-byte multiples preserve 76-column MIME lines.
            for (int offset = 0; offset < bytes.Length; offset += bytesPerChunk)
            {
                int count = Math.Min(bytesPerChunk, bytes.Length - offset);
                string encoded = Convert.ToBase64String(bytes, offset, count);
                await wire.WriteRawAsync(WrapBase64(encoded));
                if (offset + count < bytes.Length) await wire.WriteRawAsync("\r\n");
            }
        }

        private static async Task WriteMimeTextAsync(MailConnection wire, string text)
        {
            if (!string.IsNullOrEmpty(text)) await wire.WriteRawAsync(text);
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
                string encodedBody = EncodeBody(normalized);
                bool hasAttachments = attachments != null && attachments.Count > 0;
                string boundary = hasAttachments ? "gmail-mobile-" + Guid.NewGuid().ToString("N") : null;
                string headers = "From: " + account.Address + "\r\nTo: " + string.Join(",\r\n ", recipients) +
                    "\r\nDate: " + DateTime.UtcNow.ToString("ddd, dd MMM yyyy HH:mm:ss +0000", CultureInfo.InvariantCulture) +
                    "\r\nMessage-ID: <" + Guid.NewGuid().ToString("N") + "@" + account.Address.Split('@')[1] + ">" +
                    "\r\nSubject: " + Subject(subject) + "\r\nMIME-Version: 1.0\r\n";
                string textHeaders = "Content-Type: text/plain; charset=UTF-8\r\n" +
                    "Content-Transfer-Encoding: base64\r\n\r\n";

                // Stream each attachment in bounded chunks. The previous code
                // held the source bytes, Base64 string and complete MIME message
                // simultaneously, which could exhaust Lumia memory at the 10 MB
                // attachment limit.
                if (!hasAttachments)
                {
                    await WriteMimeTextAsync(wire, headers + textHeaders + encodedBody);
                }
                else
                {
                    await WriteMimeTextAsync(wire, headers + "Content-Type: multipart/mixed; boundary=\"" +
                        boundary + "\"\r\n\r\n--" + boundary + "\r\n" + textHeaders + encodedBody);
                    foreach (var attachment in attachments)
                    {
                        if (attachment == null) continue;
                        string type = MediaType(attachment.ContentType);
                        string partHeaders = "\r\n--" + boundary + "\r\nContent-Type: " + type +
                            FileNameParameters("name", attachment.Name) +
                            "\r\nContent-Transfer-Encoding: base64\r\nContent-Disposition: attachment" +
                            FileNameParameters("filename", attachment.Name) + "\r\n\r\n";
                        await WriteMimeTextAsync(wire, partHeaders);
                        await WriteBase64Async(wire, attachment.Bytes);
                    }
                    await WriteMimeTextAsync(wire, "\r\n--" + boundary + "--");
                }
                await wire.FlushAsync();

                // All body lines are Base64, so none can start with a dot. A
                // failure before the final DATA terminator is a definite send
                // failure; after its write begins, delivery may be ambiguous.
                try
                {
                    await wire.WriteRawAsync("\r\n.\r\n", flush: true);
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
