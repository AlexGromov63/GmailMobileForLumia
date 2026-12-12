using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Security.Authentication.Web;
using System.Runtime.InteropServices;
using GmailMobile.Helpers;

namespace GmailMobile.Services
{
    public static class AuthService
    {
        private const string TokenKey = "gmail_oauth_token";
        private const string ClientId = "73450510011-n55jvt6o8h83l49m2md5u5k73g4t2kch.apps.googleusercontent.com";
        private const string RedirectUri = "http://localhost";
        private const string Scope = "https://mail.google.com/ https://www.googleapis.com/auth/userinfo.email";
        private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
        private const string TokenEndpoint = "https://oauth2.googleapis.com/token";

        public static bool IsAuthenticated { get; private set; }

        [DllImport("GmailCore.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern void AuthModule_SetToken([MarshalAs(UnmanagedType.LPStr)] string token);

        public static async Task InitializeAsync()
        {
            var local = ApplicationData.Current.LocalSettings;
            if (local.Values.TryGetValue(TokenKey, out var val) && val is string stored)
            {
                IsAuthenticated = true;
                AuthModule_SetToken(stored);
                return;
            }

            // PKCE: random verifier + S256 challenge
            var verifier = Base64Url(RandomBytes(32));
            var challenge = Base64Url(Sha256(Encoding.ASCII.GetBytes(verifier)));

            var authUri = new Uri(AuthEndpoint +
                "?client_id=" + Uri.EscapeDataString(ClientId) +
                "&response_type=code" +
                "&scope=" + Uri.EscapeDataString(Scope) +
                "&redirect_uri=" + Uri.EscapeDataString(RedirectUri) +
                "&code_challenge=" + challenge +
                "&code_challenge_method=S256" +
                "&access_type=offline");

            var result = await WebAuthenticationBroker.AuthenticateAsync(
                WebAuthenticationOptions.None, authUri, new Uri(RedirectUri));

            if (result.ResponseStatus != WebAuthenticationStatus.Success) return;

            var response = result.ResponseData;
            var query = response.Contains("#") ? response.Split('#')[1] : response.Split('?')[1];
            var code = GetQueryValue(query, "code");
            if (string.IsNullOrEmpty(code)) return;

            // Exchange code for tokens
            using (var http = new HttpClient())
            {
                var content = new FormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string,string>("client_id", ClientId),
                    new KeyValuePair<string,string>("code", code),
                    new KeyValuePair<string,string>("code_verifier", verifier),
                    new KeyValuePair<string,string>("grant_type", "authorization_code"),
                    new KeyValuePair<string,string>("redirect_uri", RedirectUri),
                });
                var resp = await http.PostAsync(TokenEndpoint, content);
                var body = await resp.Content.ReadAsStringAsync();
                var accessToken = SimpleJson.GetString(body, "access_token");
                if (!string.IsNullOrEmpty(accessToken))
                {
                    local.Values[TokenKey] = accessToken;
                    AuthModule_SetToken(accessToken);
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

        private static string GetQueryValue(string query, string key)
        {
            foreach (var pair in query.Split('&'))
            {
                var kv = pair.Split('=');
                if (kv.Length == 2 && kv[0] == key)
                    return Uri.UnescapeDataString(kv[1]);
            }
            return null;
        }

        private static byte[] RandomBytes(int n)
        {
            var b = new byte[n];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return b;
        }

        private static byte[] Sha256(byte[] data)
        {
            using (var sha = SHA256.Create()) return sha.ComputeHash(data);
        }

        private static string Base64Url(byte[] data)
        {
            return Convert.ToBase64String(data)
                .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }
    }
}
