using Newtonsoft.Json;

namespace ChatPlexMod_SpectatorCamera
{
    internal class SCConfig : CP_SDK.Config.JsonConfig<SCConfig>
    {
        [JsonProperty] internal bool Enabled = true;
        [JsonProperty] internal float FOV = 90f;
        [JsonProperty] internal float PosSmooth = 5f;
        [JsonProperty] internal float RotSmooth = 4f;
        [JsonProperty] internal float ZOffset = -0.35f;
        [JsonProperty] internal float YOffset = 0.0f;

        public override string GetRelativePath()
            => $"{CP_SDK.ChatPlexSDK.ProductName}Plus/SpectatorCamera/Config";
    }
}
