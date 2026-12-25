using ChatPlexMod_SteamMultiplayer.Game;
using HarmonyLib;
using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.Patches
{
    internal static class SoloPickerHelper
    {
        private static bool s_HidPracticeButton;
        private static bool s_PolyglotResolved;
        private static MethodInfo s_LocalizationGetMethod;

        internal static string GetLocalizedPlayLabel()
        {
            if (!s_PolyglotResolved)
            {
                s_PolyglotResolved = true;
                try
                {
                    var l_LocType = Type.GetType("BGLib.Polyglot.Localization, BGLib.Polyglot");
                    s_LocalizationGetMethod = l_LocType?.GetMethod("Get", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
                }
                catch { }
            }

            try
            {
                var l_Val = s_LocalizationGetMethod?.Invoke(null, new object[] { "BUTTON_PLAY" }) as string;
                if (!string.IsNullOrEmpty(l_Val) && !string.Equals(l_Val, "BUTTON_PLAY", StringComparison.Ordinal))
                    return l_Val;
            }
            catch { }

            return "PLAY";
        }

        internal static void ApplyPracticeButtonVisibility(StandardLevelDetailView p_DetailView)
        {
            if (p_DetailView == null || p_DetailView._practiceButton == null)
                return;

            if (SteamMultiplayer.IsSelectingSongInSolo)
            {
                if (p_DetailView._practiceButton.gameObject.activeSelf)
                {
                    p_DetailView._practiceButton.gameObject.SetActive(false);
                    s_HidPracticeButton = true;
                }
            }
            else if (s_HidPracticeButton)
            {
                p_DetailView._practiceButton.gameObject.SetActive(true);
                s_HidPracticeButton = false;
            }
        }

        internal static void StopSongPreview()
        {
            var l_Preview = Resources.FindObjectsOfTypeAll<SongPreviewPlayer>().FirstOrDefault();
            if (l_Preview != null)
            {
                l_Preview.CrossfadeToDefault();
            }
        }

        internal static void RestoreDetailViewActionButton()
        {
            var l_DetailView = Resources.FindObjectsOfTypeAll<StandardLevelDetailView>().FirstOrDefault();
            if (l_DetailView != null)
            {
                if (l_DetailView._actionButtonText != null)
                    l_DetailView._actionButtonText.text = SteamMultiplayer.IsSelectingSongInSolo ? "SELECT" : GetLocalizedPlayLabel();

                ApplyPracticeButtonVisibility(l_DetailView);
            }
        }
    }

    [HarmonyPatch(typeof(LevelSelectionFlowCoordinator), "get_actionButtonText")]
    internal static class PLevelSelectionFlowCoordinator_ActionButtonText
    {
        private static void Postfix(ref string __result)
        {
            if (SteamMultiplayer.IsSelectingSongInSolo)
                __result = "SELECT";
        }
    }

    [HarmonyPatch(typeof(LevelSelectionFlowCoordinator), "get_hidePracticeButton")]
    internal static class PLevelSelectionFlowCoordinator_HidePractice
    {
        private static void Postfix(ref bool __result)
        {
            if (SteamMultiplayer.IsSelectingSongInSolo)
                __result = true;
        }
    }

    [HarmonyPatch(typeof(SinglePlayerLevelSelectionFlowCoordinator), nameof(SinglePlayerLevelSelectionFlowCoordinator.ActionButtonWasPressed))]
    internal static class PSinglePlayerLevelSelectionFlowCoordinator_ActionButtonWasPressed
    {
        private static bool Prefix(SinglePlayerLevelSelectionFlowCoordinator __instance)
        {
            if (!SteamMultiplayer.IsSelectingSongInSolo)
                return true;

            SteamMultiplayer.IsSelectingSongInSolo = false;

            var l_Level = __instance.selectedBeatmapLevel;
            var l_Key = __instance.selectedBeatmapKey;
            var l_ActiveLobby = SteamMultiplayer.Instance?.LobbyManager;

            if (l_ActiveLobby != null && l_ActiveLobby.IsInLobby && l_Level != null)
            {
                l_ActiveLobby.SetSelectedSong(
                    l_Level.levelID,
                    l_Level.songName,
                    l_Key.characteristic.SerializedName(),
                    (int)l_Key.difficulty
                );
            }

            SoloPickerHelper.StopSongPreview();
            SoloPickerHelper.RestoreDetailViewActionButton();

            var l_GameMFC = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
            if (l_GameMFC != null)
            {
                l_GameMFC.DismissFlowCoordinator(
                    __instance,
                    HMUI.ViewController.AnimationDirection.Horizontal,
                    () => SteamMultiplayer.Instance?.PresentLobby(),
                    true
                );
            }
            else
            {
                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() => SteamMultiplayer.Instance?.PresentLobby());
            }

            return false;
        }
    }

    [HarmonyPatch(typeof(StandardLevelDetailView), nameof(StandardLevelDetailView.RefreshContent))]
    internal static class PStandardLevelDetailView_RefreshContent
    {
        private static void Postfix(StandardLevelDetailView __instance)
        {
            if (__instance == null)
                return;

            if (__instance._actionButtonText != null)
            {
                if (SteamMultiplayer.IsSelectingSongInSolo)
                    __instance._actionButtonText.text = "SELECT";
                else if (__instance._actionButtonText.text == "SELECT")
                    __instance._actionButtonText.text = SoloPickerHelper.GetLocalizedPlayLabel();
            }

            SoloPickerHelper.ApplyPracticeButtonVisibility(__instance);
        }
    }

    [HarmonyPatch(typeof(MainFlowCoordinator), nameof(MainFlowCoordinator.HandleSoloFreePlayFlowCoordinatorDidFinish))]
    internal static class PMainFlowCoordinator_SoloDidFinish
    {
        private static bool Prefix(MainFlowCoordinator __instance, LevelSelectionFlowCoordinator flowCoordinator)
        {
            if (!SteamMultiplayer.IsSelectingSongInSolo)
                return true;

            SteamMultiplayer.IsSelectingSongInSolo = false;
            SoloPickerHelper.StopSongPreview();
            SoloPickerHelper.RestoreDetailViewActionButton();

            __instance.DismissFlowCoordinator(
                flowCoordinator,
                HMUI.ViewController.AnimationDirection.Horizontal,
                () => SteamMultiplayer.Instance?.PresentLobby(),
                true
            );
            return false;
        }
    }

    [HarmonyPatch(typeof(MainFlowCoordinator), nameof(MainFlowCoordinator.HandleEditAvatarFlowCoordinatorHelperDidFinish))]
    internal static class PMainFlowCoordinator_EditAvatarDidFinish
    {
        private static bool Prefix(MainFlowCoordinator __instance, HMUI.FlowCoordinator flowCoordinator)
        {
            if (!SteamMultiplayer.IsEditingAvatarFromLobby)
                return true;

            SteamMultiplayer.OnNativeAvatarEditorFinished(__instance, flowCoordinator);
            return false;
        }
    }

    [HarmonyPatch(typeof(MenuTransitionsHelper), nameof(MenuTransitionsHelper.StartStandardLevel))]
    internal static class PMenuTransitionsHelper_StartStandardLevel
    {
        private static bool Prefix(
            GameMode gameMode,
            in BeatmapKey beatmapKey,
            BeatmapLevel beatmapLevel,
            GameplayModifiers gameplayModifiers,
            PracticeSettings practiceSettings)
        {
            if (practiceSettings != null)
                return true;

            if (GameplaySync.IsLaunchingFromSync)
            {
                SteamMultiplayer.IsSelectingSongInSolo = false;
                return true;
            }

            if (SteamMultiplayer.IsSelectingSongInSolo)
            {
                SteamMultiplayer.IsSelectingSongInSolo = false;

                var l_ActiveLobby = SteamMultiplayer.Instance?.LobbyManager;
                if (l_ActiveLobby != null && l_ActiveLobby.IsInLobby && beatmapLevel != null)
                {
                    l_ActiveLobby.SetSelectedSong(
                        beatmapLevel.levelID,
                        beatmapLevel.songName,
                        beatmapKey.characteristic.SerializedName(),
                        (int)beatmapKey.difficulty
                    );
                }

                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
                {
                    SoloPickerHelper.StopSongPreview();
                    SoloPickerHelper.RestoreDetailViewActionButton();
                    SteamMultiplayer.Instance?.PresentLobby();
                });
                return false;
            }

            if (GameplaySync.IsLaunchingFromSync || gameMode != GameMode.Solo)
                return true;

            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby || !l_Lobby.IsHost || beatmapLevel == null)
                return true;

            l_Lobby.BroadcastStartForNativeSolo(beatmapLevel, beatmapKey, gameplayModifiers);
            return true;
        }
    }
}
