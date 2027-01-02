using IPA;

namespace BeatSaberPlus_SteamMultiplayer
{
    /// <summary>
    /// Standalone BSIPA entry point for SteamMP_Multiplayer (no ChatPlexSDK dependency).
    /// </summary>
    [Plugin(RuntimeOptions.SingleStartInit)]
    public class Plugin
    {
        [Init]
        public Plugin(IPA.Logging.Logger p_Logger)
        {
            ChatPlexMod_SteamMultiplayer.Logger.Instance = new ChatPlexMod_SteamMultiplayer.ModLogger(p_Logger);
        }

        [OnStart]
        public void OnStart()
        {
            ChatPlexMod_SteamMultiplayer.Core.MainThreadDispatcher.EnsureInitialized();
            ChatPlexMod_SteamMultiplayer.Core.BeatSaverApiClient.InitializeMainThreadPaths();
            ChatPlexMod_SteamMultiplayer.Core.GameLifecycle.Initialize();
            ChatPlexMod_SteamMultiplayer.SteamMultiplayer.EnsureStarted();
        }

        [OnExit]
        public void OnExit()
        {
            ChatPlexMod_SteamMultiplayer.SteamMultiplayer.EnsureStopped();
            ChatPlexMod_SteamMultiplayer.Core.GameLifecycle.Shutdown();
            ChatPlexMod_SteamMultiplayer.Core.MainThreadDispatcher.Shutdown();
        }
    }
}
