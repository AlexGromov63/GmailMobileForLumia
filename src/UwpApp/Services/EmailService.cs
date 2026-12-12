using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GmailMobile.Localization;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    public static class EmailService
    {
        public static event Action<string> EmailDeleted;
        public static string LastSendError { get; private set; }

        // Capture the account on the UI thread. Run protocol and MIME work off it.
        private static async Task<T> RunAsync<T>(Func<MailAccount, Task<T>> operation)
        {
            var account = AuthService.Current;
            if (account == null) throw new InvalidOperationException(AppStrings.Current.SignInRequired);
            try
            {
                return await Task.Run(() => operation(account));
            }
            catch (MailLoginException)
            {
                AuthService.Reject(account);
                throw;
            }
            catch (OperationCanceledException)
            {
                throw new IOException(AppStrings.Current.MailTimedOut);
            }
        }

        public static Task<Email[]> GetEmailsAsync(string labelId = "INBOX", int maxResults = 25, string category = null) =>
            RunAsync(async account =>
            {
                using (var imap = new GmailImap())
                    return await imap.FetchAsync(account, labelId, Math.Max(1, Math.Min(25, maxResults)), null, category);
            });

        public static Task<Email> GetEmailAsync(string messageId) =>
            RunAsync(async account =>
            {
                using (var imap = new GmailImap())
                {
                    var results = await imap.FetchAsync(account, messageId.Split(':')[0], 1, messageId);
                    return results.FirstOrDefault(m => m.Id == messageId) ??
                        throw new IOException(AppStrings.Current.MessageMoved);
                }
            });

        public static async Task<bool> DeleteEmailAsync(string emailId)
        {
            await RunAsync(async account =>
            {
                using (var imap = new GmailImap())
                    await imap.TrashAsync(account, emailId);
                return true;
            });
            EmailDeleted?.Invoke(emailId);
            return true;
        }

        public static async Task<bool> SendEmailAsync(string to, string subject, string body)
        {
            LastSendError = null;
            try
            {
                return await RunAsync(async account =>
                {
                    await GmailSmtp.SendAsync(account, to, subject ?? "", body ?? "");
                    return true;
                });
            }
            catch (Exception ex)
            {
                LastSendError = ex.Message;
                return false;
            }
        }
    }
}
