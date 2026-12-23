using HarmonyLib;
using System.Linq;
using TMPro;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.Patches
{
    internal static class MainMenuIntegrationHelper
    {
        private static string s_OriginalOnlineLabel;

        internal static void RefreshOnlineButtonLabel(MainMenuViewController p_VC = null)
        {
            try
            {
                if (p_VC == null)
                {
                    p_VC = Resources.FindObjectsOfTypeAll<MainMenuViewController>()
                        .FirstOrDefault(v => v != null && v.isActiveAndEnabled);
                }

                if (p_VC == null || p_VC._multiplayerButton == null)
                    return;

                var l_TMP = p_VC._multiplayerButton.GetComponentInChildren<TextMeshProUGUI>(true);
                if (l_TMP == null)
                    return;

                var l_Localized = l_TMP.GetComponent("LocalizedTextMeshProUGUI") as Behaviour;

                if (string.IsNullOrEmpty(s_OriginalOnlineLabel))
                    s_OriginalOnlineLabel = string.IsNullOrEmpty(l_TMP.text) ? "ONLINE" : l_TMP.text;

                var l_Inst = SteamMultiplayer.Instance;
                bool l_Active = l_Inst != null && l_Inst.IsEnabled && SMConfig.Instance.ReplaceOnlineButton;

                if (l_Active)
                {
                    if (l_Localized != null)
                        l_Localized.enabled = false;

                    var l_Lobby = l_Inst.LobbyManager;
                    if (l_Lobby != null && l_Lobby.IsInLobby)
                        l_TMP.text = $"STEAM CO-OP ({l_Lobby.GetMembersSnapshot().Count}p)";
                    else
                        l_TMP.text = "STEAM CO-OP";
                }
                else
                {
                    if (l_Localized != null)
                        l_Localized.enabled = true;

                    if (!string.IsNullOrEmpty(s_OriginalOnlineLabel))
                        l_TMP.text = s_OriginalOnlineLabel;
                }
            }
            catch
            {
            }
        }
    }

    [HarmonyPatch(typeof(MainMenuViewController), nameof(MainMenuViewController.DidActivate))]
    internal static class PMainMenuViewController_DidActivate
    {
        private static void Postfix(MainMenuViewController __instance)
            => MainMenuIntegrationHelper.RefreshOnlineButtonLabel(__instance);
    }

    [HarmonyPatch(typeof(MainFlowCoordinator), nameof(MainFlowCoordinator.HandleMainMenuViewControllerDidFinish))]
    internal static class PMainFlowCoordinator_HandleMainMenuDidFinish
    {
        private static bool Prefix(MainMenuViewController viewController, MainMenuViewController.MenuButton subMenuType)
        {
            if (subMenuType != MainMenuViewController.MenuButton.Multiplayer)
                return true;

            var l_Inst = SteamMultiplayer.Instance;
            if (l_Inst == null || !l_Inst.IsEnabled || !SMConfig.Instance.ReplaceOnlineButton)
                return true;

            l_Inst.PresentLobby();
            return false;
        }
    }
}
