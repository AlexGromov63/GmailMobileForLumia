using System;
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
        public Email SelectedEmail { get; private set; }
        public string PageBody { get; private set; }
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
            NextPageCommand = new RelayCommand(async () => await ChangePageAsync(1), () => !closed && !busy && page + 1 < availablePages);
            PreviousPageCommand = new RelayCommand(async () => await ChangePageAsync(-1), () => !closed && !busy && page > 0);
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
            PageBody = preview.Body;
            Notify(nameof(PageBody));
            return StartAsync();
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
            IsLoading = true;
            canRetry = false;
            LastError = null;
            LoadStatus = AppStrings.Current.ReaderLoading;
            page = 0; availablePages = 1;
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
                    availablePages = Math.Max(1, (p.Characters + MessageDocument.PageChars - 1) / MessageDocument.PageChars);
                    if (page == 0 && !string.IsNullOrEmpty(p.FirstPage) && PageBody != p.FirstPage)
                    {
                        PageBody = p.FirstPage; Notify(nameof(PageBody));
                        BeginMarkRead();
                    }
                    LoadStatus = AppStrings.Current.ReaderLoading + " " + (p.Downloaded / 1024) + " / " + (p.Total / 1024) + " " + AppStrings.Current.ReaderKiB;
                    Notify(nameof(LoadStatus)); Notify(nameof(PageInfo)); UpdateCommands();
                });
                document = await MessageDocument.CreateAsync(token, progress);
                await EmailService.LoadDocumentAsync(SelectedEmail.Id, document, token);
                if (closed) return;
                availablePages = document.Pages;
                foreach (var attachment in document.Attachments) Attachments.Add(attachment);
                Notify(nameof(HasAttachments));
                LastError = document.Notice;
                await fileGate.WaitAsync(token);
                try { PageBody = await document.ReadPageAsync(page); }
                finally { fileGate.Release(); }
                Notify(nameof(PageBody));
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
            if (closed || busy || document == null || target < 0 || target >= availablePages) return;
            busy = true; UpdateCommands();
            await fileGate.WaitAsync();
            try
            {
                PageBody = await document.ReadPageAsync(target);
                page = target;
                Notify(nameof(PageBody)); Notify(nameof(PageInfo));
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
            Notify(nameof(IsLoading)); Notify(nameof(IsDeleting)); Notify(nameof(CanRetry));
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
