using System;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using GmailMobile.Localization;
using GmailMobile.Services;
using GmailMobile.ViewModels;

namespace GmailMobile.Views
{
    public sealed partial class ComposeEmailPage : Page
    {
        private static readonly SemaphoreSlim DraftLock = new SemaphoreSlim(1, 1);

        private readonly ComposeEmailViewModel _vm;
        private readonly DispatcherTimer _autosave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        private int _editVersion, _savedVersion;
        private bool _onPage;
        private bool _discarding, _discarded;
        private string _draftFile = Services.AuthService.DraftFileName;

        public ComposeEmailPage()
        {
            this.InitializeComponent();
            _vm = new ComposeEmailViewModel();
            _autosave.Tick += Autosave_Tick;
            _vm.SendSucceeded += OnSendSucceeded;
            _vm.PropertyChanged += OnViewModelPropertyChanged;
            this.DataContext = _vm;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _onPage = true;
            try
            {
                ToTextBox.IsEnabled = SubjectTextBox.IsEnabled = BodyEditor.IsEnabled = false;
                AttachButton.IsEnabled = false;
                _restoreFailed = false;
                if (e.Parameter is GmailMobile.Models.ReplyRequest reply)
                {
                    if (AuthService.Current?.Key != reply.AccountKey)
                        throw new InvalidOperationException("The reply account changed.");
                    ComposeTitle.Text = AppStrings.Current.Reply;
                    _draftFile = reply.DraftFileName;
                    _vm.To = reply.To;
                    _vm.Subject = reply.Subject;
                }
                await RestoreDraftAsync();
            }
            catch (Exception)
            {
                _restoreFailed = true;
                DraftStatus.Text = AppStrings.Current.DraftRestoreError;
            }
            finally
            {
                _restoring = false;
                _vm.IsReady = true;
                UpdateDiscardButton();
                ToTextBox.IsEnabled = SubjectTextBox.IsEnabled = BodyEditor.IsEnabled = true;
                AttachButton.IsEnabled = true;
                if (_onPage && !string.IsNullOrWhiteSpace(_vm.To))
                    BodyEditor.Focus(FocusState.Programmatic);
            }
        }

        private void ComposeViewport_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (BodyEditor != null) BodyEditor.Height = Math.Max(160, Math.Min(720, e.NewSize.Height - 296));
        }

        private async void Autosave_Tick(object sender, object e)
        {
            _autosave.Stop();
            if (_onPage && !_vm.IsSending) await SaveDraftAsync();
        }

        private void ShowDraftInfo(string text)
        {
            DraftInfo.Text = text;
            DraftInfo.Visibility = Visibility.Visible;
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            _onPage = false;
            _autosave.Stop();
            _vm.SendSucceeded -= OnSendSucceeded;
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
            // Back keeps the draft, matching Gmail. SaveDraftAsync no-ops after
            // a successful send or while the initial restore is still running.
            _ = SaveDraftAsync();
        }

        private void OnViewModelPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ComposeEmailViewModel.IsReady) ||
                e.PropertyName == nameof(ComposeEmailViewModel.IsSending)) UpdateDiscardButton();
            if (!_restoring && !_restoreFailed && !_sent && !_discarding && !_discarded && _onPage &&
                (e.PropertyName == nameof(ComposeEmailViewModel.To) ||
                 e.PropertyName == nameof(ComposeEmailViewModel.Subject) ||
                 e.PropertyName == nameof(ComposeEmailViewModel.Body)))
            {
                _editVersion++;
                ShowDraftInfo(AppStrings.Current.DraftEditing);
                _autosave.Stop();
                _autosave.Start();
            }
            // Disable all inputs while a send is in flight.
            // (StackPanel has no IsEnabled in UWP; set it on the controls.)
            if (e.PropertyName == nameof(ComposeEmailViewModel.IsSending))
            {
                bool enabled = !_vm.IsSending && !_sent;
                ToTextBox.IsEnabled = enabled;
                SubjectTextBox.IsEnabled = enabled;
                BodyEditor.IsEnabled = enabled;
                AttachButton.IsEnabled = enabled;
                if (_vm.IsSending) _autosave.Stop();
                else if (enabled && _onPage && _editVersion != _savedVersion) _autosave.Start();
            }
        }

        private async void AttachButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_vm.IsReady || _vm.IsSending) return;
            AttachButton.IsEnabled = false;
            _vm.IsReady = false;
            try
            {
                var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
                picker.FileTypeFilter.Add("*");
                var files = await picker.PickMultipleFilesAsync();
                if (!_onPage || !_vm.IsCurrentAccount || files == null) return;
                _vm.IsReady = true;
                await _vm.AddAttachmentsAsync(files);
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("Attachment picker", ex);
                if (!_restoreFailed) DraftStatus.Text = AppStrings.Current.AttachmentReadFailed;
            }
            finally
            {
                _vm.IsReady = _onPage && !_sent;
                AttachButton.IsEnabled = _vm.IsReady;
            }
        }

        private void UpdateDiscardButton()
        {
            DiscardButton.IsEnabled = _onPage && !_restoring && !_restoreFailed && !_sent &&
                !_discarding && !_discarded && _vm.IsReady && !_vm.IsSending && _vm.IsCurrentAccount;
        }

        private async void Discard_Click(object sender, RoutedEventArgs e)
        {
            if (!DiscardButton.IsEnabled || !_vm.IsCurrentAccount || Frame?.CanGoBack != true) return;
            var strings = AppStrings.Current;
            DiscardButton.IsEnabled = false;
            try
            {
                var confirm = new ContentDialog
                {
                    Title = strings.DiscardDraft,
                    Content = new TextBlock { Text = strings.DiscardPrompt, TextWrapping = TextWrapping.Wrap },
                    PrimaryButtonText = strings.DiscardDraft, CloseButtonText = strings.Cancel,
                    DefaultButton = ContentDialogButton.Close
                };
                if (await confirm.ShowAsync() != ContentDialogResult.Primary ||
                    !_onPage || !_vm.IsCurrentAccount || !_vm.IsReady || _vm.IsSending || _sent) return;

                // Serialize with an autosave already writing. Any save waiting
                // behind this deletion checks the flags again under DraftLock.
                _discarding = true;
                _autosave.Stop();
                _vm.IsReady = false;
                ToTextBox.IsEnabled = SubjectTextBox.IsEnabled = BodyEditor.IsEnabled = AttachButton.IsEnabled = false;
                await ClearDraftAsync();
                _discarded = true;
                if (Frame?.Content == this && Frame.CanGoBack) Frame.GoBack();
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("Discard local draft", ex);
                if (!_discarded) DraftStatus.Text = strings.DiscardFailed;
            }
            finally
            {
                if (_discarding && !_discarded && _onPage)
                {
                    _vm.IsReady = true;
                    ToTextBox.IsEnabled = SubjectTextBox.IsEnabled = BodyEditor.IsEnabled = AttachButton.IsEnabled = true;
                    if (_savedVersion != _editVersion) _autosave.Start();
                }
                _discarding = false;
                UpdateDiscardButton();
            }
        }

        private async void OnSendSucceeded()
        {
            _sent = true;
            _autosave.Stop();
            _vm.IsReady = false;
            SendButton.IsEnabled = false;
            AttachButton.IsEnabled = false;
            try { await ClearDraftAsync(); }
            catch (Exception) { DraftStatus.Text = AppStrings.Current.DraftRemoveError; }
            // Navigate back only when SendEmailAsync actually returned true.
            if (Frame?.Content == this && Frame.CanGoBack) Frame.GoBack();
        }

        // -------------------------------------------------------------------
        // Draft persistence (used by App.OnSuspending and on page load)
        // -------------------------------------------------------------------

        internal bool IsSending => _vm.IsSending || _discarding;
        private bool _restoring = true;
        private bool _sent;
        private bool _restoreFailed;

        public async Task SaveDraftAsync()
        {
            // Fail closed for this entire page instance, including suspension.
            // An unreadable original must never be replaced by blank/partial UI.
            if (_restoring || _sent || _restoreFailed || _discarding || _discarded) return;
            await DraftLock.WaitAsync();
            try
            {
                if (_restoring || _sent || _restoreFailed || _discarding || _discarded) return;
                if (_savedVersion == _editVersion || !_vm.IsCurrentAccount) return;
                int saving = _editVersion;
                await ComposeDraftStore.SaveAsync(_draftFile, new ComposeDraftContent
                {
                    To = _vm.To ?? "",
                    Subject = _vm.Subject ?? "",
                    Body = _vm.Body ?? ""
                }, BodyEditor.MaxLength);
                _savedVersion = saving;
                if (!_sent && !_discarding && !_discarded && _onPage && saving == _editVersion)
                {
                    if (DraftStatus.Text == AppStrings.Current.DraftSaveError) DraftStatus.Text = string.Empty;
                    ShowDraftInfo(AppStrings.Current.DraftSavedLocal);
                }
            }
            catch (Exception)
            {
                DraftStatus.Text = AppStrings.Current.DraftSaveError;
            }
            finally { DraftLock.Release(); }
        }

        private async Task RestoreDraftAsync()
        {
            await DraftLock.WaitAsync();
            try
            {
                var draft = await ComposeDraftStore.LoadAsync(_draftFile, BodyEditor.MaxLength);
                if (draft != null)
                {
                    // The store has already parsed and validated every field.
                    // If a control assignment fails, OnNavigatedTo still marks
                    // the original read-only for the rest of this page instance.
                    _vm.To = draft.To;
                    _vm.Subject = draft.Subject;
                    _vm.Body = draft.Body;
                    BodyEditor.Text = draft.Body;
                    if (draft.To.Length + draft.Subject.Length + draft.Body.Length > 0)
                        ShowDraftInfo(AppStrings.Current.DraftRestoredLocal);
                }
            }
            finally { DraftLock.Release(); }
        }

        private async Task ClearDraftAsync()
        {
            if (_restoreFailed) throw new InvalidDataException("The original draft was not restored.");
            await DraftLock.WaitAsync();
            try
            {
                if (_restoreFailed) throw new InvalidDataException("The original draft was not restored.");
                await ComposeDraftStore.ClearAsync(_draftFile);
            }
            finally { DraftLock.Release(); }
        }
    }
}
