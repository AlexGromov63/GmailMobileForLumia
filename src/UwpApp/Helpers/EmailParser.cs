using System;
using GmailMobile.Models;

namespace GmailMobile.Helpers
{
    /// <summary>
    /// Pure (platform-independent) parser for the raw pipe-delimited strings
    /// returned by the native EmailFetcher_Fetch function.
    /// Format: "id|subject|from|snippet" (older builds: "id|snippet").
    /// </summary>
    public static class EmailParser
    {
        public static Email Parse(string raw)
        {
            if (raw == null) throw new ArgumentNullException(nameof(raw));
            var parts = raw.Split('|');
            var email = new Email
            {
                Id = parts.Length > 0 && !string.IsNullOrEmpty(parts[0]) ? parts[0] : Guid.NewGuid().ToString()
            };
            if (parts.Length >= 4)
            {
                email.Subject = parts[1];
                email.From = parts[2];
                email.Body = parts[3];
            }
            else
            {
                email.Subject = "(no subject)";
                email.From = "unknown";
                email.Body = parts.Length > 1 ? parts[1] : "";
            }
            return email;
        }

        public static Email[] ParseAll(string[] rawEmails)
        {
            if (rawEmails == null) return Array.Empty<Email>();
            var list = new Email[rawEmails.Length];
            for (int i = 0; i < rawEmails.Length; i++)
                list[i] = Parse(rawEmails[i]);
            return list;
        }
    }
}
