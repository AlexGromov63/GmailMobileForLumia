using System;
using System.Diagnostics;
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
            Debug.WriteLine("GmailMobile startup: MainPage loading XAML");
            this.InitializeComponent();
            Debug.WriteLine("GmailMobile startup: MainPage XAML loaded");
            // Keep the selected folder/category and scroll position when the
            // user returns from a message, the composer or Settings.
            NavigationCacheMode = NavigationCacheMode.Required;
            Debug.WriteLine("GmailMobile startup: constructing mailbox view model");
            _vm = new MainPageViewModel();
            this.DataContext = _vm;

            Debug.WriteLine("GmailMobile startup: MainPage constructed");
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

        private void MailboxPivot_Loaded(object sender, RoutedEventArgs e) => SizePivotHeaders();
        private void MailboxPivot_SizeChanged(object sender, SizeChangedEventArgs e) => SizePivotHeaders();
        private void SizePivotHeaders()
        {
            if (_vm == null || MailboxPivot.ActualWidth <= 0) return;
            // Leave room for the native header panel's end insets. All five
            // headers fit, so the native carousel keeps their order stationary.
            double width = Math.Max(28, (MailboxPivot.ActualWidth - 32) / _vm.Categories.Count);
            foreach (var category in _vm.Categories) category.HeaderWidth = width;
        }

        private void EmailList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is GmailMobile.Models.Email email)
                Frame.Navigate(typeof(Views.EmailDetailPage), email);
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
