using System;
using System.Text;
using System.Net;
using System.Text.RegularExpressions;

namespace GmailMobile.Services
{
    internal static class MailPreviewText
    {
        // A missing/wrong Content-Type and escaped HTML occur in both MIME
        // text alternatives and display headers. Require structural markup at
        // the start, not a random angle bracket, address or inline code sample.
        internal const int ProbeChars = 2048;
        private static readonly Regex BlockStart = new Regex(
            @"\A[\s\uFEFF\u200B]*(?><!--[\s\S]*?-->\s*)*<(?:!doctype\s+html|html|head|body|p|div|span|table|tr|td|br|h[1-6]|ul|ol|li|blockquote|section|article|center|style)(?=[\s/>])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Editors sometimes wrap an escaped message in ordinary HTML.
        // Leave embedded examples in code/pre and surrounding prose alone.
        private static readonly Regex Wrapper = new Regex(
            @"\A\s*(?><(?:html|body|div|p|span)(?:\s[^<>]*)?>\s*)+(?=&)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // -1 is plain text, 0 is markup, 1 or 2 is escaped markup.
        internal static int MarkupDepth(string value)
        {
            if (string.IsNullOrEmpty(value)) return -1;
            if (value.IndexOf('<') < 0 && value.IndexOf('&') < 0) return -1;
            string sample = value.Length > ProbeChars ? value.Substring(0, ProbeChars) : value;
            int fallback = -1;
            if (sample.IndexOf('&') >= 0)
            {
                var wrapper = Wrapper.Match(sample);
                if (wrapper.Success)
                {
                    fallback = 0;
                    sample = sample.Substring(wrapper.Length);
                }
            }
            for (int depth = 0; depth <= 2; depth++)
            {
                if (BlockStart.IsMatch(sample)) return depth;
                if (depth == 2 || sample.IndexOf('&') < 0) break;
                string decoded = WebUtility.HtmlDecode(sample);
                if (decoded == sample) break;
                sample = decoded;
            }
            return fallback;
        }

        // Preserve line breaks in ordinary text. Inferred markup is only
        // converted to inert text, never passed to the browser.
        internal static string Readable(string value, bool declaredHtml = false)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            int depth = MarkupDepth(value);
            if (!declaredHtml && depth < 0) return value;
            for (int i = 0; i < depth; i++) value = WebUtility.HtmlDecode(value);
            return FromHtml(value, 65536);
        }

        internal static string Header(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            // Keep a reply/forward prefix while cleaning the original heading.
            int offset = 0;
            while (offset < value.Length)
            {
                int colon = value.IndexOf(':', offset, Math.Min(4, value.Length - offset));
                if (colon < 0) break;
                string prefix = value.Substring(offset, colon - offset);
                if (!prefix.Equals("Re", StringComparison.OrdinalIgnoreCase) &&
                    !prefix.Equals("Fw", StringComparison.OrdinalIgnoreCase) &&
                    !prefix.Equals("Fwd", StringComparison.OrdinalIgnoreCase)) break;
                offset = colon + 1;
                while (offset < value.Length && char.IsWhiteSpace(value[offset])) offset++;
            }
            if (offset == 0) return Plain(Readable(value), 65536);
            return Plain(value.Substring(0, offset) + Readable(value.Substring(offset)), 65536);
        }

        internal static string Sender(string value)
        {
            // Keep the address visible and leave the raw From field intact for Reply.
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            int start = value.LastIndexOf('<');
            if (start > 0 && value.EndsWith(">", StringComparison.Ordinal) &&
                value.IndexOf('@', start) > start)
            {
                string name = Header(value.Substring(0, start));
                return (name.Length > 0 ? name + " " : "") + Plain(value.Substring(start), 320);
            }
            return Header(value);
        }

        // Use the reader's inert streaming parser, including truncated tags and
        // unfinished script/style sections, instead of stripping tags with regex.
        internal static string FromHtml(string html, int limit = 200)
        {
            var records = new StringBuilder();
            var converter = new HtmlBodyConverter(new BodyRecordWriter(part => records.Append(part)), readFonts: false);
            var bounded = (html ?? string.Empty);
            if (bounded.Length > 65536) bounded = bounded.Substring(0, 65536);
            var chars = bounded.ToCharArray();
            converter.Write(chars, chars.Length);
            converter.Finish();
            return FromLines(new EmailBodyDecoder().Decode(records.ToString(), true), limit);
        }

        internal static string FromLines(System.Collections.Generic.IEnumerable<BodyLine> lines, int limit = 200)
        {
            var text = new StringBuilder();
            foreach (var line in lines)
            {
                foreach (var span in line.Spans)
                    text.Append(span.IsImage ? span.ImageAlt : span.Text);
                text.Append(' ');
            }
            return Plain(text.ToString(), limit);
        }

        // Plain text stays plain: comparisons, angle-bracket URLs, literal HTML
        // examples and source code are content, not markup to be stripped.
        internal static string Plain(string value, int limit = 200)
        {
            if (string.IsNullOrEmpty(value) || limit <= 0) return string.Empty;
            var result = new StringBuilder();
            bool space = false;
            foreach (char c in value)
            {
                if (char.IsWhiteSpace(c)) { space = result.Length > 0; continue; }
                if (char.IsControl(c) || c == '\u200b' || c == '\ufeff' || c == '\u00ad' ||
                    c == '\ufffe' || c == '\uffff' || (c >= '\u202a' && c <= '\u202e')) continue;
                if (space && result.Length < limit) result.Append(' ');
                space = false;
                if (result.Length >= limit) break;
                result.Append(c);
            }
            if (result.Length > 0 && char.IsHighSurrogate(result[result.Length - 1])) result.Length--;
            return result.ToString().Trim();
        }
    }
}
