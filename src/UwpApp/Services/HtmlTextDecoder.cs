using System;
using System.Net;
using System.Text;

namespace GmailMobile.Services
{
    // Stateful inert HTML-to-text conversion. No WebView or remote resource loading.
    internal sealed class HtmlTextDecoder
    {
        private readonly Action<string> write;
        private readonly StringBuilder tag = new StringBuilder();
        private readonly StringBuilder entity = new StringBuilder();
        private readonly StringBuilder text = new StringBuilder();
        private bool inTag, comment;
        private char quote;
        private string hidden;
        internal HtmlTextDecoder(Action<string> write) { this.write = write; }
        internal void Write(char[] chars, int count)
        {
            for (int i = 0; i < count; i++)
            {
                char c = chars[i];
                if (inTag)
                {
                    if (comment)
                    {
                        if (tag.Length > 3) tag.Remove(0, tag.Length - 3);
                        tag.Append(c);
                        if (tag.ToString().EndsWith("-->", StringComparison.Ordinal)) { inTag = comment = false; tag.Clear(); }
                        continue;
                    }
                    if (tag.Length < 4096) tag.Append(c);
                    if (tag.ToString() == "!--") { comment = true; continue; }
                    if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                    if (c == '\'' || c == '"') { quote = c; continue; }
                    if (c != '>') continue;
                    string value = tag.ToString().TrimEnd('>').Trim();
                    int end = value.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
                    string name = (end < 0 ? value : value.Substring(0, end)).TrimEnd('/').ToLowerInvariant();
                    if (hidden != null) { if (name == "/" + hidden) hidden = null; }
                    else if (name == "script" || name == "style" || name == "head") hidden = name;
                    else if (name == "br" || name == "/p" || name == "/div" || name == "/tr" || name == "/li") text.Append('\n');
                    else if (name == "/td" || name == "/th") text.Append('\t');
                    inTag = false;
                    tag.Clear();
                    continue;
                }
                if (c == '<') { FlushEntity(); inTag = true; tag.Clear(); continue; }
                if (hidden != null) continue;
                if (entity.Length > 0)
                {
                    entity.Append(c);
                    if (c == ';' || char.IsWhiteSpace(c) || entity.Length >= 32) FlushEntity();
                }
                else if (c == '&') entity.Append(c);
                else text.Append(c);
            }
            FlushText();
        }
        private void FlushEntity()
        {
            if (entity.Length == 0) return;
            text.Append(WebUtility.HtmlDecode(entity.ToString()));
            entity.Clear();
        }
        private void FlushText() { if (text.Length > 0) { write(text.ToString()); text.Clear(); } }
        internal void Finish() { FlushEntity(); FlushText(); }
    }
}
