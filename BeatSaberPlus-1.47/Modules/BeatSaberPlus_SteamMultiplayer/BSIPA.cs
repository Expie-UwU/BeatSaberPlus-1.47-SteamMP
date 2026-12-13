using IPA;

namespace BeatSaberPlus_SteamMultiplayer
{
    /// <summary>
    /// BSIPA entry point for BeatSaberPlus_SteamMultiplayer.
    /// </summary>
    [Plugin(RuntimeOptions.SingleStartInit)]
    public class Plugin
    {
        [Init]
        public Plugin(IPA.Logging.Logger p_Logger)
        {
            ChatPlexMod_SteamMultiplayer.Logger.Instance = new CP_SDK.Logging.IPALogger(p_Logger);
        }

        [OnEnable]
        public void OnEnable() { }

        [OnDisable]
        public void OnDisable() { }
    }
}
