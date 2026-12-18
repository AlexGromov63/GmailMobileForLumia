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
