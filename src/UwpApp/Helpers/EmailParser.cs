using System;
using System.Collections.Generic;
using System.Globalization;
using GmailMobile.Models;

namespace GmailMobile.Helpers
{
    /// <summary>
    /// Pure (platform-independent) parser for the structured JSON email objects
    /// returned by the native EmailFetcher_Fetch / EmailFetcher_GetMessage functions:
    /// {"id","threadId","subject","from","to","date","snippet","body","isRead","internalDate"}.
    /// The legacy pipe-delimited format ("id|subject|from|snippet") is still
    /// accepted by Parse/ParseAll for backwards compatibility.
    /// </summary>
    public static class EmailParser
    {
        public static Email Parse(string raw)
        {
            if (raw == null) throw new ArgumentNullException(nameof(raw));

            var trimmed = raw.TrimStart();
            if (trimmed.StartsWith("{", StringComparison.Ordinal))
            {
                var obj = SimpleJson.ParseObject(trimmed);
                if (obj != null) return FromDictionary(obj);
            }

            // Legacy pipe-delimited format.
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

        /// <summary>Parse a JSON array of email objects returned by EmailFetcher_Fetch.</summary>
        public static Email[] ParseJsonArray(string json)
        {
            if (string.IsNullOrEmpty(json)) return Array.Empty<Email>();
            var array = SimpleJson.ParseArray(json);
            if (array == null) return Array.Empty<Email>();

            var result = new List<Email>(array.Count);
            foreach (var item in array)
            {
                if (item is Dictionary<string, object> obj)
                    result.Add(FromDictionary(obj));
            }
            return result.ToArray();
        }

        private static Email FromDictionary(Dictionary<string, object> obj)
        {
            var email = new Email
            {
                Id = GetStr(obj, "id"),
                ThreadId = GetStr(obj, "threadId"),
                Subject = GetStr(obj, "subject"),
                From = GetStr(obj, "from"),
                To = GetStr(obj, "to"),
                Snippet = GetStr(obj, "snippet"),
                Body = GetStr(obj, "body"),
                IsRead = GetBool(obj, "isRead", true)
            };

            if (string.IsNullOrEmpty(email.Id))
                email.Id = Guid.NewGuid().ToString();
            if (string.IsNullOrEmpty(email.Body))
                email.Body = email.Snippet;
            if (string.IsNullOrEmpty(email.Subject))
                email.Subject = "(no subject)";

            // Prefer Gmail's internalDate (milliseconds since Unix epoch, UTC).
            var internalDate = GetStr(obj, "internalDate");
            if (!string.IsNullOrEmpty(internalDate) &&
                long.TryParse(internalDate, NumberStyles.Integer, CultureInfo.InvariantCulture, out long ms) && ms > 0)
            {
                email.Timestamp = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms);
            }
            else
            {
                var dateHeader = GetStr(obj, "date");
                if (!string.IsNullOrEmpty(dateHeader) &&
                    DateTime.TryParse(dateHeader, CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime parsed))
                {
                    email.Timestamp = parsed;
                }
            }

            return email;
        }

        private static string GetStr(Dictionary<string, object> obj, string key)
        {
            if (obj.TryGetValue(key, out var v) && v != null)
            {
                if (v is string s) return s;
                if (v is double d) return d.ToString(CultureInfo.InvariantCulture);
                if (v is bool b) return b ? "true" : "false";
            }
            return string.Empty;
        }

        private static bool GetBool(Dictionary<string, object> obj, string key, bool defaultValue)
        {
            if (obj.TryGetValue(key, out var v))
            {
                if (v is bool b) return b;
                if (v is string s && bool.TryParse(s, out bool parsed)) return parsed;
            }
            return defaultValue;
        }
    }
}
