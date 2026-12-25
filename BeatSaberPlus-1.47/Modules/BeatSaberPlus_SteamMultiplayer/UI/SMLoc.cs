using System;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Lightweight EN/RU localization helper using strictly Teko/SiraLocalizer-safe ASCII + Russian Cyrillic.
    /// </summary>
    internal static class SMLoc
    {
        internal static event Action OnLanguageChanged;

        internal static bool IsRu
            => string.Equals(SMConfig.Instance?.Language, "ru", StringComparison.OrdinalIgnoreCase);

        internal static string Code => IsRu ? "RU" : "EN";

        internal static string Pick(string p_En, string p_Ru)
            => IsRu ? p_Ru : p_En;

        internal static void SetLanguage(string p_Lang)
        {
            string l_Normalized = string.Equals(p_Lang, "ru", StringComparison.OrdinalIgnoreCase) ? "ru" : "en";
            if (string.Equals(SMConfig.Instance.Language, l_Normalized, StringComparison.OrdinalIgnoreCase))
                return;

            SMConfig.Instance.Language = l_Normalized;
            SMConfig.Instance.Save();
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() => OnLanguageChanged?.Invoke());
        }

        internal static void ToggleLanguage()
            => SetLanguage(IsRu ? "en" : "ru");
    }
}
