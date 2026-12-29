using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using GmailMobile.Localization;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    internal static class MailMime
    {
        private const int MaxHeaderChars = 65536;

        // Parse only sees the 8 KiB preview bytes fetched by GmailImap, so the
        // decoded body is bounded by the fetch and needs no separate cap.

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
                bytes = FromBase64(text);
                if (bytes == null) return "";
            }
            else if (transfer == "quoted-printable")
            {
                // A decoded payload is never larger than its encoded octets.
                bytes = new byte[text.Length];
                int used = 0;
                var decoder = new MimeTransferDecoder(transfer, (block, count) =>
                {
                    Buffer.BlockCopy(block, 0, bytes, used, count);
                    used += count;
                }, text.Length);
                decoder.Write(text);
                decoder.Finish();
                Array.Resize(ref bytes, used);
            }
            else
            {
                bytes = new byte[text.Length];
                for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)text[i];
            }
            if (!string.IsNullOrEmpty(charset))
            {
                try { return MimeStreamReader.EncodingFor(charset).GetString(bytes); }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
            }
            return Encoding.UTF8.GetString(bytes);
        }

        // MIME previews stop at the fetch boundary and real headers carry stray
        // whitespace or damaged padding. Whitespace is removed and only
        // complete, alphabet-valid quartets reach Convert.FromBase64String, so a
        // cut preview cannot raise (and log) a first-chance FormatException on
        // every list and reader load. Returns null when nothing is decodable;
        // valid Base64 keeps its exact bytes and padding.
        internal static byte[] FromBase64(string text)
        {
            if (string.IsNullOrEmpty(text)) return new byte[0];
            var clean = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
                if (!char.IsWhiteSpace(text[i])) clean.Append(text[i]);
            // Bits of an incomplete trailing quartet cannot be recovered.
            int length = clean.Length - clean.Length % 4;
            if (length == 0) return new byte[0];
            int padding = 0;
            for (int i = 0; i < length; i++)
            {
                char c = clean[i];
                if (c == '=')
                {
                    // Padding is legal only in the last two positions.
                    if (i < length - 2 || ++padding > 2) return null;
                    continue;
                }
                if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
                    (c >= '0' && c <= '9') || c == '+' || c == '/')) return null;
            }
            // A single '=' must close the final quartet ("ABC=" not "AB=C").
            if (padding > 0 && clean[length - 1] != '=') return null;
            try { return Convert.FromBase64String(clean.ToString(0, length)); }
            catch (FormatException) { return null; }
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

        // Match an entire MIME delimiter line. A prefix of a nested boundary
        // (e.g. --outer-alt) is not a delimiter for --outer.
        private static int Boundary(string raw, string marker, int start, int end,
            out int childStart, out bool closing)
        {
            childStart = end;
            closing = false;
            while (start < end)
            {
                int pos = raw.IndexOf(marker, start, end - start, StringComparison.Ordinal);
                if (pos < 0) break;
                start = pos + marker.Length;
                if (pos > 0 && raw[pos - 1] != '\n') continue;
                int tail = start;
                closing = tail + 1 < end && raw[tail] == '-' && raw[tail + 1] == '-';
                if (closing) tail += 2;
                while (tail < end && (raw[tail] == ' ' || raw[tail] == '\t')) tail++;
                if (tail < end && raw[tail] == '\r') tail++;
                if (tail < end && raw[tail] != '\n') continue;
                childStart = Math.Min(end, tail + 1);
                return pos;
            }
            return -1;
        }

        // Choose one readable branch locally. A later text attachment cannot
        // replace an earlier HTML body, even in a nested multipart/mixed.
        private static string ReadPart(string raw, int start, int end, int depth,
            ref int budget, Email message)
        {
            if (start >= end || depth > 10 || --budget < 0) return null;
            int split = start, bodyStart = end;
            while (split < end)
            {
                int lf = raw.IndexOf('\n', split, end - split);
                if (lf < 0) { split = end; break; }
                if (lf == split || (lf == split + 1 && raw[split] == '\r'))
                {
                    bodyStart = lf + 1;
                    break;
                }
                split = lf + 1;
            }
            string headers = Regex.Replace(raw.Substring(start, Math.Min(split - start, MaxHeaderChars)), @"\r?\n[ \t]+", " ");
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
            if (bodyStart >= end) return null;
            string type = Header(headers, "Content-Type");
            string disposition = Header(headers, "Content-Disposition");
            if (disposition.StartsWith("attachment", StringComparison.OrdinalIgnoreCase) ||
                MimeStreamReader.Parameter(disposition, "filename").Length != 0 ||
                MimeStreamReader.Parameter(type, "name").Length != 0) return null;
            string media = type.Split(';')[0].Trim().ToLowerInvariant();
            if (media.StartsWith("multipart/", StringComparison.Ordinal))
            {
                string boundary = MimeStreamReader.Parameter(type, "boundary");
                if (boundary.Length == 0 || boundary.Length > 200) return null;
                string marker = "--" + boundary;
                int child;
                bool closing;
                int pos = Boundary(raw, marker, bodyStart, end, out child, out closing);
                while (pos >= 0 && !closing && child < end && budget > 0)
                {
                    int nextStart;
                    pos = Boundary(raw, marker, child, end, out nextStart, out closing);
                    string body = ReadPart(raw, child, pos < 0 ? end : pos, depth + 1, ref budget, message);
                    if (!string.IsNullOrWhiteSpace(body)) return body;
                    child = nextStart;
                }
                return null;
            }
            if (media != "" && media != "text/plain" && media != "text/html") return null;
            string text = Decode(raw.Substring(bodyStart, end - bodyStart),
                Header(headers, "Content-Transfer-Encoding").ToLowerInvariant(), MimeStreamReader.Parameter(type, "charset"));
            return MailPreviewText.Readable(text, media == "text/html");
        }

        internal static Email Parse(byte[] raw)
        {
            var message = new Email();
            int budget = 100;
            string text = Octets(raw);
            string body = ReadPart(text, 0, text.Length, 0, ref budget, message) ?? string.Empty;
            message.Body = body.Trim();
            string preview = MailPreviewText.Plain(body);
            message.Snippet = preview.Length == 0 ? AppStrings.Current.NoPreview : preview;
            return message;
        }
    }
}
