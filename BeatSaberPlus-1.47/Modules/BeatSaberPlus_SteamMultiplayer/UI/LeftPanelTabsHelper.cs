using ChatPlexMod_SteamMultiplayer.Core;
using ChatPlexMod_SteamMultiplayer.UI.Toolkit;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Shared top 3-tab strip for the Left Panel (Modifiers | Quick Songs | Settings).
    /// </summary>
    internal sealed class LeftPanelTabsStrip
    {
        private static readonly Color s_ActiveBg   = new Color(0.10f, 0.56f, 0.96f, 0.78f);
        private static readonly Color s_InactiveBg = new Color(0.14f, 0.17f, 0.24f, 0.42f);

        private UISecondaryButton m_ModsBtn;
        private UISecondaryButton m_SongsBtn;
        private UISecondaryButton m_SettingsBtn;
        private readonly SteamMultiplayer.ELeftPanelMode m_ActiveMode;

        private LeftPanelTabsStrip(SteamMultiplayer.ELeftPanelMode p_ActiveMode)
        {
            m_ActiveMode = p_ActiveMode;
        }

        internal static LeftPanelTabsStrip Build(SteamMultiplayer.ELeftPanelMode p_ActiveMode, out UIHLayout p_Layout)
        {
            var l_Strip = new LeftPanelTabsStrip(p_ActiveMode);

            p_Layout = UIHLayout.Make(
                UISecondaryButton.Make("Modifiers", () => SteamMultiplayer.Instance?.SetLeftPanelMode(SteamMultiplayer.ELeftPanelMode.Modifiers))
                    .SetFontSize(2.65f)
                    .SetWidth(35f)
                    .SetHeight(5.4f)
                    .Bind(ref l_Strip.m_ModsBtn),

                UISecondaryButton.Make("Quick Songs", () => SteamMultiplayer.Instance?.SetLeftPanelMode(SteamMultiplayer.ELeftPanelMode.QuickSongs))
                    .SetFontSize(2.65f)
                    .SetWidth(35f)
                    .SetHeight(5.4f)
                    .Bind(ref l_Strip.m_SongsBtn),

                UISecondaryButton.Make("Settings", () => SteamMultiplayer.Instance?.SetLeftPanelMode(SteamMultiplayer.ELeftPanelMode.Settings))
                    .SetFontSize(2.65f)
                    .SetWidth(35f)
                    .SetHeight(5.4f)
                    .Bind(ref l_Strip.m_SettingsBtn)
            )
            .SetWidth(110f)
            .SetPadding(1)
            .SetSpacing(1.5f)
            .SetBackground(true, new Color(0.04f, 0.07f, 0.13f, 0.30f), true);

            l_Strip.Refresh();
            return l_Strip;
        }

        internal void Refresh()
        {
            m_ModsBtn?.SetText(SMLoc.Pick("Modifiers", "Модификаторы"));
            m_SongsBtn?.SetText(SMLoc.Pick("Quick Songs", "Песни"));
            m_SettingsBtn?.SetText(SMLoc.Pick("Settings", "Настройки"));

            m_ModsBtn?.SetBackgroundColor(m_ActiveMode == SteamMultiplayer.ELeftPanelMode.Modifiers ? s_ActiveBg : s_InactiveBg);
            m_SongsBtn?.SetBackgroundColor(m_ActiveMode == SteamMultiplayer.ELeftPanelMode.QuickSongs ? s_ActiveBg : s_InactiveBg);
            m_SettingsBtn?.SetBackgroundColor(m_ActiveMode == SteamMultiplayer.ELeftPanelMode.Settings ? s_ActiveBg : s_InactiveBg);
        }
    }
}
