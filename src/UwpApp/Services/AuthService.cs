using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Security.Authentication.Web;
using Windows.Security.Credentials;
using Windows.Storage;
using GmailMobile.Helpers;

namespace GmailMobile.Services
{
    /// <summary>
    /// Google OAuth 2.0 + PKCE (S256) for UWP / Windows 10 Mobile.
    /// Uses the custom URI scheme "gmailmobile://oauth2callback" (declared in
    /// Package.appxmanifest) instead of the unsupported http://localhost redirect.
    /// Tokens are stored securely in PasswordVault and refreshed automatically.
    /// </summary>
    public static class AuthService
    {
        private const string VaultResource = "GmailMobile";
        private const string AccessTokenUser = "access_token";
        private const string RefreshTokenUser = "refresh_token";
        private const string ExpiresAtUser = "expires_at";
        private const string VerifierKey = "gmail_pkce_verifier";

        // Credentials live in OAuthCredentials.cs (git-ignored); see OAuthCredentials.sample.cs.
        private const string ClientId = OAuthCredentials.ClientId;
        private const string ClientSecret = OAuthCredentials.ClientSecret;
        public const string RedirectUri = "gmailmobile://oauth2callback";
        private const string Scope = "https://mail.google.com/";
        private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
        private const string TokenEndpoint = "https://oauth2.googleapis.com/token";

        private static readonly SemaphoreSlim _initLock = new SemaphoreSlim(1, 1);
        private static string _accessToken;
        private static string _refreshToken;
        private static DateTimeOffset _expiresAt = DateTimeOffset.MinValue;

        public static bool IsAuthenticated { get; private set; }
        public static string LastError { get; private set; }

        [DllImport("GmailCore.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern void AuthModule_SetToken(byte[] token);

        // -------------------------------------------------------------------
        // Initialization / restore
        // -------------------------------------------------------------------

        /// <summary>
        /// Restores credentials from PasswordVault and refreshes the access token
        /// if it has expired. Does NOT launch an interactive sign-in; use
        /// SignInAsync() for that. Guarded against concurrent calls.
        /// </summary>
        public static async Task InitializeAsync()
        {
            await _initLock.WaitAsync();
            try
            {
                if (IsAuthenticated && !IsTokenExpired()) return;

                LoadFromVault();
                if (string.IsNullOrEmpty(_accessToken) && string.IsNullOrEmpty(_refreshToken))
                {
                    IsAuthenticated = false;
                    return;
                }

                if (IsTokenExpired())
                {
                    if (!await RefreshAccessTokenCoreAsync())
                    {
                        IsAuthenticated = false;
                        return;
                    }
                }
                else
                {
                    ApplyAccessToken(_accessToken);
                }
                IsAuthenticated = true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                IsAuthenticated = false;
            }
            finally
            {
                _initLock.Release();
            }
        }

        // -------------------------------------------------------------------
        // Interactive sign-in (WebAuthenticationBroker + PKCE)
        // -------------------------------------------------------------------

        public static async Task<bool> SignInAsync()
        {
            await _initLock.WaitAsync();
            try
            {
                LastError = null;
                var verifier = Base64Url(RandomBytes(32));
                ApplicationData.Current.LocalSettings.Values[VerifierKey] = verifier;
                var challenge = Base64Url(Sha256(Encoding.ASCII.GetBytes(verifier)));

                var authUri = new Uri(AuthEndpoint +
                    "?client_id=" + Uri.EscapeDataString(ClientId) +
                    "&response_type=code" +
                    "&scope=" + Uri.EscapeDataString(Scope) +
                    "&redirect_uri=" + Uri.EscapeDataString(RedirectUri) +
                    "&code_challenge=" + challenge +
                    "&code_challenge_method=S256" +
                    "&access_type=offline" +
                    "&prompt=consent");

                WebAuthenticationResult result;
                try
                {
                    result = await WebAuthenticationBroker.AuthenticateAsync(
                        WebAuthenticationOptions.None, authUri, new Uri(RedirectUri));
                }
                catch (Exception ex)
                {
                    LastError = "Authentication could not be started: " + ex.Message;
                    return false;
                }

                if (result.ResponseStatus == WebAuthenticationStatus.UserCancel)
                    return false;
                if (result.ResponseStatus != WebAuthenticationStatus.Success)
                {
                    LastError = "Authentication failed: " + result.ResponseStatus;
                    if (!string.IsNullOrEmpty(result.ResponseErrorDetail))
                        LastError += " (" + result.ResponseErrorDetail + ")";
                    return false;
                }

                return await ExchangeCodeFromCallbackAsync(result.ResponseData);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
            finally
            {
                _initLock.Release();
            }
        }

        /// <summary>
        /// Handles the protocol activation callback (gmailmobile://oauth2callback?...).
        /// Safe against ?error= responses and values containing '='.
        /// </summary>
        public static async Task<bool> CompleteOAuthAsync(Uri callbackUri)
        {
            await _initLock.WaitAsync();
            try
            {
                return await ExchangeCodeFromCallbackAsync(callbackUri?.ToString());
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
            finally
            {
                _initLock.Release();
            }
        }

        private static async Task<bool> ExchangeCodeFromCallbackAsync(string callback)
        {
            var parameters = ParseCallbackParameters(callback);
            if (parameters.TryGetValue("error", out var error))
            {
                parameters.TryGetValue("error_description", out var description);
                LastError = "Google sign-in error: " + error +
                            (string.IsNullOrEmpty(description) ? "" : " - " + description);
                return false;
            }

            if (!parameters.TryGetValue("code", out var code) || string.IsNullOrEmpty(code))
            {
                LastError = "No authorization code in the sign-in response.";
                return false;
            }

            var verifier = ApplicationData.Current.LocalSettings.Values[VerifierKey] as string;
            if (string.IsNullOrEmpty(verifier))
            {
                LastError = "PKCE verifier missing; please start sign-in again.";
                return false;
            }

            using (var http = new HttpClient())
            {
                var content = new FormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string, string>("client_id", ClientId),
                    new KeyValuePair<string, string>("client_secret", ClientSecret),
                    new KeyValuePair<string, string>("code", code),
                    new KeyValuePair<string, string>("code_verifier", verifier),
                    new KeyValuePair<string, string>("grant_type", "authorization_code"),
                    new KeyValuePair<string, string>("redirect_uri", RedirectUri),
                });
                var resp = await http.PostAsync(TokenEndpoint, content);
                var body = await resp.Content.ReadAsStringAsync();
                if (!resp.IsSuccessStatusCode)
                {
                    LastError = "Token exchange failed (HTTP " + (int)resp.StatusCode + "): " + body;
                    return false;
                }
                return StoreTokenResponse(body);
            }
        }

        // -------------------------------------------------------------------
        // Token access / refresh
        // -------------------------------------------------------------------

        /// <summary>Returns a valid access token, refreshing it first if expired.</summary>
        public static async Task<string> GetValidAccessTokenAsync()
        {
            await _initLock.WaitAsync();
            try
            {
                if (IsTokenExpired())
                {
                    if (!await RefreshAccessTokenCoreAsync()) return null;
                }
                return _accessToken;
            }
            finally
            {
                _initLock.Release();
            }
        }

        /// <summary>
        /// Refreshes the access token using the stored refresh token.
        /// Used automatically before expiry and to retry once after HTTP 401.
        /// </summary>
        public static async Task<bool> RefreshAccessTokenAsync()
        {
            await _initLock.WaitAsync();
            try
            {
                return await RefreshAccessTokenCoreAsync();
            }
            finally
            {
                _initLock.Release();
            }
        }

        // Caller must hold _initLock.
        private static async Task<bool> RefreshAccessTokenCoreAsync()
        {
            if (string.IsNullOrEmpty(_refreshToken)) LoadFromVault();
            if (string.IsNullOrEmpty(_refreshToken))
            {
                LastError = "No refresh token available; please sign in again.";
                IsAuthenticated = false;
                return false;
            }

            try
            {
                using (var http = new HttpClient())
                {
                    var content = new FormUrlEncodedContent(new[]
                    {
                        new KeyValuePair<string, string>("client_id", ClientId),
                        new KeyValuePair<string, string>("client_secret", ClientSecret),
                        new KeyValuePair<string, string>("refresh_token", _refreshToken),
                        new KeyValuePair<string, string>("grant_type", "refresh_token"),
                    });
                    var resp = await http.PostAsync(TokenEndpoint, content);
                    var body = await resp.Content.ReadAsStringAsync();
                    if (!resp.IsSuccessStatusCode)
                    {
                        LastError = "Token refresh failed (HTTP " + (int)resp.StatusCode + ").";
                        if ((int)resp.StatusCode == 400 || (int)resp.StatusCode == 401)
                            IsAuthenticated = false; // refresh token revoked/invalid
                        return false;
                    }
                    return StoreTokenResponse(body);
                }
            }
            catch (Exception ex)
            {
                LastError = "Token refresh failed: " + ex.Message;
                return false;
            }
        }

        // Caller must hold _initLock.
        private static bool StoreTokenResponse(string body)
        {
            var accessToken = SimpleJson.GetString(body, "access_token");
            if (string.IsNullOrEmpty(accessToken))
            {
                LastError = "No access_token in the token response.";
                return false;
            }

            var refreshToken = SimpleJson.GetString(body, "refresh_token");
            var expiresIn = SimpleJson.GetInt(body, "expires_in", 3600);

            _accessToken = accessToken;
            if (!string.IsNullOrEmpty(refreshToken)) _refreshToken = refreshToken;
            _expiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn);

            SaveToVault();
            ApplyAccessToken(accessToken);
            IsAuthenticated = true;
            LastError = null;
            return true;
        }

        private static bool IsTokenExpired()
        {
            // 60 second clock-skew allowance.
            return string.IsNullOrEmpty(_accessToken) ||
                   DateTimeOffset.UtcNow >= _expiresAt - TimeSpan.FromSeconds(60);
        }

        private static void ApplyAccessToken(string token)
        {
            AuthModule_SetToken(string.IsNullOrEmpty(token) ? null : Utf8Bytes(token));
        }

        // -------------------------------------------------------------------
        // Sign out
        // -------------------------------------------------------------------

        public static void SignOut()
        {
            _initLock.Wait();
            try
            {
                var vault = new PasswordVault();
                try
                {
                    foreach (var cred in vault.RetrieveAll())
                    {
                        if (cred.Resource == VaultResource) vault.Remove(cred);
                    }
                }
                catch { /* vault empty */ }

                _accessToken = null;
                _refreshToken = null;
                _expiresAt = DateTimeOffset.MinValue;
                AuthModule_SetToken(null);
                IsAuthenticated = false;
                LastError = null;
                ApplicationData.Current.LocalSettings.Values.Remove(VerifierKey);
            }
            finally
            {
                _initLock.Release();
            }
        }

        // -------------------------------------------------------------------
        // PasswordVault persistence
        // -------------------------------------------------------------------

        private static void SaveToVault()
        {
            var vault = new PasswordVault();
            SaveCredential(vault, AccessTokenUser, _accessToken);
            SaveCredential(vault, RefreshTokenUser, _refreshToken);
            SaveCredential(vault, ExpiresAtUser, _expiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        }

        private static void SaveCredential(PasswordVault vault, string userName, string secret)
        {
            RemoveCredential(vault, userName);
            if (!string.IsNullOrEmpty(secret))
                vault.Add(new PasswordCredential(VaultResource, userName, secret));
        }

        private static void RemoveCredential(PasswordVault vault, string userName)
        {
            try
            {
                foreach (var cred in vault.RetrieveAll())
                {
                    if (cred.Resource == VaultResource && cred.UserName == userName)
                        vault.Remove(cred);
                }
            }
            catch { /* credential not present */ }
        }

        private static void LoadFromVault()
        {
            try
            {
                var vault = new PasswordVault();
                foreach (var cred in vault.RetrieveAll())
                {
                    if (cred.Resource != VaultResource) continue;
                    cred.RetrievePassword();
                    switch (cred.UserName)
                    {
                        case AccessTokenUser: _accessToken = cred.Password; break;
                        case RefreshTokenUser: _refreshToken = cred.Password; break;
                        case ExpiresAtUser:
                            if (long.TryParse(cred.Password, NumberStyles.Integer, CultureInfo.InvariantCulture, out long secs))
                                _expiresAt = DateTimeOffset.FromUnixTimeSeconds(secs);
                            break;
                    }
                }
            }
            catch
            {
                // No stored credentials.
            }
        }

        // -------------------------------------------------------------------
        // Safe callback parsing (no IndexOutOfRangeException, '=' in values OK)
        // -------------------------------------------------------------------

        public static Dictionary<string, string> ParseCallbackParameters(string uri)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(uri)) return dict;

            int q = uri.IndexOfAny(new[] { '?', '#' });
            if (q < 0 || q + 1 >= uri.Length) return dict;

            var query = uri.Substring(q + 1);
            int fragment = query.IndexOf('#');
            if (fragment >= 0) query = query.Substring(0, fragment);

            foreach (var pair in query.Split('&'))
            {
                if (string.IsNullOrEmpty(pair)) continue;
                var kv = pair.Split(new[] { '=' }, 2); // values may contain '='
                var key = Uri.UnescapeDataString(kv[0]);
                var value = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : string.Empty;
                dict[key] = value;
            }
            return dict;
        }

        // -------------------------------------------------------------------
        // PKCE / encoding helpers
        // -------------------------------------------------------------------

        private static byte[] Utf8Bytes(string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s);
            var result = new byte[bytes.Length + 1]; // null terminator for native
            Array.Copy(bytes, result, bytes.Length);
            return result;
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
