using System.Text.RegularExpressions;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using GmailMobile.Localization;
using GmailMobile.Services;

namespace GmailMobile.Views
{
    public sealed partial class SignInDialog : ContentDialog
    {
        public SignInDialog()
        {
            this.InitializeComponent();
            PrimaryButtonClick += OnPrimaryButtonClick;
        }

        public string Address => AddressTextBox.Text.Trim();

        public string Secret => AppPasswordBox.Password.Replace(" ", "").Trim();

        public void ClearSecret() => AppPasswordBox.Password = string.Empty;

        private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            if (MailConnection.IsAddress(Address) && Regex.IsMatch(Secret, @"\A[a-zA-Z0-9]{16}\z"))
            {
                ValidationText.Visibility = Visibility.Collapsed;
                return;
            }

            ValidationText.Text = AppStrings.Current.InvalidSignInDetails;
            ValidationText.Visibility = Visibility.Visible;
            args.Cancel = true;
        }
    }
}
