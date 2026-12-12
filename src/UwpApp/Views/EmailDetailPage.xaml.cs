using Windows.UI.Xaml.Controls;
using GmailMobile.ViewModels;

namespace GmailMobile.Views
{
    public sealed partial class EmailDetailPage : Page
    {
        public EmailDetailPage()
        {
            this.InitializeComponent();
            this.DataContext = new EmailDetailViewModel();
        }

        protected override void OnNavigatedTo(Windows.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is GmailMobile.Models.Email email)
                ((EmailDetailViewModel)this.DataContext).SelectedEmail = email;
        }
    }
}