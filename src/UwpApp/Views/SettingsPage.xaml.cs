using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using GmailMobile.Localization;

namespace GmailMobile.Views
{
    public sealed partial class SettingsPage : Page
    {
        public SettingsPage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            EnglishRadio.IsChecked = !AppStrings.Current.IsRussian;
            RussianRadio.IsChecked = AppStrings.Current.IsRussian;
        }

        private void EnglishRadio_Click(object sender, RoutedEventArgs e) =>
            AppStrings.Current.SetLanguage("en");

        private void RussianRadio_Click(object sender, RoutedEventArgs e) =>
            AppStrings.Current.SetLanguage("ru");

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack) Frame.GoBack();
        }
    }
}
