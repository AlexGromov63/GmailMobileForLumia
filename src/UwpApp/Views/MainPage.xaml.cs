using Windows.UI.Xaml.Controls;
using GmailMobile.ViewModels;
using Windows.UI.Xaml;

namespace GmailMobile.Views
{
    public sealed partial class MainPage : Page
    {
        public MainPage()
        {
            this.InitializeComponent();
            this.DataContext = new MainPageViewModel();
            EmailList.SelectionChanged += OnSelectionChanged;
        }

        private void OnSelectionChanged(object sender, Windows.UI.Xaml.Controls.SelectionChangedEventArgs e)
        {
            if (EmailList.SelectedItem is GmailMobile.Models.Email email)
            {
                Frame.Navigate(typeof(Views.EmailDetailPage), email);
            }
        }

        private void ComposeButton_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(Views.ComposeEmailPage));
        }
    }
}