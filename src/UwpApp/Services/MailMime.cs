using System;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    internal static class MailMime
    {
        // Preserve the original octets until each MIME part declares its charset.
        private static string Octets(byte[] bytes)
        {
            var chars = new char[bytes.Length];
            for (int i = 0; i < bytes.Length; i++) chars[i] = (char)bytes[i];
            return new string(chars);
        }

        private static string Header(string headers, string field)
        {
            var match = Regex.Match(headers, "^" + field + @":[ \t]*([^\r\n]*)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
            return match.Groups[1].Value.Trim();
        }

        private static string Decode(string text, string transfer, string charset)
        {
            byte[] bytes;
            if (transfer == "base64")
            {
                string data = Regex.Replace(text, @"\s", "");
                // A bounded IMAP preview may end in the middle of a quartet.
                try { bytes = Convert.FromBase64String(data.Substring(0, data.Length / 4 * 4)); }
                catch (FormatException) { return ""; }
            }
            else
            {
                if (transfer == "quoted-printable")
                {
                    text = text.Replace("=\r\n", "").Replace("=\n", "");
                    text = Regex.Replace(text, @"=([0-9A-Fa-f]{2})", m =>
                        ((char)Convert.ToByte(m.Groups[1].Value, 16)).ToString());
                }
                bytes = new byte[text.Length];
                for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)text[i];
            }
            if (!string.IsNullOrEmpty(charset))
            {
                try { return Encoding.GetEncoding(charset).GetString(bytes); }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
            }
            return Encoding.UTF8.GetString(bytes);
        }

        private static string Words(string value)
        {
            value = Regex.Replace(value, @"(?<=\?=)\s+(?==\?)", "");
            string decoded = Decode(value, "", "");
            return Regex.Replace(decoded, @"=\?([^?\s]{1,60})\?([bBqQ])\?([^?]*)\?=", m =>
                m.Groups[2].Value.ToUpperInvariant() == "B"
                    ? Decode(m.Groups[3].Value, "base64", m.Groups[1].Value)
                    : Decode(m.Groups[3].Value.Replace('_', ' '), "quoted-printable", m.Groups[1].Value));
        }

        private static string Param(string type, string key)
        {
            var match = Regex.Match(type, ";\\s*" + key + "\\s*=\\s*(?:\"([^\"]*)\"|([^;\\s]+))", RegexOptions.IgnoreCase);
            return match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
        }

        private static void ReadPart(string raw, int depth, ref int budget, ref string plain, ref string html, Email message)
        {
            if (depth > 10 || --budget < 0 || plain != null) return;
            int split = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            string headers = Regex.Replace(split < 0 ? raw : raw.Substring(0, split), @"\r\n[ \t]+", " ");
            if (depth == 0)
            {
                message.Subject = Words(Header(headers, "Subject"));
                message.From = Words(Header(headers, "From"));
                message.To = Words(Header(headers, "To"));
                DateTimeOffset date;
                string stamp = Regex.Replace(Header(headers, "Date"), @"\s*\([^()]*\)$", "");
                if (DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date))
                    message.Timestamp = date.UtcDateTime;
            }
            if (split < 0 || Header(headers, "Content-Disposition").StartsWith("attachment", StringComparison.OrdinalIgnoreCase)) return;
            string type = Header(headers, "Content-Type");
            string media = type.Split(';')[0].Trim().ToLowerInvariant();
            if (media.StartsWith("multipart/"))
            {
                string boundary = Param(type, "boundary");
                if (boundary.Length == 0 || boundary.Length > 120) return;
                string delimiter = "\r\n--" + boundary;
                int start = raw.IndexOf(delimiter, split, StringComparison.Ordinal);
                while (start >= 0 && budget > 0 && plain == null)
                {
                    int after = start + delimiter.Length;
                    if (after + 1 >= raw.Length || raw[after] == '-') break;
                    int body = raw.IndexOf("\r\n", after, StringComparison.Ordinal);
                    if (body < 0) break;
                    int next = raw.IndexOf(delimiter, body + 2, StringComparison.Ordinal);
                    int end = next < 0 ? raw.Length : next;
                    ReadPart(raw.Substring(body + 2, end - body - 2), depth + 1, ref budget, ref plain, ref html, message);
                    start = next;
                }
                return;
            }
            if (media != "" && media != "text/plain" && media != "text/html") return;
            string text = Decode(raw.Substring(split + 4), Header(headers, "Content-Transfer-Encoding").ToLowerInvariant(), Param(type, "charset"));
            if (string.IsNullOrWhiteSpace(text)) return;
            if (media == "text/html") html = text;
            else plain = text;
        }

        internal static Email Parse(byte[] raw)
        {
            var message = new Email();
            int budget = 100;
            string plain = null, html = null;
            ReadPart(Octets(raw), 0, ref budget, ref plain, ref html, message);
            if (plain == null && html != null)
            {
                // Convert to inert text. Never load scripts, links, or remote images.
                try
                {
                    html = Regex.Replace(html, @"(?is)<(script|style|head)\b[^>]*>.*?</\1>", "", RegexOptions.None, TimeSpan.FromSeconds(1));
                    html = Regex.Replace(html, @"(?i)<(?:br|/p|/div|/tr)\b[^>]{0,1000}>", "\n");
                    plain = WebUtility.HtmlDecode(Regex.Replace(html, @"<[^>]{0,4096}>", "", RegexOptions.None, TimeSpan.FromSeconds(1)));
                }
                catch (RegexMatchTimeoutException)
                {
                    plain = "This HTML message is too complex to display.";
                }
            }
            if (message.Subject.Length == 0) message.Subject = "(no subject)";
            message.Body = (plain ?? "").Trim();
            message.Snippet = Regex.Replace(message.Body.Substring(0, Math.Min(200, message.Body.Length)), @"\s+", " ");
            return message;
        }
    }
}
