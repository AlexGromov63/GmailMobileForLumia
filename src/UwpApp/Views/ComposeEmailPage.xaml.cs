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
            BodyEditor.Document.GetText(Windows.UI.Text.TextGetOptions.None, out string body);
            _vm.Body = body;
            await _vm.SendCommand.Execute(null);
            Frame.GoBack();
        }
    }
}