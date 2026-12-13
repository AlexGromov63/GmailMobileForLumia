using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Security.Credentials;
using GmailMobile.Localization;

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
            var dialog = new Views.SignInDialog();
            var result = await dialog.ShowAsync();
            var secret = dialog.Secret;
            var email = dialog.Address;
            dialog.ClearSecret();
            if (result != Windows.UI.Xaml.Controls.ContentDialogResult.Primary) return false;

            if (!MailConnection.IsAddress(email) || !Regex.IsMatch(secret, @"\A[a-zA-Z0-9]{16}\z"))
            {
                LastError = AppStrings.Current.InvalidSignInDetails;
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
            LastError = AppStrings.Current.SignInRejected;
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
            // Forget the active credential even if the locker cannot be accessed.
            Current = null;
            var vault = new PasswordVault();
            try
            {
                foreach (var entry in vault.RetrieveAll())
                    if (entry.Resource == Resource || entry.Resource == "GmailMobile") vault.Remove(entry);
            }
            catch (Exception ex) when (ex.HResult == unchecked((int)0x80070490))
            {
                // RetrieveAll also throws ERROR_NOT_FOUND for an empty locker.
            }
        }
    }
}
