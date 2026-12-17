using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using GmailMobile.Localization;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    public enum EmailChangeKind { Read, Deleted }

    /// <summary>Account-scoped completion notice for a successful mail mutation.</summary>
    public sealed class EmailChangeEventArgs : EventArgs
    {
        internal EmailChangeEventArgs(MailAccount account, string emailId, EmailChangeKind kind)
        {
            Account = account;
            AccountKey = account.Key;
            EmailId = emailId;
            Kind = kind;
        }
        public string AccountKey { get; }
        public string EmailId { get; }
        public EmailChangeKind Kind { get; }
        internal MailAccount Account { get; }
    }

    internal sealed class MessageAccountChangedException : Exception { }

    internal sealed class DocumentLoadSession
    {
        internal readonly MailAccount Account;
        internal readonly string Id;
        internal readonly long CacheGeneration;

        internal DocumentLoadSession(MailAccount account, string id)
        {
            Account = account;
            Id = id;
            CacheGeneration = MessageCacheService.CaptureGeneration();
        }

        internal bool IsCurrent => ReferenceEquals(AuthService.Current, Account);

        internal void EnsureCurrent()
        {
            if (!IsCurrent) throw new MessageAccountChangedException();
        }
    }

    public static class EmailService
    {
        private static long _revision;
        internal static long Revision => Interlocked.Read(ref _revision);
        // Kept for source compatibility. New UI code uses the account-scoped event.
        public static event Action<string> EmailDeleted;
        public static event EventHandler<EmailChangeEventArgs> EmailChanged;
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

        internal static DocumentLoadSession BeginDocumentLoad(string id)
        {
            var account = AuthService.Current;
            if (account == null) throw new InvalidOperationException(AppStrings.Current.SignInRequired);
            return new DocumentLoadSession(account, id);
        }

        internal static Task LoadDocumentAsync(string id, MessageDocument document,
            CancellationToken cancellation, bool allowCache = true) =>
            LoadDocumentAsync(BeginDocumentLoad(id), document, cancellation, allowCache);

        internal static async Task LoadDocumentAsync(DocumentLoadSession session, MessageDocument document,
            CancellationToken cancellation, bool allowCache = true)
        {
            session.EnsureCurrent();
            if (allowCache &&
                await MessageCacheService.ReplayCachedAsync(session.Account.Key, session.Id,
                    document, cancellation).ConfigureAwait(false))
            {
                session.EnsureCurrent();
                return;
            }

            session.EnsureCurrent();
            try
            {
                await Task.Run(async () =>
                {
                    try
                    {
                        // Never issue the old message ID against a newly current
                        // account, and never finish/store an obsolete account load.
                        session.EnsureCurrent();
                        using (var imap = new GmailImap(cancellation))
                            await imap.DownloadAsync(session.Account, session.Id, cancellation, document.AppendAsync);
                        session.EnsureCurrent();
                        document.Finish();
                        session.EnsureCurrent();
                        // Cache copying/index commit is detached from reader
                        // completion. The document owns the ticket and drains it
                        // before its working original can be deleted on Close.
                        document.AttachCacheStore(MessageCacheService.StoreAsync(
                            session.Account.Key, session.Id, document, session.CacheGeneration));
                        session.EnsureCurrent();
                    }
                    finally { document.StopResourceWaits(); }
                }, cancellation);
            }
            catch (MailLoginException) { AuthService.Reject(session.Account); throw; }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            { throw new IOException(AppStrings.Current.MailTimedOut); }
        }

        // Corruption fallback continues the original session: no recapture of
        // AuthService.Current and no replacement of its store generation token.
        internal static Task LoadDocumentNetworkOnlyAsync(DocumentLoadSession session,
            MessageDocument document, CancellationToken cancellation) =>
            LoadDocumentAsync(session, document, cancellation, allowCache: false);

        internal static Task MarkReadAsync(string id, CancellationToken cancellation) =>
            MarkReadAsync(BeginDocumentLoad(id), cancellation);

        internal static async Task MarkReadAsync(DocumentLoadSession session, CancellationToken cancellation)
        {
            session.EnsureCurrent();
            try
            {
                await Task.Run(async () =>
                {
                    session.EnsureCurrent();
                    using (var imap = new GmailImap(cancellation))
                        await imap.MarkReadAsync(session.Account, session.Id);
                    session.EnsureCurrent();
                }, cancellation);
            }
            catch (MailLoginException) { AuthService.Reject(session.Account); throw; }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            { throw new IOException(AppStrings.Current.MailTimedOut); }
            if (session.IsCurrent)
                EmailChanged?.Invoke(null, new EmailChangeEventArgs(session.Account, session.Id, EmailChangeKind.Read));
        }

        public static Task<bool> DeleteEmailAsync(string emailId) =>
            DeleteEmailAsync(BeginDocumentLoad(emailId));

        internal static async Task<bool> DeleteEmailAsync(DocumentLoadSession session)
        {
            session.EnsureCurrent();
            try
            {
                await Task.Run(async () =>
                {
                    session.EnsureCurrent();
                    using (var imap = new GmailImap())
                        await imap.TrashAsync(session.Account, session.Id);
                });
            }
            catch (MailLoginException) { AuthService.Reject(session.Account); throw; }
            catch (OperationCanceledException) { throw new IOException(AppStrings.Current.MailTimedOut); }

            // The mutation used only the captured account. Purge that same scope
            // even if the active account changed while IMAP was in flight.
            _ = MessageCacheService.DeleteAsync(session.Account.Key, session.Id);
            if (session.IsCurrent)
            {
                Interlocked.Increment(ref _revision);
                EmailDeleted?.Invoke(session.Id);
                EmailChanged?.Invoke(null, new EmailChangeEventArgs(session.Account, session.Id, EmailChangeKind.Deleted));
            }
            return true;
        }

        public static async Task<bool> SendEmailAsync(string to, string subject, string body)
        {
            LastSendError = null;
            var account = AuthService.Current;
            try
            {
                bool sent = await RunAsync(async current =>
                {
                    await GmailSmtp.SendAsync(current, to, subject ?? "", body ?? "");
                    return true;
                });
                if (ReferenceEquals(AuthService.Current, account)) Interlocked.Increment(ref _revision);
                return sent;
            }
            catch (Exception ex)
            {
                LastSendError = ex.Message;
                return false;
            }
        }
    }
}
