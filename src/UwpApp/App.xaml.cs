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
        }

        protected override async void OnLaunched(LaunchActivatedEventArgs e)
        {
            Frame rootFrame = EnsureRootFrame();

            // Restore persisted credentials (refreshes the token if needed).
            await Services.AuthService.InitializeAsync();

            if (rootFrame.Content == null)
            {
                if (!rootFrame.Navigate(typeof(Views.MainPage), e.Arguments))
                    throw new InvalidOperationException("Failed to create initial page.");
            }

            Window.Current.Activate();
        }

        protected override async void OnActivated(IActivatedEventArgs args)
        {
            // OAuth callback via the custom protocol declared in Package.appxmanifest:
            // gmailmobile://oauth2callback?code=... (or ?error=...)
            if (args.Kind == ActivationKind.Protocol && args is ProtocolActivatedEventArgs protocolArgs)
            {
                Frame rootFrame = EnsureRootFrame();

                if (protocolArgs.Uri.Scheme.Equals("gmailmobile", StringComparison.OrdinalIgnoreCase))
                {
                    await Services.AuthService.CompleteOAuthAsync(protocolArgs.Uri);
                }

                if (rootFrame.Content == null)
                    rootFrame.Navigate(typeof(Views.MainPage));
                else if (rootFrame.Content is Views.MainPage mainPage)
                    await mainPage.RefreshAfterSignInAsync();

                Window.Current.Activate();
                return;
            }

            base.OnActivated(args);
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
                rootFrame.GoBack();
                e.Handled = true;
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

        private void OnSuspending(object sender, SuspendingEventArgs e)
        {
            var deferral = e.SuspendingOperation.GetDeferral();
            try
            {
                // Persist the compose draft so it survives suspension/termination.
                if (Window.Current.Content is Frame rootFrame &&
                    rootFrame.Content is Views.ComposeEmailPage composePage)
                {
                    composePage.SaveDraft();
                }
            }
            finally
            {
                deferral.Complete();
            }
        }
    }
}
