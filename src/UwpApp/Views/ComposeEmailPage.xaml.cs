using System;
using System.Threading.Tasks;
using System.Threading;
using Windows.Data.Json;
using Windows.Storage;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using GmailMobile.Localization;
using GmailMobile.ViewModels;

namespace GmailMobile.Views
{
    public sealed partial class ComposeEmailPage : Page
    {
        private static readonly SemaphoreSlim DraftLock = new SemaphoreSlim(1, 1);
        private const string DraftToKey = "draft_to";
        private const string DraftSubjectKey = "draft_subject";
        private const string DraftBodyKey = "draft_body";

        private readonly ComposeEmailViewModel _vm;
        private readonly string _draftFile = Services.AuthService.DraftFileName;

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
                await RestoreDraftAsync();
            }
            catch (Exception)
            {
                DraftStatus.Text = AppStrings.Current.DraftRestoreError;
            }
            finally
            {
                _restoring = false;
                _vm.IsReady = true;
                ToTextBox.IsEnabled = SubjectTextBox.IsEnabled = BodyEditor.IsEnabled = true;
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
            }
        }

        private async void OnSendSucceeded()
        {
            _sent = true;
            SendButton.IsEnabled = false;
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

        public async Task SaveDraftAsync()
        {
            if (_restoring || _sent) return;
            await DraftLock.WaitAsync();
            try
            {
                if (_sent) return;
                var draft = new JsonObject();
                draft.SetNamedValue(DraftToKey, JsonValue.CreateStringValue(_vm.To ?? ""));
                draft.SetNamedValue(DraftSubjectKey, JsonValue.CreateStringValue(_vm.Subject ?? ""));
                draft.SetNamedValue(DraftBodyKey, JsonValue.CreateStringValue(_vm.Body ?? ""));
                var folder = ApplicationData.Current.LocalFolder;
                var file = await folder.CreateFileAsync(_draftFile + ".tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(file, draft.Stringify());
                if (!_sent)
                {
                    await file.RenameAsync(_draftFile, NameCollisionOption.ReplaceExisting);
                    if (_sent) await file.DeleteAsync();
                }
                else await file.DeleteAsync();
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
                var file = await ApplicationData.Current.LocalFolder.TryGetItemAsync(_draftFile) as StorageFile;
                if (file != null)
                {
                    var draft = JsonObject.Parse(await FileIO.ReadTextAsync(file));
                    _vm.To = draft.GetNamedString(DraftToKey);
                    _vm.Subject = draft.GetNamedString(DraftSubjectKey);
                    _vm.Body = draft.GetNamedString(DraftBodyKey);
                    // Drafts written before the composer had a length cap could exceed
                    // the TextBox limit; trim so restoring never overflows the control.
                    if (_vm.Body.Length > BodyEditor.MaxLength)
                        _vm.Body = _vm.Body.Substring(0, BodyEditor.MaxLength);
                    BodyEditor.Text = _vm.Body;
                }
            }
            finally { DraftLock.Release(); }
        }

        private async Task ClearDraftAsync()
        {
            await DraftLock.WaitAsync();
            try
            {
                var file = await ApplicationData.Current.LocalFolder.TryGetItemAsync(_draftFile);
                if (file != null) await file.DeleteAsync();
            }
            finally { DraftLock.Release(); }
        }
    }
}
