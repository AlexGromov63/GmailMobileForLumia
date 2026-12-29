using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using GmailMobile.Localization;

namespace GmailMobile.Services
{
    public sealed class MessageAttachment : INotifyPropertyChanged
    {
        public string Name { get; internal set; }
        public long Size { get; internal set; }
        internal string Path { get; set; }
        internal string ContentId { get; set; }
        internal string MediaType { get; set; }
        internal string ContentLocation { get; set; }
        internal bool IsInline { get; set; }

        public string DisplayName => Name + " \u2014 " + FormatSize(Size);

        public event PropertyChangedEventHandler PropertyChanged;

        internal void NotifyDisplayNameChanged() =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));

        private static string FormatSize(long bytes)
        {
            var culture = AppStrings.Current.Culture;
            if (bytes < 1024) return bytes.ToString(culture) + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#", culture) + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.#", culture) + " MB";
        }
    }

    internal sealed class MimeStreamReader : IDisposable
    {
        private sealed class Frame
        {
            internal string Boundary;
            internal bool Alternative;
            internal int Child;
            internal int Selected = -1;
            // The less preferred representation is held until the frame closes
            // or a readable preferred sibling wins.
            internal Spool PendingFallback;
        }

        // Spools a fallback alternative to disk without buffering the whole part.
        private sealed class Spool : IDisposable
        {
            internal readonly int Child;
            private readonly string path;
            private StreamWriter writer;
            internal bool HasContent;
            // Set once the finished spool is handed to the frame. Body disposal
            // must then leave the file for the later plain/HTML decision.
            internal bool HandedOff;
            internal Spool(string directory, int child)
            {
                Child = child;
                path = Path.Combine(directory, "alt-" + Guid.NewGuid().ToString("N") + ".txt");
                writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write,
                    FileShare.Read, 16384), new UTF8Encoding(false));
            }
            internal void Write(string value)
            {
                if (writer == null) return;
                HasContent = true;
                writer.Write(value);
            }
            internal void Close()
            {
                if (writer == null) return;
                writer.Flush();
                writer.Dispose();
                writer = null;
            }
            internal void CopyTo(Action<string> sink)
            {
                // UWP has no string-path StreamReader constructor; open the
                // spool explicitly. Disposing the reader closes the stream.
                using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.Read, 16384), Encoding.UTF8, false, 16384))
                {
                    var buffer = new char[16384];
                    int count;
                    while ((count = reader.Read(buffer, 0, buffer.Length)) > 0)
                        sink(new string(buffer, 0, count));
                }
            }
            internal void Discard()
            {
                Close();
                try { if (File.Exists(path)) File.Delete(path); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            internal void Release()
            {
                Close();
                if (!HandedOff) Discard();
            }
            public void Dispose() => Release();
        }
        // Keep the original decoded HTML separately from the paged text fallback.
        // The cap prevents a single HTML document overwhelming the phone WebView.
        private sealed class HtmlPart : IDisposable
        {
            internal readonly string Path;
            private StreamWriter writer;
            private int characters;
            // Large newsletters are expensive to lay out twice on a Lumia.
            // Still spool the complete HTML for an explicit Original view.
            internal bool AutoLayout => characters <= 192 * 1024;
            private bool capped;
            internal HtmlPart(string directory)
            {
                Path = System.IO.Path.Combine(directory, "html-" + Guid.NewGuid().ToString("N") + ".html");
                writer = new StreamWriter(new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
            }
            internal void Write(char[] value, int count)
            {
                characters += count;
                if (characters > HtmlEmailDocument.MaxSourceChars) { capped = true; return; }
                writer.Write(value, 0, count);
            }
            internal string Finish()
            {
                Dispose();
                return capped ? null : Path;
            }
            public void Dispose() { writer?.Dispose(); writer = null; }
        }

        private readonly List<Frame> frames = new List<Frame>();
        private readonly StringBuilder line = new StringBuilder(8192);
        private readonly StringBuilder headers = new StringBuilder();
        private readonly Action<string> write, warn;
        private readonly string directory;
        private readonly List<MessageAttachment> attachments;
        private readonly CancellationToken cancellation;
        private readonly int depth;
        private readonly bool preferHtml;
        private readonly Action<string, bool> htmlReady;
        private bool readingHeaders = true, lineStart = true, boundaryLineStart = true, lastByteWasNewline = true, disposed;
        private Body body;
        private bool failedPart;

        internal MimeStreamReader(string directory, Action<string> write, Action<string> warn,
            List<MessageAttachment> attachments, CancellationToken cancellation, int depth = 0, bool preferHtml = false, Action<string, bool> htmlReady = null)
        {
            this.directory = directory; this.write = write; this.warn = warn;
            this.attachments = attachments; this.cancellation = cancellation; this.depth = depth; this.preferHtml = preferHtml; this.htmlReady = htmlReady;
        }
        internal void Feed(byte[] bytes, int count)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int i = 0; i < count; i++)
            {
                if (line.Length == 0) boundaryLineStart = lastByteWasNewline;
                line.Append((char)bytes[i]);
                lastByteWasNewline = bytes[i] == 10 || bytes[i] == 13;
                if (bytes[i] == 10 || line.Length == 8192) ProcessLine();
            }
        }
        private void FinishBody(bool atBoundary = false)
        {
            if (body == null) return;
            try { body.Finish(atBoundary); }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is InvalidDataException)
            { warn(AppStrings.Current.ReaderPartDecodeWarning); }
            finally { body.Dispose(); body = null; }
        }
        private void ProcessLine()
        {
            string piece = line.ToString(); line.Clear();
            // Only boundary detection may trim whitespace. Body octets and
            // quoted-printable trailing spaces must remain untouched.
            string boundaryText = piece.TrimEnd('\r', '\n', ' ', '\t');
            int boundary = -1;
            if (boundaryLineStart && boundaryText.StartsWith("--", StringComparison.Ordinal))
                for (int i = frames.Count - 1; i >= 0; i--)
                    if (boundaryText == "--" + frames[i].Boundary || boundaryText == "--" + frames[i].Boundary + "--") { boundary = i; break; }
            bool wasStart = lineStart;
            lineStart = piece.EndsWith("\n", StringComparison.Ordinal);
            if (boundary >= 0)
            {
                FinishBody(true); failedPart = false;
                bool closing = boundaryText == "--" + frames[boundary].Boundary + "--";
                int remove = boundary + (closing ? 0 : 1);
                FlushPendingAlternatives(remove);
                frames.RemoveRange(remove, frames.Count - remove);
                if (!closing) frames[boundary].Child++;
                readingHeaders = !closing; headers.Clear();
                return;
            }
            if (readingHeaders)
            {
                if (wasStart && (piece == "\r\n" || piece == "\n"))
                {
                    readingHeaders = false;
                    try { StartBody(Regex.Replace(headers.ToString(), @"\r?\n[ \t]+", " ")); }
                    catch (InvalidDataException)
                    {
                        // Skip only this MIME part; later parts and the original
                        // message remain usable even with an unknown transfer codec.
                        failedPart = true;
                        body = null;
                        warn(AppStrings.Current.ReaderPartDecodeWarning);
                    }
                    headers.Clear();
                }
                else
                {
                    if (headers.Length + piece.Length > 262144) throw new InvalidDataException("Oversized MIME headers.");
                    headers.Append(piece);
                }
            }
            else if (!failedPart && body != null)
            {
                try { body.Write(piece); }
                catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is InvalidDataException)
                {
                    failedPart = true; body.Dispose(); body = null;
                    warn(AppStrings.Current.ReaderPartDecodeWarning);
                }
            }
        }
        private static string Field(string headers, string key) =>
            Regex.Match(headers, "^" + key + @":[ \t]*([^\r\n]*)", RegexOptions.IgnoreCase | RegexOptions.Multiline).Groups[1].Value.Trim();

        internal static string Parameter(string header, string key)
        {
            var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Regex.Matches(header, ";\\s*([^=;\\s]+)\\s*=\\s*(?:\"((?:\\\\.|[^\"])*)\"|([^;\\s]+))"))
                parameters[m.Groups[1].Value] = m.Groups[2].Success ? Regex.Replace(m.Groups[2].Value, @"\\(.)", "$1") : m.Groups[3].Value;
            string value;
            bool encoded = parameters.TryGetValue(key + "*", out value);
            if (!encoded && !parameters.TryGetValue(key, out value))
            {
                var joined = new StringBuilder();
                for (int i = 0; i < 100; i++)
                {
                    string part;
                    if (parameters.TryGetValue(key + "*" + i + "*", out part)) { encoded = true; joined.Append(part); }
                    else if (parameters.TryGetValue(key + "*" + i, out part)) joined.Append(part);
                    else break;
                }
                value = joined.ToString();
            }
            if (!encoded) return DecodeWords(value ?? "");
            var segments = value.Split(new[] { '\'' }, 3);
            string charset = segments.Length == 3 ? segments[0] : "utf-8";
            string payload = segments.Length == 3 ? segments[2] : value;
            var bytes = new List<byte>();
            for (int i = 0; i < payload.Length; i++)
            {
                byte b;
                if (payload[i] == '%' && i + 2 < payload.Length && byte.TryParse(payload.Substring(i + 1, 2),
                    System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out b)) { bytes.Add(b); i += 2; }
                else bytes.Add((byte)payload[i]);
            }
            try { return EncodingFor(charset).GetString(bytes.ToArray()); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException)
            { return Encoding.UTF8.GetString(bytes.ToArray()); }
        }
        private static string DecodeWords(string value) => Regex.Replace(value, @"=\?([^?]+)\?([bBqQ])\?([^?]*)\?=", m =>
        {
            try
            {
                using (var bytes = new MemoryStream())
                {
                    bool base64 = m.Groups[2].Value.ToUpperInvariant() == "B";
                    var decoder = new MimeTransferDecoder(base64 ? "base64" : "quoted-printable", (b, n) => bytes.Write(b, 0, n));
                    decoder.Write(base64 ? m.Groups[3].Value : m.Groups[3].Value.Replace('_', ' ')); decoder.Finish();
                    return EncodingFor(m.Groups[1].Value).GetString(bytes.ToArray());
                }
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is NotSupportedException) { return m.Value; }
        });
        internal static Encoding EncodingFor(string charset)
        {
            if (string.IsNullOrEmpty(charset)) return Encoding.UTF8;
            // Common aliases found in old mail.
            if (charset.Equals("utf8", StringComparison.OrdinalIgnoreCase)) charset = "utf-8";
            if (charset.Equals("cp1251", StringComparison.OrdinalIgnoreCase)) charset = "windows-1251";
            if (charset.Equals("cp1252", StringComparison.OrdinalIgnoreCase)) charset = "windows-1252";
            return Encoding.GetEncoding(charset);
        }
        private bool Suppressed()
        {
            foreach (var frame in frames)
                if (frame.Alternative && frame.Selected >= 0 && frame.Selected != frame.Child) return true;
            return false;
        }
        private bool SuppressedText()
        {
            // Only multipart/alternative siblings are interchangeable. Distinct
            // plain and HTML sections under mixed/related must both survive.
            return Suppressed();
        }
        private void SelectBranch()
        {
            foreach (var frame in frames)
                if (frame.Alternative && frame.Selected < 0)
                {
                    // A plain-text sibling won; the held HTML is not needed.
                    if (frame.PendingFallback != null)
                    {
                        frame.PendingFallback.Discard();
                        frame.PendingFallback = null;
                    }
                    frame.Selected = frame.Child;
                }
        }

        // The frame that owns a held HTML part is closing, so nothing later can
        // prefer plain text over it. Flush it in document order.
        private void FlushPendingAlternatives(int from)
        {
            for (int i = frames.Count - 1; i >= from; i--)
            {
                var frame = frames[i];
                var spool = frame.PendingFallback;
                if (spool == null) continue;
                frame.PendingFallback = null;
                if (frame.Selected >= 0)
                {
                    spool.Discard();
                    continue;
                }
                frame.Selected = spool.Child;
                for (int outer = 0; outer < i; outer++)
                    if (frames[outer].Alternative && frames[outer].Selected < 0)
                        frames[outer].Selected = frames[outer].Child;
                spool.CopyTo(write);
                spool.Discard();
            }
        }
        private void StartBody(string h)
        {
            string type = Field(h, "Content-Type");
            string media = type.Split(';')[0].Trim().ToLowerInvariant();
            string disposition = Field(h, "Content-Disposition");
            string filename = Parameter(disposition, "filename");
            if (filename.Length == 0) filename = Parameter(type, "name");
            string transfer = Field(h, "Content-Transfer-Encoding");
            bool attachment = disposition.StartsWith("attachment", StringComparison.OrdinalIgnoreCase);
            if (media.StartsWith("multipart/", StringComparison.Ordinal) && frames.Count > 0)
            {
                // A structured sibling (for example multipart/related) is a
                // later representation. If HTML is already held, keep that
                // first representation instead of emitting both.
                var parent = frames[frames.Count - 1];
                if (!preferHtml && parent.Alternative && parent.Selected < 0 && parent.PendingFallback != null)
                {
                    var held = parent.PendingFallback;
                    parent.PendingFallback = null;
                    parent.Selected = held.Child;
                    held.CopyTo(write);
                    held.Discard();
                }
            }
            if (media.StartsWith("multipart/", StringComparison.Ordinal))
            {
                string delimiter = Parameter(type, "boundary");
                if (delimiter.Length == 0 || delimiter.Length > 200 || frames.Count + depth >= 64)
                    throw new InvalidDataException("Unsupported multipart structure.");
                frames.Add(new Frame { Boundary = delimiter, Alternative = media == "multipart/alternative" });
                return;
            }
            bool isText = !attachment && filename.Length == 0 && (media == "" || media == "text/plain" || media == "text/html");
            if (isText ? SuppressedText() : Suppressed()) return;
            if (isText)
            {
                Encoding encoding;
                try { encoding = EncodingFor(Parameter(type, "charset")); }
                catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException)
                { encoding = Encoding.UTF8; warn(AppStrings.Current.ReaderUnknownCharset); }

                var alternative = frames.Count > 0 && frames[frames.Count - 1].Alternative
                    ? frames[frames.Count - 1] : null;
                if (alternative != null && alternative.Selected < 0 && media == (preferHtml ? "text/plain" : "text/html"))
                {
                    // Hold the fallback on disk until a preferred representation
                    // produces content; empty/unsupported preferred bodies
                    // leave this readable fallback available.
                    if (alternative.PendingFallback != null) return;
                    var spool = new Spool(directory, alternative.Child);
                    body = Body.Text(transfer, encoding, media == "text/html", spool.Write,
                        () =>
                        {
                            spool.Close();
                            if (spool.HasContent)
                            {
                                spool.HandedOff = true;
                                alternative.PendingFallback = spool;
                            }
                            else spool.Discard();
                        },
                        spool.Release);
                    return;
                }

                // Select the first readable alternative and stream it immediately.
                // Later alternatives are suppressed, so plain/HTML never duplicate.
                var htmlPart = media == "text/html" && htmlReady != null ? new HtmlPart(directory) : null;
                bool selectedText = false, needsLayout = false;
                try
                {
                    body = Body.Text(transfer, encoding, media == "text/html", value =>
                    {
                        // An empty or undecodable part must not reserve the
                        // alternative branch before it produces any visible text.
                        if (string.IsNullOrWhiteSpace(value)) { write(value); return; }
                        selectedText = true;
                        SelectBranch();
                        write(value);
                    }, () =>
                    {
                        if (htmlPart != null)
                        {
                            string path = htmlPart.Finish();
                            if (selectedText) htmlReady(path, needsLayout && htmlPart.AutoLayout);
                        }
                        else if (selectedText)
                        {
                            // A mixed document cannot be represented by its
                            // single HTML fragment without losing other text.
                            htmlReady?.Invoke(null, false);
                        }
                    }, () => htmlPart?.Dispose(), htmlPart == null ? (Action<char[], int>)null : htmlPart.Write,
                        rich => needsLayout = rich);
                }
                catch { htmlPart?.Dispose(); throw; }
            }
            else if (!attachment && filename.Length == 0 && media == "message/rfc822" && depth + frames.Count < 64)
            {
                // The native fallback includes the forwarded message as well.
                // Do not replace the whole message with only its first HTML part.
                htmlReady?.Invoke(null, false);
                body = Body.Nested(transfer, new MimeStreamReader(directory, write, warn, attachments, cancellation, depth + frames.Count + 1, preferHtml));
                SelectBranch();
                write("\r\n──────── Forwarded message ────────\r\n");
            }
            else
            {
                if (attachments.Count >= 1000) { warn(AppStrings.Current.ReaderMoreAttachments); return; }
                if (filename.Length == 0) filename = media == "message/rfc822" ? "message.eml" : "attachment.bin";
                filename = Regex.Replace(filename, @"[\x00-\x1f<>:""/\\|?*]", "_").Trim(' ', '.');
                if (filename.Length == 0) filename = "attachment.bin";
                if (filename.Length > 120) filename = filename.Substring(filename.Length - 120);
                var item = new MessageAttachment { IsInline = !attachment && (disposition.StartsWith("inline", StringComparison.OrdinalIgnoreCase) || Field(h, "Content-ID").Length > 0), ContentLocation = Field(h, "Content-Location").Trim(), ContentId = Field(h, "Content-ID").Trim().Trim('<', '>'), MediaType = media, Name = filename, Path = Path.Combine(directory, Guid.NewGuid().ToString("N") + "-" + filename) };
                body = Body.Attachment(transfer, item, attachments);
            }
        }
        internal void Finish()
        {
            cancellation.ThrowIfCancellationRequested();
            if (line.Length > 0) ProcessLine();
            FinishBody();
            if (frames.Count > 0)
            {
                warn(AppStrings.Current.ReaderIncompleteMime);
                // An unterminated message still shows the held representation.
                FlushPendingAlternatives(0);
                frames.Clear();
            }
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            body?.Dispose();
            body = null;
            foreach (var frame in frames)
                frame.PendingFallback?.Discard();
            frames.Clear();
        }

        private sealed class Body : IDisposable
        {
            private MimeTransferDecoder transfer;
            private Action finish;
            private Action dispose;
            private bool completed;
            private string tail = "";
            internal void Write(string piece)
            {
                // The CRLF immediately before a MIME boundary belongs to the
                // delimiter, not the payload (including binary attachments).
                string pending = tail + piece;
                int length = Math.Max(0, pending.Length - 2);
                if (length > 0) transfer.Write(pending.Substring(0, length));
                tail = pending.Substring(length);
            }
            internal void Finish(bool atBoundary)
            {
                if (atBoundary && tail.EndsWith("\r\n", StringComparison.Ordinal)) tail = tail.Substring(0, tail.Length - 2);
                else if (atBoundary && tail.EndsWith("\n", StringComparison.Ordinal)) tail = tail.Substring(0, tail.Length - 1);
                transfer.Write(tail);
                transfer.Finish(); finish(); completed = true;
            }
            internal static Body Text(string encoding, Encoding charset, bool html, Action<string> write,
                Action finished = null, Action disposed = null, Action<char[], int> rawHtml = null, Action<bool> layout = null)
            {
                var body = new Body();
                var decoder = charset.GetDecoder();
                var chars = new char[charset.GetMaxCharCount(8192)];
                bool emitted = false;
                // Text and HTML parts both stream into framed, styled records;
                // the writer emits nothing until real content appears, so an
                // empty part still cannot claim the alternative branch.
                var writer = new BodyRecordWriter(value => { emitted = true; write(value); });
                // A MIME line, transfer block or folded quoted-printable run
                // can end halfway through the opening tag. Inspect one bounded
                // prefix after transfer and charset decoding, then stream.
                var prefix = new char[MailPreviewText.ProbeChars];
                int used = 0;
                BodyConverter converter = null;
                Action<byte[], int, bool> convert = (bytes, count, flush) =>
                {
                    int n = decoder.GetChars(bytes, 0, count, chars, 0, flush);
                    if (n > 0) rawHtml?.Invoke(chars, n);
                    if (converter == null)
                    {
                        int take = Math.Min(prefix.Length - used, n);
                        Array.Copy(chars, 0, prefix, used, take);
                        used += take;
                        if (!flush && used < prefix.Length) return;
                        int depth = MailPreviewText.MarkupDepth(new string(prefix, 0, used));
                        converter = html || depth >= 0
                            ? (BodyConverter)new HtmlBodyConverter(writer, !html || depth > 0, depth)
                            : new TextBodyConverter(writer);
                        converter.Write(prefix, used);
                        prefix = null;
                        n -= take;
                        if (n > 0) Array.Copy(chars, take, chars, 0, n);
                    }
                    if (n > 0) converter.Write(chars, n);
                };
                body.transfer = new MimeTransferDecoder(encoding, (bytes, count) => convert(bytes, count, false));
                body.finish = () =>
                {
                    convert(new byte[0], 0, true);
                    converter?.Finish();
                    layout?.Invoke((converter as HtmlBodyConverter)?.NeedsLayout == true);
                    if (emitted) write("\r\n\r\n");
                    finished?.Invoke();
                };
                body.dispose = disposed;
                return body;
            }
            internal static Body Nested(string encoding, MimeStreamReader nested)
            {
                return new Body { transfer = new MimeTransferDecoder(encoding, nested.Feed), finish = nested.Finish, dispose = nested.Dispose };
            }
            internal static Body Attachment(string encoding, MessageAttachment item, List<MessageAttachment> items)
            {
                // Validate the transfer encoding before creating the file.
                FileStream file = null;
                var body = new Body();
                body.transfer = new MimeTransferDecoder(encoding, (bytes, count) => file.Write(bytes, 0, count));
                file = new FileStream(item.Path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16384);
                body.finish = () => { file.Flush(); item.Size = file.Length; file.Dispose(); items.Add(item); };
                body.dispose = () => { file.Dispose(); if (!body.completed && File.Exists(item.Path)) File.Delete(item.Path); };
                return body;
            }
            public void Dispose() { dispose?.Invoke(); }
        }
    }
}
