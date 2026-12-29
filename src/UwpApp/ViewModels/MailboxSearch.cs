using System;
using System.Collections.Generic;
using System.Linq;
using GmailMobile.Models;
using GmailMobile.Helpers;

namespace GmailMobile.ViewModels
{
    // One snapshot of the active account's in-memory rows. No persisted query,
    // extra IMAP connection, paging cursor changes or mutation of category lists.
    public sealed class MailboxSearch
    {
        public Email[] Emails { get; private set; }
        public bool HasMore => false;
        public RelayCommand LoadMoreCommand => null;
        internal int Total { get; private set; }

        internal MailboxSearch(IEnumerable<Email> rows, string query, bool unread)
        {
            var words = (query ?? "").Split(new[] { ' ', '\t', '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var matches = new List<Email>();
            foreach (var mail in rows)
            {
                if (mail == null || string.IsNullOrWhiteSpace(mail.Id) || !ids.Add(mail.Id)) continue;
                Total++;
                if (unread && mail.IsRead) continue;
                if (words.Length > 0)
                {
                    string subject = mail.DisplaySubject;
                    bool match = true;
                    foreach (string word in words)
                    {
                        if (Contains(mail.From, word) || Contains(mail.To, word) ||
                            Contains(subject, word) || Contains(mail.PreviewLine, word)) continue;
                        match = false;
                        break;
                    }
                    if (!match) continue;
                }
                matches.Add(mail);
            }
            Emails = matches.OrderByDescending(row => row.Timestamp).ToArray();
        }

        private static bool Contains(string value, string term) =>
            !string.IsNullOrEmpty(value) && value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
