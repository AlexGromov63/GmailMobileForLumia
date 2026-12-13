using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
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
            Debug.WriteLine("GmailMobile startup: App constructor entered");
#if DEBUG
            this.UnhandledException += OnUnhandledExceptionForDiagnostics;
#endif
            Debug.WriteLine("GmailMobile startup: registering code-page provider");
            // Enable windows-1251/koi8-r/iso-8859-x decoding on UWP.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            Debug.WriteLine("GmailMobile startup: loading application XAML");
            this.InitializeComponent();
            Debug.WriteLine("GmailMobile startup: application XAML loaded");
            this.Suspending += OnSuspending;
            this.Resuming += OnResuming;
        }

        private Task startupCleanup;

        protected override async void OnLaunched(LaunchActivatedEventArgs e)
        {
            Debug.WriteLine("GmailMobile startup: OnLaunched entered");
            Frame rootFrame = EnsureRootFrame();
            Debug.WriteLine("GmailMobile startup: root frame ready");

            Window.Current.Activate();
            // Finish cleanup before navigation can create a reader. Repeated
            // launch activation must never delete the current reader's files.
            if (startupCleanup == null) startupCleanup = Services.MessageDocument.CleanupTemporaryFilesAsync();
            await startupCleanup;
            Debug.WriteLine("GmailMobile startup: temporary file cleanup complete");

            if (rootFrame.Content == null)
            {
                Debug.WriteLine("GmailMobile startup: navigating to MainPage");
                if (!rootFrame.Navigate(typeof(Views.MainPage), e.Arguments))
                    throw new InvalidOperationException("Failed to create initial page.");
            }

            Window.Current.Activate();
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
            // Preserve the XAML/page-construction error instead of replacing
            // it with a generic navigation message and losing its call stack.
            throw new InvalidOperationException("Failed to load page " + e.SourcePageType.FullName, e.Exception);
        }

#if DEBUG
        private void OnUnhandledExceptionForDiagnostics(object sender, Windows.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            Debug.WriteLine("GmailMobile unhandled managed exception: " + e.Exception);
            // Leave Handled unchanged so the debugger can stop at the failure.
        }
#endif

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
