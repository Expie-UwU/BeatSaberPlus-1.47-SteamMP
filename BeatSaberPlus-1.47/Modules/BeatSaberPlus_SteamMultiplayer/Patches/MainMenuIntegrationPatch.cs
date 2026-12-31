using HarmonyLib;
using System;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.Patches
{
    internal static class MainMenuIntegrationHelper
    {
        private static string s_OriginalOnlineLabel;
        private static MainMenuViewController s_CachedMainMenuVC;

        private static bool s_PolyglotResolved;
        private static PropertyInfo s_LocalizationInstanceProp;
        private static MethodInfo s_LocalizationGetMethod;
        private static MethodInfo s_AddOnLocalizeEventMethod;
        private static MethodInfo s_RemoveOnLocalizeEventMethod;
        private static Type s_LocalizedTMPType;

        private static void EnsurePolyglotResolved()
        {
            if (s_PolyglotResolved)
                return;
            s_PolyglotResolved = true;

            try
            {
                var l_LocType = Type.GetType("BGLib.Polyglot.Localization, BGLib.Polyglot");
                if (l_LocType != null)
                {
                    s_LocalizationInstanceProp = l_LocType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                    s_LocalizationGetMethod = l_LocType.GetMethod("Get", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
                }

                var l_ModelType = Type.GetType("BGLib.Polyglot.LocalizationModel, BGLib.Polyglot");
                if (l_ModelType != null)
                {
                    s_AddOnLocalizeEventMethod = l_ModelType.GetMethod("AddOnLocalizeEvent", BindingFlags.Public | BindingFlags.Instance);
                    s_RemoveOnLocalizeEventMethod = l_ModelType.GetMethod("RemoveOnLocalizeEvent", BindingFlags.Public | BindingFlags.Instance);
                }

                s_LocalizedTMPType = Type.GetType("BGLib.Polyglot.LocalizedTextMeshProUGUI, BGLib.Polyglot");
            }
            catch
            {
            }
        }

        private static object GetLocalizationInstance()
        {
            EnsurePolyglotResolved();
            try { return s_LocalizationInstanceProp?.GetValue(null); }
            catch { return null; }
        }

        private static string GetLocalizedString(string p_Key, string p_Fallback)
        {
            EnsurePolyglotResolved();
            try
            {
                var l_Val = s_LocalizationGetMethod?.Invoke(null, new object[] { p_Key }) as string;
                if (!string.IsNullOrEmpty(l_Val) && !string.Equals(l_Val, p_Key, StringComparison.Ordinal))
                    return l_Val;
            }
            catch
            {
            }
            return p_Fallback;
        }

        internal static void RefreshOnlineButtonLabel(MainMenuViewController p_VC = null)
        {
            try
            {
                if (p_VC != null)
                    s_CachedMainMenuVC = p_VC;
                else if (s_CachedMainMenuVC != null && s_CachedMainMenuVC)
                    p_VC = s_CachedMainMenuVC;
                else
                {
                    // Drop isActiveAndEnabled filter: BeatSaberPlus deactivates MainMenuViewController's screen while Settings/Lobby UI is open.
                    p_VC = Resources.FindObjectsOfTypeAll<MainMenuViewController>()
                        .FirstOrDefault(v => v != null);
                    if (p_VC != null)
                        s_CachedMainMenuVC = p_VC;
                }

                if (p_VC == null || p_VC._multiplayerButton == null)
                    return;

                var l_TMP = p_VC._multiplayerButton.GetComponentInChildren<TextMeshProUGUI>(true);
                if (l_TMP == null)
                    return;

                EnsurePolyglotResolved();
                Behaviour l_Localized = l_TMP.GetComponent("LocalizedTextMeshProUGUI") as Behaviour;
                if (l_Localized == null && s_LocalizedTMPType != null)
                    l_Localized = p_VC._multiplayerButton.GetComponentInChildren(s_LocalizedTMPType, true) as Behaviour;

                if (string.IsNullOrEmpty(s_OriginalOnlineLabel))
                    s_OriginalOnlineLabel = string.IsNullOrEmpty(l_TMP.text) ? "ONLINE" : l_TMP.text;

                var l_Inst = SteamMultiplayer.Instance;
                bool l_Active = l_Inst != null && l_Inst.IsEnabled && SMConfig.Instance.ReplaceOnlineButton;
                var l_LocInstance = GetLocalizationInstance();

                if (l_Active)
                {
                    if (l_Localized != null)
                    {
                        try
                        {
                            if (l_LocInstance != null && s_RemoveOnLocalizeEventMethod != null)
                                s_RemoveOnLocalizeEventMethod.Invoke(l_LocInstance, new object[] { l_Localized });
                        }
                        catch { }
                        l_Localized.enabled = false;
                    }

                    var l_Lobby = l_Inst.LobbyManager;
                    if (l_Lobby != null && l_Lobby.IsInLobby)
                        l_TMP.text = $"STEAM CO-OP ({l_Lobby.GetMembersSnapshot().Count}p)";
                    else
                        l_TMP.text = "STEAM CO-OP";
                }
                else
                {
                    bool l_Relocalized = false;
                    if (l_Localized != null)
                    {
                        l_Localized.enabled = true;
                        try
                        {
                            if (l_LocInstance != null && s_AddOnLocalizeEventMethod != null)
                            {
                                s_AddOnLocalizeEventMethod.Invoke(l_LocInstance, new object[] { l_Localized });
                                l_Relocalized = true;
                            }
                        }
                        catch { }
                    }

                    if (!l_Relocalized)
                        l_TMP.text = GetLocalizedString("BUTTON_ONLINE", s_OriginalOnlineLabel ?? "ONLINE");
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
        {
            SteamMultiplayer.Instance?.EnsureMenuButtonRegistered();
            MainMenuIntegrationHelper.RefreshOnlineButtonLabel(__instance);
        }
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
