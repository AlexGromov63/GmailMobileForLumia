using System.Collections.Generic;
using System.Text;

namespace GmailMobile.Services
{
    // Framing characters for the reader's presentation stream. body.txt stores
    // styled, linkified lines as self-contained records so every fixed-size
    // page decodes on its own. Email content can never forge the framing
    // because the writer escapes these characters inside record payloads.
    internal static class BodyStream
    {
        internal const char Escape = '\uE000';      // escape prefix inside payloads
        internal const char RecordStart = '\uE001';
        internal const char FlagsEnd = '\uE002';
        internal const char RecordEnd = '\uE003';
        internal const char Rule = '\uE006';
        internal const int MaxRecordChars = 8192;

        internal static bool IsFraming(char c) => c >= Escape && c <= Rule;

        // A literal framing character inside a payload is stored as Escape + digit.
        internal static void EscapePayload(string text, StringBuilder target)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (IsFraming(c)) target.Append(Escape).Append((char)('0' + (c - Escape)));
                else target.Append(c);
            }
        }

        internal static string UnescapePayload(string payload)
        {
            if (payload.IndexOf(Escape) < 0) return payload;
            var text = new StringBuilder(payload.Length);
            for (int i = 0; i < payload.Length; i++)
            {
                char c = payload[i];
                if (c == Escape && i + 1 < payload.Length)
                {
                    char digit = payload[++i];
                    if (digit >= '0' && digit <= '6') { text.Append((char)(Escape + (digit - '0'))); continue; }
                    break; // A malformed pair drops the rest; later records still parse.
                }
                text.Append(c);
            }
            return text.ToString();
        }
    }

    public sealed class BodySpan
    {
        internal string Text;
        internal string Link;
        internal bool Bold, Italic, Underline, Mono, Secondary, Large;
        internal int MarkerLevel = -1;   // >= 0: this span is a list marker at that indent
        internal int QuoteDepth;
        internal bool IsImage;           // an image placeholder, localized when rendered
        internal string ImageSource;
        internal int ImageWidth, ImageHeight;
        internal string ImageAlt;        // "" for an image without alt text
    }

    public sealed class BodyLine
    {
        internal readonly List<BodySpan> Spans = new List<BodySpan>();
        internal bool Rule;
        internal int MarkerLevel = -1;
        internal int QuoteDepth;
        internal bool IsBlank => !Rule && Spans.Count == 0;
    }
}
