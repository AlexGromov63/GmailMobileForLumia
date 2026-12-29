using System;
using System.IO;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GmailMobile.Services
{
    // Only Settings calls this. Keep public release metadata separate from mail connections.
    internal sealed class GitHubRelease
    {
        private const string Repository = "AlexGromov63/GmailMobileForLumia";
        private const string Endpoint = "https://api.github.com/repos/" + Repository + "/releases/latest";

        public Version Version { get; private set; }
        public Uri DownloadUri { get; private set; }

        [DataContract]
        private sealed class ReleaseInfo
        {
            [DataMember(Name = "tag_name", IsRequired = true)] public string Tag { get; set; }
            [DataMember(Name = "draft", IsRequired = true)] public bool Draft { get; set; }
            [DataMember(Name = "prerelease", IsRequired = true)] public bool Prerelease { get; set; }
            [DataMember(Name = "assets", IsRequired = true)] public Asset[] Assets { get; set; }
        }

        [DataContract]
        private sealed class Asset
        {
            [DataMember(Name = "name")] public string Name { get; set; }
            [DataMember(Name = "state")] public string State { get; set; }
        }

        public static async Task<GitHubRelease> CheckAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
            {
                client.Timeout = TimeSpan.FromSeconds(10);
                client.MaxResponseContentBufferSize = 256 * 1024;
                client.DefaultRequestHeaders.UserAgent.ParseAdd("GmailMobileForLumia");
                client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                using (var response = await client.GetAsync(Endpoint, token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    return Parse(bytes);
                }
            }
        }

        internal static GitHubRelease Parse(byte[] bytes)
        {
            ReleaseInfo release;
            using (var stream = new MemoryStream(bytes, false))
                release = (ReleaseInfo)new DataContractJsonSerializer(typeof(ReleaseInfo)).ReadObject(stream);

            if (release == null || release.Draft || release.Prerelease || release.Assets == null ||
                !Regex.IsMatch(release.Tag ?? "", @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,127}\z"))
                return null;

            // Older releases have arbitrary tags. Use the four-part ARM package name
            // and build a fixed-repository link instead of following a URL from JSON.
            GitHubRelease best = null;
            foreach (var asset in release.Assets)
            {
                if (asset == null || asset.State != "uploaded") continue;
                var match = Regex.Match(asset.Name ?? "",
                    @"\AGmailMobile_([0-9]{1,5}(?:\.[0-9]{1,5}){3})_arm\.appxbundle\z",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                Version version;
                if (!match.Success || !System.Version.TryParse(match.Groups[1].Value, out version) ||
                    version.Major > ushort.MaxValue || version.Minor > ushort.MaxValue ||
                    version.Build > ushort.MaxValue || version.Revision > ushort.MaxValue ||
                    (best != null && version <= best.Version)) continue;

                best = new GitHubRelease
                {
                    Version = version,
                    DownloadUri = new Uri("https://github.com/" + Repository + "/releases/download/" +
                                          release.Tag + "/" + asset.Name)
                };
            }
            return best;
        }
    }
}
