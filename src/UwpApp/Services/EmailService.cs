using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using GmailMobile.Localization;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    public static class EmailService
    {
        private static long _revision;
        internal static long Revision => Interlocked.Read(ref _revision);
        public static event Action<string> EmailDeleted;
        public static string LastSendError { get; private set; }

        // Capture the account on the UI thread. Run protocol and MIME work off it.
        private static async Task<T> RunAsync<T>(Func<MailAccount, Task<T>> operation, CancellationToken cancellation = default(CancellationToken))
        {
            var account = AuthService.Current;
            if (account == null) throw new InvalidOperationException(AppStrings.Current.SignInRequired);
            try
            {
                return await Task.Run(() => operation(account), cancellation);
            }
            catch (MailLoginException)
            {
                AuthService.Reject(account);
                throw;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw new IOException(AppStrings.Current.MailTimedOut);
            }
        }

        public static Task<Email[]> GetEmailsAsync(string labelId = "INBOX", int maxResults = 25, string category = null,
            CancellationToken cancellation = default(CancellationToken)) =>
            RunAsync(async account =>
            {
                using (var imap = new GmailImap(cancellation))
                    return await imap.FetchAsync(account, labelId, Math.Max(1, Math.Min(25, maxResults)), category);
            }, cancellation);

        internal static Task<MailboxPage> GetMailboxPageAsync(string folder, string category,
            string cursor, CancellationToken cancellation) =>
            RunAsync(async account =>
            {
                using (var imap = new GmailImap(cancellation))
                    return await imap.FetchPageAsync(account, folder, category, cursor);
            }, cancellation);

        internal static async Task LoadDocumentAsync(string id, MessageDocument document, CancellationToken cancellation)
        {
            var account = AuthService.Current;
            if (account == null) throw new InvalidOperationException(AppStrings.Current.SignInRequired);
            try
            {
                await Task.Run(async () =>
                {
                    try
                    {
                        using (var imap = new GmailImap(cancellation))
                            await imap.DownloadAsync(account, id, cancellation, document.AppendAsync);
                        document.Finish();
                    }
                    finally { document.StopResourceWaits(); }
                }, cancellation);
            }
            catch (MailLoginException) { AuthService.Reject(account); throw; }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            { throw new IOException(AppStrings.Current.MailTimedOut); }
        }

        internal static async Task MarkReadAsync(string id, CancellationToken cancellation)
        {
            var account = AuthService.Current;
            if (account == null) throw new InvalidOperationException(AppStrings.Current.SignInRequired);
            try
            {
                await Task.Run(async () =>
                {
                    using (var imap = new GmailImap(cancellation)) await imap.MarkReadAsync(account, id);
                }, cancellation);
            }
            catch (MailLoginException) { AuthService.Reject(account); throw; }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            { throw new IOException(AppStrings.Current.MailTimedOut); }
        }

        public static async Task<bool> DeleteEmailAsync(string emailId)
        {
            await RunAsync(async account =>
            {
                using (var imap = new GmailImap())
                    await imap.TrashAsync(account, emailId);
                return true;
            });
            Interlocked.Increment(ref _revision);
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
                    Interlocked.Increment(ref _revision);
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
