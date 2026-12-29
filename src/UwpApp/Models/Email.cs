using System;
using System.ComponentModel;
using GmailMobile.Localization;
using GmailMobile.Services;

namespace GmailMobile.Models
{
    public class Email : INotifyPropertyChanged
    {
        public string Id { get; set; } = string.Empty;
        public string ThreadId { get; set; } = string.Empty;
        // Search and virtualized rows read the same formatted headers often.
        // Keep localization fallbacks dynamic and invalidate on raw changes.
        private string from = string.Empty, subject = string.Empty;
        private string formattedFrom, formattedSubject;
        public string From
        {
            get => from;
            set { from = value; formattedFrom = null; }
        }
        public string To { get; set; } = string.Empty;
        public string Subject
        {
            get => subject;
            set { subject = value; formattedSubject = null; }
        }
        private string snippet = string.Empty;
        public string Snippet
        {
            get => snippet;
            set
            {
                if (snippet == value) return;
                snippet = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Snippet)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PreviewLine)));
            }
        }
        public string PreviewLine => AppStrings.IsPreviewPlaceholder(Snippet) ? string.Empty : Snippet;

        // Keep the full mailbox and unmodified headers for details and replies.
        // Sent mail and drafts are identified by their recipient in the list.
        private bool Outgoing => !string.IsNullOrWhiteSpace(To) && Id != null &&
            (Id.StartsWith("SENT:", StringComparison.Ordinal) || Id.StartsWith("DRAFTS:", StringComparison.Ordinal));
        public string Correspondent
        {
            get
            {
                string address = Outgoing ? MailPreviewText.Sender(To) : DisplaySender;
                int open = address.LastIndexOf('<');
                if (open >= 0 && address.EndsWith(">", StringComparison.Ordinal) &&
                    address.IndexOf('<') == open && address.IndexOf('@', open) > open)
                {
                    string label = address.Substring(0, open).Trim().Trim('"').Trim();
                    if (label.Length > 0 && label.IndexOf('@') < 0) return label;
                    if (label.Length == 0) return address.Substring(open + 1, address.Length - open - 2);
                }
                return address;
            }
        }
        public string ListName => Outgoing ? AppStrings.Current.To + " · " + Correspondent : Correspondent;
        public string FullDate => Timestamp == default(DateTime) ? "" :
            Timestamp.ToLocalTime().ToString("f", AppStrings.Current.Culture);

        internal bool SamePreview(Email other) => other != null && Id == other.Id &&
            ThreadId == other.ThreadId && From == other.From && To == other.To &&
            Subject == other.Subject && Snippet == other.Snippet && Body == other.Body &&
            Timestamp == other.Timestamp && IsPartial == other.IsPartial && IsInTrash == other.IsInTrash &&
            IsRead == other.IsRead;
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
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ListName)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FullDate)));
        }

        public string DisplaySubject
        {
            get
            {
                var text = formattedSubject ?? (formattedSubject = MailPreviewText.Header(Subject));
                return text.Length == 0 ? AppStrings.Current.NoSubject : text;
            }
        }

        public string DisplaySender
        {
            get
            {
                var text = formattedFrom ?? (formattedFrom = MailPreviewText.Sender(From));
                return text.Length == 0 ? AppStrings.Current.UnknownSender : text;
            }
        }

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
