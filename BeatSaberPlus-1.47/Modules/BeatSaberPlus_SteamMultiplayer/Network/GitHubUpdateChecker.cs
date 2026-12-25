using CP_SDK.Network;
using Newtonsoft.Json.Linq;
using System;
using System.Threading;

namespace ChatPlexMod_SteamMultiplayer.Network
{
    /// <summary>
    /// Checks GitHub Releases for newer BeatSaberPlus-1.47-SteamMP versions with caching and backoff.
    /// </summary>
    internal static class GitHubUpdateChecker
    {
        public const string LatestReleaseApiUrl = "https://api.github.com/repos/Expie-UwU/BeatSaberPlus-1.47-SteamMP/releases/latest";
        public const string DefaultReleasePageUrl = "https://github.com/Expie-UwU/BeatSaberPlus-1.47-SteamMP/releases/latest";

        private static readonly TimeSpan s_SuccessCacheDuration = TimeSpan.FromSeconds(1800); // 30 min
        private static readonly TimeSpan s_FailureBackoffDuration = TimeSpan.FromSeconds(300); // 5 min
        private static readonly object s_Lock = new object();

        private static WebClientUnity s_Client;
        private static CancellationTokenSource s_Cts;
        private static bool s_InFlight;
        private static bool s_HasSucceeded;
        private static DateTimeOffset s_LastSuccessUtc = DateTimeOffset.MinValue;
        private static DateTimeOffset s_LastFailureUtc = DateTimeOffset.MinValue;

        public static event Action OnUpdateStatusChanged;

        public static bool IsUpdateAvailable { get; private set; }
        public static string LatestVersionTag { get; private set; } = string.Empty;
        public static string LatestVersionClean { get; private set; } = string.Empty;
        public static string ReleaseUrl { get; private set; } = DefaultReleasePageUrl;
        public static bool HasCheckedOnce { get; private set; }

        public static void CheckForUpdatesIfNeeded(bool p_Force = false)
        {
            WebClientUnity l_Client;
            CancellationToken l_Token;

            lock (s_Lock)
            {
                if (s_InFlight)
                    return;

                DateTimeOffset l_Now = DateTimeOffset.UtcNow;
                if (!p_Force)
                {
                    if (s_HasSucceeded && (l_Now - s_LastSuccessUtc) < s_SuccessCacheDuration)
                        return;

                    if (s_LastFailureUtc != DateTimeOffset.MinValue && (l_Now - s_LastFailureUtc) < s_FailureBackoffDuration)
                        return;
                }

                s_InFlight = true;

                if (s_Client == null)
                {
                    s_Client = new WebClientUnity(string.Empty, TimeSpan.FromSeconds(8), true)
                    {
                        MaxRetry = 1
                    };
                    s_Client.SetHeader("User-Agent", $"BeatSaberPlus-SteamMP/{SteamLobbyManager.LocalModVersion}");
                    s_Client.SetHeader("Accept", "application/vnd.github+json");
                }

                if (s_Cts == null || s_Cts.IsCancellationRequested)
                {
                    try { s_Cts?.Dispose(); } catch { }
                    s_Cts = new CancellationTokenSource();
                }

                l_Client = s_Client;
                l_Token = s_Cts.Token;
            }

            try
            {
                l_Client.GetAsync(LatestReleaseApiUrl, l_Token, OnResponse, true, null);
            }
            catch (Exception l_Ex)
            {
                lock (s_Lock)
                {
                    s_InFlight = false;
                    s_LastFailureUtc = DateTimeOffset.UtcNow;
                }

                Logger.Instance?.Warning($"[GitHubUpdateChecker] Failed to start update check: {l_Ex.Message}");
            }
        }

        private static void OnResponse(WebResponse p_Resp)
        {
            bool l_Notify = false;

            try
            {
                if (p_Resp == null || !p_Resp.IsSuccessStatusCode || string.IsNullOrEmpty(p_Resp.BodyString))
                {
                    lock (s_Lock)
                        s_LastFailureUtc = DateTimeOffset.UtcNow;

                    string l_Reason = p_Resp == null
                        ? "no response"
                        : $"HTTP {(int)p_Resp.StatusCode} {p_Resp.ReasonPhrase}";
                    Logger.Instance?.Warning($"[GitHubUpdateChecker] Update check failed ({l_Reason}).");
                    return;
                }

                var l_Json = JObject.Parse(p_Resp.BodyString);
                bool l_IsDraft = l_Json.Value<bool?>("draft") ?? false;
                bool l_IsPrerelease = l_Json.Value<bool?>("prerelease") ?? false;
                if (l_IsDraft || l_IsPrerelease)
                {
                    lock (s_Lock)
                    {
                        s_HasSucceeded = true;
                        s_LastSuccessUtc = DateTimeOffset.UtcNow;
                        HasCheckedOnce = true;
                    }
                    return;
                }

                string l_Tag = (l_Json.Value<string>("tag_name") ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(l_Tag) || !TryParseSemVer(l_Tag, out var l_LatestVer))
                {
                    lock (s_Lock)
                        s_LastFailureUtc = DateTimeOffset.UtcNow;

                    Logger.Instance?.Warning($"[GitHubUpdateChecker] Invalid release tag '{l_Tag}'.");
                    return;
                }

                if (!TryParseSemVer(SteamLobbyManager.LocalModVersion, out var l_LocalVer))
                {
                    lock (s_Lock)
                        s_LastFailureUtc = DateTimeOffset.UtcNow;
                    return;
                }

                string l_HtmlUrl = (l_Json.Value<string>("html_url") ?? string.Empty).Trim();
                string l_SafeUrl = (!string.IsNullOrEmpty(l_HtmlUrl) && l_HtmlUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
                    ? l_HtmlUrl
                    : DefaultReleasePageUrl;

                bool l_NewUpdate = l_LatestVer > l_LocalVer;
                string l_Clean = $"{l_LatestVer.Major}.{l_LatestVer.Minor}.{l_LatestVer.Build}";

                bool l_Changed;
                lock (s_Lock)
                {
                    l_Changed = !HasCheckedOnce
                        || IsUpdateAvailable != l_NewUpdate
                        || !string.Equals(LatestVersionTag, l_Tag, StringComparison.Ordinal)
                        || !string.Equals(ReleaseUrl, l_SafeUrl, StringComparison.Ordinal);

                    IsUpdateAvailable = l_NewUpdate;
                    LatestVersionTag = l_Tag;
                    LatestVersionClean = l_Clean;
                    ReleaseUrl = l_SafeUrl;
                    HasCheckedOnce = true;
                    s_HasSucceeded = true;
                    s_LastSuccessUtc = DateTimeOffset.UtcNow;
                }

                if (l_NewUpdate)
                    Logger.Instance?.Info($"[GitHubUpdateChecker] Update available: {l_Tag} (current: v{SteamLobbyManager.LocalModVersion}).");

                l_Notify = l_Changed;
            }
            catch (Exception l_Ex)
            {
                lock (s_Lock)
                    s_LastFailureUtc = DateTimeOffset.UtcNow;

                Logger.Instance?.Warning($"[GitHubUpdateChecker] Failed to parse release response: {l_Ex.Message}");
            }
            finally
            {
                lock (s_Lock)
                    s_InFlight = false;
            }

            if (l_Notify)
            {
                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() => OnUpdateStatusChanged?.Invoke());
            }
        }

        public static bool TryParseSemVer(string p_Raw, out Version p_Version)
        {
            p_Version = null;
            if (string.IsNullOrWhiteSpace(p_Raw))
                return false;

            string l_Text = p_Raw.Trim();
            if (l_Text.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                l_Text = l_Text.Substring(1).Trim();

            int l_CutIdx = l_Text.IndexOfAny(new[] { '-', '+' });
            if (l_CutIdx >= 0)
                l_Text = l_Text.Substring(0, l_CutIdx).Trim();

            if (string.IsNullOrEmpty(l_Text))
                return false;

            string[] l_Parts = l_Text.Split(new[] { '.' });
            if (l_Parts.Length == 2)
                l_Text = $"{l_Parts[0]}.{l_Parts[1]}.0";
            else if (l_Parts.Length > 3)
                l_Text = $"{l_Parts[0]}.{l_Parts[1]}.{l_Parts[2]}";
            else if (l_Parts.Length < 2)
                return false;

            if (!Version.TryParse(l_Text, out var l_Parsed))
                return false;

            int l_Build = l_Parsed.Build >= 0 ? l_Parsed.Build : 0;
            p_Version = new Version(l_Parsed.Major, l_Parsed.Minor, l_Build);
            return true;
        }

        public static void Shutdown()
        {
            lock (s_Lock)
            {
                if (s_Cts != null)
                {
                    try { s_Cts.Cancel(); } catch { }
                    try { s_Cts.Dispose(); } catch { }
                    s_Cts = null;
                }

                s_InFlight = false;
            }
        }
    }
}
