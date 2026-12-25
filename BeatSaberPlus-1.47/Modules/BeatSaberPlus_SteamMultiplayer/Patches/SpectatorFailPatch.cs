using HarmonyLib;
using System.Reflection;

namespace ChatPlexMod_SteamMultiplayer.Patches
{
    [HarmonyPatch(typeof(StandardLevelGameplayManager), nameof(StandardLevelGameplayManager.HandleGameEnergyDidReach0))]
    internal static class PStandardLevelGameplayManager_HandleGameEnergyDidReach0
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(StandardLevelGameplayManager __instance)
        {
            if (Game.GameplaySync.BypassNextFailIntercept)
                return true;

            var l_MP = SteamMultiplayer.Instance;
            if (l_MP == null || l_MP.LobbyManager == null || !l_MP.LobbyManager.IsInLobby || l_MP.GameplaySync == null)
                return true;

            if (l_MP.GameplaySync.IsSpectating)
                return false;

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
        [HarmonyPriority(Priority.First)]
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
        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
            => Game.GameplaySync.ActiveSpectator == null || !Game.GameplaySync.ActiveSpectator.IsSpectatingPlaying;
    }

    [HarmonyPatch]
    internal static class PHapticFeedbackManager_SuppressSpectatorHaptics
    {
        private static MethodBase TargetMethod()
            => AccessTools.Method("BeatSaber.Haptics.HapticFeedbackManager:PlayHapticFeedback");

        private static bool Prepare()
            => TargetMethod() != null;

        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
            => Game.GameplaySync.ActiveSpectator == null || !Game.GameplaySync.ActiveSpectator.IsSpectatingPlaying;
    }

    [HarmonyPatch(typeof(ScoreController), nameof(ScoreController.HandleNoteWasSpawned))]
    internal static class PScoreController_SpectateIgnoreSpawned
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
            => Game.GameplaySync.ActiveSpectator == null || !Game.GameplaySync.ActiveSpectator.IsSpectating;
    }

    [HarmonyPatch(typeof(ScoreController), nameof(ScoreController.HandleNoteWasCut))]
    internal static class PScoreController_SpectateIgnoreCut
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
            => Game.GameplaySync.ActiveSpectator == null || !Game.GameplaySync.ActiveSpectator.IsSpectating;
    }

    [HarmonyPatch(typeof(ScoreController), nameof(ScoreController.HandleNoteWasMissed))]
    internal static class PScoreController_SpectateIgnoreMissed
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
            => Game.GameplaySync.ActiveSpectator == null || !Game.GameplaySync.ActiveSpectator.IsSpectating;
    }

    [HarmonyPatch(typeof(ComboController), nameof(ComboController.HandleNoteWasCut))]
    internal static class PComboController_SpectateIgnoreCut
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
            => Game.GameplaySync.ActiveSpectator == null || !Game.GameplaySync.ActiveSpectator.IsSpectating;
    }

    [HarmonyPatch(typeof(ComboController), nameof(ComboController.HandleNoteWasMissed))]
    internal static class PComboController_SpectateIgnoreMissed
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
            => Game.GameplaySync.ActiveSpectator == null || !Game.GameplaySync.ActiveSpectator.IsSpectating;
    }

    [HarmonyPatch(typeof(MissedNoteEffectSpawner), nameof(MissedNoteEffectSpawner.HandleNoteWasMissed))]
    internal static class PMissedNoteEffectSpawner_SpectateIgnoreMissed
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
            => Game.GameplaySync.ActiveSpectator == null || !Game.GameplaySync.ActiveSpectator.IsSpectating;
    }

    [HarmonyPatch(typeof(PauseMenuManager), nameof(PauseMenuManager.ShowMenu))]
    internal static class PPauseMenuManager_HideRestartInCoop
    {
        private static int s_HidRestartButtonInstanceId;

        private static void Postfix(PauseMenuManager __instance)
        {
            if (__instance == null || __instance._restartButton == null)
                return;

            int l_Id = __instance.GetInstanceID();
            bool l_InLobby = SteamMultiplayer.Instance?.LobbyManager?.IsInLobby == true;
            if (l_InLobby)
            {
                if (__instance._restartButton.gameObject.activeSelf)
                {
                    __instance._restartButton.gameObject.SetActive(false);
                    s_HidRestartButtonInstanceId = l_Id;
                }
            }
            else if (s_HidRestartButtonInstanceId == l_Id)
            {
                __instance._restartButton.gameObject.SetActive(true);
                s_HidRestartButtonInstanceId = 0;
            }
        }
    }

    [HarmonyPatch(typeof(PauseController), nameof(PauseController.HandlePauseMenuManagerDidPressRestartButton))]
    internal static class PPauseController_BlockRestartInCoop
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
            => SteamMultiplayer.Instance?.LobbyManager?.IsInLobby != true;
    }

    [HarmonyPatch(typeof(GameSongController), nameof(GameSongController.StartSong))]
    internal static class PGameSongController_AudioStartBarrier
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(GameSongController __instance, float songTimeOffset)
        {
            var l_Sync = SteamMultiplayer.Instance?.GameplaySync;
            if (l_Sync != null && l_Sync.TryHoldAudioStartBarrier(__instance, songTimeOffset))
                return false;

            return true;
        }
    }
}
