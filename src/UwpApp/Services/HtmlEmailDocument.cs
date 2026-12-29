using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace GmailMobile.Services
{
    // Keep the sender's layout markup instead of translating it to XAML lines.
    // This is also a security boundary: only inert email markup reaches WebView.
    internal static class HtmlEmailDocument
    {
        internal const int MaxSourceChars = 2 * 1024 * 1024;
        private static readonly HashSet<string> Tags = new HashSet<string>(
            ("html head body div span p br hr a img picture source table thead tbody tfoot tr td th col colgroup caption " +
             "h1 h2 h3 h4 h5 h6 b strong i em u s strike del ins small big sub sup blockquote pre code " +
             "ul ol li dl dt dd center font address abbr bdi bdo wbr section article header footer main").Split(' '));
        private static readonly HashSet<string> Attributes = new HashSet<string>(
            ("style class id dir lang title alt width height align valign border cellpadding cellspacing " +
             "colspan rowspan bgcolor color size face nowrap start type value span role aria-label sizes media").Split(' '));
        private static readonly HashSet<string> Hidden = new HashSet<string>(
            "script iframe object applet svg math textarea title xmp plaintext template".Split(' '));
        private static readonly Regex Attribute = new Regex(
            @"([a-zA-Z_:][a-zA-Z0-9_.:\-]*)(?:\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'=<>`]+)))?",
            RegexOptions.CultureInvariant);
        private static readonly Regex CssImport = new Regex(
            @"@import\b(?:[^""';{}]|""[^""]*""|'[^']*')*(?:;|\z)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ImageCss = new Regex(@"url\(\s*(?:""([^""]*)""|'([^']*)'|([^\s)]*))\s*\)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static string Read(string path, CancellationToken cancellation = default(CancellationToken),
            bool externalStyles = false)
        {
            using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read), Encoding.UTF8))
            {
                var chars = new char[8192];
                var text = new StringBuilder();
                int count;
                while ((count = reader.Read(chars, 0, chars.Length)) > 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (text.Length + count > MaxSourceChars) throw new InvalidDataException("HTML email exceeds the phone layout limit.");
                    text.Append(chars, 0, count);
                }
                return Build(text.ToString(), cancellation, externalStyles);
            }
        }

        internal static string Build(string source, CancellationToken cancellation = default(CancellationToken),
            bool externalStyles = false)
        {
            cancellation.ThrowIfCancellationRequested();
            if (source.Length > MaxSourceChars) throw new InvalidDataException("HTML email exceeds the phone layout limit.");
            var output = new StringBuilder(source.Length);
            var head = new StringBuilder();
            var htmlAttributes = new Dictionary<string, string>();
            var bodyAttributes = new Dictionary<string, string>();
            head.Append("<meta charset='utf-8'>")
                .Append("<meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; script-src 'none'; object-src 'none'; frame-src 'none'; child-src 'none'; connect-src 'none'; form-action 'none'; base-uri 'none'; img-src http: https: data: ms-local-stream:; style-src 'unsafe-inline'")
                .Append(externalStyles ? " http: https:; font-src http: https: data:" : "; font-src data:")
                .Append("\">")
                .Append("<meta name='viewport' content='width=device-width, initial-scale=1'>")
                // Defaults precede sender styles, which retain their precedence.
                // Do not force every image to a width, height, or block display.
                .Append("<style>body{margin:0;padding:0;overflow-wrap:break-word;font-family:'Segoe UI',sans-serif;font-size:15px}</style>");
            int position = 0;
            int tags = 0;
            while (position < source.Length)
            {
                if ((++tags & 63) == 0) cancellation.ThrowIfCancellationRequested();
                int start = source.IndexOf('<', position);
                if (start < 0) { output.Append(source, position, source.Length - position); break; }
                output.Append(source, position, start - position);
                if (start + 4 <= source.Length && string.CompareOrdinal(source, start, "<!--", 0, 4) == 0)
                {
                    // Scan only this comment, including the alternate --!> ending.
                    position = start + 4;
                    while (position < source.Length)
                    {
                        int close = source.IndexOf('>', position);
                        if (close < 0) { position = source.Length; break; }
                        position = close + 1;
                        if ((close >= start + 6 && source[close - 2] == '-' && source[close - 1] == '-') ||
                            (close >= start + 7 && source[close - 3] == '-' && source[close - 2] == '-' &&
                             source[close - 1] == '!')) break;
                    }
                    continue;
                }
                int end = TagEnd(source, start + 1, cancellation);
                if (end < 0) { output.Append(WebUtility.HtmlEncode(source.Substring(start))); break; }
                int cursor = start + 1;
                bool closing = cursor < end && source[cursor] == '/';
                if (closing) cursor++;
                int nameStart = cursor;
                while (cursor < end && char.IsLetterOrDigit(source[cursor])) cursor++;
                string name = source.Substring(nameStart, cursor - nameStart).ToLowerInvariant();
                position = end + 1;
                if (name.Length == 0 || !char.IsLetter(source[nameStart]))
                {
                    if (source[start + 1] != '!' && source[start + 1] != '?')
                        output.Append(WebUtility.HtmlEncode(source.Substring(start, end - start + 1)));
                    continue;
                }
                // Read raw-text elements as the browser would, never parsing their
                // contents as tags or accidentally reviving hidden active markup.
                if (!closing && (Hidden.Contains(name) || name == "style"))
                {
                    int rawEnd = source.IndexOf("</" + name, position, StringComparison.OrdinalIgnoreCase);
                    if (name == "style" && rawEnd >= 0)
                    {
                        var styleAttrs = ReadAttributes(source.Substring(cursor, end - cursor));
                        string type = Get(styleAttrs, "type");
                        if (type.Length == 0 || type.Equals("text/css", StringComparison.OrdinalIgnoreCase))
                        {
                            string css = source.Substring(position, rawEnd - position);
                            // Do not wait for an external stylesheet before the
                            // first layout. The CSP also blocks escaped imports.
                            if (!externalStyles && css.IndexOf("@import", StringComparison.OrdinalIgnoreCase) >= 0)
                                css = CssImport.Replace(css, "");
                            head.Append("<style media=\"").Append(WebUtility.HtmlEncode(Get(styleAttrs, "media")))
                                .Append("\">").Append(RewriteCss(css)).Append("</style>");
                        }
                    }
                    if (rawEnd < 0) position = source.Length;
                    else { int stop = TagEnd(source, rawEnd + 2, cancellation); position = stop < 0 ? source.Length : stop + 1; }
                    continue;
                }
                if (closing)
                {
                    if (name != "html" && name != "body" && name != "head" && Tags.Contains(name))
                        output.Append("</").Append(name).Append('>');
                    continue;
                }
                if (name == "link" && !externalStyles) continue;
                if (!Tags.Contains(name) && name != "link" && name != "meta") continue;
                var attrs = ReadAttributes(source.Substring(cursor, end - cursor));
                if (name == "html" || name == "body" || name == "head")
                {
                    if (!closing && name != "head")
                    {
                        var target = name == "html" ? htmlAttributes : bodyAttributes;
                        foreach (var pair in attrs)
                            if (!target.ContainsKey(pair.Key)) target.Add(pair.Key, pair.Value);
                    }
                    continue;
                }
                if (name == "meta")
                {
                    if (!closing && Get(attrs, "name").Equals("viewport", StringComparison.OrdinalIgnoreCase))
                        head.Append("<meta name='viewport' content=\"").Append(WebUtility.HtmlEncode(Get(attrs, "content"))).Append("\">");
                    continue;
                }
                if (name == "link")
                {
                    string href = RemoteUrl(Get(attrs, "href"));
                    if (!closing && href != null && Get(attrs, "rel").Equals("stylesheet", StringComparison.OrdinalIgnoreCase))
                        head.Append("<link rel='stylesheet' href=\"").Append(WebUtility.HtmlEncode(href))
                            .Append("\" media=\"").Append(WebUtility.HtmlEncode(Get(attrs, "media"))).Append("\">");
                    continue;
                }
                output.Append('<');
                output.Append(name);
                AppendAttributes(output, name, attrs);
                output.Append('>');
            }
            var document = new StringBuilder(output.Length + head.Length + 256);
            document.Append("<!doctype html><html");
            AppendAttributes(document, "html", htmlAttributes);
            document.Append("><head>").Append(head).Append("</head><body");
            AppendAttributes(document, "body", bodyAttributes);
            return document.Append('>').Append(output).Append("</body></html>").ToString();
        }

        private static void AppendAttributes(StringBuilder output, string name, Dictionary<string, string> attrs)
        {
            foreach (var pair in attrs)
            {
                string value = pair.Value;
                if (pair.Key == "href" && name == "a") value = Link(value);
                else if ((pair.Key == "src" && name == "img") || pair.Key == "background") value = ImageUrl(value);
                else if (pair.Key == "srcset" && (name == "img" || name == "source")) value = SourceSet(value);
                else if (!Attributes.Contains(pair.Key)) continue;
                if (value == null) continue;
                if (pair.Key == "style") value = RewriteCss(value);
                output.Append(' ').Append(pair.Key).Append("=\"").Append(WebUtility.HtmlEncode(value)).Append('"');
            }
        }

        private static int TagEnd(string source, int start, CancellationToken cancellation)
        {
            char quote = '\0';
            for (int i = start; i < source.Length; i++)
            {
                if (((i - start) & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                char c = source[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if (c == '\'' || c == '"') quote = c;
                else if (c == '>') return i;
            }
            return -1;
        }
        private static Dictionary<string, string> ReadAttributes(string source)
        {
            var result = new Dictionary<string, string>();
            foreach (Match match in Attribute.Matches(source))
            {
                string key = match.Groups[1].Value.ToLowerInvariant();
                if (result.ContainsKey(key)) continue;
                string value = match.Groups[2].Success ? match.Groups[2].Value :
                    match.Groups[3].Success ? match.Groups[3].Value : match.Groups[4].Value;
                result.Add(key, WebUtility.HtmlDecode(value));
            }
            return result;
        }
        private static string Get(Dictionary<string, string> attrs, string key) => attrs.TryGetValue(key, out string value) ? value : "";
        private static string RemoteUrl(string value)
        {
            value = value.Trim();
            if (value.StartsWith("//", StringComparison.Ordinal)) value = "https:" + value;
            return Uri.TryCreate(value, UriKind.Absolute, out Uri uri) &&
                (uri.Scheme == "http" || uri.Scheme == "https") && string.IsNullOrEmpty(uri.UserInfo) ? uri.AbsoluteUri : null;
        }
        private static string Link(string value)
        {
            value = value.Trim();
            if (value.StartsWith("#", StringComparison.Ordinal)) return value;
            if (Uri.TryCreate(value, UriKind.Absolute, out Uri uri) && uri.Scheme == "mailto") return value;
            return RemoteUrl(value);
        }
        private static string ImageUrl(string value)
        {
            value = value.Trim();
            if (value.Length == 0) return null;
            if (value.StartsWith("cid:", StringComparison.OrdinalIgnoreCase))
            {
                try { return "/cid/" + Uri.EscapeDataString(Uri.UnescapeDataString(value.Substring(4)).Trim('<', '>')); }
                catch (UriFormatException) { return null; }
            }
            string remote = RemoteUrl(value);
            if (remote != null) return remote;
            if (Regex.IsMatch(value, @"\Adata:image/(png|jpeg|gif|bmp|webp);base64,", RegexOptions.IgnoreCase)) return value;
            // Relative Content-Location MIME resources are resolved against the
            // current message only, never against arbitrary local storage.
            if (!Uri.TryCreate(value, UriKind.Absolute, out Uri unused)) return "/part/" + Uri.EscapeDataString(value);
            return null;
        }
        private static string SourceSet(string source)
        {
            var candidates = new List<string>();
            int i = 0;
            while (i < source.Length)
            {
                while (i < source.Length && (char.IsWhiteSpace(source[i]) || source[i] == ',')) i++;
                int start = i;
                while (i < source.Length && !char.IsWhiteSpace(source[i])) i++;
                string url = source.Substring(start, i - start);
                bool trailingComma = url.EndsWith(",", StringComparison.Ordinal);
                url = url.TrimEnd(',');
                start = i;
                if (!trailingComma) while (i < source.Length && source[i] != ',') i++;
                string descriptor = trailingComma ? "" : source.Substring(start, i - start).Trim();
                if (descriptor.Length != 0 && !Regex.IsMatch(descriptor, @"\A[0-9]+(?:\.[0-9]+)?[wx]\z")) return null;
                string safe = ImageUrl(url);
                if (safe == null) return null;
                candidates.Add(safe + (descriptor.Length > 0 ? " " + descriptor : ""));
            }
            return candidates.Count == 0 ? null : string.Join(", ", candidates);
        }
        private static string RewriteCss(string css) =>
            css.IndexOf("url", StringComparison.OrdinalIgnoreCase) < 0 ? css : ImageCss.Replace(css, match =>
        {
            string url = match.Groups[1].Success ? match.Groups[1].Value :
                match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value;
            string safe = ImageUrl(url);
            return safe == null ? "url('')" : "url('" + safe.Replace("'", "%27") + "')";
        });
    }
}
