using System;
using System.Text;

namespace GmailMobile.Services
{
    // Streams plain-text MIME parts as linkified, framed records. Lines are
    // buffered so a URL split across network chunks is still recognized, and
    // a pathologically long line force-flushes in bounded pieces without
    // splitting a surrogate pair or turning a truncated URL prefix into a link.
    internal sealed class TextBodyConverter : BodyConverter
    {
        private readonly StringBuilder line = new StringBuilder(BodyStream.MaxRecordChars + 2);
        private bool continues;   // this buffer continues a line that was force-flushed
        private bool midToken;    // this buffer starts inside a token from a force-flush

        internal TextBodyConverter(BodyRecordWriter writer) : base(writer) { }

        internal override void Write(char[] chars, int count)
        {
            for (int i = 0; i < count; i++)
            {
                char c = chars[i];
                if (c == '\n')
                {
                    // Normalize the CRLF of an original message to a plain line end.
                    if (line.Length > 0 && line[line.Length - 1] == '\r') line.Length--;
                    if (line.Length == 0)
                    {
                        // A newline right after a force-flush still only ends
                        // the current line; a real blank line is a paragraph.
                        if (continues) Writer.NewLine();
                        else Writer.Gap();
                        continues = false;
                        midToken = false;
                        continue;
                    }
                    FlushLine(true);
                    continue;
                }
                line.Append(c);
                // Hold a trailing high surrogate until its low surrogate
                // arrives so a record boundary can never split the pair.
                if (line.Length >= BodyStream.MaxRecordChars && !char.IsHighSurrogate(c))
                    ForceFlush();
            }
        }

        internal override void Finish()
        {
            if (line.Length > 0) FlushLine(true);
            else if (continues) Writer.NewLine();
        }

        private void FlushLine(bool endOfLine)
        {
            if (line.Length == 0) return;
            string text = line.ToString();
            line.Clear();
            // A source line end is always a token boundary.
            Emit(text, midToken, false);
            midToken = false;
            if (endOfLine)
            {
                Writer.NewLine();
                continues = false;
            }
        }

        private void ForceFlush()
        {
            if (line.Length == 0) return;
            int split = line.Length;
            // Keep a surrogate pair together; hold the high surrogate for the
            // next chunk when the limit lands between the two halves.
            if (split > 1 && char.IsHighSurrogate(line[split - 1])) split--;

            // Prefer the last word gap so an ordinary URL stays in one piece.
            int boundary = split;
            while (boundary > 0 && !char.IsWhiteSpace(line[boundary - 1])) boundary--;
            bool endsMidToken;
            if (boundary > 0)
            {
                split = boundary;
                endsMidToken = false;
            }
            else
            {
                // No word gap: the token continues in the next chunk (even if
                // the buffer happens to end there), so it must not be linked.
                endsMidToken = true;
            }

            string text = line.ToString(0, split);
            int rest = line.Length - split;
            string tail = rest > 0 ? line.ToString(split, rest) : "";
            line.Clear();
            if (tail.Length > 0) line.Append(tail);
            Emit(text, midToken, endsMidToken);
            midToken = endsMidToken;
            continues = true;
        }

        private void Emit(string text, bool startsMidToken, bool endsMidToken)
        {
            foreach (var span in TextLinkifier.Build(text, startsMidToken, endsMidToken))
                Writer.Span(BodyRecordWriter.Flags(false, false, false, false, false, false, 0, -1, span.Link), span.Text);
        }
    }
}
