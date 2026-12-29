using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using GmailMobile.Helpers;
using GmailMobile.Localization;
using GmailMobile.Models;
using GmailMobile.Services;

namespace GmailMobile.ViewModels
{
    public class EmailDetailViewModel : INotifyPropertyChanged
    {
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly SemaphoreSlim fileGate = new SemaphoreSlim(1, 1);
        private readonly Windows.UI.Core.CoreDispatcher dispatcher =
            Windows.UI.Core.CoreWindow.GetForCurrentThread()?.Dispatcher;
        private CancellationTokenSource attempt;
        private Task loadTask = Task.CompletedTask;
        private MessageDocument document;
        private DocumentLoadSession documentSession;
        private string expectedAccountKey;
        private bool closed, busy, markingStarted, canRetry, accountChanged;
        private int generation, markGeneration, documentGeneration;
        private long page, availablePages = 1;
        private EmailBodyDecoder bodyDecoder = new EmailBodyDecoder();
        private static readonly BodyLine[] NoLines = new BodyLine[0];
        public Email SelectedEmail { get; private set; }
        public string PageBody { get; private set; }
        public IReadOnlyList<BodyLine> BodyLines { get; private set; } = NoLines;
        internal string HtmlSourcePath { get; private set; }
        private string alternateHtmlPath;
        private bool htmlReady;
        internal bool OriginalRequested { get; private set; }
        public bool UseHtml => htmlReady && !string.IsNullOrEmpty(HtmlSourcePath);
        public bool HasHtmlSource => !string.IsNullOrEmpty(HtmlSourcePath);
        public bool IsHtmlLoading => HasHtmlSource && !htmlReady;
        public bool IsReaderBusy => IsLoading || IsHtmlLoading;
        public string ReaderStatus => IsLoading ? LoadStatus : IsHtmlLoading ? AppStrings.Current.ReaderRendering : "";
        public bool ShowTextPager => !UseHtml;
        public bool ShowPageControls => ShowTextPager && availablePages > 1 && !IsLoading;
        public bool CanRestoreHtml => !closed && !HasHtmlSource &&
            !string.IsNullOrEmpty(alternateHtmlPath) && documentSession?.IsCurrent == true;
        // Decide before creating a WebView. Keep the saved original available
        // and respect a manual switch during progressive download.
        private void OfferHtml(string path, bool preferNative)
        {
            if (alternateHtmlPath != null && alternateHtmlPath != path)
            {
                alternateHtmlPath = null;
                Notify(nameof(CanRestoreHtml));
            }
            if (preferNative && path != null && path != HtmlSourcePath && path != alternateHtmlPath)
            {
                alternateHtmlPath = path;
                Notify(nameof(CanRestoreHtml));
            }
            SetHtmlSource(path);
        }

        private void SetHtmlSource(string path, bool originalRequested = false)
        {
            if (path == alternateHtmlPath) path = null;
            if (HtmlSourcePath == path) return;
            OriginalRequested = path != null && originalRequested;
            HtmlSourcePath = path;
            htmlReady = false;
            Notify(nameof(HtmlSourcePath)); Notify(nameof(CanRestoreHtml)); Notify(nameof(HasHtmlSource)); Notify(nameof(UseHtml)); Notify(nameof(ShowTextPager)); Notify(nameof(ShowPageControls)); Notify(nameof(IsHtmlLoading)); Notify(nameof(IsReaderBusy)); Notify(nameof(ReaderStatus));
            UpdateCommands();
        }
        internal bool MarkHtmlReady()
        {
            if (closed || !HasHtmlSource || documentSession?.IsCurrent != true) return false;
            if (!htmlReady)
            {
                htmlReady = true;
                Notify(nameof(UseHtml)); Notify(nameof(ShowTextPager)); Notify(nameof(ShowPageControls)); Notify(nameof(IsHtmlLoading)); Notify(nameof(IsReaderBusy)); Notify(nameof(ReaderStatus)); UpdateCommands();
            }
            if (document?.Complete == true) PopulateAttachments();
            return true;
        }
        internal async Task<Uri> ResolveFallbackImageAsync(string source, CancellationToken token)
        {
            var session = documentSession;
            var current = document;
            if (closed || string.IsNullOrEmpty(source) || session == null ||
                !session.IsCurrent || !ReferenceEquals(session, documentSession) || current == null) return null;
            if (Uri.TryCreate(source, UriKind.Absolute, out Uri remote) &&
                (remote.Scheme == "https" || remote.Scheme == "http") && remote.UserInfo.Length == 0) return remote;
            bool cid = source.StartsWith("cid:", StringComparison.OrdinalIgnoreCase);
            string reference = cid ? Uri.UnescapeDataString(source.Substring(4)).Trim('<', '>') : source;
            string path = await current.FindImageAsync(reference, cid, token);
            if (closed || !session.IsCurrent || !ReferenceEquals(session, documentSession) ||
                !ReferenceEquals(current, document) || path == null) return null;
            string root = ApplicationData.Current.TemporaryFolder.Path + System.IO.Path.DirectorySeparatorChar;
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
            var pieces = path.Substring(root.Length).Replace('\\', '/').Split('/');
            for (int i = 0; i < pieces.Length; i++) pieces[i] = Uri.EscapeDataString(pieces[i]);
            return new Uri("ms-appdata:///temp/" + string.Join("/", pieces));
        }
        internal void UseTextFallback()
        {
            if (closed) return;
            // Repeated native failure/readable requests must keep the original
            // source available for the user's explicit switch back to HTML.
            if (HasHtmlSource) alternateHtmlPath = HtmlSourcePath;
            SetHtmlSource(null);
            // Changing the source already tells the page to render text.
            if (document?.Complete == true) PopulateAttachments();
        }
        internal void RestoreHtmlView()
        {
            if (!CanRestoreHtml || busy) return;
            string path = alternateHtmlPath;
            alternateHtmlPath = null;
            SetHtmlSource(path, originalRequested: true);
        }

        internal async Task ReturnToTopAsync()
        {
            if (closed || busy || IsLoading || !HasCurrentDocument) return;
            if (page == 0) { PageChanged?.Invoke(); return; }
            await ReadPageAsync(0);
        }

        private void PopulateAttachments()
        {
            Attachments.Clear(); SelectedAttachment = null;
            if (!HasCurrentDocument) { Notify(nameof(HasAttachments)); return; }
            foreach (var attachment in document.Attachments)
                if (!UseHtml || !attachment.IsInline) Attachments.Add(attachment);
            Notify(nameof(HasAttachments));
        }
        internal Task<string> FindHtmlImageAsync(string reference, bool cid, CancellationToken token)
        {
            var session = documentSession;
            var current = document;
            if (closed || string.IsNullOrEmpty(reference) || session == null ||
                !session.IsCurrent || !ReferenceEquals(session, documentSession) || current == null)
                return Task.FromResult<string>(null);
            return FindHtmlImageCoreAsync(session, current, reference, cid, token);
        }
        private async Task<string> FindHtmlImageCoreAsync(DocumentLoadSession session, MessageDocument current,
            string reference, bool cid, CancellationToken token)
        {
            string path = await current.FindImageAsync(reference, cid, token);
            if (closed || !session.IsCurrent || !ReferenceEquals(session, documentSession) ||
                !ReferenceEquals(current, document) || path == null) return null;
            return path;
        }
        public string PageInfo => (page + 1) + " / " + availablePages + (IsLoading ? "+" : "");
        public string LoadStatus { get; private set; }
        public string LastError { get; private set; }
        public bool IsLoading { get; private set; }
        public bool IsDeleting { get; private set; }
        public bool CanRetry => !closed && !IsLoading && !busy && !IsDeleting && canRetry;
        public bool ShowLoadCommands => IsLoading || CanRetry;
        public ObservableCollection<MessageAttachment> Attachments { get; } = new ObservableCollection<MessageAttachment>();
        public bool HasAttachments => Attachments.Count > 0;
        private MessageAttachment selectedAttachment;
        public MessageAttachment SelectedAttachment
        {
            get => selectedAttachment;
            set { selectedAttachment = value; Notify(); UpdateCommands(); }
        }
        public RelayCommand NextPageCommand { get; }
        public RelayCommand PreviousPageCommand { get; }
        public RelayCommand SaveOriginalCommand { get; }
        public RelayCommand SaveAttachmentCommand { get; }
        public RelayCommand OpenAttachmentCommand { get; }
        public RelayCommand RetryCommand { get; }
        public RelayCommand CancelLoadCommand { get; }
        public RelayCommand DeleteEmailCommand { get; }
        public RelayCommand MarkSpamCommand { get; }
        public event Action DeleteSucceeded;

        private bool HasCurrentDocument => documentSession?.IsCurrent == true && document?.Complete == true;
        public bool CanReply => CreateReply() != null;

        internal Models.ReplyRequest CreateReply() => !closed && !IsDeleting && !accountChanged &&
            documentSession?.IsCurrent == true ? Models.ReplyRequest.Create(SelectedEmail, documentSession.Account.Key) : null;

        private bool CanUseFiles => !closed && !busy && !IsDeleting && HasCurrentDocument;
        private string DiagnosticMessageId
        {
            get
            {
                string id = SelectedEmail?.Id;
                if (string.IsNullOrEmpty(id)) return "none";
                int length = Math.Min(id.Length, 48);
                var safe = new char[length];
                for (int i = 0; i < length; i++)
                {
                    char c = id[i];
                    safe[i] = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                        (c >= '0' && c <= '9') || c == ':' || c == '-' || c == '_' ? c : '_';
                }
                return new string(safe);
            }
        }
        private void ReportFailure(string stage, Exception error) =>
            PlatformDiagnostics.Failure("EmailDetail " + stage + " [message " + DiagnosticMessageId + "]", error);
        public EmailDetailViewModel()
        {
            AppStrings.Current.LanguageChanged += OnLanguageChanged;
            AuthService.AuthChanged += OnAuthChanged;
            NextPageCommand = new RelayCommand(async () => await ChangePageAsync(1), () => !UseHtml && !closed && !busy && !IsLoading && HasCurrentDocument && page + 1 < availablePages);
            PreviousPageCommand = new RelayCommand(async () => await ChangePageAsync(-1), () => !UseHtml && !closed && !busy && !IsLoading && HasCurrentDocument && page > 0);
            SaveOriginalCommand = new RelayCommand(async () => await SaveAsync(null), () => CanUseFiles);
            SaveAttachmentCommand = new RelayCommand(async () => await SaveAsync(SelectedAttachment), () => CanUseFiles && SelectedAttachment != null);
            OpenAttachmentCommand = new RelayCommand(async () => await OpenAttachmentAsync(), () => CanUseFiles && SelectedAttachment != null);
            RetryCommand = new RelayCommand(async () => await StartAsync(), () => !closed && !IsLoading && !busy && !IsDeleting && !accountChanged && SelectedEmail != null);
            CancelLoadCommand = new RelayCommand(() => attempt?.Cancel(), () => !closed && IsLoading);
            MarkSpamCommand = new RelayCommand(async () => await MarkSelectedAsSpamAsync(),
                () => !closed && !busy && !IsLoading && !IsDeleting && HasCurrentDocument &&
                    SelectedEmail != null && !string.IsNullOrEmpty(SelectedEmail.Id) &&
                    !SelectedEmail.Id.StartsWith("SPAM:", StringComparison.Ordinal));
            DeleteEmailCommand = new RelayCommand(async () => await DeleteSelectedEmailAsync(),
                () => !closed && !busy && !IsLoading && !IsDeleting && HasCurrentDocument && SelectedEmail != null && !SelectedEmail.IsInTrash && !string.IsNullOrEmpty(SelectedEmail.Id));
        }
        private void RunOnUi(Action action)
        {
            if (dispatcher == null || dispatcher.HasThreadAccess) { action(); return; }
            _ = dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => action());
        }

        private void OnAuthChanged(object sender, AuthChangedEventArgs args) => RunOnUi(() =>
        {
            if (documentSession != null && !documentSession.IsCurrent)
                _ = InvalidateDocumentSessionAsync();
        });

        private async Task InvalidateDocumentSessionAsync()
        {
            if (closed) return;
            accountChanged = true;
            canRetry = false;
            documentSession = null;
            ++generation;
            attempt?.Cancel();
            ResetDocumentPresentation();
            IsLoading = false;
            LastError = null;
            LoadStatus = "";
            Update();
            await fileGate.WaitAsync();
            try
            {
                var stale = document;
                document = null;
                if (stale != null)
                {
                    try { await stale.DeleteAsync(); }
                    catch (Exception ex) { ReportFailure("invalidate cleanup", ex); /* Startup cleanup retries locked reader files. */ }
                }
            }
            finally { fileGate.Release(); }
        }

        public Task OpenAsync(Email preview) => OpenAsync(preview, null);

        internal Task OpenAsync(Email preview, string accountKey)
        {
            expectedAccountKey = AccountStore.NormalizeKey(accountKey) ?? AuthService.Current?.Key;
            SelectedEmail = preview;
            Notify(nameof(SelectedEmail));
            bodyDecoder.Reset();
            SetPage(AppStrings.IsPreviewPlaceholder(preview.Body) ? preview.PreviewLine : preview.Body, flush: true);
            return StartAsync();
        }

        // Raw page text stays available for diagnostics; the decoded lines are
        // what the reader page actually displays.
        private void SetPage(string raw, bool flush)
        {
            PageBody = raw;
            BodyLines = bodyDecoder.Decode(raw ?? "", flush);
            Notify(nameof(PageBody));
            Notify(nameof(BodyLines));
            Notify(nameof(PageInfo));
        }
        private void ResetDocumentPresentation()
        {
            ++documentGeneration;
            alternateHtmlPath = null;
            SetHtmlSource(null);
            page = 0; availablePages = 1;
            bodyDecoder.Reset();
            SetPage("", flush: true);
            Attachments.Clear(); SelectedAttachment = null;
            markingStarted = false;
            ++markGeneration;
            Notify(nameof(HasAttachments));
        }

        private Task StartAsync()
        {
            if (closed || IsLoading || busy) return Task.CompletedTask;
            loadTask = LoadAsync();
            return loadTask;
        }
        private async Task LoadAsync()
        {
            int current = ++generation;
            accountChanged = false;
            documentSession = null;
            alternateHtmlPath = null;
            SetHtmlSource(null);
            IsLoading = true;
            canRetry = false;
            LastError = null;
            LoadStatus = AppStrings.Current.ReaderLoading;
            page = 0; availablePages = 1;
            bodyDecoder.Reset();
            Attachments.Clear(); SelectedAttachment = null;
            Notify(nameof(HasAttachments));
            Update();
            attempt?.Dispose();
            attempt = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token = attempt.Token;
            try
            {
                await fileGate.WaitAsync(token);
                try
                {
                    if (document != null) { await document.DeleteAsync(); document = null; }
                }
                finally { fileGate.Release(); }
                var load = EmailService.BeginDocumentLoad(SelectedEmail.Id, expectedAccountKey);
                // Bind the display session before any progressive progress can
                // publish HTML, so readiness/images are accepted while loading.
                documentSession = load;
                if (!load.IsCurrent) throw new MessageAccountChangedException();

                Progress<ReaderProgress> CreateProgress(int documentIdentity) => new Progress<ReaderProgress>(p =>
                {
                    if (closed || current != generation || documentIdentity != documentGeneration ||
                        !IsLoading || !load.IsCurrent || !ReferenceEquals(documentSession, load)) return;
                    OfferHtml(p.HtmlSourcePath, p.PreferNative);
                    availablePages = Math.Max(1, (p.Characters + MessageDocument.PageChars - 1) / MessageDocument.PageChars);
                    if (page == 0 && !string.IsNullOrEmpty(p.FirstPage) && PageBody != p.FirstPage)
                    {
                        bodyDecoder.Reset();
                        SetPage(p.FirstPage, flush: false);
                    }
                    var strings = AppStrings.Current;
                    LoadStatus = p.Total > 0 ? string.Format(strings.Culture, strings.ReaderProgress,
                        Math.Min(100d, 100d * p.Downloaded / p.Total), Math.Ceiling(p.Downloaded / 1024d),
                        Math.Ceiling(p.Total / 1024d)) : strings.ReaderLoading;
                    Notify(nameof(LoadStatus)); Notify(nameof(ReaderStatus)); Notify(nameof(PageInfo)); UpdateCommands();
                });

                int identity = ++documentGeneration;
                document = await MessageDocument.CreateAsync(token, CreateProgress(identity));
                try
                {
                    await EmailService.LoadDocumentAsync(load, document, token);
                }
                catch (MessageCacheCorruptException ex)
                {
                    ReportFailure("cache corrupt fallback", ex);
                    // Invalidate queued callbacks before deleting the contaminated
                    // document. None of its preview/HTML/read state may survive.
                    ResetDocumentPresentation();

                    await fileGate.WaitAsync(token);
                    try
                    {
                        if (document != null)
                        {
                            // A locked old folder is cleaned at startup/later retry;
                            // it must not prevent a fresh network-only document.
                            try { await document.DeleteAsync(); }
                            catch (Exception cleanup) { ReportFailure("cache corrupt cleanup", cleanup); }
                            document = null;
                        }
                    }
                    finally { fileGate.Release(); }
                    if (closed) return;
                    load.EnsureCurrent();
                    identity = ++documentGeneration;
                    document = await MessageDocument.CreateAsync(token, CreateProgress(identity));
                    await EmailService.LoadDocumentNetworkOnlyAsync(load, document, token);
                }
                load.EnsureCurrent();
                if (closed || !ReferenceEquals(documentSession, load)) return;
                OfferHtml(document.HtmlSourcePath, document.PreferNative);
                availablePages = document.Pages;
                PopulateAttachments();
                LastError = document.Notice;
                await fileGate.WaitAsync(token);
                try
                {
                    var raw = await document.ReadPageAsync(page);
                    // Reuse a fully decoded progressive snapshot. Only flush
                    // a final partial record, or decode a changed snapshot.
                    if (!ReferenceEquals(raw, PageBody) || (availablePages == 1 && bodyDecoder.HasPending))
                    {
                        bodyDecoder.Reset();
                        SetPage(raw, flush: page + 1 >= availablePages);
                    }
                }
                finally { fileGate.Release(); }
                load.EnsureCurrent();
                // Long headers can fill the list's entire bounded IMAP prefix.
                // Reuse the decoded body only after a successful, current load.
                if (!closed && SelectedEmail.IsPartial && SelectedEmail.PreviewLine.Length == 0 && page == 0)
                {
                    string snippet = MailPreviewText.FromLines(BodyLines);
                    if (snippet.Length != 0 && snippet != AppStrings.Current.ReaderNoReadableText)
                    {
                        SelectedEmail.Body = snippet;
                        SelectedEmail.Snippet = snippet;
                    }
                }
                BeginMarkRead(load);
                LoadStatus = "";
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                if (!closed && !accountChanged)
                {
                    canRetry = true;
                    LoadStatus = AppStrings.Current.ReaderCancelled;
                }
            }
            catch (MessageTooLargeException)
            {
                if (!closed && !accountChanged)
                {
                    LastError = AppStrings.Current.ReaderMessageTooLarge;
                    LoadStatus = "";
                }
            }
            catch (MessageAccountChangedException)
            {
                if (!closed && !accountChanged) await InvalidateDocumentSessionAsync();
            }
            catch (Exception ex)
            {
                if (!closed && !accountChanged)
                {
                    ReportFailure("load", ex);
                    canRetry = true;
                    LastError = ex.Message;
                    LoadStatus = AppStrings.Current.ReaderRetryHint;
                }
            }
            finally { IsLoading = false; if (!closed) Update(); }
        }
        private void OnLanguageChanged(object sender, EventArgs e)
        {
            SelectedEmail?.RefreshLanguage();
            // Attachment rows format their size with the active culture.
            foreach (var attachment in Attachments) attachment.NotifyDisplayNameChanged();
            // Image placeholders are localized at render time.
            Notify(nameof(ReaderStatus));
            Notify(nameof(BodyLines));
        }
        private void BeginMarkRead(DocumentLoadSession load)
        {
            if (closed || markingStarted || SelectedEmail.IsRead || !load.IsCurrent) return;
            markingStarted = true;
            _ = MarkReadAsync(++markGeneration, load);
        }
        private async Task MarkReadAsync(int mark, DocumentLoadSession load)
        {
            try
            {
                if (!load.IsCurrent) return;
                await EmailService.MarkReadAsync(load, CancellationToken.None);
                if (mark == markGeneration && load.IsCurrent) SelectedEmail.IsRead = true;
            }
            catch (Exception ex)
            {
                // Only the latest attempt may re-arm marking; a stale failure
                // must not reset the flag while a newer request is in flight.
                if (mark == markGeneration) markingStarted = false;
                if (!closed)
                {
                    if (load.IsCurrent) ReportFailure("mark read", ex);
                    LastError = AppStrings.Current.ReaderMarkReadFailed + " " + ex.Message; Notify(nameof(LastError));
                }
            }
        }
        private Task ChangePageAsync(int direction) => ReadPageAsync(page + direction);

        private async Task ReadPageAsync(long target)
        {
            if (closed || busy || IsLoading || !HasCurrentDocument || target < 0 || target >= availablePages) return;
            busy = true; UpdateCommands();
            await fileGate.WaitAsync();
            try
            {
                // Decode into temporary state. A failed read must not advance
                // the page number or corrupt the shared holdback.
                var decoder = bodyDecoder;
                if (target < page)
                {
                    // Moving backwards re-reads a complete page. Its first
                    // record may have started on the previous page, so prime
                    // the holdback from that page before decoding the target.
                    decoder = new EmailBodyDecoder();
                    if (target > 0)
                        decoder.Decode(await document.ReadPageAsync(target - 1), flush: false);
                }
                string raw = await document.ReadPageAsync(target);
                if (closed || !HasCurrentDocument) return;
                var lines = decoder.Decode(raw, flush: target + 1 >= availablePages && document.Complete);

                bodyDecoder = decoder;
                page = target;
                PageBody = raw;
                BodyLines = lines;
                Notify(nameof(PageBody));
                Notify(nameof(BodyLines));
                Notify(nameof(PageInfo));
                PageChanged?.Invoke();
            }
            catch (Exception ex) { ReportFailure("page turn", ex); LastError = ex.Message; Notify(nameof(LastError)); }
            finally { fileGate.Release(); busy = false; UpdateCommands(); }
        }
        public event Action PageChanged;

        private bool IsFileSessionCurrent(DocumentLoadSession session) =>
            !closed && session != null && session.IsCurrent && ReferenceEquals(session, documentSession);

        private async Task SaveAsync(MessageAttachment attachment)
        {
            if (!CanUseFiles) return;
            var session = documentSession;
            busy = true; UpdateCommands();
            await fileGate.WaitAsync();
            try
            {
                if (!IsFileSessionCurrent(session)) return;
                string name = attachment?.Name ?? "message.eml";
                string extension = System.IO.Path.GetExtension(name);
                var picker = new FileSavePicker { SuggestedFileName = name };
                picker.FileTypeChoices.Add(AppStrings.Current.ReaderFile, new[] { string.IsNullOrEmpty(extension) ? ".bin" : extension });
                // These awaits intentionally preserve the UI context. Pickers,
                // command notifications and every session check stay UI-affine.
                var target = await picker.PickSaveFileAsync().AsTask();
                if (target == null || !IsFileSessionCurrent(session)) return;
                var source = await StorageFile.GetFileFromPathAsync(attachment?.Path ?? document.RawPath).AsTask();
                if (!IsFileSessionCurrent(session)) return;
                await source.CopyAndReplaceAsync(target).AsTask();
                if (!IsFileSessionCurrent(session))
                {
                    try { await target.DeleteAsync().AsTask(); }
                    catch (Exception cleanup) { ReportFailure("stale save cleanup", cleanup); }
                }
            }
            catch (Exception ex)
            {
                ReportFailure(attachment == null ? "save original" : "save attachment", ex);
                if (IsFileSessionCurrent(session)) { LastError = ex.Message; Notify(nameof(LastError)); }
            }
            finally { fileGate.Release(); busy = false; UpdateCommands(); }
        }
        private async Task OpenAttachmentAsync()
        {
            if (!CanUseFiles || SelectedAttachment == null) return;
            var session = documentSession;
            var attachment = SelectedAttachment;
            busy = true; UpdateCommands();
            await fileGate.WaitAsync();
            StorageFolder folder = null;
            try
            {
                if (!IsFileSessionCurrent(session)) return;
                // A successful export outlives the reader for the receiving app.
                folder = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync(
                    "opened-" + Guid.NewGuid().ToString("N")).AsTask();
                if (!IsFileSessionCurrent(session)) { await folder.DeleteAsync().AsTask(); return; }
                var source = await StorageFile.GetFileFromPathAsync(attachment.Path).AsTask();
                if (!IsFileSessionCurrent(session)) { await folder.DeleteAsync().AsTask(); return; }
                var exported = await source.CopyAsync(folder, attachment.Name, NameCollisionOption.GenerateUniqueName).AsTask();
                if (!IsFileSessionCurrent(session)) { await folder.DeleteAsync().AsTask(); return; }
                // Launcher and the result notification must remain on the UI thread.
                bool launched = await Launcher.LaunchFileAsync(exported,
                    new LauncherOptions { TreatAsUntrusted = true }).AsTask();
                if (!launched && IsFileSessionCurrent(session))
                {
                    LastError = AppStrings.Current.ReaderNoHandler; Notify(nameof(LastError));
                }
                if (!launched)
                {
                    try { await folder.DeleteAsync().AsTask(); }
                    catch (Exception cleanup) { ReportFailure("open attachment cleanup", cleanup); }
                }
            }
            catch (Exception ex)
            {
                ReportFailure("open attachment", ex);
                if (IsFileSessionCurrent(session)) { LastError = ex.Message; Notify(nameof(LastError)); }
            }
            finally { fileGate.Release(); busy = false; UpdateCommands(); }
        }
        public async Task CloseAsync()
        {
            if (closed) return;
            closed = true; lifetime.Cancel();
            AppStrings.Current.LanguageChanged -= OnLanguageChanged;
            AuthService.AuthChanged -= OnAuthChanged;
            documentSession = null;
            try { await loadTask; }
            finally
            {
                await fileGate.WaitAsync();
                try
                {
                    if (document != null) await document.DeleteAsync();
                }
                catch (Exception ex) { ReportFailure("close cleanup", ex); /* Temporary storage is reclaimed by the OS if deletion fails. */ }
                finally { document = null; fileGate.Release(); attempt?.Dispose(); lifetime.Dispose(); }
            }
        }
        public async Task<bool> DeleteSelectedEmailAsync()
        {
            if (!DeleteEmailCommand.CanExecute(null)) return false;
            var session = documentSession;
            IsDeleting = true; LastError = null; Update();
            try
            {
                if (session == null || !session.IsCurrent) return false;
                if (await EmailService.DeleteEmailAsync(session)) { DeleteSucceeded?.Invoke(); return true; }
                LastError = AppStrings.Current.CouldNotDelete;
            }
            catch (Exception ex) { ReportFailure("delete message", ex); LastError = AppStrings.Current.DeleteFailed + " " + ex.Message; }
            finally { IsDeleting = false; Update(); }
            return false;
        }
        private async Task MarkSelectedAsSpamAsync()
        {
            if (!MarkSpamCommand.CanExecute(null)) return;
            var session = documentSession;
            IsDeleting = true; LastError = null; Update();
            try
            {
                if (session == null || !session.IsCurrent) return;
                if (await EmailService.MarkSpamAsync(session)) DeleteSucceeded?.Invoke();
            }
            catch (Exception ex)
            {
                ReportFailure("mark spam", ex);
                LastError = AppStrings.Current.SpamFailed;
            }
            finally { IsDeleting = false; Update(); }
        }

        private void Update()
        {
            Notify(nameof(IsLoading)); Notify(nameof(IsReaderBusy)); Notify(nameof(ReaderStatus)); Notify(nameof(IsDeleting)); Notify(nameof(CanRetry));
            Notify(nameof(ShowLoadCommands)); Notify(nameof(LoadStatus)); Notify(nameof(CanRestoreHtml)); Notify(nameof(CanReply));
            Notify(nameof(LastError)); Notify(nameof(PageInfo)); Notify(nameof(ShowPageControls)); UpdateCommands();
        }
        private void UpdateCommands()
        {
            NextPageCommand.RaiseCanExecuteChanged(); PreviousPageCommand.RaiseCanExecuteChanged();
            SaveOriginalCommand.RaiseCanExecuteChanged(); SaveAttachmentCommand.RaiseCanExecuteChanged();
            OpenAttachmentCommand.RaiseCanExecuteChanged(); RetryCommand.RaiseCanExecuteChanged();
            CancelLoadCommand.RaiseCanExecuteChanged(); DeleteEmailCommand.RaiseCanExecuteChanged(); MarkSpamCommand.RaiseCanExecuteChanged();
        }
        public event PropertyChangedEventHandler PropertyChanged;
        private void Notify([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
