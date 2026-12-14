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
        private CancellationTokenSource attempt;
        private Task loadTask = Task.CompletedTask;
        private MessageDocument document;
        private bool closed, busy, markingStarted, canRetry;
        private int generation, markGeneration;
        private long page, availablePages = 1;
        private EmailBodyDecoder bodyDecoder = new EmailBodyDecoder();
        private static readonly BodyLine[] NoLines = new BodyLine[0];
        public Email SelectedEmail { get; private set; }
        public string PageBody { get; private set; }
        public IReadOnlyList<BodyLine> BodyLines { get; private set; } = NoLines;
        internal string HtmlSourcePath { get; private set; }
        private string failedHtmlPath;
        private bool htmlReady;
        public bool UseHtml => htmlReady && !string.IsNullOrEmpty(HtmlSourcePath);
        public bool HasHtmlSource => !string.IsNullOrEmpty(HtmlSourcePath);
        public bool IsHtmlLoading => HasHtmlSource && !htmlReady;
        public bool IsReaderBusy => IsLoading || IsHtmlLoading;
        public string ReaderStatus => IsLoading ? LoadStatus : IsHtmlLoading ? AppStrings.Current.ReaderRendering : "";
        public bool ShowTextPager => !UseHtml;
        private void SetHtmlSource(string path)
        {
            if (path == failedHtmlPath) path = null;
            if (HtmlSourcePath == path) return;
            HtmlSourcePath = path;
            htmlReady = false;
            Notify(nameof(HtmlSourcePath)); Notify(nameof(HasHtmlSource)); Notify(nameof(UseHtml)); Notify(nameof(ShowTextPager)); Notify(nameof(IsHtmlLoading)); Notify(nameof(IsReaderBusy)); Notify(nameof(ReaderStatus));
            UpdateCommands();
        }
        internal void MarkHtmlReady()
        {
            if (closed || !HasHtmlSource) return;
            htmlReady = true;
            Notify(nameof(UseHtml)); Notify(nameof(ShowTextPager)); Notify(nameof(IsHtmlLoading)); Notify(nameof(IsReaderBusy)); Notify(nameof(ReaderStatus)); UpdateCommands();
            if (document?.Complete == true) PopulateAttachments();
        }
        internal async Task<Uri> ResolveFallbackImageAsync(string source, CancellationToken token)
        {
            if (closed || string.IsNullOrEmpty(source)) return null;
            if (Uri.TryCreate(source, UriKind.Absolute, out Uri remote) &&
                (remote.Scheme == "https" || remote.Scheme == "http") && remote.UserInfo.Length == 0) return remote;
            bool cid = source.StartsWith("cid:", StringComparison.OrdinalIgnoreCase);
            string reference = cid ? Uri.UnescapeDataString(source.Substring(4)).Trim('<', '>') : source;
            var current = document;
            if (current == null) return null;
            string path = await current.FindImageAsync(reference, cid, token);
            if (closed || current != document || path == null) return null;
            string root = ApplicationData.Current.TemporaryFolder.Path + System.IO.Path.DirectorySeparatorChar;
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
            var pieces = path.Substring(root.Length).Replace('\\', '/').Split('/');
            for (int i = 0; i < pieces.Length; i++) pieces[i] = Uri.EscapeDataString(pieces[i]);
            return new Uri("ms-appdata:///temp/" + string.Join("/", pieces));
        }
        internal void UseTextFallback()
        {
            failedHtmlPath = HtmlSourcePath;
            SetHtmlSource(null);
            if (document?.Complete == true) PopulateAttachments();
            Notify(nameof(BodyLines));
        }
        private void PopulateAttachments()
        {
            Attachments.Clear(); SelectedAttachment = null;
            foreach (var attachment in document.Attachments)
                if (!UseHtml || !attachment.IsInline) Attachments.Add(attachment);
            Notify(nameof(HasAttachments));
        }
        internal Task<string> FindHtmlImageAsync(string reference, bool cid, CancellationToken token) =>
            document != null ? document.FindImageAsync(reference, cid, token) : Task.FromResult<string>(null);
        public string AvatarInitial
        {
            get
            {
                string name = SelectedEmail?.DisplaySender ?? "";
                foreach (char c in name)
                    if (char.IsLetterOrDigit(c)) return char.ToUpperInvariant(c).ToString();
                return "?";
            }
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
        public event Action DeleteSucceeded;

        private bool CanUseFiles => !closed && !busy && !IsDeleting && document?.Complete == true;
        public EmailDetailViewModel()
        {
            AppStrings.Current.LanguageChanged += OnLanguageChanged;
            NextPageCommand = new RelayCommand(async () => await ChangePageAsync(1), () => !UseHtml && !closed && !busy && !IsLoading && page + 1 < availablePages);
            PreviousPageCommand = new RelayCommand(async () => await ChangePageAsync(-1), () => !UseHtml && !closed && !busy && !IsLoading && page > 0);
            SaveOriginalCommand = new RelayCommand(async () => await SaveAsync(null), () => CanUseFiles);
            SaveAttachmentCommand = new RelayCommand(async () => await SaveAsync(SelectedAttachment), () => CanUseFiles && SelectedAttachment != null);
            OpenAttachmentCommand = new RelayCommand(async () => await OpenAttachmentAsync(), () => CanUseFiles && SelectedAttachment != null);
            RetryCommand = new RelayCommand(async () => await StartAsync(), () => !closed && !IsLoading && !busy && !IsDeleting && SelectedEmail != null);
            CancelLoadCommand = new RelayCommand(() => attempt?.Cancel(), () => !closed && IsLoading);
            DeleteEmailCommand = new RelayCommand(async () => await DeleteSelectedEmailAsync(),
                () => !closed && !busy && !IsLoading && !IsDeleting && SelectedEmail != null && !SelectedEmail.IsInTrash && !string.IsNullOrEmpty(SelectedEmail.Id));
        }
        public Task OpenAsync(Email preview)
        {
            SelectedEmail = preview;
            Notify(nameof(SelectedEmail));
            Notify(nameof(AvatarInitial));
            bodyDecoder.Reset();
            SetPage(preview.Body, flush: true);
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
        private Task StartAsync()
        {
            if (closed || IsLoading || busy) return Task.CompletedTask;
            loadTask = LoadAsync();
            return loadTask;
        }
        private async Task LoadAsync()
        {
            int current = ++generation;
            failedHtmlPath = null;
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
                var progress = new Progress<ReaderProgress>(p =>
                {
                    if (closed || current != generation || !IsLoading) return;
                    SetHtmlSource(p.HtmlSourcePath);
                    availablePages = Math.Max(1, (p.Characters + MessageDocument.PageChars - 1) / MessageDocument.PageChars);
                    if (page == 0 && !string.IsNullOrEmpty(p.FirstPage) && PageBody != p.FirstPage)
                    {
                        // Each preview is the complete first page from offset
                        // zero, not a continuation of the previous snapshot.
                        bodyDecoder.Reset();
                        SetPage(p.FirstPage, flush: false);
                        BeginMarkRead();
                    }
                    LoadStatus = AppStrings.Current.ReaderLoading + " " + (p.Downloaded / 1024) + " / " + (p.Total / 1024) + " " + AppStrings.Current.ReaderKiB;
                    Notify(nameof(LoadStatus)); Notify(nameof(ReaderStatus)); Notify(nameof(PageInfo)); UpdateCommands();
                });
                document = await MessageDocument.CreateAsync(token, progress);
                await EmailService.LoadDocumentAsync(SelectedEmail.Id, document, token);
                if (closed) return;
                SetHtmlSource(document.HtmlSourcePath);
                availablePages = document.Pages;
                PopulateAttachments();
                LastError = document.Notice;
                await fileGate.WaitAsync(token);
                try
                {
                    // The decoder restarts with the completed file: records are
                    // self-contained, so any page decodes on its own.
                    bodyDecoder.Reset();
                    SetPage(await document.ReadPageAsync(page), flush: page + 1 >= availablePages);
                    // The preview placeholder has been replaced by the final
                    // first page; keep the scroll position at the top.
                    PageChanged?.Invoke();
                }
                finally { fileGate.Release(); }
                BeginMarkRead();
                LoadStatus = "";
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            { if (!closed) { canRetry = true; LoadStatus = AppStrings.Current.ReaderCancelled; } }
            catch (MessageTooLargeException)
            { if (!closed) { LastError = AppStrings.Current.ReaderMessageTooLarge; LoadStatus = ""; } }
            catch (Exception ex)
            { if (!closed) { canRetry = true; LastError = ex.Message; LoadStatus = AppStrings.Current.ReaderRetryHint; } }
            finally { IsLoading = false; if (!closed) Update(); }
        }
        private void OnLanguageChanged(object sender, EventArgs e)
        {
            SelectedEmail?.RefreshLanguage();
            // Attachment rows format their size with the active culture.
            foreach (var attachment in Attachments) attachment.NotifyDisplayNameChanged();
            // The avatar and image placeholders are localized at render time.
            Notify(nameof(AvatarInitial));
            Notify(nameof(ReaderStatus));
            Notify(nameof(BodyLines));
        }
        private void BeginMarkRead()
        {
            if (closed || markingStarted || SelectedEmail.IsRead) return;
            markingStarted = true;
            _ = MarkReadAsync(++markGeneration);
        }
        private async Task MarkReadAsync(int mark)
        {
            try
            {
                await EmailService.MarkReadAsync(SelectedEmail.Id, CancellationToken.None);
                SelectedEmail.IsRead = true;
            }
            catch (Exception ex)
            {
                // Only the latest attempt may re-arm marking; a stale failure
                // must not reset the flag while a newer request is in flight.
                if (mark == markGeneration) markingStarted = false;
                if (!closed) { LastError = AppStrings.Current.ReaderMarkReadFailed + " " + ex.Message; Notify(nameof(LastError)); }
            }
        }
        private async Task ChangePageAsync(int direction)
        {
            long target = page + direction;
            if (closed || busy || IsLoading || document == null || target < 0 || target >= availablePages) return;
            busy = true; UpdateCommands();
            await fileGate.WaitAsync();
            try
            {
                // Decode into temporary state. A failed read must not advance
                // the page number or corrupt the shared holdback.
                var decoder = bodyDecoder;
                if (direction < 0)
                {
                    // Moving backwards re-reads a complete page. Its first
                    // record may have started on the previous page, so prime
                    // the holdback from that page before decoding the target.
                    decoder = new EmailBodyDecoder();
                    if (target > 0)
                        decoder.Decode(await document.ReadPageAsync(target - 1), flush: false);
                }
                string raw = await document.ReadPageAsync(target);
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
            catch (Exception ex) { LastError = ex.Message; Notify(nameof(LastError)); }
            finally { fileGate.Release(); busy = false; UpdateCommands(); }
        }
        public event Action PageChanged;

        private async Task SaveAsync(MessageAttachment attachment)
        {
            if (!CanUseFiles) return;
            busy = true; UpdateCommands();
            await fileGate.WaitAsync();
            try
            {
                string name = attachment?.Name ?? "message.eml";
                string extension = System.IO.Path.GetExtension(name);
                var picker = new FileSavePicker { SuggestedFileName = name };
                picker.FileTypeChoices.Add(AppStrings.Current.ReaderFile, new[] { string.IsNullOrEmpty(extension) ? ".bin" : extension });
                var target = await picker.PickSaveFileAsync();
                if (target != null && !closed)
                {
                    var source = await StorageFile.GetFileFromPathAsync(attachment?.Path ?? document.RawPath);
                    await source.CopyAndReplaceAsync(target);
                }
            }
            catch (Exception ex) { LastError = ex.Message; Notify(nameof(LastError)); }
            finally { fileGate.Release(); busy = false; UpdateCommands(); }
        }
        private async Task OpenAttachmentAsync()
        {
            if (!CanUseFiles || SelectedAttachment == null) return;
            var attachment = SelectedAttachment;
            busy = true; UpdateCommands();
            await fileGate.WaitAsync();
            try
            {
                // The exported copy outlives the reader while the receiving app opens it.
                var folder = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync("opened-" + Guid.NewGuid().ToString("N"));
                var source = await StorageFile.GetFileFromPathAsync(attachment.Path);
                var exported = await source.CopyAsync(folder, attachment.Name, NameCollisionOption.GenerateUniqueName);
                if (!await Launcher.LaunchFileAsync(exported, new LauncherOptions { TreatAsUntrusted = true }))
                {
                    LastError = AppStrings.Current.ReaderNoHandler; Notify(nameof(LastError));
                    try { await folder.DeleteAsync(); }
                    catch (Exception) { /* Startup cleanup will retry the temporary copy. */ }
                }
            }
            catch (Exception ex) { LastError = ex.Message; Notify(nameof(LastError)); }
            finally { fileGate.Release(); busy = false; UpdateCommands(); }
        }
        public async Task CloseAsync()
        {
            if (closed) return;
            closed = true; lifetime.Cancel();
            AppStrings.Current.LanguageChanged -= OnLanguageChanged;
            try { await loadTask; }
            finally
            {
                await fileGate.WaitAsync();
                try
                {
                    if (document != null) await document.DeleteAsync();
                }
                catch (Exception) { /* Temporary storage is reclaimed by the OS if deletion fails. */ }
                finally { document = null; fileGate.Release(); attempt?.Dispose(); lifetime.Dispose(); }
            }
        }
        public async Task<bool> DeleteSelectedEmailAsync()
        {
            if (!DeleteEmailCommand.CanExecute(null)) return false;
            IsDeleting = true; LastError = null; Update();
            try
            {
                if (await EmailService.DeleteEmailAsync(SelectedEmail.Id)) { DeleteSucceeded?.Invoke(); return true; }
                LastError = AppStrings.Current.CouldNotDelete;
            }
            catch (Exception ex) { LastError = AppStrings.Current.DeleteFailed + " " + ex.Message; }
            finally { IsDeleting = false; Update(); }
            return false;
        }
        private void Update()
        {
            Notify(nameof(IsLoading)); Notify(nameof(IsReaderBusy)); Notify(nameof(ReaderStatus)); Notify(nameof(IsDeleting)); Notify(nameof(CanRetry));
            Notify(nameof(ShowLoadCommands)); Notify(nameof(LoadStatus));
            Notify(nameof(LastError)); Notify(nameof(PageInfo)); UpdateCommands();
        }
        private void UpdateCommands()
        {
            NextPageCommand.RaiseCanExecuteChanged(); PreviousPageCommand.RaiseCanExecuteChanged();
            SaveOriginalCommand.RaiseCanExecuteChanged(); SaveAttachmentCommand.RaiseCanExecuteChanged();
            OpenAttachmentCommand.RaiseCanExecuteChanged(); RetryCommand.RaiseCanExecuteChanged();
            CancelLoadCommand.RaiseCanExecuteChanged(); DeleteEmailCommand.RaiseCanExecuteChanged();
        }
        public event PropertyChangedEventHandler PropertyChanged;
        private void Notify([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
