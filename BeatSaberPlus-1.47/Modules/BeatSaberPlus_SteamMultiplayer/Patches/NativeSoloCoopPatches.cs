using ChatPlexMod_SteamMultiplayer.Game;
using HarmonyLib;
using System.Linq;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.Patches
{
    internal static class SoloPickerHelper
    {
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
                    l_DetailView._actionButtonText.text = SteamMultiplayer.IsSelectingSongInSolo ? "SELECT" : "PLAY";

                if (l_DetailView._practiceButton != null)
                    l_DetailView._practiceButton.gameObject.SetActive(!SteamMultiplayer.IsSelectingSongInSolo);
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
        private static string s_LastLevelId;
        private static string s_LastChar;
        private static int s_LastDiff = -1;

        private static void Postfix(StandardLevelDetailView __instance)
        {
            if (__instance == null)
                return;

            if (__instance._actionButtonText != null)
            {
                if (SteamMultiplayer.IsSelectingSongInSolo)
                    __instance._actionButtonText.text = "SELECT";
                else if (__instance._actionButtonText.text == "SELECT")
                    __instance._actionButtonText.text = "PLAY";
            }

            if (__instance._practiceButton != null)
                __instance._practiceButton.gameObject.SetActive(!SteamMultiplayer.IsSelectingSongInSolo);

            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby || !l_Lobby.IsHost)
                return;

            var l_Level = __instance._beatmapLevel;
            if (l_Level == null)
                return;

            var l_Key = __instance.beatmapKey;
            var l_Char = l_Key.characteristic.SerializedName();
            int l_Diff = (int)l_Key.difficulty;

            if (s_LastLevelId == l_Level.levelID && s_LastChar == l_Char && s_LastDiff == l_Diff)
                return;

            s_LastLevelId = l_Level.levelID;
            s_LastChar = l_Char;
            s_LastDiff = l_Diff;

            l_Lobby.SetSelectedSong(l_Level.levelID, l_Level.songName, l_Char, l_Diff);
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

    [HarmonyPatch(typeof(MenuTransitionsHelper), nameof(MenuTransitionsHelper.StartStandardLevel))]
    internal static class PMenuTransitionsHelper_StartStandardLevel
    {
        private static bool Prefix(GameMode gameMode, in BeatmapKey beatmapKey, BeatmapLevel beatmapLevel)
        {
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

            l_Lobby.BroadcastStartForNativeSolo(beatmapLevel, beatmapKey);
            return true;
        }
    }
}
