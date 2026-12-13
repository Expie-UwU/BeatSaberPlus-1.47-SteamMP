using CP_SDK.XUI;
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Left-panel song browser inside Steam Multiplayer (no need to go back to Solo).
    /// </summary>
    internal sealed class SongListView : CP_SDK.UI.ViewController<SongListView>
    {
        private const int PageSize = 7;

        private XUITextInput m_SearchInput;
        private XUIText m_PageText;
        private XUISecondaryButton m_PrevBtn;
        private XUISecondaryButton m_NextBtn;
        private readonly XUISecondaryButton[] m_SongButtons = new XUISecondaryButton[PageSize];

        private readonly List<BeatmapLevel> m_AllLevels = new List<BeatmapLevel>();
        private readonly List<BeatmapLevel> m_FilteredLevels = new List<BeatmapLevel>();
        private int m_PageIndex;
        private string m_FilterText = string.Empty;

        protected override sealed void OnViewCreation()
        {
            var l_Rows = new List<IXUIElement>
            {
                Templates.TitleBar("Songs"),

                XUIHLayout.Make(
                    XUITextInput.Make("Search song...")
                        .OnValueChanged(OnSearchChanged)
                        .Bind(ref m_SearchInput),
                    XUISecondaryButton.Make("Refresh", RefreshCatalog)
                        .SetWidth(18f)
                ).SetSpacing(1f)
            };

            for (int l_I = 0; l_I < PageSize; ++l_I)
            {
                int l_Slot = l_I;
                l_Rows.Add(
                    XUISecondaryButton.Make("-", () => OnSongSlotClicked(l_Slot))
                        .SetFontSize(3.1f)
                        .SetWidth(68f)
                        .SetHeight(6.5f)
                        .Bind(ref m_SongButtons[l_Slot])
                );
            }

            l_Rows.Add(
                XUIHLayout.Make(
                    XUISecondaryButton.Make("<", () => ChangePage(-1)).SetWidth(14f).Bind(ref m_PrevBtn),
                    XUIText.Make("Page 1 / 1").SetAlign(TextAlignmentOptions.Center).SetFontSize(3.3f).Bind(ref m_PageText),
                    XUISecondaryButton.Make(">", () => ChangePage(1)).SetWidth(14f).Bind(ref m_NextBtn)
                ).SetSpacing(2f)
            );

            Templates.FullRectLayout(l_Rows.ToArray())
                .SetWidth(74f)
                .SetHeight(80f)
                .SetSpacing(1.2f)
                .SetPadding(2)
                .SetBackground(true, null, true)
                .BuildUI(transform);

            RefreshCatalog();
        }

        protected override sealed void OnViewActivation()
        {
            if (m_AllLevels.Count == 0)
                RefreshCatalog();
            else
                RenderPage();
        }

        public void RefreshCatalog()
        {
            m_AllLevels.Clear();

            try
            {
                var l_Model = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>()
                    .FirstOrDefault(x => x._beatmapLevelsModel != null)?._beatmapLevelsModel;

                if (l_Model != null)
                {
                    var l_Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    foreach (var l_Pack in l_Model.GetAllPacks())
                    {
                        if (l_Pack?._allBeatmapLevels == null)
                            continue;

                        foreach (var l_Lvl in l_Pack._allBeatmapLevels)
                        {
                            if (l_Lvl != null && l_Seen.Add(l_Lvl.levelID))
                                m_AllLevels.Add(l_Lvl);
                        }
                    }

                    if (l_Model._customLevelsRepository?._idToBeatmapLevel != null)
                    {
                        foreach (var l_Lvl in l_Model._customLevelsRepository._idToBeatmapLevel.Values)
                        {
                            if (l_Lvl != null && l_Seen.Add(l_Lvl.levelID))
                                m_AllLevels.Add(l_Lvl);
                        }
                    }

                    m_AllLevels.Sort((a, b) => string.Compare(a.songName, b.songName, StringComparison.OrdinalIgnoreCase));
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error("[SongListView.RefreshCatalog] Error:");
                Logger.Instance?.Error(l_Ex);
            }

            ApplyFilter();
        }

        private void OnSearchChanged(string p_Text)
        {
            m_FilterText = p_Text ?? string.Empty;
            m_PageIndex = 0;
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            m_FilteredLevels.Clear();

            if (string.IsNullOrWhiteSpace(m_FilterText))
            {
                m_FilteredLevels.AddRange(m_AllLevels);
            }
            else
            {
                var l_Q = m_FilterText.Trim();
                foreach (var l_Lvl in m_AllLevels)
                {
                    if ((l_Lvl.songName != null && l_Lvl.songName.IndexOf(l_Q, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (l_Lvl.songAuthorName != null && l_Lvl.songAuthorName.IndexOf(l_Q, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        m_FilteredLevels.Add(l_Lvl);
                    }
                }
            }

            m_PageIndex = 0;
            RenderPage();
        }

        private void ChangePage(int p_Delta)
        {
            int l_MaxPage = Math.Max(0, (m_FilteredLevels.Count - 1) / PageSize);
            m_PageIndex = Mathf.Clamp(m_PageIndex + p_Delta, 0, l_MaxPage);
            RenderPage();
        }

        public void RenderPage()
        {
            int l_TotalPages = Math.Max(1, (m_FilteredLevels.Count + PageSize - 1) / PageSize);
            m_PageIndex = Mathf.Clamp(m_PageIndex, 0, l_TotalPages - 1);

            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            bool l_CanPick = l_Lobby != null && l_Lobby.IsInLobby && l_Lobby.IsHost;

            for (int l_I = 0; l_I < PageSize; ++l_I)
            {
                var l_Btn = m_SongButtons[l_I];
                if (l_Btn == null || l_Btn.Element == null)
                    continue;

                int l_Idx = m_PageIndex * PageSize + l_I;
                if (l_Idx < m_FilteredLevels.Count)
                {
                    var l_Lvl = m_FilteredLevels[l_Idx];
                    var l_Label = string.IsNullOrEmpty(l_Lvl.songAuthorName)
                        ? l_Lvl.songName
                        : $"{l_Lvl.songName} - {l_Lvl.songAuthorName}";

                    if (l_Label.Length > 36)
                        l_Label = l_Label.Substring(0, 33) + "...";

                    l_Btn.SetActive(true);
                    l_Btn.SetText(l_Label);
                    l_Btn.SetInteractable(l_CanPick);
                }
                else
                {
                    l_Btn.SetActive(false);
                }
            }

            if (m_PageText != null && m_PageText.Element != null)
                m_PageText.SetText($"{m_PageIndex + 1} / {l_TotalPages} ({m_FilteredLevels.Count})");

            m_PrevBtn?.SetInteractable(m_PageIndex > 0);
            m_NextBtn?.SetInteractable(m_PageIndex < l_TotalPages - 1);
        }

        private void OnSongSlotClicked(int p_Slot)
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby || !l_Lobby.IsHost)
                return;

            int l_Idx = m_PageIndex * PageSize + p_Slot;
            if (l_Idx < 0 || l_Idx >= m_FilteredLevels.Count)
                return;

            var l_Level = m_FilteredLevels[l_Idx];
            var l_Chars = l_Level.GetCharacteristics(GameplayType.BeatSaber);
            var l_Char = l_Chars != null && l_Chars.Length > 0
                ? (l_Chars.Contains(BeatmapCharacteristic.Standard) ? BeatmapCharacteristic.Standard : l_Chars[0])
                : BeatmapCharacteristic.Standard;

            var l_Diffs = l_Level.GetDifficulties(GameplayType.BeatSaber, l_Char)?.ToList();
            var l_Diff = BeatmapDifficulty.Normal;
            if (l_Diffs != null && l_Diffs.Count > 0)
            {
                if (l_Diffs.Contains(BeatmapDifficulty.Hard))
                    l_Diff = BeatmapDifficulty.Hard;
                else if (l_Diffs.Contains(BeatmapDifficulty.Normal))
                    l_Diff = BeatmapDifficulty.Normal;
                else
                    l_Diff = l_Diffs[0];
            }

            l_Lobby.SetSelectedSong(l_Level.levelID, l_Level.songName, l_Char.SerializedName(), (int)l_Diff);
        }
    }
}
