using IPA;

namespace BeatSaberPlus_SpectatorCamera
{
    [Plugin(RuntimeOptions.SingleStartInit)]
    public class Plugin
    {
        [Init]
        public Plugin(IPA.Logging.Logger p_Logger)
        {
            ChatPlexMod_SpectatorCamera.Logger.Instance = new CP_SDK.Logging.IPALogger(p_Logger);
        }

        [OnEnable]
        public void OnEnable() { }

        [OnDisable]
        public void OnDisable() { }
    }
}
