using Windows.UI.Xaml.Controls;
using GmailMobile.ViewModels;
using Windows.UI.Xaml;

namespace GmailMobile.Views
{
    public sealed partial class ComposeEmailPage : Page
    {
        private readonly ComposeEmailViewModel _vm;
        public ComposeEmailPage()
        {
            this.InitializeComponent();
            _vm = new ComposeEmailViewModel();
            this.DataContext = _vm;
        }

        private async void SendButton_Click(object sender, RoutedEventArgs e)
        {
            // Get body
            BodyEditor.Document.GetText(Windows.UI.Text.TextGetOptions.None, out string body);
            _vm.Body = body;

            // Get To and Subject
            var to = ToTextBox.Text;
            _vm.To = to;
            var subject = SubjectTextBox.Text;
            _vm.Subject = subject;

            await _vm.SendAsync();
            Frame.GoBack();
        }
    }
}