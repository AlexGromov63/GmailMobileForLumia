using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Windows.UI.Core;
using GmailMobile.Helpers;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    /// <summary>Native error raised by GmailCore.dll, including the native return code.</summary>
    public class GmailCoreException : Exception
    {
        public int Code { get; }
        public bool IsUnauthorized => Code == -401;

        public GmailCoreException(int code, string message) : base(message) => Code = code;
    }

    public static class EmailService
    {
        // All native string parameters are marshaled as explicit UTF-8 byte arrays
        // (null-terminated), which works on every UWP version including 15063.
        [DllImport("GmailCore.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int EmailFetcher_Fetch(byte[] accountId, byte[] labelId, int maxResults, out IntPtr jsonOut);

        [DllImport("GmailCore.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int EmailFetcher_GetMessage(byte[] accountId, byte[] messageId, out IntPtr jsonOut);

        [DllImport("GmailCore.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int EmailFetcher_Delete(byte[] emailId);

        [DllImport("GmailCore.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int MessageComposer_Send(byte[] to, byte[] subject, byte[] body, out IntPtr errorOut);

        // NOTE: no P/Invoke for CoTaskMemFree - Marshal.FreeCoTaskMem is used instead.

        private static CoreDispatcher _dispatcher;
        private static event Action<string> _emailDeleted;

        /// <summary>Raised after a successful delete; marshaled onto the UI thread.</summary>
        public static event Action<string> EmailDeleted
        {
            add
            {
                _emailDeleted += value;
                if (_dispatcher == null)
                    _dispatcher = CoreWindow.GetForCurrentThread()?.Dispatcher;
            }
            remove => _emailDeleted -= value;
        }

        /// <summary>Error details from the most recent SendEmailAsync failure.</summary>
        public static string LastSendError { get; private set; }

        // -------------------------------------------------------------------
        // Fetch
        // -------------------------------------------------------------------

        /// <summary>
        /// Fetches emails (including decoded bodies) for the given folder/label.
        /// Throws GmailCoreException on native errors; refreshes the token and
        /// retries once when Gmail returns HTTP 401.
        /// </summary>
        public static async Task<Email[]> GetEmailsAsync(string labelId = "INBOX", int maxResults = 25)
        {
            EnsureAuthenticated();
            return await WithAuthRetry(() => Task.Run(() =>
            {
                int res = EmailFetcher_Fetch(Utf8("me"), Utf8OrNull(labelId), maxResults, out IntPtr ptr);
                try
                {
                    ThrowOnError(res, "Fetching emails failed");
                    return EmailParser.ParseJsonArray(PtrToStringUtf8(ptr));
                }
                finally
                {
                    if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr);
                }
            }));
        }

        /// <summary>Fetches one full message with its decoded body.</summary>
        public static async Task<Email> GetEmailAsync(string messageId)
        {
            EnsureAuthenticated();
            return await WithAuthRetry(() => Task.Run(() =>
            {
                int res = EmailFetcher_GetMessage(Utf8("me"), Utf8(messageId), out IntPtr ptr);
                try
                {
                    ThrowOnError(res, "Fetching the message failed");
                    var json = PtrToStringUtf8(ptr);
                    var obj = SimpleJson.ParseObject(json);
                    if (obj == null) throw new GmailCoreException(res, "The message response was empty or invalid.");
                    return EmailParser.Parse(json);
                }
                finally
                {
                    if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr);
                }
            }));
        }

        // -------------------------------------------------------------------
        // Send
        // -------------------------------------------------------------------

        /// <summary>
        /// Sends an email. Returns true on success; on failure returns false and
        /// LastSendError contains a descriptive error (native/API error details).
        /// </summary>
        public static async Task<bool> SendEmailAsync(string to, string subject, string body)
        {
            LastSendError = null;
            try
            {
                EnsureAuthenticated();
                return await WithAuthRetry(() => Task.Run(() =>
                {
                    int res = MessageComposer_Send(Utf8(to ?? ""), Utf8(subject ?? ""), Utf8(body ?? ""), out IntPtr errPtr);
                    try
                    {
                        if (res == 0) return true;
                        var details = PtrToStringUtf8(errPtr);
                        throw new GmailCoreException(res,
                            string.IsNullOrEmpty(details) ? DescribeError(res, "Sending the email failed") : details);
                    }
                    finally
                    {
                        if (errPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(errPtr);
                    }
                }));
            }
            catch (Exception ex)
            {
                LastSendError = ex.Message;
                return false;
            }
        }

        // -------------------------------------------------------------------
        // Delete
        // -------------------------------------------------------------------

        public static async Task<bool> DeleteEmailAsync(string emailId)
        {
            EnsureAuthenticated();
            var deleted = await WithAuthRetry(() => Task.Run(() =>
            {
                int res = EmailFetcher_Delete(Utf8(emailId));
                ThrowOnError(res, "Deleting the email failed");
                return true;
            }));

            if (deleted) RaiseEmailDeleted(emailId);
            return deleted;
        }

        // -------------------------------------------------------------------
        // Helpers
        // -------------------------------------------------------------------

        private static void EnsureAuthenticated()
        {
            if (!AuthService.IsAuthenticated)
                throw new InvalidOperationException("You are not signed in. Please sign in first.");
        }

        /// <summary>Retries the operation once after refreshing an expired (401) token.</summary>
        private static async Task<T> WithAuthRetry<T>(Func<Task<T>> operation)
        {
            try
            {
                return await operation();
            }
            catch (GmailCoreException ex) when (ex.IsUnauthorized)
            {
                if (!await AuthService.RefreshAccessTokenAsync())
                    throw new GmailCoreException(ex.Code,
                        "Your session has expired. Please sign in again. " + (AuthService.LastError ?? ""));
                return await operation();
            }
        }

        private static void ThrowOnError(int code, string action)
        {
            if (code == 0) return;
            throw new GmailCoreException(code, DescribeError(code, action));
        }

        private static string DescribeError(int code, string action)
        {
            switch (code)
            {
                case -401: return action + ": not authorized (HTTP 401). Please sign in again.";
                case -2: return action + ": no access token is set.";
                case -1: return action + ": invalid argument.";
                default:
                    if (code <= -100 && code > -1000)
                        return action + ": Gmail API returned HTTP " + (-code) + ".";
                    return action + " (native error " + code + "). Check your network connection.";
            }
        }

        private static void RaiseEmailDeleted(string emailId)
        {
            var handler = _emailDeleted;
            if (handler == null) return;

            if (_dispatcher != null && !_dispatcher.HasThreadAccess)
            {
                _ = _dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => handler(emailId));
            }
            else
            {
                handler(emailId);
            }
        }

        private static byte[] Utf8(string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s ?? string.Empty);
            var result = new byte[bytes.Length + 1];
            Array.Copy(bytes, result, bytes.Length);
            return result;
        }

        private static byte[] Utf8OrNull(string s) => string.IsNullOrEmpty(s) ? null : Utf8(s);

        /// <summary>Reads a null-terminated UTF-8 native string (not ANSI).</summary>
        private static string PtrToStringUtf8(IntPtr ptr)
        {
            if (ptr == IntPtr.Zero) return null;
            var bytes = new List<byte>(256);
            int offset = 0;
            byte b;
            while ((b = Marshal.ReadByte(ptr, offset++)) != 0)
                bytes.Add(b);
            return Encoding.UTF8.GetString(bytes.ToArray());
        }
    }
}
