using System;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace GmailMobile
{
    sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            this.Suspending += OnSuspending;
            this.Resuming += OnResuming;
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Frame rootFrame = EnsureRootFrame();

            // MainPage restores credentials while the loading indicator is visible.

            if (rootFrame.Content == null)
            {
                if (!rootFrame.Navigate(typeof(Views.MainPage), e.Arguments))
                    throw new InvalidOperationException("Failed to create initial page.");
            }

            Window.Current.Activate();
            _ = Services.MessageDocument.CleanupTemporaryFilesAsync();
        }

        private Frame EnsureRootFrame()
        {
            Frame rootFrame = Window.Current.Content as Frame;
            if (rootFrame == null)
            {
                rootFrame = new Frame();
                rootFrame.NavigationFailed += OnNavigationFailed;
                rootFrame.Navigated += OnFrameNavigated;
                Window.Current.Content = rootFrame;

                // Windows 10 Mobile hardware/on-screen Back button support.
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            return rootFrame;
        }

        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            if (Window.Current.Content is Frame rootFrame && rootFrame.CanGoBack)
            {
                e.Handled = true;
                // Do not detach the success handler during a mail mutation.
                if (rootFrame.Content is Views.ComposeEmailPage compose && compose.IsSending) return;
                if (rootFrame.Content is Views.EmailDetailPage detail && detail.IsDeleting) return;
                rootFrame.GoBack();
            }
        }

        private void OnFrameNavigated(object sender, NavigationEventArgs e)
        {
            var frame = (Frame)sender;
            SystemNavigationManager.GetForCurrentView().AppViewBackButtonVisibility = frame.CanGoBack
                ? AppViewBackButtonVisibility.Visible
                : AppViewBackButtonVisibility.Collapsed;
        }

        private void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            throw new InvalidOperationException("Failed to load page " + e.SourcePageType.FullName);
        }

        private void OnResuming(object sender, object e)
        {
            // There is no periodic timer: refresh once after a long suspension.
            if (Window.Current.Content is Frame rootFrame &&
                rootFrame.Content is Views.MainPage mainPage)
                mainPage.RefreshIfStale();
        }

        private async void OnSuspending(object sender, SuspendingEventArgs e)
        {
            var deferral = e.SuspendingOperation.GetDeferral();
            try
            {
                // Persist the compose draft so it survives suspension/termination.
                if (Window.Current.Content is Frame rootFrame &&
                    rootFrame.Content is Views.ComposeEmailPage composePage)
                {
                    await composePage.SaveDraftAsync();
                }
            }
            finally
            {
                deferral.Complete();
            }
        }
    }
}
