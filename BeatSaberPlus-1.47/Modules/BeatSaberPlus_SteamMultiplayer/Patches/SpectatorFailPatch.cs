using HarmonyLib;
using System;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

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

            // Always close non-blocking pause overlay on real fail (both when entering spectator mode
            // and when failing as the last alive / solo player so Pause UI never lingers over fail dissolve).
            if (NonBlockingPauseState.IsOpen)
                NonBlockingPauseState.ForceCloseIfOpen(p_ReturningToMenu: false);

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
            if (NonBlockingPauseState.IsOpen)
                NonBlockingPauseState.ForceCloseIfOpen(p_ReturningToMenu: true);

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

    /// <summary>
    /// Tracks non-blocking (no-desync) multiplayer pause state so Beat Saber's AudioTimeSyncController,
    /// notes, and score keep running while the pause UI is open and sabers are temporarily disabled.
    /// Always enforced during Steam Multiplayer lobbies so no player can freeze cubes and desync scores.
    /// </summary>
    internal static class NonBlockingPauseState
    {
        private const float StateChangeDebounceSeconds = 0.25f;

        internal static bool IsOpen { get; private set; }
        internal static float LastStateChangeTime { get; private set; } = -10f;
        private static bool s_DisabledSabersByUs;
        private static bool s_SentPausedByUs;
        private static PauseMenuManager s_ActiveMenu;

        internal static bool ShouldUseNonBlockingPause()
        {
            var l_MP = SteamMultiplayer.Instance;
            return l_MP?.LobbyManager != null && l_MP.LobbyManager.IsInLobby;
        }

        internal static bool IsInDebounceWindow()
            => Time.realtimeSinceStartup - LastStateChangeTime < StateChangeDebounceSeconds;

        internal static void Open(PauseMenuManager p_Menu)
        {
            IsOpen = true;
            s_ActiveMenu = p_Menu;
            s_DisabledSabersByUs = false;
            s_SentPausedByUs = false;
            LastStateChangeTime = Time.realtimeSinceStartup;

            var l_MP = SteamMultiplayer.Instance;
            bool l_Spectating = l_MP?.GameplaySync != null && l_MP.GameplaySync.IsSpectating;
            if (!l_Spectating && l_MP?.LobbyManager != null && l_MP.LobbyManager.IsInLobby)
            {
                s_SentPausedByUs = true;
                l_MP.LobbyManager.SetLocalPaused(true);
            }

            if (!l_Spectating)
            {
                try
                {
                    var l_SaberMgr = Resources.FindObjectsOfTypeAll<SaberManager>().FirstOrDefault();
                    if (l_SaberMgr != null && l_SaberMgr.enabled)
                    {
                        l_SaberMgr.disableSabers = true;
                        l_SaberMgr.RefreshSabers();
                        s_DisabledSabersByUs = true;
                    }
                }
                catch (Exception) { }
            }
        }

        internal static void Close(PauseMenuManager p_Menu, bool p_ReturningToMenu)
        {
            var l_Menu = p_Menu != null ? p_Menu : s_ActiveMenu;
            bool l_WasPausedByUs = s_SentPausedByUs;
            IsOpen = false;
            s_ActiveMenu = null;
            s_SentPausedByUs = false;
            LastStateChangeTime = Time.realtimeSinceStartup;

            if (l_Menu != null && l_Menu)
            {
                l_Menu.enabled = false;
                if (l_Menu._menuControllersParent != null)
                    l_Menu._menuControllersParent.SetActive(false);
                if (l_Menu._vrPointer != null)
                    l_Menu._vrPointer.enabled = false;
                l_Menu.gameObject.SetActive(false);
            }

            if (s_DisabledSabersByUs)
            {
                s_DisabledSabersByUs = false;
                try
                {
                    var l_SaberMgr = Resources.FindObjectsOfTypeAll<SaberManager>().FirstOrDefault();
                    if (l_SaberMgr != null)
                    {
                        l_SaberMgr.disableSabers = false;
                        l_SaberMgr.RefreshSabers();
                    }
                }
                catch (Exception) { }
            }

            if (!p_ReturningToMenu)
            {
                var l_MP = SteamMultiplayer.Instance;
                bool l_Spectating = l_MP?.GameplaySync != null && l_MP.GameplaySync.IsSpectating;
                if ((l_WasPausedByUs || !l_Spectating) && l_MP?.LobbyManager != null && l_MP.LobbyManager.IsInLobby)
                    l_MP.LobbyManager.SetLocalPaused(false);
            }
        }

        internal static void ForceCloseIfOpen(bool p_ReturningToMenu = false)
        {
            if (!IsOpen)
                return;

            Close(s_ActiveMenu, p_ReturningToMenu);
        }

        internal static void Reset()
        {
            IsOpen = false;
            s_DisabledSabersByUs = false;
            s_SentPausedByUs = false;
            s_ActiveMenu = null;
            LastStateChangeTime = -10f;
        }
    }

    [HarmonyPatch(typeof(PauseController), nameof(PauseController.Pause))]
    internal static class PPauseController_NonBlockingPause
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(
            PauseController __instance,
            ref PauseController.PauseState ____paused,
            ref float ____pauseChangedStateTime,
            PauseMenuManager ____pauseMenuManager)
        {
            if (!NonBlockingPauseState.ShouldUseNonBlockingPause())
                return true;

            // Already open or inside debounce window (e.g. same-frame Menu button press that just closed pause)
            if (NonBlockingPauseState.IsOpen || NonBlockingPauseState.IsInDebounceWindow())
                return false;

            // Only intercept when gameplay is actually playing and Beat Saber allows pausing.
            if (____paused != PauseController.PauseState.Playing || !__instance.canPause)
                return false;

            if (____pauseMenuManager != null)
            {
                ____pauseChangedStateTime = Time.realtimeSinceStartup;
                NonBlockingPauseState.Open(____pauseMenuManager);
                ____pauseMenuManager.ShowMenu();
            }

            return false;
        }
    }

    [HarmonyPatch(typeof(GamePause), nameof(GamePause.Pause))]
    internal static class PGamePause_PreventBlockingPauseInCoop
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
            => !NonBlockingPauseState.ShouldUseNonBlockingPause();
    }

    [HarmonyPatch(typeof(PauseController), nameof(PauseController.Resume))]
    internal static class PPauseController_NonBlockingResume
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(PauseMenuManager ____pauseMenuManager)
        {
            if (!NonBlockingPauseState.IsOpen)
                return true;

            NonBlockingPauseState.Close(____pauseMenuManager, p_ReturningToMenu: false);
            return false;
        }
    }

    [HarmonyPatch(typeof(PauseController), nameof(PauseController.TogglePause))]
    internal static class PPauseController_NonBlockingTogglePause
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(PauseController __instance, PauseMenuManager ____pauseMenuManager)
        {
            if (!NonBlockingPauseState.ShouldUseNonBlockingPause())
                return true;

            if (NonBlockingPauseState.IsInDebounceWindow())
                return false;

            if (NonBlockingPauseState.IsOpen)
                NonBlockingPauseState.Close(____pauseMenuManager, p_ReturningToMenu: false);
            else
                __instance.Pause();

            return false;
        }
    }

    [HarmonyPatch(typeof(PauseMenuManager), nameof(PauseMenuManager.Start))]
    internal static class PPauseMenuManager_StartHideRestartInCoop
    {
        private static void Postfix(PauseMenuManager __instance)
        {
            if (__instance == null || __instance._restartButton == null)
                return;

            if (SteamMultiplayer.Instance?.LobbyManager?.IsInLobby == true)
                __instance._restartButton.gameObject.SetActive(false);
        }
    }

    [HarmonyPatch(typeof(PauseMenuManager), nameof(PauseMenuManager.ShowMenu))]
    internal static class PPauseMenuManager_HideRestartInCoop
    {
        private static int s_HidRestartButtonInstanceId;

        [HarmonyPriority(Priority.First)]
        private static bool Prefix(
            PauseMenuManager __instance,
            ref float ____disabledInteractionRemainingTime,
            PauseAnimationController ____pauseAnimationController,
            Transform ____pauseContainerTransform,
            EnvironmentSpawnRotation ____environmentSpawnRotation,
            Button ____backButton,
            Button ____restartButton,
            Button ____continueButton)
        {
            if (!NonBlockingPauseState.IsOpen)
                return true;

            __instance.gameObject.SetActive(true);
            __instance.enabled = true;
            if (__instance._menuControllersParent != null)
                __instance._menuControllersParent.SetActive(true);
            if (__instance._vrPointer != null)
                __instance._vrPointer.enabled = true;

            ____disabledInteractionRemainingTime = 0.2f;
            ____pauseAnimationController?.StartEnterPauseAnimation();
            if (____pauseContainerTransform != null && ____environmentSpawnRotation != null)
                ____pauseContainerTransform.eulerAngles = new Vector3(0f, ____environmentSpawnRotation.targetRotation, 0f);

            if (____backButton != null)
            {
                ____backButton.gameObject.SetActive(true);
                ____backButton.interactable = true;
            }
            if (____restartButton != null)
                ____restartButton.gameObject.SetActive(false);
            if (____continueButton != null)
            {
                ____continueButton.gameObject.SetActive(true);
                ____continueButton.interactable = true;
            }

            return false;
        }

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

    [HarmonyPatch(typeof(PauseMenuManager), nameof(PauseMenuManager.ContinueButtonPressed))]
    internal static class PPauseMenuManager_NonBlockingContinue
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(PauseMenuManager __instance)
        {
            if (!NonBlockingPauseState.IsOpen)
                return true;

            NonBlockingPauseState.Close(__instance, p_ReturningToMenu: false);
            return false;
        }
    }

    [HarmonyPatch(typeof(PauseMenuManager), nameof(PauseMenuManager.MenuButtonPressed))]
    internal static class PPauseMenuManager_NonBlockingMenu
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(PauseMenuManager __instance)
        {
            if (!NonBlockingPauseState.IsOpen)
                return true;

            NonBlockingPauseState.Close(__instance, p_ReturningToMenu: true);
            return true;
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
