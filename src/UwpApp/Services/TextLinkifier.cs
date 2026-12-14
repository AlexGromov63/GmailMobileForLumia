using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace GmailMobile.Services
{
    // Turns plain-text lines into styled spans. Recognized URLs and email
    // addresses become links. Angle brackets are treated as link delimiters
    // only when the enclosed text is itself a URL or address, so ordinary
    // bracketed text survives intact; for "Bob <bob@example.com>" the address
    // becomes a mailto link and the surrounding text is untouched.
    internal static class TextLinkifier
    {
        // The trailing lookahead makes an over-long token fail to match instead
        // of matching a truncated prefix. A shortened link would open the wrong
        // destination, so such a token stays plain text.
        private const int MaxTokenChars = 2040;
        private static readonly Regex Pattern = new Regex(
            "<(?<bracketed>[^<>\\s]{3," + MaxTokenChars + "})>" +
            "|(?<url>\\b(?:https?://|mailto:)[^<>\\s]{1," + MaxTokenChars + "})(?![^<>\\s])" +
            "|(?<www>\\bwww\\.[^<>\\s]{1," + MaxTokenChars + "})(?![^<>\\s])" +
            "|(?<mail>\\b[A-Za-z0-9._%+-]{1,64}@[A-Za-z0-9-]+(?:\\.[A-Za-z0-9-]+)+\\b)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // A candidate is only a link when it resolves to a usable target.
        internal static string Target(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string trimmed = text.Trim();
            if (trimmed.Length == 0 || trimmed.Length > MaxTokenChars) return null;
            string lower = trimmed.ToLowerInvariant();
            if (lower.StartsWith("http://", StringComparison.Ordinal) ||
                lower.StartsWith("https://", StringComparison.Ordinal) ||
                lower.StartsWith("mailto:", StringComparison.Ordinal)) return trimmed;
            if (lower.StartsWith("www.", StringComparison.Ordinal)) return "https://" + trimmed;
            int at = trimmed.IndexOf('@');
            if (at > 0 && at < trimmed.Length - 1 && trimmed.IndexOf('.', at) >= 0 &&
                trimmed.IndexOfAny(new[] { ' ', '/', '\\' }) < 0) return "mailto:" + trimmed;
            return null;
        }

        // startsMidToken/endsMidToken describe force-split chunks of one long
        // line. A match touching such an edge cannot be trusted, because the
        // token itself may continue in the neighbouring chunk.
        internal static List<BodySpan> Build(string line, bool startsMidToken = false, bool endsMidToken = false)
        {
            var spans = new List<BodySpan>();
            var plain = new StringBuilder();
            int last = 0;
            foreach (Match match in Pattern.Matches(line))
            {
                if (startsMidToken && match.Index == 0) continue;
                if (endsMidToken && match.Index + match.Length == line.Length) continue;
                bool bracketed = match.Groups["bracketed"].Success;
                string label = bracketed ? match.Groups["bracketed"].Value : match.Value;
                string target = Target(label);
                string suffix = "";
                if (target != null && !bracketed)
                {
                    // Move trailing punctuation such as a sentence period or an
                    // unbalanced closing parenthesis back into plain text.
                    int keep = label.Length;
                    while (keep > 0 && IsTrailing(label[keep - 1]))
                    {
                        char c = label[keep - 1];
                        if (c == ')' && label.IndexOf('(') >= 0) break;
                        if (c == ']' && label.IndexOf('[') >= 0) break;
                        keep--;
                    }
                    if (keep == 0) target = null;
                    else if (keep < label.Length)
                    {
                        suffix = label.Substring(keep);
                        label = label.Substring(0, keep);
                        target = Target(label);
                    }
                }
                if (target == null) continue;
                plain.Append(line, last, match.Index - last);
                if (plain.Length > 0) { spans.Add(new BodySpan { Text = plain.ToString() }); plain.Clear(); }
                spans.Add(new BodySpan { Text = label, Link = target });
                if (suffix.Length > 0) plain.Append(suffix);
                last = match.Index + match.Length;
            }
            if (last < line.Length) plain.Append(line, last, line.Length - last);
            if (plain.Length > 0) spans.Add(new BodySpan { Text = plain.ToString() });
            return spans;
        }

        private static bool IsTrailing(char c) =>
            c == '.' || c == ',' || c == ';' || c == ':' || c == '!' || c == '?' ||
            c == ')' || c == ']' || c == '"' || c == '\'' || c == '*';
    }
}
