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

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            RestoreDraft();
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
                bool enabled = !_vm.IsSending;
                ToTextBox.IsEnabled = enabled;
                SubjectTextBox.IsEnabled = enabled;
                BodyEditor.IsEnabled = enabled;
            }
        }

        private void OnSendSucceeded()
        {
            ClearDraft();
            // Navigate back only when SendEmailAsync actually returned true.
            if (Frame.CanGoBack) Frame.GoBack();
        }

        // -------------------------------------------------------------------
        // Draft persistence (used by App.OnSuspending and on page load)
        // -------------------------------------------------------------------

        public void SaveDraft()
        {
            BodyEditor.Document.GetText(Windows.UI.Text.TextGetOptions.None, out string body);
            var settings = ApplicationData.Current.LocalSettings.Values;
            settings[DraftToKey] = _vm.To ?? string.Empty;
            settings[DraftSubjectKey] = _vm.Subject ?? string.Empty;
            settings[DraftBodyKey] = body ?? string.Empty;
        }

        private void RestoreDraft()
        {
            var settings = ApplicationData.Current.LocalSettings.Values;
            if (settings.TryGetValue(DraftToKey, out var to) && to is string toText)
                _vm.To = toText;
            if (settings.TryGetValue(DraftSubjectKey, out var subject) && subject is string subjectText)
                _vm.Subject = subjectText;
            if (settings.TryGetValue(DraftBodyKey, out var body) && body is string bodyText && !string.IsNullOrEmpty(bodyText))
            {
                BodyEditor.Document.SetText(Windows.UI.Text.TextSetOptions.None, bodyText);
                _vm.Body = bodyText;
            }
        }

        private static void ClearDraft()
        {
            var settings = ApplicationData.Current.LocalSettings.Values;
            settings.Remove(DraftToKey);
            settings.Remove(DraftSubjectKey);
            settings.Remove(DraftBodyKey);
        }
    }
}
