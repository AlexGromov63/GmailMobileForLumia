using System;
using System.Collections.Generic;
using System.Text;

namespace GmailMobile.Services
{
    // Decodes fixed-size pages of the presentation stream into styled lines.
    // Records are self-contained, so every page decodes independently and the
    // reader can re-read any page without extra state. An incomplete trailing
    // record is held back and prepended to the next page by the view model.
    internal sealed class EmailBodyDecoder
    {
        // Bounds the holdback: a payload never exceeds 8 KiB and escaping can
        // double it, so a larger holdback means a damaged stream and is
        // rendered best-effort.
        private const int MaxHoldback = BodyStream.MaxRecordChars * 2 + 512;

        private readonly StringBuilder pending = new StringBuilder();

        internal bool HasPending => pending.Length != 0;
        internal void Reset() => pending.Clear();

        internal IReadOnlyList<BodyLine> Decode(string page, bool flush)
        {
            string buffer;
            if (pending.Length > 0)
            {
                pending.Append(page ?? "");
                buffer = pending.ToString();
                pending.Clear();
            }
            else buffer = page ?? "";

            int cut;
            if (flush) cut = buffer.Length;
            else
            {
                cut = SafeCut(buffer);
                if (cut < 0)
                {
                    // No complete record yet: keep everything for the next
                    // page unless the holdback grows pathologically large.
                    if (buffer.Length > MaxHoldback) cut = buffer.Length;
                    else { pending.Append(buffer); return new List<BodyLine>(); }
                }
            }
            if (cut < buffer.Length) pending.Append(buffer, cut, buffer.Length - cut);
            return Parse(buffer, cut);
        }

        // Returns the end of the last complete record (plus any stray plain
        // text after it), or -1 when the buffer holds no complete record.
        // Unframed text, for example the no-readable-text notice, is safe to
        // cut at any point.
        private static int SafeCut(string buffer)
        {
            int cut = -1, i = 0;
            while (i < buffer.Length)
            {
                char c = buffer[i];
                if (c == BodyStream.RecordStart)
                {
                    int end = buffer.IndexOf(BodyStream.RecordEnd, i + 1);
                    if (end < 0) break; // The record continues on the next page.
                    i = end + 1;
                    cut = i;
                    continue;
                }
                if (c == BodyStream.Rule) { i++; cut = i; continue; }
                i++;
                cut = i;
            }
            if (cut > 0 && cut < buffer.Length &&
                char.IsHighSurrogate(buffer[cut - 1]) && char.IsLowSurrogate(buffer[cut])) cut--;
            return cut;
        }

        private static List<BodyLine> Parse(string buffer, int end)
        {
            var lines = new List<BodyLine>();
            var current = new BodyLine();
            var stray = new StringBuilder();
            bool lastWasBlank = false;

            void AddSpan(BodySpan span)
            {
                if (string.IsNullOrEmpty(span.Text)) return;
                current.Spans.Add(span);
                if (span.MarkerLevel >= 0 && current.MarkerLevel < 0) current.MarkerLevel = span.MarkerLevel;
                if (span.QuoteDepth > current.QuoteDepth) current.QuoteDepth = span.QuoteDepth;
            }

            void FlushStray()
            {
                if (stray.Length == 0) return;
                AddSpan(new BodySpan { Text = stray.ToString() });
                stray.Clear();
            }

            void EndLine()
            {
                FlushStray();
                if (current.Rule || current.Spans.Count > 0)
                {
                    lines.Add(current);
                    lastWasBlank = false;
                }
                else if (lines.Count > 0 && !lastWasBlank)
                {
                    lines.Add(current); // A blank line separates paragraphs.
                    lastWasBlank = true;
                }
                current = new BodyLine();
            }

            void AddRecord(BodySpan style, string payload)
            {
                int start = 0;
                for (int p = 0; p <= payload.Length; p++)
                {
                    if (p < payload.Length && payload[p] != '\n') continue;
                    string piece = payload.Substring(start, p - start).TrimEnd('\r');
                    if (piece.Length > 0) AddSpan(Clone(style, piece));
                    if (p < payload.Length) EndLine();
                    start = p + 1;
                }
            }

            int i = 0;
            while (i < end)
            {
                char c = buffer[i];
                if (c == BodyStream.RecordStart)
                {
                    int flagsEnd = buffer.IndexOf(BodyStream.FlagsEnd, i + 1);
                    int recordEnd = flagsEnd < 0 ? -1 : buffer.IndexOf(BodyStream.RecordEnd, flagsEnd + 1);
                    if (recordEnd < 0)
                    {
                        // Only reachable on the final page or after a forced
                        // cut: show the truncated record's content best-effort.
                        FlushStray();
                        AddRecord(StyleFrom(flagsEnd < 0 ? "" : buffer.Substring(i + 1, flagsEnd - i - 1)),
                            flagsEnd < 0 ? "" : BodyStream.UnescapePayload(buffer.Substring(flagsEnd + 1, end - flagsEnd - 1)));
                        break;
                    }
                    string flags = buffer.Substring(i + 1, flagsEnd - i - 1);
                    string payload = BodyStream.UnescapePayload(buffer.Substring(flagsEnd + 1, recordEnd - flagsEnd - 1));
                    FlushStray();
                    AddRecord(StyleFrom(flags), payload);
                    i = recordEnd + 1;
                    continue;
                }
                if (c == BodyStream.Rule)
                {
                    EndLine();
                    lines.Add(new BodyLine { Rule = true });
                    lastWasBlank = false;
                    i++;
                    continue;
                }
                if (BodyStream.IsFraming(c)) { i++; continue; } // Damaged framing disappears.
                if (c == '\n') { EndLine(); i++; continue; }
                if (c == '\r') { i++; continue; }
                stray.Append(c);
                i++;
            }
            EndLine();
            return lines;
        }

        private static BodySpan StyleFrom(string flags)
        {
            var span = new BodySpan();
            string link = null;
            for (int f = 0; f < flags.Length; f++)
            {
                switch (flags[f])
                {
                    case 'B': span.Bold = true; break;
                    case 'I': span.Italic = true; break;
                    case 'U': span.Underline = true; break;
                    case 'M': span.Mono = true; break;
                    case 'S': span.Secondary = true; break;
                    case 'D': span.Large = true; break;
                    case 'F': span.Face = TakeDigits(flags, ref f); break;
                    case 'J': span.FontPixels = Math.Min(48, Math.Max(10, TakeDigits(flags, ref f))); break;
                    case 'Q': span.QuoteDepth = Math.Max(1, TakeDigits(flags, ref f)); break;
                    case 'L': span.MarkerLevel = Math.Max(0, TakeDigits(flags, ref f)); break;
                    case 'P':
                    {
                        span.IsImage = true;
                        span.ImageAlt = "";
                        int length = TakeDigits(flags, ref f);
                        if (f + 1 < flags.Length && flags[f + 1] == ':')
                        {
                            int start = f + 2;
                            int take = Math.Min(length, flags.Length - start);
                            if (take > 0) span.ImageAlt = FlagText(flags.Substring(start, take));
                            f = start + take - 1;
                        }
                        else f = flags.Length;
                        break;
                    }
                    case 'V':
                    {

                        span.ImageSource = "";
                        int length = TakeDigits(flags, ref f);
                        if (f + 1 < flags.Length && flags[f + 1] == ':')
                        {
                            int start = f + 2;
                            int take = Math.Min(length, flags.Length - start);
                            if (take > 0) span.ImageSource = FlagText(flags.Substring(start, take));
                            f = start + take - 1;
                        }
                        else f = flags.Length;
                        break;
                    }
                    case 'W': span.ImageWidth = Math.Min(4096, TakeDigits(flags, ref f)); break;
                    case 'Z': span.ImageHeight = Math.Min(4096, TakeDigits(flags, ref f)); break;
                    case 'H':
                        if (f + 1 < flags.Length && flags[f + 1] == ':') link = flags.Substring(f + 2);
                        f = flags.Length;
                        break;
                }
            }
            span.Link = link;
            return span;
        }

        // Flags come from BodyRecordWriter, but a damaged page can still carry a
        // truncated length or malformed payload. Decode through the validated
        // Base64 path so a bad record fails quietly instead of raising.
        private static string FlagText(string data)
        {
            byte[] bytes = MailMime.FromBase64(data);
            return bytes == null || bytes.Length == 0 ? "" : Encoding.UTF8.GetString(bytes);
        }

        private static int TakeDigits(string flags, ref int index)
        {
            int value = 0;
            while (index + 1 < flags.Length && flags[index + 1] >= '0' && flags[index + 1] <= '9')
            {
                value = value * 10 + (flags[index + 1] - '0');
                index++;
            }
            return value;
        }

        private static BodySpan Clone(BodySpan style, string text) => new BodySpan
        {
            Text = text,
            Link = style.Link,
            Bold = style.Bold,
            Italic = style.Italic,
            Underline = style.Underline,
            Mono = style.Mono,
            Secondary = style.Secondary,
            Large = style.Large,
            Face = style.Face, FontPixels = style.FontPixels,
            MarkerLevel = style.MarkerLevel,
            QuoteDepth = style.QuoteDepth,
            IsImage = style.IsImage,
            ImageSource = style.ImageSource,
            ImageWidth = style.ImageWidth, ImageHeight = style.ImageHeight,
            ImageAlt = style.ImageAlt
        };
    }
}
