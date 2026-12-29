using System;
using System.ComponentModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using GmailMobile.Services;
using GmailMobile.ViewModels;

namespace GmailMobile.Views
{
    public sealed partial class EmailDetailPage : Page
    {
        private readonly EmailDetailViewModel _vm;
        private EmailHtmlPresenter htmlPresenter;
        private int presentationGeneration;

        internal bool IsDeleting => _vm.IsDeleting;

        public EmailDetailPage()
        {
            this.InitializeComponent();
            _vm = new EmailDetailViewModel();
            _vm.DeleteSucceeded += OnDeleteSucceeded;
            _vm.PageChanged += OnPageChanged;
            _vm.PropertyChanged += OnViewModelPropertyChanged;
            this.DataContext = _vm;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            EmailService.EmailChanged += OnReaderChange;
            if (e.Parameter is GmailMobile.Models.EmailOpenRequest request && request.Email != null)
                await _vm.OpenAsync(request.Email, request.AccountKey);
            else if (e.Parameter is GmailMobile.Models.Email email)
                await _vm.OpenAsync(email);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            ++presentationGeneration;
            EmailService.EmailChanged -= OnReaderChange;
            base.OnNavigatedFrom(e);
            _vm.DeleteSucceeded -= OnDeleteSucceeded;
            _vm.PageChanged -= OnPageChanged;
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
            htmlPresenter?.Dispose();
            htmlPresenter = null;
            HtmlHost.Content = null;
            _ = _vm.CloseAsync();
        }

        private async void OnReaderChange(object sender, EmailChangeEventArgs args)
        {
            // A cache failure must not make a confirmed move appear to fail.
            try
            {
                if (Dispatcher.HasThreadAccess) MainPage.ActiveInstance?.RecordReaderChange(args);
                else await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal,
                    () => MainPage.ActiveInstance?.RecordReaderChange(args));
            }
            catch (Exception ex) { PlatformDiagnostics.Failure("Reader mailbox update", ex); }
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(EmailDetailViewModel.HasAttachments) && !_vm.HasAttachments)
                AttachmentTray.Visibility = Visibility.Collapsed;
            if (e.PropertyName == nameof(EmailDetailViewModel.HtmlSourcePath))
            {
                int generation = ++presentationGeneration;
                var old = htmlPresenter;
                htmlPresenter = null;
                old?.Dispose();
                HtmlHost.Content = null;
                if (!_vm.HasHtmlSource)
                {
                    // Keep the existing selectable text and scroll position.
                    // Rebuild only when HTML replaced it or inline images now
                    // need the native image resolver.
                    if (BodyHost.Content == null || HasInlineImages()) RenderText();
                    return;
                }

                // Let the first native text layout paint before activating Edge.
                // A pending request can be superseded by Back, a late MIME part
                // or a manual change to readable view.
                _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () =>
                {
                    if (generation != presentationGeneration || !_vm.HasHtmlSource) return;
                    try
                    {
                        var presenter = new EmailHtmlPresenter(_vm.HtmlSourcePath, _vm.FindHtmlImageAsync,
                            _vm.OriginalRequested);
                        htmlPresenter = presenter;
                        presenter.Failed += () =>
                        {
                            if (ReferenceEquals(htmlPresenter, presenter)) _vm.UseTextFallback();
                        };
                        presenter.Ready += () =>
                        {
                            if (ReferenceEquals(htmlPresenter, presenter) && _vm.MarkHtmlReady())
                                BodyHost.Content = null;
                        };
                        HtmlHost.Content = presenter.View;
                        presenter.Load();
                    }
                    catch (Exception ex)
                    {
                        PlatformDiagnostics.Failure("EmailDetailPage HTML presenter setup", ex);
                        if (generation == presentationGeneration) _vm.UseTextFallback();
                    }
                });
            }
            if (e.PropertyName == nameof(EmailDetailViewModel.BodyLines) && !_vm.UseHtml)
                RenderText();
        }

        private void MessageScroll_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            // Do not replace the page underneath a reader who has started scrolling.
            if (_vm.IsHtmlLoading && !_vm.OriginalRequested && MessageScroll.VerticalOffset > 32)
                _vm.UseTextFallback();
        }

        private bool HasInlineImages()
        {
            foreach (var line in _vm.BodyLines)
                foreach (var span in line.Spans)
                    if (span.IsImage) return true;
            return false;
        }

        private void RenderText()
        {
            Func<string, System.Threading.CancellationToken, System.Threading.Tasks.Task<Uri>> resolve = null;
            if (!_vm.HasHtmlSource) resolve = _vm.ResolveFallbackImageAsync;
            BodyHost.Content = EmailBodyPresenter.Build(_vm.BodyLines, resolve, BodyHost.Foreground);
        }

        private void OnPageChanged()
        {
            bool changed;
            SafeVisualTree.TryChangeView(MessageScroll, null, 0, null, true, out changed);
        }

        private void OnDeleteSucceeded()
        {
            // Navigate back only after a successful deletion.
            if (Frame.CanGoBack) Frame.GoBack();
        }

        private async void Details_Click(object sender, RoutedEventArgs e)
        {
            var email = _vm.SelectedEmail;
            if (email == null) return;
            var strings = Localization.AppStrings.Current;
            var details = new StackPanel();
            void Field(string title, string value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                details.Children.Add(new TextBlock
                {
                    Text = title, Style = (Style)Application.Current.Resources["AppSecondaryTextStyle"]
                });
                details.Children.Add(new TextBlock
                {
                    Text = value, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
                    Margin = new Thickness(0, 1, 0, 12)
                });
            }
            Field(strings.FromLabel, email.DisplaySender);
            Field(strings.To, email.To);
            Field(strings.ReaderWhen, email.FullDate);
            Field(strings.Subject, email.DisplaySubject);
            var dialog = new ContentDialog
            {
                Title = strings.ReaderDetails, CloseButtonText = strings.Back,
                Content = new ScrollViewer { Content = details, MaxHeight = 320,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
            };
            try { await dialog.ShowAsync(); }
            catch (Exception ex) { PlatformDiagnostics.Failure("Message details", ex); }
        }

        private void ReadableView_Click(object sender, RoutedEventArgs e) => _vm.UseTextFallback();

        private void OriginalView_Click(object sender, RoutedEventArgs e) => _vm.RestoreHtmlView();

        private void Reply_Click(object sender, RoutedEventArgs e)
        {
            var reply = _vm.CreateReply();
            if (reply != null) Frame.Navigate(typeof(ComposeEmailPage), reply);
        }

        private void AttachmentToggle_Click(object sender, RoutedEventArgs e)
        {
            AttachmentTray.Visibility = AttachmentTray.Visibility == Visibility.Visible
                ? Visibility.Collapsed : Visibility.Visible;
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            // Do not detach the page while a delete request is still running.
            if (_vm.IsDeleting) return;
            if (Frame.CanGoBack) Frame.GoBack();
        }
    }
}
