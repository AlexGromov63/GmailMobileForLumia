using System;
using System.ComponentModel;
using GmailMobile.Localization;

namespace GmailMobile.Models
{
    public class Email : INotifyPropertyChanged
    {
        public string Id { get; set; } = string.Empty;
        public string ThreadId { get; set; } = string.Empty;
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public string Snippet { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public DateTime Timestamp { get; set; }
        public bool IsPartial { get; set; }
        public bool IsInTrash { get; set; }
        private bool isRead;
        public bool IsRead
        {
            get => isRead;
            set
            {
                if (isRead == value) return;
                isRead = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRead)));
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;

        public void RefreshLanguage()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplaySubject)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplaySender)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayDate)));
        }

        public string DisplaySubject =>
            string.IsNullOrWhiteSpace(Subject) ? AppStrings.Current.NoSubject : Subject;

        public string DisplaySender =>
            string.IsNullOrWhiteSpace(From) ? AppStrings.Current.UnknownSender : From;

        /// <summary>Compact, familiar date text for the message list and reading view.</summary>
        public string DisplayDate
        {
            get
            {
                if (Timestamp == default(DateTime)) return string.Empty;
                var local = Timestamp.ToLocalTime();
                var today = DateTime.Now.Date;
                var strings = AppStrings.Current;
                if (local.Date == today) return local.ToString("t", strings.Culture);
                if (local.Date == today.AddDays(-1)) return strings.Yesterday;
                return local.Year == today.Year
                    ? local.ToString("MMM d", strings.Culture)
                    : local.ToString("MMM d, yyyy", strings.Culture);
            }
        }
    }

    internal sealed class ReplyRequest
    {
        internal string AccountKey { get; private set; }
        internal string MessageId { get; private set; }
        internal string To { get; private set; }
        internal string Subject { get; private set; }
        internal static ReplyRequest Create(Email email, string accountKey)
        {
            if (email == null || string.IsNullOrEmpty(accountKey)) return null;
            string sender = (email.From ?? "").Trim();
            if (sender.IndexOfAny(new[] { '\r', '\n' }) >= 0) return null;
            int open = sender.LastIndexOf('<');
            if (open >= 0 && sender.EndsWith(">", StringComparison.Ordinal))
                sender = sender.Substring(open + 1, sender.Length - open - 2).Trim();
            if (!Services.MailConnection.IsAddress(sender)) return null;
            string subject = (email.Subject ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            return new ReplyRequest { AccountKey = accountKey, MessageId = email.Id,
                To = sender, Subject = subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase)
                    ? subject : "Re: " + subject };
        }
        internal string DraftFileName
        {
            get
            {
                using (var sha = System.Security.Cryptography.SHA256.Create())
                    return "reply-" + BitConverter.ToString(sha.ComputeHash(
                        System.Text.Encoding.UTF8.GetBytes(AccountKey + "\n" + MessageId))).Replace("-", "") + ".json";
            }
        }
    }

    // Toast navigation carries account identity separately from the preview's
    // mailbox/UIDVALIDITY/UID, which is unique only within one account.
    internal sealed class EmailOpenRequest
    {
        internal EmailOpenRequest(string accountKey, Email email)
        {
            AccountKey = accountKey;
            Email = email;
        }
        internal string AccountKey { get; }
        internal Email Email { get; }
    }
}
