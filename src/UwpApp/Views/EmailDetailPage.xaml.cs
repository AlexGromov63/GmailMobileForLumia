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
        }

        private void OnDeleteSucceeded()
        {
            // Navigate back only after a successful deletion.
            if (Frame.CanGoBack) Frame.GoBack();
        }
    }
}
