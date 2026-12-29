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

    // Only local, known family names reach XAML. The numeric identifier
    // stays in the temporary presentation stream, never in the raw message.
    internal static class MailFonts
    {
        private static readonly string[] Names = { null, "Arial", "Arial Narrow", "Arial Black",
            "Comic Sans MS", "Courier New", "Garamond", "Georgia", "Tahoma", "Times New Roman",
            "Trebuchet MS", "Verdana", "Segoe UI", "Calibri", "Cambria", "Consolas", "Impact" };

        internal static string Name(int id) => id > 0 && id < Names.Length ? Names[id] : null;

        internal static int Find(string families)
        {
            foreach (var family in families.Split(','))
            {
                string name = family.Trim().Trim('\'', '"').Trim();
                switch (name.ToLowerInvariant())
                {
                    case "sans-serif": case "helvetica": name = "Arial"; break;
                    case "serif": case "times": name = "Times New Roman"; break;
                    case "monospace": case "courier": name = "Courier New"; break;
                    case "arial narrow sans-serif": name = "Arial Narrow"; break;
                    case "comic sans": name = "Comic Sans MS"; break;
                }
                for (int i = 1; i < Names.Length; i++)
                    if (string.Equals(name, Names[i], System.StringComparison.OrdinalIgnoreCase)) return i;
            }
            return 0;
        }
    }

    public sealed class BodySpan
    {
        internal string Text;
        internal string Link;
        internal bool Bold, Italic, Underline, Mono, Secondary, Large;
        internal int Face, FontPixels;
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
