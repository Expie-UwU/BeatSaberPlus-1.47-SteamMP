using CP_SDK.XUI;
using System;
using TMPro;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Left-panel settings view for Steam Multiplayer HUD, avatars, spectator comfort, audio, and lobby rules.
    /// </summary>
    internal sealed class LobbySettingsView : CP_SDK.UI.ViewController<LobbySettingsView>
    {
        private XUIToggle m_ShowInGameHUDToggle;
        private XUIToggle m_CompactHUDToggle;
        private XUIToggle m_ShowAvatarsToggle;
        private XUIToggle m_ShowNameTagsToggle;
        private XUIToggle m_ShowPodiumsToggle;
        private XUIToggle m_ShowLeaderCrownToggle;

        private XUIToggle m_ShowSabersInMenuToggle;
        private XUIToggle m_ShowAvatarPopupsToggle;
        private XUIToggle m_ComfortSnapSpectatorToggle;
        private XUIToggle m_EnableSoundCuesToggle;
        private XUIToggle m_AllowClientSongSelectToggle;
        private XUIToggle m_ReplaceOnlineButtonToggle;

        private XUISlider m_MaxPlayersSlider;
        private XUISlider m_HUDScaleSlider;
        private XUISlider m_HUDOpacitySlider;

        private bool m_PreventChanges;

        private static XUIHLayout MakeToggleRow(string p_Label, bool p_Initial, ref XUIToggle p_Bind, Action<bool> p_OnChanged)
            => XUIHLayout.Make(
                XUIVLayout.Make(
                    XUIText.Make(p_Label)
                        .SetAlign(TextAlignmentOptions.MidlineLeft)
                        .SetFontSize(2.75f)
                )
                .SetWidth(33f)
                .SetPadding(0),

                XUIToggle.Make()
                    .SetValue(p_Initial, false)
                    .OnValueChanged(p_OnChanged)
                    .Bind(ref p_Bind)
            )
            .SetWidth(50f)
            .SetPadding(0)
            .SetSpacing(1f);

        private static XUIHLayout MakeSliderRow(
            string p_Label,
            float p_Min,
            float p_Max,
            float p_Increment,
            bool p_IsInteger,
            float p_Initial,
            Func<float, string> p_Formatter,
            ref XUISlider p_Bind,
            Action<float> p_OnChanged)
            => XUIHLayout.Make(
                XUIVLayout.Make(
                    XUIText.Make(p_Label)
                        .SetAlign(TextAlignmentOptions.MidlineLeft)
                        .SetFontSize(2.85f)
                )
                .SetWidth(28f)
                .SetPadding(0),

                XUISlider.Make()
                    .SetMinValue(p_Min)
                    .SetMaxValue(p_Max)
                    .SetIncrements(p_Increment)
                    .SetInteger(p_IsInteger)
                    .SetFormatter(p_Formatter)
                    .SetValue(p_Initial, false)
                    .OnValueChanged(p_OnChanged)
                    .Bind(ref p_Bind)
            )
            .SetWidth(104f)
            .SetPadding(0)
            .SetSpacing(2f);

        protected override sealed void OnViewCreation()
        {
            var l_Cfg = SMConfig.Instance;

            Templates.FullRectLayout(
                XUIHLayout.Make(
                    XUISecondaryButton.Make("< Modifiers", OnBackToModifiersClicked)
                        .SetFontSize(2.8f)
                        .SetWidth(24f)
                        .SetHeight(5.8f),
                    Templates.TitleBar("Multiplayer Settings")
                )
                .SetPadding(0)
                .SetSpacing(2f),

                XUIHLayout.Make(
                    XUIVLayout.Make(
                        MakeToggleRow("In-Game HUD",      l_Cfg.ShowInGameHUD,        ref m_ShowInGameHUDToggle,        _ => OnSettingChanged()),
                        MakeToggleRow("Compact HUD",      l_Cfg.CompactHUD,           ref m_CompactHUDToggle,           _ => OnSettingChanged()),
                        MakeToggleRow("3D Avatars",       l_Cfg.ShowAvatars,          ref m_ShowAvatarsToggle,          _ => OnSettingChanged()),
                        MakeToggleRow("Avatar NameTags",  l_Cfg.ShowNameTags,         ref m_ShowNameTagsToggle,         _ => OnSettingChanged()),
                        MakeToggleRow("3D Podiums",       l_Cfg.ShowPodiums,          ref m_ShowPodiumsToggle,          _ => OnSettingChanged()),
                        MakeToggleRow("Leader Crown",     l_Cfg.ShowLeaderCrown,      ref m_ShowLeaderCrownToggle,      _ => OnSettingChanged())
                    )
                    .SetWidth(53f)
                    .SetPadding(1)
                    .SetSpacing(0.75f),

                    XUIVLayout.Make(
                        MakeToggleRow("Sabers in Menu",   l_Cfg.ShowSabersInMenu,     ref m_ShowSabersInMenuToggle,     _ => OnSettingChanged()),
                        MakeToggleRow("3D FX Popups",     l_Cfg.ShowAvatarPopups,     ref m_ShowAvatarPopupsToggle,     _ => OnSettingChanged()),
                        MakeToggleRow("Spectator Snap",   l_Cfg.ComfortSnapSpectator, ref m_ComfortSnapSpectatorToggle, _ => OnSettingChanged()),
                        MakeToggleRow("Sound Cues",       l_Cfg.EnableSoundCues,      ref m_EnableSoundCuesToggle,      _ => OnSettingChanged()),
                        MakeToggleRow("Client Song Pick", l_Cfg.AllowClientSongSelect,ref m_AllowClientSongSelectToggle,_ => OnSettingChanged()),
                        MakeToggleRow("Online -> SteamMP",l_Cfg.ReplaceOnlineButton,  ref m_ReplaceOnlineButtonToggle,  _ => OnSettingChanged())
                    )
                    .SetWidth(53f)
                    .SetPadding(1)
                    .SetSpacing(0.75f)
                )
                .SetWidth(112f)
                .SetPadding(1)
                .SetSpacing(2f)
                .SetBackground(true, new Color(0.08f, 0.10f, 0.16f, 0.55f), true),

                XUIVLayout.Make(
                    MakeSliderRow(
                        "Max Players",
                        2f, 16f, 1f, true,
                        Mathf.Clamp(l_Cfg.MaxPlayers, 2, 16),
                        v => $"{Mathf.RoundToInt(v)}p",
                        ref m_MaxPlayersSlider,
                        _ => OnSettingChanged()
                    ),
                    MakeSliderRow(
                        "HUD Scale",
                        0.5f, 1.5f, 0.05f, false,
                        Mathf.Clamp(l_Cfg.HUDScale, 0.5f, 1.5f),
                        v => $"{Mathf.RoundToInt(v * 100f)}%",
                        ref m_HUDScaleSlider,
                        _ => OnSettingChanged()
                    ),
                    MakeSliderRow(
                        "HUD Opacity",
                        0.0f, 1.0f, 0.05f, false,
                        Mathf.Clamp01(l_Cfg.HUDOpacity),
                        v => $"{Mathf.RoundToInt(v * 100f)}%",
                        ref m_HUDOpacitySlider,
                        _ => OnSettingChanged()
                    )
                )
                .SetWidth(112f)
                .SetPadding(2)
                .SetSpacing(1.2f)
                .SetBackground(true, new Color(0.08f, 0.10f, 0.16f, 0.55f), true),

                XUIText.Make("HUD, Avatar & Spectator changes apply immediately. Max Players applies to new lobbies.")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(2.5f)
                    .SetColor(new Color(0.8f, 0.85f, 0.95f, 0.85f))
            )
            .SetSpacing(1.2f)
            .SetPadding(2)
            .SetBackground(true, null, true)
            .BuildUI(transform);

            RefreshUI();
        }

        protected override sealed void OnViewActivation()
        {
            RefreshUI();
        }

        protected override sealed void OnViewDeactivation()
        {
            SMConfig.Instance.Save();
        }

        public void RefreshUI()
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                if (m_ShowInGameHUDToggle == null || m_ShowInGameHUDToggle.Element == null)
                    return;

                m_PreventChanges = true;
                try
                {
                    var l_Cfg = SMConfig.Instance;
                    m_ShowInGameHUDToggle.SetValue(l_Cfg.ShowInGameHUD, false);
                    m_CompactHUDToggle?.SetValue(l_Cfg.CompactHUD, false);
                    m_ShowAvatarsToggle?.SetValue(l_Cfg.ShowAvatars, false);
                    m_ShowNameTagsToggle?.SetValue(l_Cfg.ShowNameTags, false);
                    m_ShowPodiumsToggle?.SetValue(l_Cfg.ShowPodiums, false);
                    m_ShowLeaderCrownToggle?.SetValue(l_Cfg.ShowLeaderCrown, false);

                    m_ShowSabersInMenuToggle?.SetValue(l_Cfg.ShowSabersInMenu, false);
                    m_ShowAvatarPopupsToggle?.SetValue(l_Cfg.ShowAvatarPopups, false);
                    m_ComfortSnapSpectatorToggle?.SetValue(l_Cfg.ComfortSnapSpectator, false);
                    m_EnableSoundCuesToggle?.SetValue(l_Cfg.EnableSoundCues, false);
                    m_AllowClientSongSelectToggle?.SetValue(l_Cfg.AllowClientSongSelect, false);
                    m_ReplaceOnlineButtonToggle?.SetValue(l_Cfg.ReplaceOnlineButton, false);

                    m_MaxPlayersSlider?.SetValue(Mathf.Clamp(l_Cfg.MaxPlayers, 2, 16), false);
                    m_HUDScaleSlider?.SetValue(Mathf.Clamp(l_Cfg.HUDScale, 0.5f, 1.5f), false);
                    m_HUDOpacitySlider?.SetValue(Mathf.Clamp01(l_Cfg.HUDOpacity), false);
                }
                finally
                {
                    m_PreventChanges = false;
                }
            });
        }

        private void OnSettingChanged()
        {
            if (m_PreventChanges)
                return;

            var l_Cfg = SMConfig.Instance;
            if (m_ShowInGameHUDToggle?.Element != null)        l_Cfg.ShowInGameHUD        = m_ShowInGameHUDToggle.Element.GetValue();
            if (m_CompactHUDToggle?.Element != null)           l_Cfg.CompactHUD           = m_CompactHUDToggle.Element.GetValue();
            if (m_ShowAvatarsToggle?.Element != null)          l_Cfg.ShowAvatars          = m_ShowAvatarsToggle.Element.GetValue();
            if (m_ShowNameTagsToggle?.Element != null)         l_Cfg.ShowNameTags         = m_ShowNameTagsToggle.Element.GetValue();
            if (m_ShowPodiumsToggle?.Element != null)          l_Cfg.ShowPodiums          = m_ShowPodiumsToggle.Element.GetValue();
            if (m_ShowLeaderCrownToggle?.Element != null)      l_Cfg.ShowLeaderCrown      = m_ShowLeaderCrownToggle.Element.GetValue();

            if (m_ShowSabersInMenuToggle?.Element != null)     l_Cfg.ShowSabersInMenu     = m_ShowSabersInMenuToggle.Element.GetValue();
            if (m_ShowAvatarPopupsToggle?.Element != null)     l_Cfg.ShowAvatarPopups     = m_ShowAvatarPopupsToggle.Element.GetValue();
            if (m_ComfortSnapSpectatorToggle?.Element != null) l_Cfg.ComfortSnapSpectator = m_ComfortSnapSpectatorToggle.Element.GetValue();
            if (m_EnableSoundCuesToggle?.Element != null)      l_Cfg.EnableSoundCues      = m_EnableSoundCuesToggle.Element.GetValue();
            if (m_AllowClientSongSelectToggle?.Element != null)l_Cfg.AllowClientSongSelect= m_AllowClientSongSelectToggle.Element.GetValue();
            if (m_ReplaceOnlineButtonToggle?.Element != null)  l_Cfg.ReplaceOnlineButton  = m_ReplaceOnlineButtonToggle.Element.GetValue();

            if (m_MaxPlayersSlider?.Element != null)           l_Cfg.MaxPlayers           = Mathf.Clamp(Mathf.RoundToInt(m_MaxPlayersSlider.Element.GetValue()), 2, 16);
            if (m_HUDScaleSlider?.Element != null)             l_Cfg.HUDScale             = Mathf.Clamp(m_HUDScaleSlider.Element.GetValue(), 0.5f, 1.5f);
            if (m_HUDOpacitySlider?.Element != null)           l_Cfg.HUDOpacity           = Mathf.Clamp01(m_HUDOpacitySlider.Element.GetValue());

            l_Cfg.Save();
            SteamMultiplayer.Instance?.ApplyHUDSettings();
            Patches.MainMenuIntegrationHelper.RefreshOnlineButtonLabel();
        }

        private void OnBackToModifiersClicked()
            => SteamMultiplayer.Instance?.SetLeftPanelMode(SteamMultiplayer.ELeftPanelMode.Modifiers);
    }
}
