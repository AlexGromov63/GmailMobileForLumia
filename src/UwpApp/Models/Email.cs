using System;

namespace GmailMobile.Models
{
    public class Email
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
        public bool IsRead { get; set; }

        /// <summary>Short display form of the timestamp for list items.</summary>
        public string DisplayDate => Timestamp == default(DateTime)
            ? string.Empty
            : Timestamp.ToLocalTime().ToString("g");
    }
}
