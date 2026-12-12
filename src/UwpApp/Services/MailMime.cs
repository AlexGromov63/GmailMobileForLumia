using System;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using GmailMobile.Localization;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    internal static class MailMime
    {
        private const int MaxHeaderChars = 65536;
        private const int MaxHtmlChars = 262144;
        private const int MaxBodyChars = 100000;

        // Preserve the original octets until each MIME part declares its charset.
        private static string Octets(byte[] bytes)
        {
            // Latin-1 maps bytes directly to characters and avoids a second
            // full-size char array. Fall back for runtimes without that code page.
            try { return Encoding.GetEncoding(28591).GetString(bytes); }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }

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
                // FromBase64String ignores MIME whitespace. Only make a cleaned
                // copy for a truncated or otherwise invalid preview.
                try { bytes = Convert.FromBase64String(text); }
                catch (FormatException)
                {
                    string data = Regex.Replace(text, @"\s", "");
                    try { bytes = Convert.FromBase64String(data.Substring(0, data.Length / 4 * 4)); }
                    catch (FormatException) { return ""; }
                }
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

        private static int IndexOf(string raw, string value, int start, int end)
        {
            int count = end - start;
            if (count < value.Length) return -1;
            return raw.IndexOf(value, start, count, StringComparison.Ordinal);
        }

        // Traverse MIME parts as ranges. Only a part that will actually be read
        // is copied into a new string; attachments are never materialized.
        private static void ReadPart(string raw, int start, int length, int depth,
            ref int budget, ref string plain, ref string html, Email message)
        {
            if (length <= 0 || depth > 10 || --budget < 0 || plain != null) return;
            int end = start + length;
            int split = IndexOf(raw, "\r\n\r\n", start, end);
            int headerLength = split < 0
                ? Math.Min(length, MaxHeaderChars)
                : Math.Min(split - start, MaxHeaderChars);
            string headers = Regex.Replace(raw.Substring(start, headerLength), @"\r\n[ \t]+", " ");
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
            int bodyStart = split + 4;
            if (bodyStart > end) return;

            if (media.StartsWith("multipart/"))
            {
                string boundary = Param(type, "boundary");
                if (boundary.Length == 0 || boundary.Length > 120) return;
                string delimiter = "\r\n--" + boundary;
                // The blank line after the headers already supplies the CRLF that
                // precedes the first boundary, so search from split + 2.
                int part = IndexOf(raw, delimiter, split + 2, end);
                while (part >= 0 && budget > 0 && plain == null)
                {
                    int after = part + delimiter.Length;
                    if (after + 1 >= end || raw[after] == '-') break;
                    int lineEnd = IndexOf(raw, "\r\n", after, end);
                    if (lineEnd < 0) break;
                    int childStart = lineEnd + 2;
                    int next = IndexOf(raw, delimiter, childStart, end);
                    int childEnd = next < 0 ? end : next;
                    ReadPart(raw, childStart, childEnd - childStart, depth + 1,
                        ref budget, ref plain, ref html, message);
                    part = next;
                }
                return;
            }

            if (media != "" && media != "text/plain" && media != "text/html") return;
            if (bodyStart >= end) return;
            string text = Decode(raw.Substring(bodyStart, end - bodyStart),
                Header(headers, "Content-Transfer-Encoding").ToLowerInvariant(), Param(type, "charset"));
            if (string.IsNullOrWhiteSpace(text)) return;
            if (media == "text/html") html = text;
            else plain = text;
        }

        internal static Email Parse(byte[] raw)
        {
            var message = new Email();
            int budget = 100;
            string plain = null, html = null;
            string text = Octets(raw);
            ReadPart(text, 0, text.Length, 0, ref budget, ref plain, ref html, message);
            if (plain == null && html != null)
            {
                // Bound regex work and output size before converting to inert text.
                // Never load scripts, links, or remote images.
                if (html.Length > MaxHtmlChars)
                {
                    html = html.Substring(0, MaxHtmlChars);
                    message.IsBodyTruncated = true;
                }
                try
                {
                    html = Regex.Replace(html, @"(?is)<(script|style|head)\b[^>]*>.*?</\1>", "", RegexOptions.None, TimeSpan.FromSeconds(1));
                    html = Regex.Replace(html, @"(?i)<(?:br|/p|/div|/tr)\b[^>]{0,1000}>", "\n");
                    plain = WebUtility.HtmlDecode(Regex.Replace(html, @"<[^>]{0,4096}>", "", RegexOptions.None, TimeSpan.FromSeconds(1)));
                }
                catch (RegexMatchTimeoutException)
                {
                    plain = AppStrings.Current.HtmlTooComplex;
                }
            }
            string body = (plain ?? "").Trim();
            if (body.Length > MaxBodyChars)
            {
                body = body.Substring(0, MaxBodyChars);
                message.IsBodyTruncated = true;
            }
            message.Body = body;
            message.Snippet = body.Length == 0
                ? AppStrings.Current.NoPreview
                : Regex.Replace(body.Substring(0, Math.Min(200, body.Length)), @"\s+", " ");
            return message;
        }
    }
}
