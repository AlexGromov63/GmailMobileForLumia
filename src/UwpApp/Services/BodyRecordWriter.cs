using System;
using System.Text;

namespace GmailMobile.Services
{
    // Serializes styled spans into the framed record stream consumed by
    // EmailBodyDecoder. Whitespace-only output is suppressed until real content
    // appears, so an empty or blank MIME part never reserves the alternative
    // branch or emits leading blank lines. Long payloads split into
    // continuation records so a page boundary never holds back too much.
    internal sealed class BodyRecordWriter
    {
        private readonly Action<string> write;
        private bool contentSeen, endedWithNewline = true;

        internal BodyRecordWriter(Action<string> write) { this.write = write; }

        // Canonical flag string shared with the decoder: B bold, I italic,
        // U underline, M monospace, S secondary color, D large, Q quote depth,
        // L list-marker level, P image alt text length:base64, H: link target
        // (always last, runs to the end).
        internal static string Flags(bool bold, bool italic, bool underline, bool mono,
            bool secondary, bool large, int quoteDepth, int markerLevel, string link,
            string imageAlt = null, string imageSource = null, int imageWidth = 0, int imageHeight = 0,
            int face = 0, int fontPixels = 0)
        {
            var flags = new StringBuilder();
            if (bold) flags.Append('B');
            if (italic) flags.Append('I');
            if (underline) flags.Append('U');
            if (mono) flags.Append('M');
            if (secondary) flags.Append('S');
            if (large) flags.Append('D');
            if (face > 0) flags.Append('F').Append(face);
            if (fontPixels > 0) flags.Append('J').Append(fontPixels);
            if (quoteDepth > 0) flags.Append('Q').Append(quoteDepth);
            if (markerLevel >= 0) flags.Append('L').Append(markerLevel);
            if (imageAlt != null)
            {
                // An empty alt string still marks the span as an image. Base64
                // keeps the payload free of framing and flag characters.
                string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(imageAlt));
                flags.Append('P').Append(encoded.Length.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .Append(':').Append(encoded);
            }
            if (!string.IsNullOrEmpty(imageSource) && imageSource.Length <= 2048)
            {
                string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(imageSource));
                flags.Append('V').Append(encoded.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(':').Append(encoded);
            }
            if (imageWidth > 0) flags.Append('W').Append(imageWidth);
            if (imageHeight > 0) flags.Append('Z').Append(imageHeight);
            if (!string.IsNullOrEmpty(link))
            {
                string target = SanitizeLink(link);
                if (target.Length > 0) flags.Append("H:").Append(target);
            }
            return flags.ToString();
        }

        // A target that cannot be represented exactly is dropped instead of
        // truncated: a shortened URL would silently open the wrong page.
        private const int MaxLinkChars = 4096;
        private const int MaxLinkSourceChars = 2048;

        private static string SanitizeLink(string link)
        {
            if (link.Length > MaxLinkSourceChars) return "";
            var clean = new StringBuilder(link.Length);
            for (int i = 0; i < link.Length; i++)
            {
                char c = link[i];
                if (c == ' ')
                {
                    if (clean.Length + 3 > MaxLinkChars) return "";
                    clean.Append("%20");
                }
                else if (c >= ' ' && !BodyStream.IsFraming(c))
                {
                    if (clean.Length + 1 > MaxLinkChars) return "";
                    clean.Append(c);
                }
            }
            return clean.ToString();
        }

        internal void Span(string spanFlags, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (!contentSeen)
            {
                if (IsBlank(text)) return;
                contentSeen = true;
            }
            WriteSpan(spanFlags, text);
        }

        internal void NewLine()
        {
            if (!contentSeen || endedWithNewline) return;
            WriteSpan("", "\n");
        }

        // An explicit line break (such as <br>) is not idempotent: two breaks
        // in a row must leave a visible blank line.
        internal void Break()
        {
            if (!contentSeen) return;
            WriteSpan("", "\n");
        }

        // A paragraph gap is an empty line between two line breaks.
        internal void Gap()
        {
            NewLine();
            if (contentSeen) WriteSpan("", "\n");
        }

        internal void Rule()
        {
            if (!contentSeen) return;
            NewLine();
            write(BodyStream.Rule.ToString());
            endedWithNewline = true;
        }

        internal void Finish() => NewLine();

        private static bool IsBlank(string text)
        {
            for (int i = 0; i < text.Length; i++)
                if (!char.IsWhiteSpace(text[i])) return false;
            return true;
        }

        private void WriteSpan(string spanFlags, string text)
        {
            string markerFlags = spanFlags;
            for (int start = 0; start < text.Length;)
            {
                int take = Math.Min(text.Length - start, BodyStream.MaxRecordChars);
                // Never separate a surrogate pair at a record boundary.
                if (start + take < text.Length && take > 1 &&
                    char.IsHighSurrogate(text[start + take - 1]) && char.IsLowSurrogate(text[start + take]))
                    take--;
                var record = new StringBuilder(take + markerFlags.Length + 4);
                record.Append(BodyStream.RecordStart).Append(markerFlags).Append(BodyStream.FlagsEnd);
                BodyStream.EscapePayload(text.Substring(start, take), record);
                record.Append(BodyStream.RecordEnd);
                write(record.ToString());
                endedWithNewline = text[start + take - 1] == '\n';
                start += take;
                // Continuations keep every style including the link target,
                // but repeat a list marker only on the first segment.
                if (HasMarker(markerFlags)) markerFlags = WithoutMarker(spanFlags);
            }
        }

        // Flags are parsed in order so letters inside the P (image alt) or H:
        // payloads can never be mistaken for the L marker.
        private static int MarkerEnd(string flags)
        {
            int i = 0;
            while (i < flags.Length)
            {
                char c = flags[i];
                if (c == 'H' && i + 1 < flags.Length && flags[i + 1] == ':') return -1;
                if (c == 'P' || c == 'V')
                {
                    i++;
                    int length = 0;
                    while (i < flags.Length && flags[i] >= '0' && flags[i] <= '9')
                    {
                        length = length * 10 + (flags[i] - '0');
                        i++;
                    }
                    if (i < flags.Length && flags[i] == ':') i++;
                    i += length;
                    continue;
                }
                if (c == 'Q' || c == 'L')
                {
                    i++;
                    while (i < flags.Length && flags[i] >= '0' && flags[i] <= '9') i++;
                    if (c == 'L') return i;
                    continue;
                }
                i++;
            }
            return -1;
        }

        private static bool HasMarker(string flags) => MarkerEnd(flags) >= 0;

        private static string WithoutMarker(string flags)
        {
            int end = MarkerEnd(flags);
            if (end < 0) return flags;
            int start = end - 1;
            while (start > 0 && flags[start - 1] >= '0' && flags[start - 1] <= '9') start--;
            if (start > 0) start--;
            return start < 0 ? flags : flags.Remove(start, end - start);
        }
    }

    // Stateful source converter: MIME chunks in, framed records out. Both
    // implementations tolerate splits at any character boundary.
    internal abstract class BodyConverter
    {
        protected readonly BodyRecordWriter Writer;
        protected BodyConverter(BodyRecordWriter writer) { Writer = writer; }
        internal abstract void Write(char[] chars, int count);
        internal abstract void Finish();
    }
}
