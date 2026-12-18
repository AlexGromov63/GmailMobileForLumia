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
            if (e.Parameter is GmailMobile.Models.EmailOpenRequest request && request.Email != null)
                await _vm.OpenAsync(request.Email, request.AccountKey);
            else if (e.Parameter is GmailMobile.Models.Email email)
                await _vm.OpenAsync(email);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            _vm.DeleteSucceeded -= OnDeleteSucceeded;
            _vm.PageChanged -= OnPageChanged;
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
            htmlPresenter?.Dispose();
            htmlPresenter = null;
            HtmlHost.Content = null;
            _ = _vm.CloseAsync();
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(EmailDetailViewModel.HasAttachments) && !_vm.HasAttachments)
                AttachmentTray.Visibility = Visibility.Collapsed;
            if (e.PropertyName == nameof(EmailDetailViewModel.HtmlSourcePath))
            {
                htmlPresenter?.Dispose();
                htmlPresenter = null;
                HtmlHost.Content = null;
                if (_vm.HasHtmlSource)
                {
                    try
                    {
                        var presenter = new EmailHtmlPresenter(_vm.HtmlSourcePath, _vm.FindHtmlImageAsync);
                        htmlPresenter = presenter;
                        presenter.Failed += () =>
                        {
                            if (ReferenceEquals(htmlPresenter, presenter))
                            {
                                PlatformDiagnostics.Failure("EmailDetailPage HTML presenter fallback",
                                    new InvalidOperationException("HTML presenter failed; using readable fallback."));
                                _vm.UseTextFallback();
                            }
                        };
                        presenter.Ready += () =>
                        {
                            // Keep readable text when readiness is rejected (closed/obsolete
                            // session or text fallback); clear it only after HTML is selected.
                            if (ReferenceEquals(htmlPresenter, presenter) && _vm.MarkHtmlReady())
                                BodyHost.Content = null;
                        };
                        HtmlHost.Content = presenter.View;
                        presenter.Load();
                    }
                    catch (Exception ex)
                    {
                        PlatformDiagnostics.Failure("EmailDetailPage HTML presenter setup", ex);
                        _vm.UseTextFallback();
                    }
                }
                else BodyHost.Content = EmailBodyPresenter.Build(_vm.BodyLines, _vm.HasHtmlSource ? null : (Func<string, System.Threading.CancellationToken, System.Threading.Tasks.Task<Uri>>)_vm.ResolveFallbackImageAsync);
            }
            if (e.PropertyName == nameof(EmailDetailViewModel.BodyLines) && !_vm.UseHtml)
                BodyHost.Content = EmailBodyPresenter.Build(_vm.BodyLines, _vm.HasHtmlSource ? null : (Func<string, System.Threading.CancellationToken, System.Threading.Tasks.Task<Uri>>)_vm.ResolveFallbackImageAsync);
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
