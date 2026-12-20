using System;
using System.Text;

namespace GmailMobile.Services
{
    internal static class MailPreviewText
    {
        // Use the reader's inert streaming parser, including truncated tags and
        // unfinished script/style sections, instead of stripping tags with regex.
        internal static string FromHtml(string html, int limit = 200)
        {
            var records = new StringBuilder();
            var converter = new HtmlBodyConverter(new BodyRecordWriter(part => records.Append(part)));
            var bounded = (html ?? string.Empty);
            if (bounded.Length > 65536) bounded = bounded.Substring(0, 65536);
            var chars = bounded.ToCharArray();
            converter.Write(chars, chars.Length);
            converter.Finish();
            var text = new StringBuilder();
            foreach (var line in new EmailBodyDecoder().Decode(records.ToString(), true))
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
                if (char.IsControl(c) || c == '\u200b' || c == '\ufeff') continue;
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
