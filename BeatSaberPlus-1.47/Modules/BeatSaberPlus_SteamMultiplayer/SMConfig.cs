using IPA.Utilities;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;

namespace ChatPlexMod_SteamMultiplayer
{
    /// <summary>
    /// Standalone JSON configuration for SteamMP Multiplayer.
    /// Stored under UserData/SteamMP_Multiplayer/Config.json with one-time migration from legacy BeatSaberPlus config.
    /// </summary>
    internal sealed class SMConfig
    {
        private static readonly object s_Lock = new object();
        private static SMConfig s_Instance;

        internal static SMConfig Instance
        {
            get
            {
                if (s_Instance != null)
                    return s_Instance;

                lock (s_Lock)
                {
                    if (s_Instance == null)
                        s_Instance = LoadOrCreate();
                    return s_Instance;
                }
            }
        }

        [JsonProperty] internal bool Enabled = true;
        [JsonProperty] internal bool ShowInGameHUD = true;
        [JsonProperty] internal bool ShowAvatars = true;
        [JsonProperty] internal int MaxPlayers = 8;
        [JsonProperty] internal float HUDOpacity = 0.42f;
        [JsonProperty] internal float HUDScale = 1.0f;
        [JsonProperty] internal bool CompactHUD = false;
        [JsonProperty] internal bool ShowNameTags = true;
        [JsonProperty] internal bool ShowSabersInMenu = false;
        [JsonProperty] internal bool EnableSoundCues = true;
        [JsonProperty] internal bool AllowClientSongSelect = true;
        // Default false for BeatMods compliance: players open Steam Co-op via the Mods menu button
        // unless they explicitly opt in to replacing the vanilla ONLINE button.
        [JsonProperty] internal bool ReplaceOnlineButton = false;
        [JsonProperty] internal bool ShowPodiums = false;
        [JsonProperty] internal bool ShowLeaderCrown = true;
        [JsonProperty] internal bool ShowAvatarPopups = true;
        [JsonProperty] internal bool NonBlockingPause = true;
        [JsonProperty] internal bool UseRealSaberModels = true;
        [JsonProperty] internal bool ShowRemoteSaberTrails = false;
        [JsonProperty] internal int SpectatorPreset = 0;
        [JsonProperty] internal bool ComfortSnapSpectator = false;
        [JsonProperty] internal string Language = "en";
        [JsonProperty] internal List<string> RecentSongIds = new List<string>();

        private static string GetConfigPath()
            => Path.Combine(UnityGame.UserDataPath, "SteamMP_Multiplayer", "Config.json");

        private static string GetLegacyConfigPath()
            => Path.Combine(UnityGame.UserDataPath, "BeatSaberPlus", "SteamMultiplayer", "Config.json");

        private static SMConfig LoadOrCreate()
        {
            var l_Config = new SMConfig();
            string l_Path = GetConfigPath();

            try
            {
                string l_SourcePath = File.Exists(l_Path)
                    ? l_Path
                    : (File.Exists(GetLegacyConfigPath()) ? GetLegacyConfigPath() : null);

                if (!string.IsNullOrEmpty(l_SourcePath))
                {
                    string l_Json = File.ReadAllText(l_SourcePath);
                    if (!string.IsNullOrWhiteSpace(l_Json))
                        JsonConvert.PopulateObject(l_Json, l_Config);
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[SMConfig] Failed to load config, using defaults: {l_Ex.Message}");
            }

            if (l_Config.RecentSongIds == null)
                l_Config.RecentSongIds = new List<string>();

            l_Config.Save();
            return l_Config;
        }

        internal void Save()
        {
            lock (s_Lock)
            {
                try
                {
                    string l_Path = GetConfigPath();
                    string l_Dir = Path.GetDirectoryName(l_Path);
                    if (!string.IsNullOrEmpty(l_Dir) && !Directory.Exists(l_Dir))
                        Directory.CreateDirectory(l_Dir);

                    string l_Json = JsonConvert.SerializeObject(this, Formatting.Indented);
                    string l_Tmp = l_Path + ".tmp";
                    File.WriteAllText(l_Tmp, l_Json);
                    if (File.Exists(l_Path))
                        File.Delete(l_Path);
                    File.Move(l_Tmp, l_Path);
                }
                catch (Exception l_Ex)
                {
                    Logger.Instance?.Warning($"[SMConfig] Failed to save config: {l_Ex.Message}");
                }
            }
        }

        internal void RecordRecentSong(string p_LevelId)
        {
            if (string.IsNullOrEmpty(p_LevelId))
                return;

            if (RecentSongIds == null)
                RecentSongIds = new List<string>();

            for (int l_I = RecentSongIds.Count - 1; l_I >= 0; --l_I)
            {
                if (string.Equals(RecentSongIds[l_I], p_LevelId, StringComparison.OrdinalIgnoreCase))
                    RecentSongIds.RemoveAt(l_I);
            }

            RecentSongIds.Insert(0, p_LevelId);
            while (RecentSongIds.Count > 25)
                RecentSongIds.RemoveAt(RecentSongIds.Count - 1);

            Save();
        }
    }
}
