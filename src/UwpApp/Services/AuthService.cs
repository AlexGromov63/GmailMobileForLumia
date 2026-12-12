using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Security.Credentials;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace GmailMobile.Services
{
    internal sealed class MailAccount
    {
        internal readonly string Address;
        internal readonly string Password;
        internal MailAccount(string address, string password)
        {
            Address = address;
            Password = password;
        }
    }

    public static class AuthService
    {
        private const string Resource = "GmailMobile.IMAP";
        internal static MailAccount Current { get; private set; }
        public static bool IsAuthenticated => Current != null;
        public static string LastError { get; private set; }

        internal static string DraftFileName
        {
            get
            {
                using (var sha = SHA256.Create())
                {
                    var bytes = Encoding.UTF8.GetBytes(Current.Address.ToLowerInvariant());
                    return "draft-" + BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") + ".json";
                }
            }
        }

        public static Task InitializeAsync()
        {
            if (!IsAuthenticated)
            {
                PasswordCredential saved;
                try
                {
                    saved = new PasswordVault().RetrieveAll().FirstOrDefault(c => c.Resource == Resource);
                }
                catch (Exception ex) when (ex.HResult == unchecked((int)0x80070490))
                {
                    // The Windows credential locker may report an empty vault as ERROR_NOT_FOUND.
                    return Task.CompletedTask;
                }
                if (saved != null)
                {
                    saved.RetrievePassword();
                    Current = new MailAccount(saved.UserName, saved.Password);
                }
            }
            return Task.CompletedTask;
        }

        public static async Task<bool> SignInAsync()
        {
            LastError = null;
            var address = new TextBox
            {
                Header = "Gmail address",
                InputScope = new InputScope { Names = { new InputScopeName { NameValue = InputScopeNameValue.EmailSmtpAddress } } },
                IsSpellCheckEnabled = false, IsTextPredictionEnabled = false
            };
            var password = new PasswordBox { Header = "16-character Google app password", MaxLength = 32 };
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = "Turn on 2-Step Verification. This app requires an account that supports app passwords. Never enter your regular Google password.",
                TextWrapping = TextWrapping.Wrap
            });
            panel.Children.Add(new HyperlinkButton
            {
                Content = "Create an app password",
                NavigateUri = new Uri("https://myaccount.google.com/apppasswords")
            });
            panel.Children.Add(address);
            panel.Children.Add(password);
            var dialog = new ContentDialog
            {
                Title = "Connect Gmail", Content = new ScrollViewer { Content = panel },
                PrimaryButtonText = "Sign in", SecondaryButtonText = "Cancel"
            };
            var result = await dialog.ShowAsync();
            var secret = password.Password.Replace(" ", "").Trim();
            password.Password = "";
            if (result != ContentDialogResult.Primary) return false;
            var email = address.Text.Trim();
            if (!MailConnection.IsAddress(email) || !Regex.IsMatch(secret, @"\A[a-zA-Z0-9]{16}\z"))
            {
                LastError = "Enter your full address and the 16 characters Google generated for this app.";
                return false;
            }

            var account = new MailAccount(email, secret);
            await Task.Run(() => GmailImap.VerifyAsync(account));
            var vault = new PasswordVault();
            vault.Add(new PasswordCredential(Resource, email, secret));
            Current = account;
            return true;
        }

        internal static void Reject(MailAccount account)
        {
            if (Current != account) return;
            LastError = "Gmail rejected the app password. Create a new one and sign in again.";
            RemoveAccount();
        }

        public static Task SignOutAsync()
        {
            RemoveAccount();
            LastError = null;
            return Task.CompletedTask;
        }

        private static void RemoveAccount()
        {
            var vault = new PasswordVault();
            foreach (var entry in vault.RetrieveAll())
                if (entry.Resource == Resource || entry.Resource == "GmailMobile") vault.Remove(entry);
            Current = null;
        }
    }
}
