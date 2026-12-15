using HarmonyLib;

namespace CP_SDK_BS.UI.Patches
{
    /// <summary>
    /// Guard against NullReferenceException in HMUI.CurvedCanvasSettings.Start when canvas is not yet attached or inactive.
    /// </summary>
    [HarmonyPatch(typeof(HMUI.CurvedCanvasSettings), "Start")]
    internal static class PCurvedCanvasSettings
    {
        private static bool Prefix(HMUI.CurvedCanvasSettings __instance)
        {
            if (__instance == null)
                return false;

            if (__instance.canvas == null)
            {
                __instance.raycastTarget = false;
                return false;
            }

            return true;
        }
    }
}
