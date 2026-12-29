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
        internal string HtmlSourcePath;
        internal bool PreferNative;
        internal long Characters, Downloaded, Total;
    }

    internal sealed class MessageDocument
    {
        internal const int PageChars = 16000;
        // Presentation records add framing and style overhead to every line.
        // Bound the generated body independently of the 64 MiB source limit so
        // a pathological message cannot exhaust a 1 GB phone's storage.
        private const long MaxPresentationChars = 32L * 1024 * 1024;
        private StorageFolder folder;
        private FileStream raw, text;
        private StreamWriter writer;
        private MimeStreamReader parser;
        private string firstPageSnapshot;
        private readonly StringBuilder firstPage = new StringBuilder(PageChars + 1);
        private readonly Stopwatch reportClock = Stopwatch.StartNew();
        private readonly List<MessageAttachment> attachments = new List<MessageAttachment>();
        private CancellationToken cancellation;
        private IProgress<ReaderProgress> progress;
        private long characters, downloaded, total;
        private bool parserFailed, disposed, presentationCapped;
        private Task cacheStore;
        private int htmlParts;
        private readonly object resourceGate = new object();
        private MessageAttachment[] resourceSnapshot = new MessageAttachment[0];
        private TaskCompletionSource<bool> resourceChanged = new TaskCompletionSource<bool>();
        private bool resourcesStopped;
        internal string HtmlSourcePath { get; private set; }
        internal bool PreferNative { get; private set; }
        private void HtmlReady(string path, bool needsLayout)
        {
            htmlParts++;
            HtmlSourcePath = htmlParts == 1 ? path : null;
            PreferNative = HtmlSourcePath != null && !needsLayout;
        }
        private void UpdateResources(bool stop = false)
        {
            TaskCompletionSource<bool> notify;
            lock (resourceGate)
            {
                if (!stop && resourceSnapshot.Length == attachments.Count) return;
                resourceSnapshot = attachments.ToArray();
                resourcesStopped |= stop;
                notify = resourceChanged;
                resourceChanged = new TaskCompletionSource<bool>();
            }
            notify.TrySetResult(true);
        }
        internal void StopResourceWaits() => UpdateResources(true);
        internal void AttachCacheStore(Task store)
        {
            if (store == null) return;
            cacheStore = cacheStore == null ? store : Task.WhenAll(cacheStore, store);
        }
        internal async Task<string> FindImageAsync(string reference, bool cid, CancellationToken token)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                Task update;
                lock (resourceGate)
                {
                    foreach (var item in resourceSnapshot)
                        if ((cid ? item.ContentId == reference : item.ContentLocation == reference) &&
                            item.MediaType != null && item.MediaType.StartsWith("image/", StringComparison.Ordinal) &&
                            item.Size <= 10 * 1024 * 1024) return item.Path;
                    if (resourcesStopped) return null;
                    update = resourceChanged.Task;
                }
                var cancelled = new TaskCompletionSource<bool>();
                using (token.Register(() => cancelled.TrySetResult(true)))
                    await Task.WhenAny(update, cancelled.Task);
            }
        }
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
                    document.attachments, cancellation, preferHtml: true, htmlReady: document.HtmlReady);
                return document;
            }
            catch
            {
                // Cleanup is secondary to the creation failure and must never
                // replace its exception/stack with a folder deletion error.
                try { await document.DeleteAsync(); }
                catch (Exception) { }
                throw;
            }
        }
        private void Warn(string message) { Notice = message; }
        private void WriteText(string value)
        {
            cancellation.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(value) || presentationCapped) return;
            if (characters + value.Length > MaxPresentationChars)
            {
                // Drop the whole record rather than truncating it mid-record,
                // then show a plain-text notice. The original message file is
                // untouched and remains available through Save original.
                presentationCapped = true;
                value = "\n" + AppStrings.Current.MessageTruncated + "\n";
            }
            writer.Write(value);
            characters += value.Length;
            int remaining = PageChars + 1 - firstPage.Length;
            if (remaining > 0)
            {
                firstPage.Append(value, 0, Math.Min(value.Length, remaining));
                firstPageSnapshot = null;
            }
        }
        internal async Task AppendAsync(byte[] chunk, long messageSize)
        {
            cancellation.ThrowIfCancellationRequested();
            await raw.WriteAsync(chunk, 0, chunk.Length, cancellation);
            downloaded += chunk.Length; total = messageSize;
            bool hadPreview = firstPage.Length > 0;
            string previousHtml = HtmlSourcePath;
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
            UpdateResources();
            if (previousHtml != HtmlSourcePath || reportClock.ElapsedMilliseconds >= 250 || downloaded == chunk.Length || (!hadPreview && firstPage.Length > 0)) Publish();
        }
        // The extra code unit belongs to page zero only when it completes
        // a surrogate pair. Match the fixed offsets used by the disk reader.
        private string FirstPageText()
        {
            if (firstPageSnapshot != null) return firstPageSnapshot;
            int end = Math.Min(PageChars, firstPage.Length);
            if (end > 0 && end < firstPage.Length && char.IsHighSurrogate(firstPage[end - 1]) &&
                char.IsLowSurrogate(firstPage[end])) end++;
            return firstPageSnapshot = firstPage.ToString(0, end);
        }

        private void Publish()
        {
            writer.Flush();
            progress?.Report(new ReaderProgress { FirstPage = FirstPageText(), HtmlSourcePath = HtmlSourcePath, PreferNative = PreferNative, Characters = characters, Downloaded = downloaded, Total = total });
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
            StopResourceWaits();
        }
        private void CloseWriters()
        {
            try { parser?.Dispose(); }
            finally
            {
                parser = null;
                try { writer?.Dispose(); }
                finally
                {
                    writer = null;
                    try { text?.Dispose(); }
                    finally
                    {
                        text = null;
                        try { raw?.Dispose(); }
                        finally { raw = null; }
                    }
                }
            }
        }
        internal async Task<string> ReadPageAsync(long page)
        {
            if (page < 0) throw new ArgumentOutOfRangeException(nameof(page));
            if (page == 0 && Complete) return FirstPageText();
            using (var input = new FileStream(TextPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 8192))
            {
                input.Position = checked(page * PageChars * 2);
                // Read fixed UTF-16 code-unit ranges. A decoder could consume a
                // character from the next page after skipping a leading surrogate.
                var bytes = new byte[(PageChars + 1) * 2];
                int count = 0, read;
                while (count < bytes.Length &&
                    (read = await input.ReadAsync(bytes, count, bytes.Length - count)) > 0)
                    count += read;
                int units = count / 2;
                var chars = new char[units];
                for (int i = 0; i < units; i++)
                    chars[i] = (char)(bytes[2 * i] | (bytes[2 * i + 1] << 8));
                int start = page > 0 && units > 0 && char.IsLowSurrogate(chars[0]) ? 1 : 0;
                int end = Math.Min(PageChars, units);
                if (end > 0 && end < units && char.IsHighSurrogate(chars[end - 1]) && char.IsLowSurrogate(chars[end]))
                    end++;
                return new string(chars, start, Math.Max(0, end - start));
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
            StopResourceWaits();
            // A detached cache snapshot may still be reading message.eml. Drain
            // its ticket before removing the working folder; cache failure is
            // always best-effort and never turns into a reader/deletion failure.
            if (cacheStore != null)
            {
                try { await cacheStore; }
                catch (Exception) { }
            }
            Exception failure = null;
            try { CloseWriters(); }
            catch (Exception ex) { failure = ex; }
            if (folder != null)
            {
                try { await folder.DeleteAsync(); }
                catch (DirectoryNotFoundException) { }
                catch (FileNotFoundException) { }
                catch (Exception ex) { if (failure == null) failure = ex; }
            }
            if (failure != null) throw failure;
            // A failed/locked removal stays retryable because disposed was not
            // set. Only a completely removed folder reaches this terminal state.
            disposed = true;
        }
    }
}
