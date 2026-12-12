using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Collections.Generic;
using GmailMobile.Models;
using GmailMobile.Helpers;

namespace GmailMobile.Services
{
    public static class EmailService
    {
        [DllImport("GmailCore.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int EmailFetcher_Fetch(string accountId, out IntPtr jsonOut);

        [DllImport("GmailCore.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int MessageComposer_Send(string to, string subject, string body);

        [DllImport("GmailCore.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int EmailFetcher_Delete(string emailId);

        [DllImport("GmailCore.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern void CoTaskMemFree(IntPtr ptr);

        public static event Action<string> EmailDeleted;

        public static Task<string[]> FetchEmailsAsync(string accountId)
        {
            return Task.Run(() =>
            {
                IntPtr ptr;
                var res = EmailFetcher_Fetch(accountId, out ptr);
                if (res != 0) return Array.Empty<string>();
                var json = Marshal.PtrToStringAnsi(ptr);
                CoTaskMemFree(ptr);
                return SimpleJson.ParseStringArray(json);
            });
        }

        public static Task<bool> SendEmailAsync(string to, string subject, string body)
        {
            return Task.Run(() => MessageComposer_Send(to, subject, body) == 0);
        }

        public static Task<bool> DeleteEmailAsync(string emailId)
        {
            return Task.Run(() =>
            {
                var res = EmailFetcher_Delete(emailId);
                if (res == 0) EmailDeleted?.Invoke(emailId);
                return res == 0;
            });
        }

        public static async Task<Email[]> GetEmailsAsync(string accountId)
        {
            if (!AuthService.IsAuthenticated)
                throw new InvalidOperationException("User is not authenticated. Call AuthService.InitializeAsync first.");

            var emails = await FetchEmailsAsync(accountId);
            return EmailParser.ParseAll(emails);
        }
    }
}
