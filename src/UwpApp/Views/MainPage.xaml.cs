using System;
using System.Diagnostics;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Xaml.Input;
using GmailMobile.ViewModels;

namespace GmailMobile.Views
{
    public sealed partial class MainPage : Page
    {
        private readonly MainPageViewModel _vm;
        private bool _swiping;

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
            AddHandler(UIElement.PointerPressedEvent,
                new PointerEventHandler((sender, args) => _swiping = false), true);
            _vm.PropertyChanged += (sender, args) =>
            {
                if (args.PropertyName == nameof(MainPageViewModel.Emails))
                    _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () =>
                    {
                        if (_vm.Emails.Count > 0) EmailList.ScrollIntoView(_vm.Emails[0]);
                    });
            };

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

        private void CategoryList_Loaded(object sender, RoutedEventArgs e) => SizeCategoryButtons();
        private void CategoryList_SizeChanged(object sender, SizeChangedEventArgs e) => SizeCategoryButtons();
        private void SizeCategoryButtons()
        {
            var panel = CategoryList.ItemsPanelRoot as ItemsWrapGrid;
            if (panel != null && CategoryList.ActualWidth > 0 && CategoryList.Items.Count > 0)
                panel.ItemWidth = CategoryList.ActualWidth / CategoryList.Items.Count;
        }

        private void Mailbox_ManipulationStarted(object sender, ManipulationStartedRoutedEventArgs e)
        {
            _swiping = false;
        }
        private void Mailbox_ManipulationDelta(object sender, ManipulationDeltaRoutedEventArgs e)
        {
            if (Math.Abs(e.Cumulative.Translation.X) > 20) _swiping = true;
        }
        private void Mailbox_ManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
        {
            double x = e.Cumulative.Translation.X;
            double y = e.Cumulative.Translation.Y;
            if (Math.Abs(x) >= 64 && Math.Abs(x) > Math.Abs(y) * 1.5)
            {
                _swiping = true;
                _vm.SwitchCategory(x < 0 ? 1 : -1);
            }
            // Keep suppression through the release event, then allow the next tap.
            _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () => _swiping = false);
        }

        private void EmailList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (!_swiping && e.ClickedItem is GmailMobile.Models.Email email)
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
