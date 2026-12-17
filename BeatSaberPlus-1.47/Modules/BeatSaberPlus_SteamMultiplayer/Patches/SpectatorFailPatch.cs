using HarmonyLib;

namespace ChatPlexMod_SteamMultiplayer.Patches
{
    [HarmonyPatch(typeof(StandardLevelGameplayManager), nameof(StandardLevelGameplayManager.HandleGameEnergyDidReach0))]
    internal static class PStandardLevelGameplayManager_HandleGameEnergyDidReach0
    {
        private static bool Prefix(StandardLevelGameplayManager __instance)
        {
            if (Game.GameplaySync.BypassNextFailIntercept)
                return true;

            var l_MP = SteamMultiplayer.Instance;
            if (l_MP == null || l_MP.LobbyManager == null || !l_MP.LobbyManager.IsInLobby || l_MP.GameplaySync == null)
                return true;

            if (__instance._initData != null && __instance._initData.continueGameplayWith0Energy)
                return true;

            if (__instance._gameState != StandardLevelGameplayManager.GameState.Playing)
                return true;

            if (l_MP.GameplaySync.TryEnterSpectatorMode(__instance))
                return false;

            return true;
        }
    }

    [HarmonyPatch(typeof(StandardLevelGameplayManager), nameof(StandardLevelGameplayManager.HandleSongDidFinish))]
    internal static class PStandardLevelGameplayManager_HandleSongDidFinish
    {
        private static bool Prefix(StandardLevelGameplayManager __instance)
        {
            var l_MP = SteamMultiplayer.Instance;
            if (l_MP?.GameplaySync == null || !l_MP.GameplaySync.IsSpectating)
                return true;

            l_MP.GameplaySync.CompleteSpectatingAsFail(__instance);
            return false;
        }
    }
}
