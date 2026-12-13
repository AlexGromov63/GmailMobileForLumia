using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using GmailMobile.ViewModels;

namespace GmailMobile.Views
{
    public sealed partial class MainPage : Page
    {
        private readonly MainPageViewModel _vm;

        public MainPage()
        {
            this.InitializeComponent();
            // Keep the selected folder/category and scroll position when the
            // user returns from a message, the composer or Settings.
            NavigationCacheMode = NavigationCacheMode.Required;
            _vm = new MainPageViewModel();
            this.DataContext = _vm;
            EmailList.SelectionChanged += OnSelectionChanged;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _vm.Activate(); // subscribes to changes and refreshes stale data
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            _vm.Deactivate(); // unsubscribes events (no leaks)
        }

        internal void RefreshIfStale() => _vm.RefreshIfStale();

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (EmailList.SelectedItem is GmailMobile.Models.Email email)
            {
                EmailList.SelectedItem = null;
                Frame.Navigate(typeof(Views.EmailDetailPage), email);
            }
        }

        private void ComposeButton_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.CanCompose) Frame.Navigate(typeof(Views.ComposeEmailPage));
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(Views.SettingsPage));
        }
    }
}
