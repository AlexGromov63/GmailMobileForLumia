using System.Threading.Tasks;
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
            _vm = new MainPageViewModel();
            this.DataContext = _vm;
            EmailList.SelectionChanged += OnSelectionChanged;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _vm.Activate(); // subscribes to EmailDeleted + starts the refresh timer
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            _vm.Deactivate(); // unsubscribes events and stops the timer (no leaks)
        }

        /// <summary>Called by App after a protocol-activated OAuth callback.</summary>
        public async Task RefreshAfterSignInAsync()
        {
            await _vm.LoadEmailsAsync();
        }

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
            Frame.Navigate(typeof(Views.ComposeEmailPage));
        }

        private void SignInOutButton_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.SignInOutCommand.CanExecute(null))
                _vm.SignInOutCommand.Execute(null);
        }
    }
}
