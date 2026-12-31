using CP_SDK.XUI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Left-panel modifiers selector using a fixed 3x5 GridLayoutGroup and original Beat Saber icons.
    /// </summary>
    internal sealed class LobbyModifiersView : CP_SDK.UI.ViewController<LobbyModifiersView>
    {
        private static readonly Color s_ActivePosBg = new Color(0.08f, 0.52f, 0.34f, 1.0f);
        private static readonly Color s_ActiveNegBg = new Color(0.68f, 0.40f, 0.08f, 1.0f);
        private static readonly Color s_ActiveNeuBg = new Color(0.10f, 0.54f, 0.94f, 1.0f);
        private static readonly Color s_InactiveBg  = new Color(0.16f, 0.19f, 0.26f, 0.92f);

        private LeftPanelTabsStrip m_Tabs;
        private XUIText m_ScoreInfoText;
        private XUIText m_HintText;

        private XUISecondaryButton m_NoFailBtn;
        private XUISecondaryButton m_OneLifeBtn;
        private XUISecondaryButton m_FourLivesBtn;

        private XUISecondaryButton m_NoBombsBtn;
        private XUISecondaryButton m_NoWallsBtn;
        private XUISecondaryButton m_NoArrowsBtn;

        private XUISecondaryButton m_GhostBtn;
        private XUISecondaryButton m_DisappearBtn;
        private XUISecondaryButton m_SmallNotesBtn;

        private XUISecondaryButton m_ProModeBtn;
        private XUISecondaryButton m_StrictAnglesBtn;
        private XUISecondaryButton m_ZenModeBtn;

        private XUISecondaryButton m_SlowerBtn;
        private XUISecondaryButton m_FasterBtn;
        private XUISecondaryButton m_SuperFastBtn;

        private XUISecondaryButton m_FreeDiffBtn;
        private XUISecondaryButton m_FreeModsBtn;
        private XUISecondaryButton m_ResetBtn;

        private static readonly Dictionary<string, Sprite> s_Icons = new Dictionary<string, Sprite>();
        private static bool s_IconsLoaded = false;

        private static readonly string[] s_ModifierFieldNames = new[]
        {
            "_noFailOn0Energy", "_instaFail", "_batteryEnergy",
            "_noBombs", "_noObstacles", "_noArrows",
            "_ghostNotes", "_disappearingArrows", "_smallCubes",
            "_proMode", "_strictAngles", "_zenMode",
            "_slowerSong", "_fasterSong", "_superFastSong"
        };

        private static void EnsureIconsLoaded()
        {
            if (s_IconsLoaded)
                return;

            try
            {
                var l_Model = Resources.FindObjectsOfTypeAll<GameplayModifiersModelSO>().FirstOrDefault();
                if (l_Model == null)
                    return;

                var l_Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                foreach (var l_FieldName in s_ModifierFieldNames)
                {
                    var l_Field = typeof(GameplayModifiersModelSO).GetField(l_FieldName, l_Flags);
                    if (l_Field?.GetValue(l_Model) is GameplayModifierParamsSO l_Params && l_Params.icon != null)
                        s_Icons[l_FieldName] = l_Params.icon;
                }

                if (s_Icons.Count > 0)
                    s_IconsLoaded = true;
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[LobbyModifiersView.EnsureIconsLoaded] {l_Ex.Message}");
            }
        }

        private static void ApplyIconLayout(CP_SDK.UI.Components.CSecondaryButton p_Btn, string p_FieldKey)
        {
            if (p_Btn == null)
                return;

            EnsureIconsLoaded();

            if (s_Icons.TryGetValue(p_FieldKey, out var l_Sprite) && l_Sprite != null && p_Btn.IconImageC != null)
            {
                p_Btn.SetIconSprite(l_Sprite);
                var l_IconLE = p_Btn.IconImageC.GetComponent<LayoutElement>() ?? p_Btn.IconImageC.gameObject.AddComponent<LayoutElement>();
                l_IconLE.ignoreLayout = true;

                var l_IconRT = p_Btn.IconImageC.rectTransform;
                l_IconRT.anchorMin = new Vector2(0.05f, 0.16f);
                l_IconRT.anchorMax = new Vector2(0.25f, 0.84f);
                l_IconRT.offsetMin = Vector2.zero;
                l_IconRT.offsetMax = Vector2.zero;
                p_Btn.IconImageC.preserveAspect = true;
                p_Btn.IconImageC.color = Color.white;

                p_Btn.TextC?.SetMargins(9.0f, 0f, 1.0f, 0f);
                p_Btn.TextC?.SetAlign(TextAlignmentOptions.MidlineLeft);
            }
            else
            {
                p_Btn.TextC?.SetMargins(1.5f, 0f, 1.5f, 0f);
                p_Btn.TextC?.SetAlign(TextAlignmentOptions.Center);
            }
        }

        private static XUISecondaryButton MakeModBtn(string p_FieldKey, string p_Label, Action p_OnClick, ref XUISecondaryButton p_Bind)
            => XUISecondaryButton.Make(p_Label, p_OnClick)
                .SetFontSize(2.55f)
                .SetWidth(33f)
                .SetHeight(7.8f)
                .OnReady(x => ApplyIconLayout(x, p_FieldKey))
                .Bind(ref p_Bind);

        protected override sealed void OnViewCreation()
        {
            EnsureIconsLoaded();
            m_Tabs = LeftPanelTabsStrip.Build(SteamMultiplayer.ELeftPanelMode.Modifiers, out var l_TabsLayout);

            Templates.FullRectLayout(
                l_TabsLayout,

                XUIText.Make("Total Score <b><color=#55CCFF>100%</color></b>   |   Max Rank <b><color=#55CCFF>SS</color></b>")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(3.15f)
                    .Bind(ref m_ScoreInfoText),

                XUIGLayout.Make(
                    MakeModBtn("_noFailOn0Energy", "No Fail\n+0% / -50%", () => ToggleModifier(m =>
                    {
                        m.NoFail = !m.NoFail;
                        if (m.NoFail) { m.InstaFail = false; m.BatteryLives = false; }
                    }), ref m_NoFailBtn),
                    MakeModBtn("_instaFail", "1 Life\n0%", () => ToggleModifier(m =>
                    {
                        m.InstaFail = !m.InstaFail;
                        if (m.InstaFail) { m.NoFail = false; m.BatteryLives = false; }
                    }), ref m_OneLifeBtn),
                    MakeModBtn("_batteryEnergy", "4 Lives\n0%", () => ToggleModifier(m =>
                    {
                        m.BatteryLives = !m.BatteryLives;
                        if (m.BatteryLives) { m.NoFail = false; m.InstaFail = false; }
                    }), ref m_FourLivesBtn),

                    MakeModBtn("_noBombs", "No Bombs\n-10%", () => ToggleModifier(m => m.NoBombs = !m.NoBombs), ref m_NoBombsBtn),
                    MakeModBtn("_noObstacles", "No Walls\n-5%", () => ToggleModifier(m => m.NoObstacles = !m.NoObstacles), ref m_NoWallsBtn),
                    MakeModBtn("_noArrows", "No Arrows\n-30%", () => ToggleModifier(m =>
                    {
                        m.NoArrows = !m.NoArrows;
                        if (m.NoArrows) m.StrictAngles = false;
                    }), ref m_NoArrowsBtn),

                    MakeModBtn("_ghostNotes", "Ghost Notes\n+11%", () => ToggleModifier(m =>
                    {
                        m.GhostNotes = !m.GhostNotes;
                        if (m.GhostNotes) m.DisappearingArrows = false;
                    }), ref m_GhostBtn),
                    MakeModBtn("_disappearingArrows", "Disappear\n+7%", () => ToggleModifier(m =>
                    {
                        m.DisappearingArrows = !m.DisappearingArrows;
                        if (m.DisappearingArrows) m.GhostNotes = false;
                    }), ref m_DisappearBtn),
                    MakeModBtn("_smallCubes", "Small Notes\n0%", () => ToggleModifier(m => m.SmallCubes = !m.SmallCubes), ref m_SmallNotesBtn),

                    MakeModBtn("_proMode", "Pro Mode\n0%", () => ToggleModifier(m => m.ProMode = !m.ProMode), ref m_ProModeBtn),
                    MakeModBtn("_strictAngles", "Strict Angles\n0%", () => ToggleModifier(m =>
                    {
                        m.StrictAngles = !m.StrictAngles;
                        if (m.StrictAngles) m.NoArrows = false;
                    }), ref m_StrictAnglesBtn),
                    MakeModBtn("_zenMode", "Zen Mode\n-100%", () => ToggleModifier(m => m.ZenMode = !m.ZenMode), ref m_ZenModeBtn),

                    MakeModBtn("_slowerSong", "Slower Song\n-30%", () => ToggleSpeedModifier(2), ref m_SlowerBtn),
                    MakeModBtn("_fasterSong", "Faster Song\n+8%", () => ToggleSpeedModifier(1), ref m_FasterBtn),
                    MakeModBtn("_superFastSong", "Super Fast\n+10%", () => ToggleSpeedModifier(3), ref m_SuperFastBtn)
                )
                .SetCellSize(new Vector2(35.0f, 7.6f))
                .SetChildAlign(TextAnchor.UpperCenter)
                .SetConstraint(GridLayoutGroup.Constraint.FixedColumnCount)
                .SetConstraintCount(3)
                .SetSpacing(new Vector2(1.5f, 1.0f))
                .SetWidth(110f)
                .SetHeight(43f),

                XUIHLayout.Make(
                    XUISecondaryButton.Make("Free Diff: OFF", OnToggleFreeDiffClicked)
                        .SetFontSize(2.45f)
                        .SetWidth(35f)
                        .SetHeight(5.6f)
                        .Bind(ref m_FreeDiffBtn),

                    XUISecondaryButton.Make("Free Mods: OFF", OnToggleFreeModsClicked)
                        .SetFontSize(2.45f)
                        .SetWidth(35f)
                        .SetHeight(5.6f)
                        .Bind(ref m_FreeModsBtn),

                    XUISecondaryButton.Make("Reset", () => ToggleModifier(_ => { }, resetAll: true))
                        .SetFontSize(2.45f)
                        .SetWidth(32f)
                        .SetHeight(5.6f)
                        .Bind(ref m_ResetBtn)
                )
                .SetPadding(0)
                .SetSpacing(1.5f),

                XUIText.Make("Host controls shared modifiers.")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(2.55f)
                    .SetColor(new Color(0.8f, 0.85f, 0.95f, 0.85f))
                    .Bind(ref m_HintText)
            )
            .SetSpacing(1.0f)
            .SetPadding(2)
            .SetBackground(true, new Color(0.05f, 0.08f, 0.14f, 0.72f), true)
            .BuildUI(transform);

            SMLoc.OnLanguageChanged += RefreshUI;
            RefreshUI();
        }

        protected override sealed void OnViewActivation()
        {
            RefreshUI();
        }

        protected override sealed void OnViewDestruction()
        {
            SMLoc.OnLanguageChanged -= RefreshUI;
        }

        private void OnToggleFreeDiffClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby || !l_Lobby.IsHost)
                return;

            l_Lobby.SetFreeDifficulty(!l_Lobby.FreeDifficulty);
        }

        private void OnToggleFreeModsClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby || !l_Lobby.IsHost)
                return;

            l_Lobby.SetFreeModifiers(!l_Lobby.FreeModifiers);
        }

        private void ToggleSpeedModifier(int p_TargetSpeed)
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby || !l_Lobby.IsHost)
                return;

            var l_Next = l_Lobby.Modifiers.Clone();
            l_Next.SongSpeed = (l_Next.SongSpeed == p_TargetSpeed) ? 0 : p_TargetSpeed;
            l_Lobby.SetModifiers(l_Next);
        }

        private void ToggleModifier(Action<Network.RoomModifiers> p_Mutate, bool resetAll = false)
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby)
                return;

            if (l_Lobby.FreeModifiers)
            {
                var l_Next = resetAll ? new Network.RoomModifiers() : l_Lobby.GetEffectiveLocalModifiers();
                if (!resetAll)
                    p_Mutate(l_Next);

                l_Lobby.SetLocalModifiers(l_Next);
                return;
            }

            if (!l_Lobby.IsHost)
                return;

            var l_RoomNext = resetAll ? new Network.RoomModifiers() : l_Lobby.Modifiers.Clone();
            if (!resetAll)
                p_Mutate(l_RoomNext);

            l_Lobby.SetModifiers(l_RoomNext);
        }

        private static void UpdateTile(XUISecondaryButton p_Btn, string p_FieldKey, bool p_Interactable, bool p_Active, Color p_ActiveColor)
        {
            if (p_Btn == null)
                return;

            if (p_Btn.Element != null && p_Btn.Element.IconImageC != null && !p_Btn.Element.IconImageC.gameObject.activeSelf)
                ApplyIconLayout(p_Btn.Element, p_FieldKey);

            p_Btn.SetInteractable(p_Interactable);
            p_Btn.SetBackgroundColor(p_Active ? p_ActiveColor : s_InactiveBg);
        }

        public void RefreshUI()
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                if (m_ScoreInfoText == null || m_ScoreInfoText.Element == null)
                    return;

                EnsureIconsLoaded();
                m_Tabs?.Refresh();

                var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
                bool l_InLobby = l_Lobby != null && l_Lobby.IsInLobby;
                bool l_IsHost = l_InLobby && l_Lobby.IsHost;
                bool l_FreeMods = l_InLobby && l_Lobby.FreeModifiers;
                bool l_CanEditMods = l_IsHost || l_FreeMods;
                var l_Mods = l_Lobby != null ? l_Lobby.GetEffectiveLocalModifiers() : new Network.RoomModifiers();

                int l_Pct = l_Mods.GetTotalScorePercent();
                string l_Rank = l_Mods.GetMaxRank();
                string l_Color = l_Pct > 100 ? "#55FF88" : (l_Pct < 100 ? "#FFAA55" : "#55CCFF");
                m_ScoreInfoText.SetText($"{SMLoc.Pick("Total Score", "Множитель")} <b><color={l_Color}>{l_Pct}%</color></b>   |   {SMLoc.Pick("Max Rank", "Макс. ранг")} <b><color={l_Color}>{l_Rank}</color></b>");

                UpdateTile(m_NoFailBtn,       "_noFailOn0Energy",    l_CanEditMods, l_Mods.NoFail,             s_ActiveNeuBg);
                UpdateTile(m_OneLifeBtn,      "_instaFail",          l_CanEditMods, l_Mods.InstaFail,          s_ActiveNeuBg);
                UpdateTile(m_FourLivesBtn,    "_batteryEnergy",      l_CanEditMods, l_Mods.BatteryLives,       s_ActiveNeuBg);

                UpdateTile(m_NoBombsBtn,      "_noBombs",            l_CanEditMods, l_Mods.NoBombs,            s_ActiveNegBg);
                UpdateTile(m_NoWallsBtn,      "_noObstacles",        l_CanEditMods, l_Mods.NoObstacles,        s_ActiveNegBg);
                UpdateTile(m_NoArrowsBtn,     "_noArrows",           l_CanEditMods, l_Mods.NoArrows,           s_ActiveNegBg);

                UpdateTile(m_GhostBtn,        "_ghostNotes",         l_CanEditMods, l_Mods.GhostNotes,         s_ActivePosBg);
                UpdateTile(m_DisappearBtn,    "_disappearingArrows", l_CanEditMods, l_Mods.DisappearingArrows, s_ActivePosBg);
                UpdateTile(m_SmallNotesBtn,   "_smallCubes",         l_CanEditMods, l_Mods.SmallCubes,         s_ActiveNeuBg);

                UpdateTile(m_ProModeBtn,      "_proMode",            l_CanEditMods, l_Mods.ProMode,            s_ActiveNeuBg);
                UpdateTile(m_StrictAnglesBtn, "_strictAngles",       l_CanEditMods, l_Mods.StrictAngles,       s_ActiveNeuBg);
                UpdateTile(m_ZenModeBtn,      "_zenMode",            l_CanEditMods, l_Mods.ZenMode,            s_ActiveNegBg);

                // Song speed always stays synced to the lobby host
                UpdateTile(m_SlowerBtn,       "_slowerSong",         l_IsHost,      l_Mods.SongSpeed == 2,     s_ActiveNegBg);
                UpdateTile(m_FasterBtn,       "_fasterSong",         l_IsHost,      l_Mods.SongSpeed == 1,     s_ActivePosBg);
                UpdateTile(m_SuperFastBtn,    "_superFastSong",      l_IsHost,      l_Mods.SongSpeed == 3,     s_ActivePosBg);

                bool l_FreeDiff = l_Lobby != null && l_Lobby.FreeDifficulty;
                if (m_FreeDiffBtn != null)
                {
                    m_FreeDiffBtn.SetText(l_FreeDiff
                        ? SMLoc.Pick("Free Diff: ON", "Своя сложн.: ВКЛ")
                        : SMLoc.Pick("Free Diff: OFF", "Своя сложн.: ВЫКЛ"));
                    m_FreeDiffBtn.SetInteractable(l_IsHost);
                    m_FreeDiffBtn.SetBackgroundColor(l_FreeDiff ? s_ActivePosBg : s_InactiveBg);
                }

                if (m_FreeModsBtn != null)
                {
                    m_FreeModsBtn.SetText(l_FreeMods
                        ? SMLoc.Pick("Free Mods: ON", "Свои моды: ВКЛ")
                        : SMLoc.Pick("Free Mods: OFF", "Свои моды: ВЫКЛ"));
                    m_FreeModsBtn.SetInteractable(l_IsHost);
                    m_FreeModsBtn.SetBackgroundColor(l_FreeMods ? s_ActivePosBg : s_InactiveBg);
                }

                if (m_ResetBtn != null)
                {
                    m_ResetBtn.SetText(SMLoc.Pick("Reset", "Сбросить"));
                    m_ResetBtn.SetInteractable(l_CanEditMods);
                }

                if (!l_InLobby)
                    m_HintText?.SetText(SMLoc.Pick(
                        "Create or join a lobby to configure shared modifiers.",
                        "Создайте или войдите в лобби для настройки модификаторов."));
                else if (l_FreeMods)
                    m_HintText?.SetText(l_IsHost
                        ? SMLoc.Pick("Free Mods ON: each player picks own mods (speed stays synced to host).", "Свои моды ВКЛ: каждый выбирает моды сам (скорость от хоста).")
                        : SMLoc.Pick("Free Mods ON: pick your own modifiers (song speed stays synced).", "Свои моды ВКЛ: выберите свои моды (скорость песни от хоста)."));
                else if (l_IsHost)
                    m_HintText?.SetText(l_FreeDiff
                        ? SMLoc.Pick("Host controls modifiers. Free Diff ON: players pick own diff.", "Хост управляет модами. Своя сложность включена.")
                        : SMLoc.Pick("Host controls modifiers, Free Diff & Free Mods.", "Хост управляет модами, сложностью и режимом модов."));
                else
                    m_HintText?.SetText(l_FreeDiff
                        ? SMLoc.Pick("Free Diff ON: pick your own difficulty in Lobby.", "Своя сложность ВКЛ: выберите сложность в лобби.")
                        : SMLoc.Pick("Host controls room modifiers.", "Хост управляет модификаторами комнаты."));
            });
        }
    }
}
