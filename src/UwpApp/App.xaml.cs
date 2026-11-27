using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;

namespace GmailMobile
{
    sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            this.Suspending += OnSuspending;

            // Initialize services
            Services.AuthService.Initialize();
            Services.EmailService.Initialize();
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Frame rootFrame = Window.Current.Content as Frame;

            if (rootFrame == null)
            {
                rootFrame = new Frame();
                Window.Current.Content = rootFrame;
            }

            if (!rootFrame.Navigate(typeof(Views.MainPage)))
                throw new InvalidOperationException("Failed to create initial page.");

            Window.Current.Activate();
        }

        private void OnSuspending(object sender, Windows.ApplicationModel.SuspensionManager.SuspendingEventArgs e)
        {
            // Application state can be saved here if needed
        }
    }
}