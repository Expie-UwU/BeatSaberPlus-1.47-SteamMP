using HarmonyLib;
using UnityEngine;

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

    [HarmonyPatch(typeof(SaberManager), nameof(SaberManager.Update))]
    internal static class PSaberManager_SpectateDriveSabers
    {
        private static void Prefix(SaberManager __instance)
        {
            var l_Sync = Game.GameplaySync.ActiveSpectator;
            if (l_Sync == null || !l_Sync.IsSpectating || __instance == null)
                return;

            if (l_Sync.TryGetSpectateWorldHands(out var l_LP, out var l_LR, out var l_RP, out var l_RR))
            {
                if (__instance._leftSaber != null && __instance._leftSaber.gameObject.activeInHierarchy)
                    __instance._leftSaber.OverridePositionAndRotation(l_LP, l_LR);

                if (__instance._rightSaber != null && __instance._rightSaber.gameObject.activeInHierarchy)
                    __instance._rightSaber.OverridePositionAndRotation(l_RP, l_RR);
            }
        }
    }

    [HarmonyPatch(typeof(NoteCutCoreEffectsSpawner), nameof(NoteCutCoreEffectsSpawner.PlayHitNoteHapticEffect))]
    internal static class PNoteCutCoreEffectsSpawner_SuppressSpectatorHaptics
    {
        private static bool Prefix()
            => Game.GameplaySync.ActiveSpectator == null || !Game.GameplaySync.ActiveSpectator.IsSpectating;
    }
}
