using ChatPlexMod_SteamMultiplayer.Core;
using ChatPlexMod_SteamMultiplayer.UI.Toolkit;
using System;
using TMPro;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Left-panel settings view with unified top tabs, EN/RU switcher, HUD, avatars, spectator comfort, and audio rules.
    /// </summary>
    internal sealed class LobbySettingsView : SteamMPViewController
    {
        private static readonly Color s_ActiveBg   = new Color(0.10f, 0.56f, 0.96f, 1.0f);
        private static readonly Color s_InactiveBg = new Color(0.16f, 0.19f, 0.26f, 0.92f);

        private LeftPanelTabsStrip m_Tabs;

        private UIText m_LangLabelText;
        private UISecondaryButton m_LangEnBtn;
        private UISecondaryButton m_LangRuBtn;

        private UIText m_ShowInGameHUDLabel;
        private UIText m_CompactHUDLabel;
        private UIText m_ShowAvatarsLabel;
        private UIText m_ShowNameTagsLabel;
        private UIText m_ShowPodiumsLabel;
        private UIText m_ShowLeaderCrownLabel;
        private UIText m_ShowRemoteTrailsLabel;

        private UIText m_ShowSabersInMenuLabel;
        private UIText m_ShowAvatarPopupsLabel;
        private UIText m_ComfortSnapLabel;
        private UIText m_SoundCuesLabel;
        private UIText m_ClientSongPickLabel;
        private UIText m_ReplaceOnlineLabel;
        private UIText m_UseRealSabersLabel;

        private UIText m_MaxPlayersLabel;
        private UIText m_HUDScaleLabel;
        private UIText m_HUDOpacityLabel;
        private UIText m_FooterText;

        private UIToggle m_ShowInGameHUDToggle;
        private UIToggle m_CompactHUDToggle;
        private UIToggle m_ShowAvatarsToggle;
        private UIToggle m_ShowNameTagsToggle;
        private UIToggle m_ShowPodiumsToggle;
        private UIToggle m_ShowLeaderCrownToggle;
        private UIToggle m_ShowRemoteTrailsToggle;

        private UIToggle m_ShowSabersInMenuToggle;
        private UIToggle m_ShowAvatarPopupsToggle;
        private UIToggle m_ComfortSnapSpectatorToggle;
        private UIToggle m_EnableSoundCuesToggle;
        private UIToggle m_AllowClientSongSelectToggle;
        private UIToggle m_ReplaceOnlineButtonToggle;
        private UIToggle m_UseRealSabersToggle;

        private UISlider m_MaxPlayersSlider;
        private UISlider m_HUDScaleSlider;
        private UISlider m_HUDOpacitySlider;

        private bool m_PreventChanges;

        private static UIHLayout MakeToggleRow(
            string p_Label,
            bool p_Initial,
            ref UIText p_LabelBind,
            ref UIToggle p_Bind,
            Action<bool> p_OnChanged)
            => UIHLayout.Make(
                UIVLayout.Make(
                    UIText.Make(p_Label)
                        .SetAlign(TextAlignmentOptions.MidlineLeft)
                        .SetFontSize(2.65f)
                        .Bind(ref p_LabelBind)
                )
                .SetWidth(33f)
                .SetPadding(0),

                UIToggle.Make()
                    .SetValue(p_Initial, false)
                    .OnValueChanged(p_OnChanged)
                    .Bind(ref p_Bind)
            )
            .SetWidth(50f)
            .SetPadding(0)
            .SetSpacing(1f);

        private static UIHLayout MakeSliderRow(
            string p_Label,
            float p_Min,
            float p_Max,
            float p_Increment,
            bool p_IsInteger,
            float p_Initial,
            Func<float, string> p_Formatter,
            ref UIText p_LabelBind,
            ref UISlider p_Bind,
            Action<float> p_OnChanged)
            => UIHLayout.Make(
                UIVLayout.Make(
                    UIText.Make(p_Label)
                        .SetAlign(TextAlignmentOptions.MidlineLeft)
                        .SetFontSize(2.7f)
                        .Bind(ref p_LabelBind)
                )
                .SetWidth(30f)
                .SetPadding(0),

                UISlider.Make()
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
            m_Tabs = LeftPanelTabsStrip.Build(SteamMultiplayer.ELeftPanelMode.Settings, out var l_TabsLayout);

            UITemplates.FullRectLayout(
                l_TabsLayout,

                UIHLayout.Make(
                    UIVLayout.Make(
                        UIText.Make("Language / Язык")
                            .SetAlign(TextAlignmentOptions.MidlineLeft)
                            .SetFontSize(2.75f)
                            .Bind(ref m_LangLabelText)
                    )
                    .SetWidth(54f)
                    .SetPadding(0),

                    UISecondaryButton.Make("English", () => SMLoc.SetLanguage("en"))
                        .SetFontSize(2.6f)
                        .SetWidth(24f)
                        .SetHeight(4.8f)
                        .Bind(ref m_LangEnBtn),

                    UISecondaryButton.Make("Русский", () => SMLoc.SetLanguage("ru"))
                        .SetFontSize(2.6f)
                        .SetWidth(24f)
                        .SetHeight(4.8f)
                        .Bind(ref m_LangRuBtn)
                )
                .SetWidth(110f)
                .SetPadding(1)
                .SetSpacing(2f)
                .SetBackground(true, new Color(0.08f, 0.12f, 0.22f, 0.72f), true),

                UIHLayout.Make(
                    UIVLayout.Make(
                        MakeToggleRow("In-Game HUD",      l_Cfg.ShowInGameHUD,        ref m_ShowInGameHUDLabel,    ref m_ShowInGameHUDToggle,        _ => OnSettingChanged()),
                        MakeToggleRow("Compact HUD",      l_Cfg.CompactHUD,           ref m_CompactHUDLabel,       ref m_CompactHUDToggle,           _ => OnSettingChanged()),
                        MakeToggleRow("3D Avatars",       l_Cfg.ShowAvatars,          ref m_ShowAvatarsLabel,      ref m_ShowAvatarsToggle,          _ => OnSettingChanged()),
                        MakeToggleRow("Avatar NameTags",  l_Cfg.ShowNameTags,         ref m_ShowNameTagsLabel,     ref m_ShowNameTagsToggle,         _ => OnSettingChanged()),
                        MakeToggleRow("3D Podiums",       l_Cfg.ShowPodiums,          ref m_ShowPodiumsLabel,      ref m_ShowPodiumsToggle,          _ => OnSettingChanged()),
                        MakeToggleRow("Leader Crown",     l_Cfg.ShowLeaderCrown,      ref m_ShowLeaderCrownLabel,  ref m_ShowLeaderCrownToggle,      _ => OnSettingChanged()),
                        MakeToggleRow("Remote Trails",    l_Cfg.ShowRemoteSaberTrails,ref m_ShowRemoteTrailsLabel, ref m_ShowRemoteTrailsToggle,     _ => OnSettingChanged())
                    )
                    .SetWidth(52f)
                    .SetPadding(0)
                    .SetSpacing(0.2f),

                    UIVLayout.Make(
                        MakeToggleRow("Sabers in Menu",   l_Cfg.ShowSabersInMenu,     ref m_ShowSabersInMenuLabel, ref m_ShowSabersInMenuToggle,     _ => OnSettingChanged()),
                        MakeToggleRow("3D FX Popups",     l_Cfg.ShowAvatarPopups,     ref m_ShowAvatarPopupsLabel, ref m_ShowAvatarPopupsToggle,     _ => OnSettingChanged()),
                        MakeToggleRow("Spectator Snap",   l_Cfg.ComfortSnapSpectator, ref m_ComfortSnapLabel,      ref m_ComfortSnapSpectatorToggle, _ => OnSettingChanged()),
                        MakeToggleRow("Sound Cues",       l_Cfg.EnableSoundCues,      ref m_SoundCuesLabel,        ref m_EnableSoundCuesToggle,      _ => OnSettingChanged()),
                        MakeToggleRow("Client Song Pick", l_Cfg.AllowClientSongSelect,ref m_ClientSongPickLabel,   ref m_AllowClientSongSelectToggle,_ => OnSettingChanged()),
                        MakeToggleRow("Online -> SteamMP",l_Cfg.ReplaceOnlineButton,  ref m_ReplaceOnlineLabel,    ref m_ReplaceOnlineButtonToggle,  _ => OnSettingChanged()),
                        MakeToggleRow("Real Sabers",      l_Cfg.UseRealSaberModels,   ref m_UseRealSabersLabel,    ref m_UseRealSabersToggle,        _ => OnSettingChanged())
                    )
                    .SetWidth(52f)
                    .SetPadding(0)
                    .SetSpacing(0.2f)
                )
                .SetWidth(110f)
                .SetPadding(1)
                .SetSpacing(1.5f)
                .SetBackground(true, new Color(0.08f, 0.11f, 0.19f, 0.65f), true),

                UIVLayout.Make(
                    MakeSliderRow(
                        "Max Players",
                        2f, 16f, 1f, true,
                        Mathf.Clamp(l_Cfg.MaxPlayers, 2, 16),
                        v => $"{Mathf.RoundToInt(v)}p",
                        ref m_MaxPlayersLabel,
                        ref m_MaxPlayersSlider,
                        _ => OnSettingChanged()
                    ),
                    MakeSliderRow(
                        "HUD Scale",
                        0.5f, 1.5f, 0.05f, false,
                        Mathf.Clamp(l_Cfg.HUDScale, 0.5f, 1.5f),
                        v => $"{Mathf.RoundToInt(v * 100f)}%",
                        ref m_HUDScaleLabel,
                        ref m_HUDScaleSlider,
                        _ => OnSettingChanged()
                    ),
                    MakeSliderRow(
                        "HUD Opacity",
                        0.0f, 1.0f, 0.05f, false,
                        Mathf.Clamp01(l_Cfg.HUDOpacity),
                        v => $"{Mathf.RoundToInt(v * 100f)}%",
                        ref m_HUDOpacityLabel,
                        ref m_HUDOpacitySlider,
                        _ => OnSettingChanged()
                    )
                )
                .SetWidth(110f)
                .SetPadding(1)
                .SetSpacing(0.45f)
                .SetBackground(true, new Color(0.08f, 0.11f, 0.19f, 0.65f), true),

                UIText.Make("")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(2.35f)
                    .SetHeight(3.4f)
                    .SetColor(new Color(0.8f, 0.85f, 0.95f, 0.85f))
                    .Bind(ref m_FooterText)
            )
            .SetSpacing(0.55f)
            .SetPadding(1)
            .SetBackground(true, new Color(0.05f, 0.08f, 0.14f, 0.72f), true)
            .BuildUI(transform);

            SMLoc.OnLanguageChanged += RefreshUI;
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

        protected override sealed void OnViewDestruction()
        {
            SMLoc.OnLanguageChanged -= RefreshUI;
        }

        public void RefreshUI()
        {
            MainThreadDispatcher.Enqueue(() =>
            {
                if (m_ShowInGameHUDToggle == null || m_ShowInGameHUDToggle.Element == null)
                    return;

                m_Tabs?.Refresh();

                bool l_IsRu = SMLoc.IsRu;
                m_LangLabelText?.SetText(SMLoc.Pick("Language", "Язык интерфейса"));
                m_LangEnBtn?.SetBackgroundColor(!l_IsRu ? s_ActiveBg : s_InactiveBg);
                m_LangRuBtn?.SetBackgroundColor(l_IsRu ? s_ActiveBg : s_InactiveBg);

                m_ShowInGameHUDLabel?.SetText(SMLoc.Pick("In-Game HUD", "HUD в игре"));
                m_CompactHUDLabel?.SetText(SMLoc.Pick("Compact HUD", "Компакт. HUD"));
                m_ShowAvatarsLabel?.SetText(SMLoc.Pick("3D Avatars", "3D-аватары"));
                m_ShowNameTagsLabel?.SetText(SMLoc.Pick("NameTags", "Имена над гол."));
                m_ShowPodiumsLabel?.SetText(SMLoc.Pick("3D Podiums", "3D-подиумы"));
                m_ShowLeaderCrownLabel?.SetText(SMLoc.Pick("Leader Crown", "Корона лидера"));
                m_ShowRemoteTrailsLabel?.SetText(SMLoc.Pick("Remote Trails", "Трейлы других"));

                m_ShowSabersInMenuLabel?.SetText(SMLoc.Pick("Sabers in Menu", "Мечи в меню"));
                m_ShowAvatarPopupsLabel?.SetText(SMLoc.Pick("3D FX Popups", "3D-попапы"));
                m_ComfortSnapLabel?.SetText(SMLoc.Pick("Spectator Snap", "Резк. камера"));
                m_SoundCuesLabel?.SetText(SMLoc.Pick("Sound Cues", "Звуки лобби"));
                m_ClientSongPickLabel?.SetText(SMLoc.Pick("Client Song Pick", "Выбор гостями"));
                m_ReplaceOnlineLabel?.SetText(SMLoc.Pick("Online -> SteamMP", "Online в SteamMP"));
                m_UseRealSabersLabel?.SetText(SMLoc.Pick("Real Sabers", "Реальные мечи"));

                m_MaxPlayersLabel?.SetText(SMLoc.Pick("Max Players", "Макс. игроков"));
                m_HUDScaleLabel?.SetText(SMLoc.Pick("HUD Scale", "Масштаб HUD"));
                m_HUDOpacityLabel?.SetText(SMLoc.Pick("HUD Opacity", "Прозрачность"));
                m_FooterText?.SetText(SMLoc.Pick(
                    "HUD, Avatar & Spectator apply live. Max Players applies to new lobbies.",
                    "HUD, аватары и камера применяются сразу. Лимит игроков - для новых лобби."));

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
                    m_ShowRemoteTrailsToggle?.SetValue(l_Cfg.ShowRemoteSaberTrails, false);

                    m_ShowSabersInMenuToggle?.SetValue(l_Cfg.ShowSabersInMenu, false);
                    m_ShowAvatarPopupsToggle?.SetValue(l_Cfg.ShowAvatarPopups, false);
                    m_ComfortSnapSpectatorToggle?.SetValue(l_Cfg.ComfortSnapSpectator, false);
                    m_EnableSoundCuesToggle?.SetValue(l_Cfg.EnableSoundCues, false);
                    m_AllowClientSongSelectToggle?.SetValue(l_Cfg.AllowClientSongSelect, false);
                    m_ReplaceOnlineButtonToggle?.SetValue(l_Cfg.ReplaceOnlineButton, false);
                    m_UseRealSabersToggle?.SetValue(l_Cfg.UseRealSaberModels, false);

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
            if (m_ShowInGameHUDToggle?.Element != null)         l_Cfg.ShowInGameHUD         = m_ShowInGameHUDToggle.Element.GetValue();
            if (m_CompactHUDToggle?.Element != null)            l_Cfg.CompactHUD            = m_CompactHUDToggle.Element.GetValue();
            if (m_ShowAvatarsToggle?.Element != null)           l_Cfg.ShowAvatars           = m_ShowAvatarsToggle.Element.GetValue();
            if (m_ShowNameTagsToggle?.Element != null)          l_Cfg.ShowNameTags          = m_ShowNameTagsToggle.Element.GetValue();
            if (m_ShowPodiumsToggle?.Element != null)           l_Cfg.ShowPodiums           = m_ShowPodiumsToggle.Element.GetValue();
            if (m_ShowLeaderCrownToggle?.Element != null)       l_Cfg.ShowLeaderCrown       = m_ShowLeaderCrownToggle.Element.GetValue();
            if (m_ShowRemoteTrailsToggle?.Element != null)      l_Cfg.ShowRemoteSaberTrails = m_ShowRemoteTrailsToggle.Element.GetValue();

            if (m_ShowSabersInMenuToggle?.Element != null)      l_Cfg.ShowSabersInMenu      = m_ShowSabersInMenuToggle.Element.GetValue();
            if (m_ShowAvatarPopupsToggle?.Element != null)      l_Cfg.ShowAvatarPopups      = m_ShowAvatarPopupsToggle.Element.GetValue();
            if (m_ComfortSnapSpectatorToggle?.Element != null)  l_Cfg.ComfortSnapSpectator  = m_ComfortSnapSpectatorToggle.Element.GetValue();
            if (m_EnableSoundCuesToggle?.Element != null)       l_Cfg.EnableSoundCues       = m_EnableSoundCuesToggle.Element.GetValue();
            if (m_AllowClientSongSelectToggle?.Element != null) l_Cfg.AllowClientSongSelect = m_AllowClientSongSelectToggle.Element.GetValue();
            if (m_ReplaceOnlineButtonToggle?.Element != null)   l_Cfg.ReplaceOnlineButton   = m_ReplaceOnlineButtonToggle.Element.GetValue();
            if (m_UseRealSabersToggle?.Element != null)         l_Cfg.UseRealSaberModels    = m_UseRealSabersToggle.Element.GetValue();

            if (m_MaxPlayersSlider?.Element != null)            l_Cfg.MaxPlayers            = Mathf.Clamp(Mathf.RoundToInt(m_MaxPlayersSlider.Element.GetValue()), 2, 16);
            if (m_HUDScaleSlider?.Element != null)              l_Cfg.HUDScale              = Mathf.Clamp(m_HUDScaleSlider.Element.GetValue(), 0.5f, 1.5f);
            if (m_HUDOpacitySlider?.Element != null)            l_Cfg.HUDOpacity            = Mathf.Clamp01(m_HUDOpacitySlider.Element.GetValue());

            l_Cfg.Save();
            SteamMultiplayer.Instance?.ApplyHUDSettings();
            Patches.MainMenuIntegrationHelper.RefreshOnlineButtonLabel();
        }
    }
}
