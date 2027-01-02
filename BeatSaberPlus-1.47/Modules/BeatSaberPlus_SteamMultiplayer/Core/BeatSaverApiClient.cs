using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ChatPlexMod_SteamMultiplayer.Core
{
    internal sealed class BeatSaverMapDifficulty
    {
        [JsonProperty("difficulty")]     public string Difficulty { get; set; }
        [JsonProperty("characteristic")] public string Characteristic { get; set; }
        [JsonProperty("ne")]             public bool NoodleExtensions { get; set; }
        [JsonProperty("me")]             public bool MappingExtensions { get; set; }
        [JsonProperty("chroma")]         public bool Chroma { get; set; }
        [JsonProperty("cinema")]         public bool Cinema { get; set; }
    }

    internal sealed class BeatSaverMapVersion
    {
        [JsonProperty("hash")]        public string Hash { get; set; }
        [JsonProperty("state")]       public string State { get; set; }
        [JsonProperty("downloadURL")] public string DownloadUrl { get; set; }
        [JsonProperty("diffs")]       public List<BeatSaverMapDifficulty> Diffs { get; set; }
    }

    internal sealed class BeatSaverMapMetadata
    {
        [JsonProperty("songName")]        public string SongName { get; set; }
        [JsonProperty("levelAuthorName")] public string LevelAuthorName { get; set; }
    }

    internal sealed class BeatSaverMapDetail
    {
        [JsonProperty("id")]       public string Id { get; set; }
        [JsonProperty("name")]     public string Name { get; set; }
        [JsonProperty("metadata")] public BeatSaverMapMetadata Metadata { get; set; }
        [JsonProperty("versions")] public List<BeatSaverMapVersion> Versions { get; set; }

        internal BeatSaverMapVersion SelectMapVersion()
        {
            if (Versions == null || Versions.Count == 0)
                return null;

            return Versions.FirstOrDefault(v => string.Equals(v.State, "Published", StringComparison.OrdinalIgnoreCase))
                ?? Versions[0];
        }
    }

    /// <summary>
    /// Lightweight, standalone HTTP client for BeatSaver API v2 and GitHub release checks.
    /// Uses .NET HttpClient and System.IO.Compression with zip-slip path validation.
    /// </summary>
    internal static class BeatSaverApiClient
    {
        private const string BeatSaverApiBase = "https://api.beatsaver.com";

        private static readonly HttpClient s_HttpClient = CreateClient();
        private static string s_CustomLevelsPath;

        private static HttpClient CreateClient()
        {
            var l_Client = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
            l_Client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"SteamMP_Multiplayer/{Network.SteamLobbyManager.LocalModVersion}");
            l_Client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
            return l_Client;
        }

        internal static void InitializeMainThreadPaths()
        {
            try
            {
                string l_DataPath = UnityEngine.Application.dataPath;
                if (!string.IsNullOrEmpty(l_DataPath))
                    s_CustomLevelsPath = Path.Combine(l_DataPath, "CustomLevels");
            }
            catch
            {
            }
        }

        internal static string ResolveCustomLevelsPath()
        {
            if (!string.IsNullOrEmpty(s_CustomLevelsPath))
                return s_CustomLevelsPath;

            if (MainThreadDispatcher.IsMainThread)
            {
                InitializeMainThreadPaths();
                if (!string.IsNullOrEmpty(s_CustomLevelsPath))
                    return s_CustomLevelsPath;
            }

            string l_BaseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrEmpty(l_BaseDir))
            {
                string l_DataDir = Path.Combine(l_BaseDir, "Beat Saber_Data");
                if (Directory.Exists(l_DataDir))
                    return Path.Combine(l_DataDir, "CustomLevels");
            }

            return null;
        }

        internal static void GetStringAsync(
            string p_Url,
            string p_AcceptHeader,
            CancellationToken p_Token,
            Action<bool, int, string> p_Callback)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    using (var l_Req = new HttpRequestMessage(HttpMethod.Get, p_Url))
                    {
                        if (!string.IsNullOrEmpty(p_AcceptHeader))
                            l_Req.Headers.TryAddWithoutValidation("Accept", p_AcceptHeader);

                        using (var l_Resp = await s_HttpClient.SendAsync(l_Req, HttpCompletionOption.ResponseContentRead, p_Token).ConfigureAwait(false))
                        {
                            string l_Body = await l_Resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                            p_Callback?.Invoke(l_Resp.IsSuccessStatusCode, (int)l_Resp.StatusCode, l_Body);
                        }
                    }
                }
                catch (Exception)
                {
                    p_Callback?.Invoke(false, 0, null);
                }
            }, p_Token);
        }

        internal static void GetMapByHash(string p_Hash, Action<bool, BeatSaverMapDetail> p_Callback)
        {
            if (string.IsNullOrWhiteSpace(p_Hash))
            {
                p_Callback?.Invoke(false, null);
                return;
            }

            string l_Url = $"{BeatSaverApiBase}/maps/hash/{Uri.EscapeDataString(p_Hash.Trim().ToLowerInvariant())}";
            _ = Task.Run(async () =>
            {
                try
                {
                    using (var l_Resp = await s_HttpClient.GetAsync(l_Url).ConfigureAwait(false))
                    {
                        if (!l_Resp.IsSuccessStatusCode)
                        {
                            p_Callback?.Invoke(false, null);
                            return;
                        }

                        string l_Json = await l_Resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        var l_Map = JsonConvert.DeserializeObject<BeatSaverMapDetail>(l_Json);
                        p_Callback?.Invoke(l_Map != null, l_Map);
                    }
                }
                catch (Exception l_Ex)
                {
                    Logger.Instance?.Warning($"[BeatSaverApiClient.GetMapByHash] {l_Ex.Message}");
                    p_Callback?.Invoke(false, null);
                }
            });
        }

        internal static void DownloadSong(
            BeatSaverMapDetail p_Map,
            BeatSaverMapVersion p_Version,
            CancellationToken p_Token,
            Action<bool, string> p_Callback,
            IProgress<float> p_Progress = null)
        {
            if (p_Map == null || p_Version == null || string.IsNullOrWhiteSpace(p_Version.DownloadUrl))
            {
                p_Callback?.Invoke(false, null);
                return;
            }

            string l_CustomLevelsPath = ResolveCustomLevelsPath();
            if (string.IsNullOrWhiteSpace(l_CustomLevelsPath))
            {
                Logger.Instance?.Warning("[BeatSaverApiClient.DownloadSong] CustomLevels path is not initialized.");
                p_Callback?.Invoke(false, null);
                return;
            }

            _ = Task.Run(async () =>
            {
                string l_TargetDir = null;
                try
                {
                    if (!Directory.Exists(l_CustomLevelsPath))
                        Directory.CreateDirectory(l_CustomLevelsPath);

                    string l_SongName = p_Map.Metadata?.SongName ?? p_Map.Name ?? p_Version.Hash ?? "map";
                    string l_Mapper = p_Map.Metadata?.LevelAuthorName ?? "mapper";
                    string l_Key = string.IsNullOrWhiteSpace(p_Map.Id) ? (p_Version.Hash?.Substring(0, Math.Min(8, p_Version.Hash.Length)) ?? "map") : p_Map.Id;
                    string l_BaseFolderName = SanitizeFolderName($"{l_Key} ({l_SongName} - {l_Mapper})");
                    if (l_BaseFolderName.Length > 100)
                        l_BaseFolderName = l_BaseFolderName.Substring(0, 100).TrimEnd(' ', '.');

                    l_TargetDir = Path.Combine(l_CustomLevelsPath, l_BaseFolderName);
                    int l_Suffix = 1;
                    while (Directory.Exists(l_TargetDir))
                    {
                        l_TargetDir = Path.Combine(l_CustomLevelsPath, $"{l_BaseFolderName}_{l_Suffix++}");
                    }

                    using (var l_Resp = await s_HttpClient.GetAsync(p_Version.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, p_Token).ConfigureAwait(false))
                    {
                        if (!l_Resp.IsSuccessStatusCode)
                        {
                            p_Callback?.Invoke(false, null);
                            return;
                        }

                        long? l_ContentLength = l_Resp.Content.Headers.ContentLength;
                        using (var l_ZipMem = new MemoryStream())
                        {
                            using (var l_Stream = await l_Resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            {
                                var l_Buffer = new byte[16384];
                                long l_TotalRead = 0;
                                int l_Read;
                                while ((l_Read = await l_Stream.ReadAsync(l_Buffer, 0, l_Buffer.Length, p_Token).ConfigureAwait(false)) > 0)
                                {
                                    p_Token.ThrowIfCancellationRequested();
                                    l_ZipMem.Write(l_Buffer, 0, l_Read);
                                    l_TotalRead += l_Read;

                                    if (l_ContentLength.HasValue && l_ContentLength.Value > 0)
                                    {
                                        float l_Frac = Math.Min(0.95f, (float)((double)l_TotalRead / l_ContentLength.Value) * 0.95f);
                                        p_Progress?.Report(l_Frac);
                                    }
                                }
                            }

                            p_Token.ThrowIfCancellationRequested();
                            Directory.CreateDirectory(l_TargetDir);
                            string l_FullTargetRoot = Path.GetFullPath(l_TargetDir);
                            if (!l_FullTargetRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                                l_FullTargetRoot += Path.DirectorySeparatorChar;

                            l_ZipMem.Position = 0;
                            using (var l_Archive = new ZipArchive(l_ZipMem, ZipArchiveMode.Read, leaveOpen: false))
                            {
                                foreach (var l_Entry in l_Archive.Entries)
                                {
                                    p_Token.ThrowIfCancellationRequested();
                                    if (string.IsNullOrEmpty(l_Entry.Name))
                                        continue;

                                    string l_DestPath = Path.GetFullPath(Path.Combine(l_TargetDir, l_Entry.FullName));
                                    if (!l_DestPath.StartsWith(l_FullTargetRoot, StringComparison.OrdinalIgnoreCase))
                                        throw new InvalidOperationException($"Blocked unsafe zip entry path: {l_Entry.FullName}");

                                    string l_ParentDir = Path.GetDirectoryName(l_DestPath);
                                    if (!string.IsNullOrEmpty(l_ParentDir) && !Directory.Exists(l_ParentDir))
                                        Directory.CreateDirectory(l_ParentDir);

                                    l_Entry.ExtractToFile(l_DestPath, overwrite: true);
                                }
                            }
                        }
                    }

                    p_Progress?.Report(1f);
                    p_Callback?.Invoke(true, l_TargetDir);
                }
                catch (Exception l_Ex)
                {
                    if (!string.IsNullOrEmpty(l_TargetDir) && Directory.Exists(l_TargetDir))
                    {
                        try { Directory.Delete(l_TargetDir, true); } catch { }
                    }

                    if (!(l_Ex is OperationCanceledException))
                        Logger.Instance?.Warning($"[BeatSaverApiClient.DownloadSong] {l_Ex.Message}");

                    p_Callback?.Invoke(false, null);
                }
            }, p_Token);
        }

        private static string SanitizeFolderName(string p_Raw)
        {
            if (string.IsNullOrWhiteSpace(p_Raw))
                return "map";

            var l_Invalid = Path.GetInvalidFileNameChars();
            var l_Sb = new StringBuilder(p_Raw.Length);
            for (int l_I = 0; l_I < p_Raw.Length; ++l_I)
            {
                char l_C = p_Raw[l_I];
                if (Array.IndexOf(l_Invalid, l_C) >= 0 || l_C == '/' || l_C == '\\')
                    l_Sb.Append('_');
                else
                    l_Sb.Append(l_C);
            }

            string l_Result = l_Sb.ToString().Trim().TrimEnd('.');
            return string.IsNullOrEmpty(l_Result) ? "map" : l_Result;
        }
    }
}
