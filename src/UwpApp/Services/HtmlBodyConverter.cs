using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using GmailMobile.Localization;

namespace GmailMobile.Services
{
    // Streams HTML MIME parts as styled, framed records: bold, italic, links,
    // lists, quotes, tables and rules become presentation records, while
    // scripts, styles, headers and remote resources disappear. Markup never
    // reaches the UI, so rendering stays inert by construction.
    internal sealed class HtmlBodyConverter : BodyConverter
    {
        private static readonly HashSet<string> SkipContent = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "script", "style", "head", "title", "iframe", "object", "embed", "svg", "applet", "select", "template", "textarea" };

        private static readonly HashSet<string> BlockTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "p", "div", "tr", "table", "ul", "ol", "li", "blockquote", "h1", "h2", "h3", "h4", "h5", "h6",
            "pre", "section", "article", "aside", "header", "footer", "main", "address", "dl", "dt", "dd",
            "form", "fieldset", "figure", "figcaption", "caption", "center"
        };

        private static readonly HashSet<string> GapOnClose = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "p", "table", "ul", "ol", "blockquote", "h1", "h2", "h3", "h4", "h5", "h6", "pre", "dl", "figure", "form", "fieldset", "center" };

        // Bounds malformed markup: a 64 MiB unterminated tag must not become
        // 128 MiB of retained UTF-16 text. An over-long tag is discarded until
        // its closing '>' and never reaches the UI.
        private const int MaxTagChars = 8192;

        private readonly StringBuilder tag = new StringBuilder(128);
        private readonly StringBuilder entity = new StringBuilder(34);
        private readonly StringBuilder span = new StringBuilder(BodyStream.MaxRecordChars + 2);
        private readonly List<bool> orderedKinds = new List<bool>();
        private readonly List<int> orderedCounters = new List<int>();
        private readonly List<string[]> attributes = new List<string[]>();
        private string skipUntil, imageAlt, imageSource;
        private int imageWidth, imageHeight;
        private bool inTag, inComment, inCdata, pendingLessThan, discardingTag;
        private char quote;
        private int commentDashes, cdataBrackets;
        // Style state is a depth count, not a boolean, so nested tags keep the
        // outer style after the inner one closes.
        private int bold, italic, underline, mono, large;
        private int face, fontPixels;
        private struct FontScope
        {
            internal string Tag;
            internal int Face, Pixels;
        }
        private readonly List<FontScope> fonts = new List<FontScope>();
        private static readonly HashSet<string> FontContainers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "font", "span", "div", "p", "body", "a", "b", "i", "u", "strong", "em", "blockquote", "li", "td" };
        private string link;
        private int quoteDepth, listDepth, markerLevel = -1;
        private bool inPre, secondary, pendingSpace, lineHasSpans;

        // A table or image benefits from the original layout. Text formatting,
        // links, quoted replies and lists are already handled by the native view.
        internal bool NeedsLayout { get; private set; }
        private readonly bool inferred, readFonts;
        private readonly string[] tails;

        internal HtmlBodyConverter(BodyRecordWriter writer, bool inferred = false, int escapedLayers = 0, bool readFonts = true)
            : base(writer)
        {
            this.inferred = inferred;
            this.readFonts = readFonts && !inferred;
            if (escapedLayers > 0) tails = new string[escapedLayers];
        }

        // Keep only an incomplete entity at each chunk edge. Never turn
        // escaped/inferred markup into a navigable link or remote image.
        private void WriteEscaped(string chunk, bool finish)
        {
            for (int i = 0; i < tails.Length; i++)
            {
                chunk = tails[i] + chunk;
                tails[i] = null;
                int amp = chunk.LastIndexOf('&');
                if (!finish && amp >= 0 && chunk.Length - amp <= 32 && chunk.IndexOf(';', amp) < 0)
                {
                    tails[i] = chunk.Substring(amp);
                    chunk = chunk.Substring(0, amp);
                }
                chunk = WebUtility.HtmlDecode(chunk);
            }
            foreach (char c in chunk) Step(c);
        }

        internal override void Write(char[] chars, int count)
        {
            if (tails != null) WriteEscaped(new string(chars, 0, count), false);
            else for (int i = 0; i < count; i++) Step(chars[i]);
        }

        internal override void Finish()
        {
            if (tails != null) WriteEscaped("", true);
            if (pendingLessThan) { pendingLessThan = false; EmitText('<'); }
            ResetTag();
            inComment = inCdata = false;
            FlushEntity();
            FlushSpan();
            Writer.Finish();
        }

        private void Step(char c)
        {
            if (inComment)
            {
                // HTML accepts both "-->" and "--!>" as the comment terminator.
                if (c == '-') commentDashes = Math.Min(2, commentDashes + 1);
                else if (c == '!' && commentDashes == 2) commentDashes = 3;
                else if (c == '>' && commentDashes >= 2) { inComment = false; commentDashes = 0; }
                else commentDashes = 0;
                return;
            }
            if (inCdata)
            {
                if (c == ']') cdataBrackets = Math.Min(2, cdataBrackets + 1);
                else if (c == '>' && cdataBrackets == 2) { inCdata = false; cdataBrackets = 0; }
                else cdataBrackets = 0;
                return;
            }
            if (inTag) { StepTag(c); return; }
            if (pendingLessThan)
            {
                pendingLessThan = false;
                // "1 < 2" and "I <3 you" are text, not tags. Only a tag-name
                // start opens markup; anything else emits the '<' literally.
                if (IsTagStart(c)) { BeginTag(c); return; }
                EmitText('<');
            }
            if (c == '<') { FlushEntity(); pendingLessThan = true; return; }
            EmitText(c);
        }

        private static bool IsTagStart(char c) =>
            c == '/' || c == '!' || c == '?' || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

        private void BeginTag(char c)
        {
            inTag = true;
            discardingTag = false;
            quote = '\0';
            tag.Clear();
            tag.Append(c);
            CheckMarkupStart();
        }

        private void StepTag(char c)
        {
            if (tag.Length >= MaxTagChars && c != '>') discardingTag = true;
            if (quote != '\0')
            {
                if (tag.Length >= MaxTagChars) discardingTag = true;
                if (!discardingTag) tag.Append(c);
                if (c == quote) quote = '\0';
                return;
            }
            if (c == '"' || c == '\'')
            {
                quote = c;
                if (!discardingTag) tag.Append(c);
                return;
            }
            if (c == '>')
            {
                if (discardingTag) ResetTag();
                else { ProcessTag(tag.ToString()); ResetTag(); }
                return;
            }
            if (tag.Length < MaxTagChars)
            {
                tag.Append(c);
                CheckMarkupStart();
            }
            else discardingTag = true;
        }

        private void ResetTag()
        {
            inTag = false;
            discardingTag = false;
            quote = '\0';
            tag.Clear();
        }

        private void CheckMarkupStart()
        {
            // Inside script/style, "<!--" is script data, not a comment that
            // could hide the closing tag and the rest of the message.
            if (skipUntil != null) return;
            if (tag.Length == 3 && tag[0] == '!' && tag[1] == '-' && tag[2] == '-')
            {
                inComment = true;
                inTag = false;
                commentDashes = 0;
                tag.Clear();
                return;
            }
            if (tag.Length == 8 && tag[0] == '!' && tag[1] == '[' &&
                tag[2] == 'C' && tag[3] == 'D' && tag[4] == 'A' && tag[5] == 'T' && tag[6] == 'A' && tag[7] == '[')
            {
                inCdata = true;
                inTag = false;
                cdataBrackets = 0;
                tag.Clear();
            }
        }

        private void ProcessTag(string raw)
        {
            string text = raw.Trim();
            bool isClosing = text.StartsWith("/", StringComparison.Ordinal);
            if (isClosing) text = text.Substring(1).TrimStart();
            int nameEnd = 0;
            // Stop at '/' as well as whitespace so <script/src=x> is still
            // recognized as a script element.
            while (nameEnd < text.Length && !char.IsWhiteSpace(text[nameEnd]) && text[nameEnd] != '/')
                nameEnd++;
            string name = text.Substring(0, nameEnd);
            if (name.Length == 0) return;
            if (name[0] == '!' || name[0] == '?') return; // declaration or processing instruction
            if (skipUntil != null)
            {
                if (isClosing && name.Equals(skipUntil, StringComparison.OrdinalIgnoreCase)) skipUntil = null;
                return;
            }
            if (!isClosing && !inferred && (name.Equals("table", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("picture", StringComparison.OrdinalIgnoreCase)))
                NeedsLayout = true;
            if (!isClosing) ParseAttributes(text, nameEnd);
            if (readFonts && FontContainers.Contains(name)) ChangeFont(name, isClosing);
            // Raw-text elements are never self-closing in HTML: <script/> and
            // <style/> still open a skipped region until their closing tag.
            if (!isClosing && SkipContent.Contains(name)) { skipUntil = name.ToLowerInvariant(); return; }
            if (name.Equals("br", StringComparison.OrdinalIgnoreCase)) { BreakLine(); return; }
            if (name.Equals("hr", StringComparison.OrdinalIgnoreCase)) { NewLine(); Writer.Rule(); return; }
            if (name.Equals("img", StringComparison.OrdinalIgnoreCase))
            {
                // A tracking pixel should not select the browser for a text message.
                if (!isClosing && !inferred && Attribute("hidden") == null &&
                    !(TinyDimension(Attribute("width")) && TinyDimension(Attribute("height"))))
                {
                    NeedsLayout = true;
                    EmitImage();
                }
                return;
            }
            if (name.Equals("a", StringComparison.OrdinalIgnoreCase))
            {
                FlushPendingSpace();
                FlushSpan();
                link = isClosing || inferred ? null : SafeLink(Attribute("href"));
                return;
            }
            if (name.Equals("td", StringComparison.OrdinalIgnoreCase) || name.Equals("th", StringComparison.OrdinalIgnoreCase))
            {
                if (isClosing) EmitSeparator();
                return;
            }
            if (name.Equals("li", StringComparison.OrdinalIgnoreCase))
            {
                if (!isClosing)
                {
                    NewLine();
                    markerLevel = Math.Max(0, Math.Min(5, listDepth - 1));
                    span.Append(listDepth > 0 && orderedKinds.Count == listDepth && orderedKinds[listDepth - 1]
                        ? (++orderedCounters[orderedCounters.Count - 1]).ToString(CultureInfo.InvariantCulture) + "."
                        : "\u2022");
                    FlushSpan();
                }
                else NewLine();
                return;
            }
            if (name.Equals("ul", StringComparison.OrdinalIgnoreCase) || name.Equals("ol", StringComparison.OrdinalIgnoreCase))
            {
                if (!isClosing)
                {
                    NewLine();
                    bool ordered = name.Equals("ol", StringComparison.OrdinalIgnoreCase);
                    if (listDepth < 6)
                    {
                        orderedKinds.Add(ordered);
                        if (ordered) orderedCounters.Add(0);
                    }
                    listDepth++;
                }
                else
                {
                    NewLine();
                    if (listDepth > 0) listDepth--;
                    if (orderedKinds.Count > listDepth)
                    {
                        if (orderedKinds[orderedKinds.Count - 1]) orderedCounters.RemoveAt(orderedCounters.Count - 1);
                        orderedKinds.RemoveAt(orderedKinds.Count - 1);
                    }
                    Writer.Gap();
                }
                return;
            }
            if (name.Equals("blockquote", StringComparison.OrdinalIgnoreCase))
            {
                NewLine();
                if (!isClosing) quoteDepth = Math.Min(4, quoteDepth + 1);
                else if (quoteDepth > 0) quoteDepth--;
                return;
            }
            if (name.Equals("pre", StringComparison.OrdinalIgnoreCase))
            {
                if (!isClosing) { NewLine(); mono++; inPre = true; }
                else { FlushSpan(); inPre = false; if (mono > 0) mono--; NewLine(); Writer.Gap(); }
                return;
            }
            if (name.Length == 2 && (name[0] == 'h' || name[0] == 'H') && name[1] >= '1' && name[1] <= '6')
            {
                FlushSpan();
                if (!isClosing) { bold++; large++; NewLine(); }
                else
                {
                    if (bold > 0) bold--;
                    if (large > 0) large--;
                    NewLine();
                    Writer.Gap();
                }
                return;
            }
            if (ToggleStyle(name, isClosing)) return;
            if (BlockTags.Contains(name))
            {
                NewLine();
                if (isClosing && GapOnClose.Contains(name)) Writer.Gap();
            }
        }

        // Gmail uses both legacy font tags and inline CSS. Track even
        // unstyled nested spans so their closing tag restores the right face.
        private void ChangeFont(string name, bool closing)
        {
            if (closing)
            {
                for (int i = fonts.Count - 1; i >= 0; i--)
                {
                    var previous = fonts[i];
                    if (!name.Equals(previous.Tag, StringComparison.OrdinalIgnoreCase)) continue;
                    fonts.RemoveRange(i, fonts.Count - i);
                    SetFont(previous.Face, previous.Pixels);
                    break;
                }
                return;
            }
            if (fonts.Count >= 64) { NeedsLayout = true; return; }
            bool legacy = name.Equals("font", StringComparison.OrdinalIgnoreCase);
            string family = legacy ? Attribute("face") : null;
            string size = legacy ? Attribute("size") : null;
            string style = Attribute("style");
            bool cssSize = false;
            if (style != null && style.IndexOf("font", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                foreach (string declaration in WebUtility.HtmlDecode(style).Split(';'))
                {
                    int colon = declaration.IndexOf(':');
                    if (colon < 1) continue;
                    string property = declaration.Substring(0, colon).Trim().ToLowerInvariant();
                    string value = declaration.Substring(colon + 1).Split('!')[0].Trim();
                    if (property == "font-family") family = value;
                    else if (property == "font-size") { size = value; cssSize = true; }
                    else if (property == "font") NeedsLayout = true;
                }
            }
            if (fonts.Count == 0 && family == null && size == null) return;
            fonts.Add(new FontScope { Tag = name, Face = face, Pixels = fontPixels });
            int nextFace = face, nextSize = fontPixels;
            if (!string.IsNullOrWhiteSpace(family))
            {
                int id = MailFonts.Find(WebUtility.HtmlDecode(family));
                if (id == 0) NeedsLayout = true;
                else nextFace = id;
            }
            if (!string.IsNullOrWhiteSpace(size))
            {
                int pixels = FontSize(size.Trim().ToLowerInvariant(), cssSize);
                if (pixels == 0) NeedsLayout = true;
                else nextSize = pixels;
            }
            SetFont(nextFace, nextSize);
        }

        private void SetFont(int family, int pixels)
        {
            if (face == family && fontPixels == pixels) return;
            FlushPendingSpace();
            FlushSpan();
            face = family;
            fontPixels = pixels;
        }

        private static int FontSize(string size, bool css)
        {
            if (!css)
            {
                switch (size)
                {
                    case "1": return 11;
                    case "2": return 13;
                    case "3": return 15;
                    case "4": return 18;
                    case "5": return 24;
                    case "6": return 32;
                    case "7": return 48;
                    default: return 0;
                }
            }
            switch (size)
            {
                case "x-small": return 11;
                case "small": return 13;
                case "medium": return 15;
                case "large": return 18;
                case "x-large": return 24;
                case "xx-large": return 32;
            }
            bool points = size.EndsWith("pt", StringComparison.Ordinal);
            if (!points && !size.EndsWith("px", StringComparison.Ordinal)) return 0;
            double number;
            if (!double.TryParse(size.Substring(0, size.Length - 2), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out number) || !(number > 0)) return 0;
            return (int)Math.Round(Math.Min(48, Math.Max(10, points ? number * 4 / 3 : number)));
        }

        private bool ToggleStyle(string name, bool closing)
        {
            int flag;
            if (name.Equals("b", StringComparison.OrdinalIgnoreCase) || name.Equals("strong", StringComparison.OrdinalIgnoreCase)) flag = 0;
            else if (name.Equals("i", StringComparison.OrdinalIgnoreCase) || name.Equals("em", StringComparison.OrdinalIgnoreCase)
                || name.Equals("cite", StringComparison.OrdinalIgnoreCase) || name.Equals("var", StringComparison.OrdinalIgnoreCase)) flag = 1;
            else if (name.Equals("u", StringComparison.OrdinalIgnoreCase) || name.Equals("ins", StringComparison.OrdinalIgnoreCase)) flag = 2;
            else if (name.Equals("code", StringComparison.OrdinalIgnoreCase) || name.Equals("tt", StringComparison.OrdinalIgnoreCase)
                || name.Equals("kbd", StringComparison.OrdinalIgnoreCase) || name.Equals("samp", StringComparison.OrdinalIgnoreCase)) flag = 3;
            else return false;
            FlushPendingSpace();
            FlushSpan();
            switch (flag)
            {
                case 0: bold = closing ? Math.Max(0, bold - 1) : bold + 1; break;
                case 1: italic = closing ? Math.Max(0, italic - 1) : italic + 1; break;
                case 2: underline = closing ? Math.Max(0, underline - 1) : underline + 1; break;
                default: mono = closing ? Math.Max(0, mono - 1) : mono + 1; break;
            }
            return true;
        }

        private void ParseAttributes(string text, int nameEnd)
        {
            attributes.Clear();
            int i = nameEnd;
            while (i < text.Length && attributes.Count < 32)
            {
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                int start = i;
                while (i < text.Length && text[i] != '=' && !char.IsWhiteSpace(text[i])) i++;
                string key = text.Substring(start, i - start);
                string value = null;
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                if (i < text.Length && text[i] == '=')
                {
                    i++;
                    while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                    if (i < text.Length && (text[i] == '"' || text[i] == '\''))
                    {
                        char q = text[i++];
                        int end = text.IndexOf(q, i);
                        if (end < 0) { value = text.Substring(i); i = text.Length; }
                        else { value = text.Substring(i, end - i); i = end + 1; }
                    }
                    else
                    {
                        int end = i;
                        while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
                        value = text.Substring(i, end - i);
                        i = end;
                    }
                }
                if (key.Length > 0) attributes.Add(new[] { key, value });
            }
        }

        private string Attribute(string key)
        {
            for (int i = 0; i < attributes.Count; i++)
                if (attributes[i][0].Equals(key, StringComparison.OrdinalIgnoreCase))
                    return attributes[i][1] ?? "";
            return null;
        }

        // Only web and mail schemes become links; relative targets and script
        // URLs fall back to plain text and nothing is ever fetched. An
        // over-long target is dropped instead of being truncated.
        private static string SafeLink(string href)
        {
            if (string.IsNullOrWhiteSpace(href)) return null;
            string trimmed = WebUtility.HtmlDecode(href).Trim();
            if (trimmed.Length > 2048) return null;
            string lower = trimmed.ToLowerInvariant();
            if (lower.StartsWith("https://", StringComparison.Ordinal) || lower.StartsWith("http://", StringComparison.Ordinal)
                || lower.StartsWith("mailto:", StringComparison.Ordinal)) return trimmed;
            if (lower.StartsWith("www.", StringComparison.Ordinal)) return "https://" + trimmed;
            return null;
        }

        private static bool TinyDimension(string size)
        {
            if (string.IsNullOrEmpty(size)) return false;
            size = size.Trim();
            return size == "0" || size == "1" || size.Equals("1px", StringComparison.OrdinalIgnoreCase) ||
                size.Equals("0px", StringComparison.OrdinalIgnoreCase);
        }

        private void EmitImage()
        {
            FlushPendingSpace();
            FlushSpan();
            string alt = Attribute("alt");
            if (!string.IsNullOrEmpty(alt)) alt = WebUtility.HtmlDecode(alt).Trim();
            if (alt != null && alt.Length > 120) alt = alt.Substring(0, 120);
            // The displayed label is localized now; the semantic alt text also
            // travels in the record so a language change can re-render it.
            string label = string.IsNullOrEmpty(alt)
                ? AppStrings.Current.ReaderInlineImageOnly
                : string.Format(AppStrings.Current.Culture, AppStrings.Current.ReaderInlineImage, alt);
            imageSource = WebUtility.HtmlDecode(Attribute("src") ?? "").Trim();
            int width, height;
            imageWidth = int.TryParse(Attribute("width"), NumberStyles.Integer, CultureInfo.InvariantCulture, out width) ? Math.Max(0, Math.Min(4096, width)) : 0;
            imageHeight = int.TryParse(Attribute("height"), NumberStyles.Integer, CultureInfo.InvariantCulture, out height) ? Math.Max(0, Math.Min(4096, height)) : 0;
            imageAlt = alt ?? "";
            secondary = true;
            span.Append(label);
            FlushSpan();
            secondary = false;
        }

        private void EmitSeparator() => span.Append('\u2002');

        private void EmitText(char c)
        {
            if (skipUntil != null) return;
            if (entity.Length > 0)
            {
                entity.Append(c);
                if (c == ';' || c == '&' || char.IsWhiteSpace(c) || entity.Length >= 32) FlushEntity();
                return;
            }
            if (c == '&') { entity.Append(c); return; }
            if (inPre) { Append(c); return; }
            if (char.IsWhiteSpace(c)) { pendingSpace = true; return; }
            bool needsSpace = pendingSpace && (span.Length > 0 || lineHasSpans);
            pendingSpace = false;
            if (needsSpace) span.Append(' ');
            Append(c);
        }

        private void FlushEntity()
        {
            if (entity.Length == 0) return;
            string raw = entity.ToString();
            entity.Clear();
            string decoded = raw;
            if (raw.EndsWith(";", StringComparison.Ordinal)) decoded = WebUtility.HtmlDecode(raw);
            else if (raw.StartsWith("&#", StringComparison.Ordinal)) decoded = WebUtility.HtmlDecode(raw + ";");
            // Whitespace before the entity still counts as a word separator.
            bool needsSpace = pendingSpace && (span.Length > 0 || lineHasSpans);
            pendingSpace = false;
            if (needsSpace) span.Append(' ');
            Append(decoded);
        }

        private void Append(char c)
        {
            // Do not flush between the two halves of a surrogate pair.
            if (span.Length >= BodyStream.MaxRecordChars && !char.IsHighSurrogate(span[span.Length - 1]))
                FlushSpan();
            span.Append(c);
        }

        private void Append(string text)
        {
            for (int i = 0; i < text.Length; i++) Append(text[i]);
        }

        private void FlushSpan()
        {
            string alt = imageAlt;
            string source = imageSource;
            int width = imageWidth, height = imageHeight;
            imageWidth = imageHeight = 0;
            imageSource = null;
            imageAlt = null;
            if (span.Length == 0) { markerLevel = -1; return; }
            string text = span.ToString();
            span.Clear();
            Writer.Span(BodyRecordWriter.Flags(bold > 0, italic > 0, underline > 0, mono > 0, secondary, large > 0,
                quoteDepth, markerLevel, link, alt, source, width, height, face, fontPixels), text);
            lineHasSpans = true;
            markerLevel = -1;
        }

        // A pending word gap belongs to the text before the tag that follows
        // it, never to the styled span (such as a link) that tag opens.
        private void FlushPendingSpace()
        {
            if (!pendingSpace) return;
            pendingSpace = false;
            if (span.Length > 0 || lineHasSpans) span.Append(' ');
        }

        private void NewLine()
        {
            FlushSpan();
            Writer.NewLine();
            lineHasSpans = false;
            pendingSpace = false;
        }

        private void BreakLine()
        {
            FlushSpan();
            Writer.Break();
            lineHasSpans = false;
            pendingSpace = false;
        }
    }
}
