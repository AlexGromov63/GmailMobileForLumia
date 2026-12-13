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
            internal int TextChild = -1;
            internal bool TextHtml;
        }
        private readonly List<Frame> frames = new List<Frame>();
        private readonly StringBuilder line = new StringBuilder(8192);
        private readonly StringBuilder headers = new StringBuilder();
        private readonly Action<string> write, warn;
        private readonly string directory;
        private readonly List<MessageAttachment> attachments;
        private readonly CancellationToken cancellation;
        private readonly int depth;
        private bool readingHeaders = true, lineStart = true, boundaryLineStart = true, lastByteWasNewline = true, disposed;
        private Body body;
        private bool failedPart;

        internal MimeStreamReader(string directory, Action<string> write, Action<string> warn,
            List<MessageAttachment> attachments, CancellationToken cancellation, int depth = 0)
        {
            this.directory = directory; this.write = write; this.warn = warn;
            this.attachments = attachments; this.cancellation = cancellation; this.depth = depth;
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

        private static string Parameter(string header, string key)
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
        private static Encoding EncodingFor(string charset)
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
        private bool SuppressedText(bool html)
        {
            if (Suppressed()) return true;
            foreach (var frame in frames)
            {
                // Some senders incorrectly use multipart/mixed for alternative
                // representations. Suppress only a later plain/HTML counterpart;
                // additional text sections of the same kind remain readable.
                if (!frame.Alternative && frame.TextChild >= 0 && frame.TextChild != frame.Child && frame.TextHtml != html)
                    return true;
            }
            return false;
        }
        private void SelectBranch()
        {
            foreach (var frame in frames)
                if (frame.Alternative && frame.Selected < 0) frame.Selected = frame.Child;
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
            if (media.StartsWith("multipart/", StringComparison.Ordinal))
            {
                string delimiter = Parameter(type, "boundary");
                if (delimiter.Length == 0 || delimiter.Length > 200 || frames.Count + depth >= 64)
                    throw new InvalidDataException("Unsupported multipart structure.");
                frames.Add(new Frame { Boundary = delimiter, Alternative = media == "multipart/alternative" });
                return;
            }
            bool isText = !attachment && filename.Length == 0 && (media == "" || media == "text/plain" || media == "text/html");
            if (isText ? SuppressedText(media == "text/html") : Suppressed()) return;
            if (isText)
            {
                Encoding encoding;
                try { encoding = EncodingFor(Parameter(type, "charset")); }
                catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException)
                { encoding = Encoding.UTF8; warn(AppStrings.Current.ReaderUnknownCharset); }
                // Select the first readable alternative and stream it immediately.
                // Later alternatives are suppressed, so plain/HTML never duplicate.
                body = Body.Text(transfer, encoding, media == "text/html", value =>
                {
                    // An empty or undecodable part must not reserve the
                    // alternative branch before it produces any visible text.
                    if (string.IsNullOrWhiteSpace(value)) { write(value); return; }
                    SelectBranch();
                    foreach (var frame in frames)
                        if (!frame.Alternative && frame.TextChild < 0)
                        {
                            frame.TextChild = frame.Child;
                            frame.TextHtml = media == "text/html";
                        }
                    write(value);
                });
            }
            else if (!attachment && filename.Length == 0 && media == "message/rfc822" && depth + frames.Count < 64)
            {
                body = Body.Nested(transfer, new MimeStreamReader(directory, write, warn, attachments, cancellation, depth + frames.Count + 1));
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
                var item = new MessageAttachment { Name = filename, Path = Path.Combine(directory, Guid.NewGuid().ToString("N") + "-" + filename) };
                body = Body.Attachment(transfer, item, attachments);
            }
        }
        internal void Finish()
        {
            cancellation.ThrowIfCancellationRequested();
            if (line.Length > 0) ProcessLine();
            if (frames.Count > 0)
            {
                warn(AppStrings.Current.ReaderIncompleteMime);
                frames.Clear();
            }
            FinishBody();
        }
        public void Dispose() { if (disposed) return; disposed = true; body?.Dispose(); body = null; }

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
            internal static Body Text(string encoding, Encoding charset, bool html, Action<string> write)
            {
                var body = new Body();
                var decoder = charset.GetDecoder();
                var chars = new char[charset.GetMaxCharCount(8192)];
                bool emitted = false;
                Action<string> emit = value =>
                {
                    if (value.Length == 0) return;
                    emitted = true;
                    write(value);
                };
                var converter = html ? new HtmlTextDecoder(emit) : null;
                Action<byte[], int, bool> convert = (bytes, count, flush) =>
                {
                    int n = decoder.GetChars(bytes, 0, count, chars, 0, flush);
                    if (converter != null) converter.Write(chars, n);
                    else if (n > 0) emit(new string(chars, 0, n));
                };
                body.transfer = new MimeTransferDecoder(encoding, (bytes, count) => convert(bytes, count, false));
                body.finish = () => { convert(new byte[0], 0, true); converter?.Finish(); if (emitted) write("\r\n\r\n"); };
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
