using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Windows.Storage;

namespace GmailMobile.Services
{
    // Overwrite the last observation for each stage. No addresses, message
    // fields, exception text or server responses go into the diagnostic values.
    internal static class DeliveryStatus
    {
        private static string Key(string key, string field) =>
            "mail_delivery_" + MailNotificationService.GetGroup(key) + "_" + field;

        private static void Write(string key, string field, object value)
        {
            try { ApplicationData.Current.LocalSettings.Values[Key(key, field)] = value; }
            catch (Exception) { }
        }

        private static string Read(string key, string field)
        {
            try
            {
                object raw;
                if (ApplicationData.Current.LocalSettings.Values.TryGetValue(Key(key, field), out raw))
                    return raw as string;
            }
            catch (Exception) { }
            return null;
        }

        private static string Stamp() => DateTime.UtcNow.ToString("u", CultureInfo.InvariantCulture);

        // Only charge the first slot. An account attempted with just a few
        // seconds left must still have its turn with a full budget next time.
        internal static List<MailAccount> Schedule(List<MailAccount> accounts)
        {
            if (accounts.Count < 2) return accounts;
            return accounts.OrderBy(a => BackgroundSyncService.ReadTimestamp(Key(a.Key, "lead"))
                ?? DateTime.MinValue).ToList();
        }

        internal static void Start(string key, string source, bool lead)
        {
            if (lead) Write(key, "lead", DateTime.UtcNow.Ticks);
            Write(key, "sync", Stamp() + " " + source + " · Started");
        }

        internal static void Finish(MailSyncResult result, string source)
        {
            if (!result.IsRejected)
                Write(result.AccountKey, "sync", Stamp() + " " + source + " · " + result.Stage);
        }

        internal static void Toast(string key, string outcome) =>
            Write(key, "toast", Stamp() + " " + outcome);

        internal static string Describe(string key)
        {
            var read = SyncStateStore.Read(key, out var state);
            var last = state.LastSuccessfulSyncUtc;
            return (Read(key, "sync") ?? "—") + "\n" + read +
                " · OK " + (last == default(DateTime) ? "—" : last.ToString("u", CultureInfo.InvariantCulture)) +
                (state.NotificationRetryUid > 0 ? " · Retry" : "") +
                "\nToast · " + (Read(key, "toast") ?? "—");
        }

        internal static void Clear(string key)
        {
            foreach (string field in new[] { "lead", "sync", "toast" })
                try { ApplicationData.Current.LocalSettings.Values.Remove(Key(key, field)); }
                catch (Exception) { }
        }
    }
}
