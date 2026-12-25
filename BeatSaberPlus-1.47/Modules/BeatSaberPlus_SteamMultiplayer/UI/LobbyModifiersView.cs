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
        private static readonly Color s_ActiveBg   = new Color(0.14f, 0.54f, 0.95f, 1.0f);
        private static readonly Color s_InactiveBg = new Color(0.19f, 0.21f, 0.27f, 0.92f);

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

            Templates.FullRectLayout(
                Templates.TitleBar("Modifiers"),

                XUIText.Make("Total Score <b><color=#55CCFF>100%</color></b>   |   Max Rank <b><color=#55CCFF>SS</color></b>")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(3.3f)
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

                    MakeModBtn("_slowerSong", "Slower Song\n-30%", () => ToggleModifier(m => m.SongSpeed = (m.SongSpeed == 2) ? 0 : 2), ref m_SlowerBtn),
                    MakeModBtn("_fasterSong", "Faster Song\n+8%", () => ToggleModifier(m => m.SongSpeed = (m.SongSpeed == 1) ? 0 : 1), ref m_FasterBtn),
                    MakeModBtn("_superFastSong", "Super Fast\n+10%", () => ToggleModifier(m => m.SongSpeed = (m.SongSpeed == 3) ? 0 : 3), ref m_SuperFastBtn)
                )
                .SetCellSize(new Vector2(35.0f, 8.2f))
                .SetChildAlign(TextAnchor.UpperCenter)
                .SetConstraint(GridLayoutGroup.Constraint.FixedColumnCount)
                .SetConstraintCount(3)
                .SetSpacing(new Vector2(1.5f, 1.2f))
                .SetWidth(110f)
                .SetHeight(47f),

                XUIHLayout.Make(
                    XUISecondaryButton.Make("Free Diff: OFF", OnToggleFreeDiffClicked)
                        .SetFontSize(2.8f)
                        .SetWidth(42f)
                        .SetHeight(5.8f)
                        .Bind(ref m_FreeDiffBtn),

                    XUISecondaryButton.Make("Reset Modifiers", () => ToggleModifier(_ => { }, resetAll: true))
                        .SetFontSize(2.8f)
                        .SetWidth(38f)
                        .SetHeight(5.8f)
                        .Bind(ref m_ResetBtn)
                )
                .SetPadding(0)
                .SetSpacing(2f),

                XUIText.Make("Host controls shared modifiers.")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(2.7f)
                    .SetColor(new Color(0.8f, 0.85f, 0.95f, 0.85f))
                    .Bind(ref m_HintText)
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

        private void OnToggleFreeDiffClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby || !l_Lobby.IsHost)
                return;

            l_Lobby.SetFreeDifficulty(!l_Lobby.FreeDifficulty);
        }

        private void ToggleModifier(Action<Network.RoomModifiers> p_Mutate, bool resetAll = false)
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby || !l_Lobby.IsHost)
                return;

            var l_Next = resetAll ? new Network.RoomModifiers() : l_Lobby.Modifiers.Clone();
            if (!resetAll)
                p_Mutate(l_Next);

            l_Lobby.SetModifiers(l_Next);
        }

        private static void UpdateTile(XUISecondaryButton p_Btn, string p_FieldKey, bool p_Interactable, bool p_Active)
        {
            if (p_Btn == null)
                return;

            if (p_Btn.Element != null && p_Btn.Element.IconImageC != null && !p_Btn.Element.IconImageC.gameObject.activeSelf)
                ApplyIconLayout(p_Btn.Element, p_FieldKey);

            p_Btn.SetInteractable(p_Interactable);
            p_Btn.SetBackgroundColor(p_Active ? s_ActiveBg : s_InactiveBg);
        }

        public void RefreshUI()
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                if (m_ScoreInfoText == null || m_ScoreInfoText.Element == null)
                    return;

                EnsureIconsLoaded();

                var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
                bool l_InLobby = l_Lobby != null && l_Lobby.IsInLobby;
                bool l_CanEdit = l_InLobby && l_Lobby.IsHost;
                var l_Mods = l_Lobby?.Modifiers ?? new Network.RoomModifiers();

                int l_Pct = l_Mods.GetTotalScorePercent();
                string l_Rank = l_Mods.GetMaxRank();
                string l_Color = l_Pct > 100 ? "#55FF88" : (l_Pct < 100 ? "#FFAA55" : "#55CCFF");
                m_ScoreInfoText.SetText($"Total Score <b><color={l_Color}>{l_Pct}%</color></b>   |   Max Rank <b><color={l_Color}>{l_Rank}</color></b>");

                UpdateTile(m_NoFailBtn,       "_noFailOn0Energy",    l_CanEdit, l_Mods.NoFail);
                UpdateTile(m_OneLifeBtn,      "_instaFail",          l_CanEdit, l_Mods.InstaFail);
                UpdateTile(m_FourLivesBtn,    "_batteryEnergy",      l_CanEdit, l_Mods.BatteryLives);

                UpdateTile(m_NoBombsBtn,      "_noBombs",            l_CanEdit, l_Mods.NoBombs);
                UpdateTile(m_NoWallsBtn,      "_noObstacles",        l_CanEdit, l_Mods.NoObstacles);
                UpdateTile(m_NoArrowsBtn,     "_noArrows",           l_CanEdit, l_Mods.NoArrows);

                UpdateTile(m_GhostBtn,        "_ghostNotes",         l_CanEdit, l_Mods.GhostNotes);
                UpdateTile(m_DisappearBtn,    "_disappearingArrows", l_CanEdit, l_Mods.DisappearingArrows);
                UpdateTile(m_SmallNotesBtn,   "_smallCubes",         l_CanEdit, l_Mods.SmallCubes);

                UpdateTile(m_ProModeBtn,      "_proMode",            l_CanEdit, l_Mods.ProMode);
                UpdateTile(m_StrictAnglesBtn, "_strictAngles",       l_CanEdit, l_Mods.StrictAngles);
                UpdateTile(m_ZenModeBtn,      "_zenMode",            l_CanEdit, l_Mods.ZenMode);

                UpdateTile(m_SlowerBtn,       "_slowerSong",         l_CanEdit, l_Mods.SongSpeed == 2);
                UpdateTile(m_FasterBtn,       "_fasterSong",         l_CanEdit, l_Mods.SongSpeed == 1);
                UpdateTile(m_SuperFastBtn,    "_superFastSong",      l_CanEdit, l_Mods.SongSpeed == 3);

                bool l_FreeDiff = l_Lobby != null && l_Lobby.FreeDifficulty;
                if (m_FreeDiffBtn != null)
                {
                    m_FreeDiffBtn.SetText(l_FreeDiff ? "Free Diff: ON" : "Free Diff: OFF");
                    m_FreeDiffBtn.SetInteractable(l_CanEdit);
                    m_FreeDiffBtn.SetBackgroundColor(l_FreeDiff ? s_ActiveBg : s_InactiveBg);
                }

                m_ResetBtn?.SetInteractable(l_CanEdit);

                if (!l_InLobby)
                    m_HintText?.SetText("Create or join a lobby to configure shared modifiers.");
                else if (l_CanEdit)
                    m_HintText?.SetText(l_FreeDiff
                        ? "Host controls modifiers. Free Diff ON: players pick own difficulty."
                        : "Host controls modifiers & Free Diff (synced to all players).");
                else
                    m_HintText?.SetText(l_FreeDiff
                        ? "Host controls modifiers. Free Diff ON: pick your own diff in Lobby."
                        : "Host controls room modifiers.");
            });
        }
    }
}
