using System;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using GmailMobile.ViewModels;

namespace GmailMobile.Views
{
    public sealed partial class ComposeEmailPage : Page
    {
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

            // Keep BodyEditor always in sync with the view model so SendCommand
            // never sends a stale/empty body (fixes the disconnected click handler).
            BodyEditor.TextChanged += BodyEditor_TextChanged;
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
                DraftStatus.Text = "Could not restore your saved draft.";
            }
            finally
            {
                _restoring = false;
                ToTextBox.IsEnabled = SubjectTextBox.IsEnabled = BodyEditor.IsEnabled = true;
            }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            _vm.SendSucceeded -= OnSendSucceeded;
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        private void BodyEditor_TextChanged(object sender, Windows.UI.Xaml.RoutedEventArgs e)
        {
            BodyEditor.Document.GetText(Windows.UI.Text.TextGetOptions.None, out string body);
            _vm.Body = body?.TrimEnd('\r', '\n') ?? string.Empty;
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
            catch (Exception) { DraftStatus.Text = "Sent, but the saved draft could not be removed."; }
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
            try
            {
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
                DraftStatus.Text = "Could not save your draft. Check free space.";
            }
        }

        private async Task RestoreDraftAsync()
        {
            var file = await ApplicationData.Current.LocalFolder.TryGetItemAsync(_draftFile) as StorageFile;
            if (file != null)
            {
                var draft = JsonObject.Parse(await FileIO.ReadTextAsync(file));
                _vm.To = draft.GetNamedString(DraftToKey);
                _vm.Subject = draft.GetNamedString(DraftSubjectKey);
                _vm.Body = draft.GetNamedString(DraftBodyKey);
                BodyEditor.Document.SetText(Windows.UI.Text.TextSetOptions.None, _vm.Body);
            }
        }

        private async Task ClearDraftAsync()
        {
            var file = await ApplicationData.Current.LocalFolder.TryGetItemAsync(_draftFile);
            if (file != null) await file.DeleteAsync();
        }
    }
}
