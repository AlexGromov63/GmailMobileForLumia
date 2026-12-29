using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Windows.Storage;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    [DataContract]
    public sealed class TileMessage
    {
        [DataMember] public string Id { get; internal set; }
        [DataMember] public string Subject { get; internal set; }
        [DataMember] public string Snippet { get; internal set; }
        [DataMember] public string From { get; internal set; }
        [DataMember] public DateTime Timestamp { get; internal set; }
        public string Address { get; internal set; }
    }

    // A small atomic LocalSettings value per account, independent of whether
    // Windows accepts toasts. All mutations share the account removal gate.
    internal static class TileMessageStore
    {
        private static string Key(string accountKey) => "tile_messages_v1_" + MailNotificationService.GetGroup(accountKey);
        internal static List<TileMessage> Load(string accountKey)
        {
            try
            {
                object raw;
                if (!ApplicationData.Current.LocalSettings.Values.TryGetValue(Key(accountKey), out raw) ||
                    !(raw is string json) || json.Length > 3500) return new List<TileMessage>();
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    var rows = ((List<TileMessage>)new DataContractJsonSerializer(typeof(List<TileMessage>)).ReadObject(stream))
                        .Where(m => m != null && ValidId(m.Id)).Take(5).ToList();
                    foreach (var row in rows)
                    {
                        row.Subject = MailPreviewText.Header(row.Subject);
                        row.From = MailPreviewText.Sender(row.From);
                        row.Snippet = MailPreviewText.Readable(row.Snippet);
                    }
                    return rows;
                }
            }
            catch (Exception) { return new List<TileMessage>(); }
        }
        private static bool ValidId(string id)
        {
            string folder, validity; long uid;
            return NotificationLaunchStore.TryParseStableId(id, out folder, out validity, out uid) && folder == "INBOX";
        }
        internal static void Merge(MailAccount account, IEnumerable<Email> emails)
        {
            if (account == null || emails == null) return;
            lock (AccountStore.SyncRoot)
            {
                if (!AuthService.IsAccountUsable(account)) return;
                var rows = Load(account.Key);
                foreach (var email in emails)
                {
                    if (email == null || !ValidId(email.Id)) continue;
                    var validity = email.Id.Split(':')[1];
                    var previous = rows.FirstOrDefault(m => m.Id == email.Id);
                    string snippet = string.IsNullOrWhiteSpace(email.Snippet) ? previous?.Snippet : email.Snippet;
                    rows.RemoveAll(m => m.Id.Split(':')[1] != validity || m.Id == email.Id);
                    rows.Add(new TileMessage { Id = email.Id, Subject = MailPreviewText.Plain(email.DisplaySubject, 96),
                        Snippet = MailPreviewText.Plain(MailPreviewText.Readable(snippet), 160), From = MailPreviewText.Plain(email.DisplaySender, 64),
                        Timestamp = email.Timestamp });
                }
                Save(account.Key, rows.OrderByDescending(m => long.Parse(m.Id.Split(':')[2])).Take(5).ToList());
            }
        }
        internal static void Remove(string accountKey, string id)
        {
            lock (AccountStore.SyncRoot)
            {
                var rows = Load(accountKey);
                rows.RemoveAll(m => m.Id == id);
                Save(accountKey, rows);
            }
        }
        internal static void Clear(string accountKey)
        {
            lock (AccountStore.SyncRoot)
            {
                try { ApplicationData.Current.LocalSettings.Values.Remove(Key(accountKey)); }
                catch (Exception) { }
            }
        }
        private static void Save(string accountKey, List<TileMessage> rows)
        {
            try
            {
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    string json;
                    using (var stream = new MemoryStream())
                    {
                        new DataContractJsonSerializer(typeof(List<TileMessage>)).WriteObject(stream, rows);
                        json = Encoding.UTF8.GetString(stream.ToArray());
                    }
                    if (json.Length <= 3500)
                    {
                        ApplicationData.Current.LocalSettings.Values[Key(accountKey)] = json;
                        return;
                    }
                    foreach (var row in rows)
                    {
                        row.Snippet = MailPreviewText.Plain(row.Snippet, row.Snippet.Length / 2);
                        row.Subject = MailPreviewText.Plain(row.Subject, Math.Max(16, row.Subject.Length / 2));
                        row.From = MailPreviewText.Plain(row.From, Math.Max(8, row.From.Length / 2));
                    }
                }
            }
            catch (Exception) { /* Tile storage must not fail mail synchronization. */ }
        }
    }
}
