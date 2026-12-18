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
        private string _draftFile = Services.AuthService.DraftFileName;

        public ComposeEmailPage()
        {
            this.InitializeComponent();
            _vm = new ComposeEmailViewModel();
            _vm.SendSucceeded += OnSendSucceeded;
            _vm.PropertyChanged += OnViewModelPropertyChanged;
            this.DataContext = _vm;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            try
            {
                ToTextBox.IsEnabled = SubjectTextBox.IsEnabled = BodyEditor.IsEnabled = false;
                AttachButton.IsEnabled = false;
                _restoreFailed = false;
                if (e.Parameter is GmailMobile.Models.ReplyRequest reply)
                {
                    if (AuthService.Current?.Key != reply.AccountKey)
                        throw new InvalidOperationException("The reply account changed.");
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
                ToTextBox.IsEnabled = SubjectTextBox.IsEnabled = BodyEditor.IsEnabled = true;
                AttachButton.IsEnabled = true;
            }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            _vm.SendSucceeded -= OnSendSucceeded;
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
            // Back keeps the draft, matching Gmail. SaveDraftAsync no-ops after
            // a successful send or while the initial restore is still running.
            _ = SaveDraftAsync();
        }

        private void OnViewModelPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            // Disable all inputs while a send is in flight.
            // (StackPanel has no IsEnabled in UWP; set it on the controls.)
            if (e.PropertyName == nameof(ComposeEmailViewModel.IsSending))
            {
                bool enabled = !_vm.IsSending && !_sent;
                ToTextBox.IsEnabled = enabled;
                SubjectTextBox.IsEnabled = enabled;
                BodyEditor.IsEnabled = enabled;
                AttachButton.IsEnabled = enabled;
            }
        }

        private async void AttachButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_vm.IsReady || _vm.IsSending) return;
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            var files = await picker.PickMultipleFilesAsync();
            if (files != null) await _vm.AddAttachmentsAsync(files);
        }

        private async void OnSendSucceeded()
        {
            _sent = true;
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

        internal bool IsSending => _vm.IsSending;
        private bool _restoring = true;
        private bool _sent;
        private bool _restoreFailed;

        public async Task SaveDraftAsync()
        {
            // Fail closed for this entire page instance, including suspension.
            // An unreadable original must never be replaced by blank/partial UI.
            if (_restoring || _sent || _restoreFailed) return;
            await DraftLock.WaitAsync();
            try
            {
                if (_restoring || _sent || _restoreFailed) return;
                await ComposeDraftStore.SaveAsync(_draftFile, new ComposeDraftContent
                {
                    To = _vm.To ?? "",
                    Subject = _vm.Subject ?? "",
                    Body = _vm.Body ?? ""
                }, BodyEditor.MaxLength);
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
