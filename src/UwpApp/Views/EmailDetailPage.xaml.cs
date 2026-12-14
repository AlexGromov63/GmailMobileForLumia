using System.ComponentModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using GmailMobile.ViewModels;

namespace GmailMobile.Views
{
    public sealed partial class EmailDetailPage : Page
    {
        private readonly EmailDetailViewModel _vm;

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
            if (e.Parameter is GmailMobile.Models.Email email)
                await _vm.OpenAsync(email);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            _vm.DeleteSucceeded -= OnDeleteSucceeded;
            _vm.PageChanged -= OnPageChanged;
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
            _ = _vm.CloseAsync();
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(EmailDetailViewModel.BodyLines))
                BodyHost.Content = EmailBodyPresenter.Build(_vm.BodyLines, _vm.ResolveImage);
        }

        private void OnPageChanged() => MessageScroll.ChangeView(null, 0, null, true);

        private void OnDeleteSucceeded()
        {
            // Navigate back only after a successful deletion.
            if (Frame.CanGoBack) Frame.GoBack();
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            // Do not detach the page while a delete request is still running.
            if (_vm.IsDeleting) return;
            if (Frame.CanGoBack) Frame.GoBack();
        }
    }
}
