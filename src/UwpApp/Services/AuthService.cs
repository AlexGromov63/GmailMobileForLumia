using System;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Web.Authentication;
using System.Runtime.InteropServices;

namespace GmailMobile.Services
{
    public static class AuthService
    {
        private const string TokenKey = "gmail_oauth_token";
        public static bool IsAuthenticated { get; private set; }

        [DllImport("GmailCore.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern void AuthModule_SetToken([MarshalAs(UnmanagedType.LPStr)] string token);

        public static async Task InitializeAsync()
        {
            var local = ApplicationData.Current.LocalSettings;
            if (local.Values.TryGetValue(TokenKey, out var val) && val is string token)
            {
                IsAuthenticated = true;
                AuthModule_SetToken(token);
                return;
            }

            var clientId = "73450510011-4jb3e1fn8v4g89clsiaumhnh3gbin56u.apps.googleusercontent.com";
            var redirectUri = "https://oauth2redirect/"; // placeholder
            var scope = Uri.EscapeDataString("https://mail.google.com/ https://www.googleapis.com/auth/userinfo.email");
            var authUri = new Uri($"https://accounts.google.com/o/oauth2/v2/auth?client_id={clientId}&response_type=token&scope={scope}&redirect_uri={redirectUri}");

            var result = await WebAuthenticationBroker.AuthenticateAsync(WebAuthenticationOptions.None, authUri, new Uri(redirectUri));
            if (result.ResponseStatus == WebAuthenticationStatus.Success)
            {
                var fragment = result.ResponseData;
                var tokenPair = fragment.Split('&')[0].Split('=');
                if (tokenPair.Length == 2)
                {
                    token = tokenPair[1];
                    local.Values[TokenKey] = token;
                    AuthModule_SetToken(token);
                    IsAuthenticated = true;
                }
            }
        }

        public static void SignOut()
        {
            ApplicationData.Current.LocalSettings.Values.Remove(TokenKey);
            AuthModule_SetToken(null);
            IsAuthenticated = false;
        }
    }
}
