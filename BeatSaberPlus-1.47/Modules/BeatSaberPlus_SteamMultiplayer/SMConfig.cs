using Newtonsoft.Json;
using System;
using System.Collections.Generic;

namespace ChatPlexMod_SteamMultiplayer
{
    /// <summary>
    /// Steam Multiplayer configuration.
    /// </summary>
    internal class SMConfig : CP_SDK.Config.JsonConfig<SMConfig>
    {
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
        [JsonProperty] internal bool ReplaceOnlineButton = true;
        [JsonProperty] internal bool ShowPodiums = true;
        [JsonProperty] internal bool ShowLeaderCrown = true;
        [JsonProperty] internal bool ShowAvatarPopups = true;
        [JsonProperty] internal bool NonBlockingPause = true;
        [JsonProperty] internal bool UseRealSaberModels = true;
        [JsonProperty] internal int SpectatorPreset = 0;
        [JsonProperty] internal bool ComfortSnapSpectator = false;
        [JsonProperty] internal string Language = "en";
        [JsonProperty] internal List<string> RecentSongIds = new List<string>();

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

        public override string GetRelativePath()
            => $"{CP_SDK.ChatPlexSDK.ProductName}Plus/SteamMultiplayer/Config";
    }
}
