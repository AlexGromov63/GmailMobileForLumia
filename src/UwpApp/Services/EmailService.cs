using System;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Collections.Generic;
using GmailMobile.Models;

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

        public static async Task<string[]> FetchEmailsAsync(string accountId)
        {
            IntPtr ptr;
            var res = EmailFetcher_Fetch(accountId, out ptr);
            if (res != 0) return Array.Empty<string>();
            var json = Marshal.PtrToStringAnsi(ptr);
            CoTaskMemFree(ptr);
            // Assume JSON array of strings
            return JsonSerializer.Deserialize<string[]>(json) ?? Array.Empty<string>();
        }

        public static async Task<bool> SendEmailAsync(string to, string subject, string body)
        {
            var res = MessageComposer_Send(to, subject, body);
            return res == 0;
        }

        public static event Action<string>? EmailDeleted;

        public static async Task<bool> DeleteEmailAsync(string emailId)
        {
            var res = EmailFetcher_Delete(emailId);
            if (res == 0) EmailDeleted?.Invoke(emailId);
            return res == 0;
        }

        public static async Task<Email[]> GetEmailsAsync(string folder)
        {
            var emails = await FetchEmailsAsync(folder);
            // For demo, create Email objects from string array
            var list = new List<Email>();
            foreach(var raw in emails)
            {
                var parts = raw.Split('|');
                list.Add(new Email{ Id=parts[0], Subject=parts[1], From=parts[2], Body=parts.Length>3?parts[3]:"" });
            }
            return list.ToArray();
        }
    }
}
