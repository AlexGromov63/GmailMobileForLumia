using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using GmailMobile.Localization;

namespace GmailMobile.Services
{
    internal sealed class ReaderProgress
    {
        internal string FirstPage;
        internal long Characters, Downloaded, Total;
    }

    internal sealed class MessageDocument
    {
        internal const int PageChars = 16000;
        private StorageFolder folder;
        private FileStream raw, text;
        private StreamWriter writer;
        private MimeStreamReader parser;
        private readonly StringBuilder firstPage = new StringBuilder(PageChars + 1);
        private readonly Stopwatch reportClock = Stopwatch.StartNew();
        private readonly List<MessageAttachment> attachments = new List<MessageAttachment>();
        private CancellationToken cancellation;
        private IProgress<ReaderProgress> progress;
        private long characters, downloaded, total;
        private bool parserFailed, disposed;
        internal bool Complete { get; private set; }
        internal string Notice { get; private set; }
        internal IReadOnlyList<MessageAttachment> Attachments => attachments;
        internal long Pages => Math.Max(1, (characters + PageChars - 1) / PageChars);
        internal string RawPath => Path.Combine(folder.Path, "message.eml");
        private string TextPath => Path.Combine(folder.Path, "body.txt");

        internal static async Task<MessageDocument> CreateAsync(CancellationToken cancellation, IProgress<ReaderProgress> progress)
        {
            var document = new MessageDocument { cancellation = cancellation, progress = progress };
            document.folder = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync("reader-" + Guid.NewGuid().ToString("N"));
            try
            {
                document.raw = new FileStream(document.RawPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
                document.text = new FileStream(document.TextPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 16384);
                document.writer = new StreamWriter(document.text, new UnicodeEncoding(false, false), 8192);
                document.parser = new MimeStreamReader(document.folder.Path, document.WriteText, document.Warn,
                    document.attachments, cancellation);
                return document;
            }
            catch { await document.DeleteAsync(); throw; }
        }
        private void Warn(string message) { Notice = message; }
        private void WriteText(string value)
        {
            cancellation.ThrowIfCancellationRequested();
            writer.Write(value);
            characters += value.Length;
            int remaining = PageChars + 1 - firstPage.Length;
            if (remaining > 0) firstPage.Append(value, 0, Math.Min(value.Length, remaining));
        }
        internal async Task AppendAsync(byte[] chunk, long messageSize)
        {
            cancellation.ThrowIfCancellationRequested();
            await raw.WriteAsync(chunk, 0, chunk.Length, cancellation);
            downloaded += chunk.Length; total = messageSize;
            bool hadPreview = firstPage.Length > 0;
            if (!parserFailed)
            {
                try { parser.Feed(chunk, chunk.Length); }
                catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is InvalidDataException || ex is NotSupportedException)
                {
                    Warn(AppStrings.Current.ReaderDecodeWarning);
                    parserFailed = true; parser.Dispose();
                }
            }
            // Publish the first non-empty page immediately, even on a fast network.
            // Otherwise a quick download could finish before the 250 ms timer and
            // leave the preview empty until the entire message had been processed.
            if (reportClock.ElapsedMilliseconds >= 250 || downloaded == chunk.Length || (!hadPreview && firstPage.Length > 0)) Publish();
        }
        private void Publish()
        {
            writer.Flush();
            string preview = firstPage.ToString();
            if (preview.Length > PageChars)
            {
                int cut = PageChars;
                if (char.IsHighSurrogate(preview[cut - 1])) cut--;
                preview = preview.Substring(0, cut);
            }
            progress?.Report(new ReaderProgress { FirstPage = preview, Characters = characters, Downloaded = downloaded, Total = total });
            reportClock.Restart();
        }
        internal void Finish()
        {
            cancellation.ThrowIfCancellationRequested();
            if (!parserFailed)
            {
                try { parser.Finish(); }
                catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is InvalidDataException || ex is NotSupportedException)
                { Warn(AppStrings.Current.ReaderDecodeWarning); }
            }
            if (characters == 0) WriteText(AppStrings.Current.ReaderNoReadableText);
            Publish();
            CloseWriters();
            Complete = true;
        }
        private void CloseWriters()
        {
            try { parser?.Dispose(); }
            finally
            {
                parser = null;
                try { writer?.Dispose(); }
                finally { writer = null; text?.Dispose(); text = null; raw?.Dispose(); raw = null; }
            }
        }
        internal async Task<string> ReadPageAsync(long page)
        {
            if (page < 0) throw new ArgumentOutOfRangeException(nameof(page));
            using (var input = new FileStream(TextPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 8192))
            {
                input.Position = checked(page * PageChars * 2);
                if (page > 0)
                {
                    // UTF-16 decoders replace a leading low surrogate with U+FFFD.
                    // Skip that code unit before constructing the StreamReader; the
                    // preceding page already includes it with its high surrogate.
                    var first = new byte[2];
                    int read = await input.ReadAsync(first, 0, 2);
                    if (read == 2)
                    {
                        char current = (char)(first[0] | (first[1] << 8));
                        if (!char.IsLowSurrogate(current)) input.Position -= 2;
                    }
                }
                using (var reader = new StreamReader(input, Encoding.Unicode, false))
                {
                    var chars = new char[PageChars];
                    int totalRead = 0, read;
                    while (totalRead < chars.Length && (read = await reader.ReadAsync(chars, totalRead, chars.Length - totalRead)) > 0) totalRead += read;
                    string value = new string(chars, 0, totalRead);
                    if (totalRead > 0 && char.IsHighSurrogate(chars[totalRead - 1]))
                    {
                        var extra = new char[1];
                        if (await reader.ReadAsync(extra, 0, 1) == 1) value += extra[0];
                    }
                    if (page > 0 && value.Length > 0 && char.IsLowSurrogate(value[0])) value = value.Substring(1);
                    return value;
                }
            }
        }
        // Called only during process launch, before a new reader can be active.
        // Reader folders from terminated sessions are safe to remove. Exported
        // attachments live for a day so the receiving app can finish reading them.
        internal static async Task CleanupTemporaryFilesAsync()
        {
            try
            {
                var folders = await ApplicationData.Current.TemporaryFolder.GetFoldersAsync();
                foreach (var folder in folders)
                {
                    try
                    {
                        bool remove = folder.Name.StartsWith("reader-", StringComparison.Ordinal);
                        if (!remove && folder.Name.StartsWith("opened-", StringComparison.Ordinal))
                        {
                            var properties = await folder.GetBasicPropertiesAsync();
                            remove = properties.DateModified < DateTimeOffset.UtcNow.AddDays(-1);
                        }
                        if (remove) await folder.DeleteAsync();
                    }
                    catch (Exception) { /* A locked file is retried on a later launch. */ }
                }
            }
            catch (Exception) { /* Temporary storage must never prevent startup. */ }
        }

        internal async Task DeleteAsync()
        {
            if (disposed) return;
            disposed = true;
            try { CloseWriters(); }
            finally { if (folder != null) await folder.DeleteAsync(); }
        }
    }
}
