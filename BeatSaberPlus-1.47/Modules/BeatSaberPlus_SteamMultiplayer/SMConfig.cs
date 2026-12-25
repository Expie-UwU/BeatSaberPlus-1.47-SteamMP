using Newtonsoft.Json;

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
        [JsonProperty] internal int SpectatorPreset = 0;
        [JsonProperty] internal bool ComfortSnapSpectator = false;

        public override string GetRelativePath()
            => $"{CP_SDK.ChatPlexSDK.ProductName}Plus/SteamMultiplayer/Config";
    }
}
