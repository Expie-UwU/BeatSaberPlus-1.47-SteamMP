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
    /// Left-panel song browser inside Steam Multiplayer (no need to go back to Solo).
    /// </summary>
    internal sealed class SongListView : CP_SDK.UI.ViewController<SongListView>
    {
        private const int PageSize = 7;

        private static readonly Color s_ActiveBg   = new Color(0.14f, 0.54f, 0.95f, 1.0f);
        private static readonly Color s_InactiveBg = new Color(0.19f, 0.21f, 0.27f, 0.92f);

        private XUITextInput m_SearchInput;
        private XUISecondaryButton m_RandomBtn;
        private XUIText m_PageText;
        private XUISecondaryButton m_PrevBtn;
        private XUISecondaryButton m_NextBtn;
        private readonly XUISecondaryButton[] m_SongButtons = new XUISecondaryButton[PageSize];

        private readonly List<BeatmapLevel> m_AllLevels = new List<BeatmapLevel>();
        private readonly List<BeatmapLevel> m_FilteredLevels = new List<BeatmapLevel>();
        private int m_PageIndex;
        private string m_FilterText = string.Empty;
        private bool m_SongsLoadedSubscribed;
        private bool m_CatalogDirty;

        protected override sealed void OnViewCreation()
        {
            var l_Rows = new List<IXUIElement>
            {
                XUIHLayout.Make(
                    XUISecondaryButton.Make("< Modifiers", OnBackToModifiersClicked)
                        .SetFontSize(2.8f)
                        .SetWidth(24f)
                        .SetHeight(5.8f),
                    Templates.TitleBar("Quick Songs")
                )
                .SetPadding(0)
                .SetSpacing(2f),

                XUIHLayout.Make(
                    XUITextInput.Make("Search song...")
                        .OnValueChanged(OnSearchChanged)
                        .OnReady(x =>
                        {
                            if (x.LElement != null)
                            {
                                x.LElement.minWidth = 60f;
                                x.LElement.preferredWidth = 65f;
                                x.LElement.flexibleWidth = 1f;
                            }
                        })
                        .Bind(ref m_SearchInput),

                    XUISecondaryButton.Make("Refresh", RefreshCatalog)
                        .SetFontSize(2.6f)
                        .SetWidth(18f)
                        .SetHeight(5.8f),

                    XUISecondaryButton.Make("Random", OnRandomClicked)
                        .SetFontSize(2.6f)
                        .SetWidth(18f)
                        .SetHeight(5.8f)
                        .Bind(ref m_RandomBtn)
                )
                .SetWidth(104f)
                .SetPadding(0)
                .SetSpacing(1.5f)
                .OnReady(x =>
                {
                    if (x.CSizeFitter != null)
                        x.CSizeFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                })
            };

            for (int l_I = 0; l_I < PageSize; ++l_I)
            {
                int l_Slot = l_I;
                l_Rows.Add(
                    XUISecondaryButton.Make("-", () => OnSongSlotClicked(l_Slot))
                        .SetFontSize(3.0f)
                        .SetWidth(104f)
                        .SetHeight(6.2f)
                        .Bind(ref m_SongButtons[l_Slot])
                );
            }

            l_Rows.Add(
                XUIHLayout.Make(
                    XUISecondaryButton.Make("<", () => ChangePage(-1)).SetWidth(14f).SetHeight(5.8f).Bind(ref m_PrevBtn),
                    XUIText.Make("Page 1 / 1").SetAlign(TextAlignmentOptions.Center).SetFontSize(3.2f).Bind(ref m_PageText),
                    XUISecondaryButton.Make(">", () => ChangePage(1)).SetWidth(14f).SetHeight(5.8f).Bind(ref m_NextBtn)
                )
                .SetPadding(0)
                .SetSpacing(2f)
            );

            Templates.FullRectLayout(l_Rows.ToArray())
                .SetSpacing(1.1f)
                .SetPadding(2)
                .SetBackground(true, null, true)
                .BuildUI(transform);

            SubscribeSongsLoaded();
            RefreshCatalog();
        }

        protected override sealed void OnViewActivation()
        {
            SubscribeSongsLoaded();
            if (m_AllLevels.Count == 0 || m_CatalogDirty)
                RefreshCatalog();
            else
                RenderPage();
        }

        protected override sealed void OnViewDeactivation()
        {
            // Keep dirty-tracking active until destruction, or unsubscribe cleanly on destroy.
        }

        protected override sealed void OnViewDestruction()
        {
            UnsubscribeSongsLoaded();
        }

        private void SubscribeSongsLoaded()
        {
            if (m_SongsLoadedSubscribed)
                return;

            m_SongsLoadedSubscribed = true;
            CP_SDK_BS.Game.Levels.OnSongsLoaded += OnSongsLoadedHandler;
        }

        private void UnsubscribeSongsLoaded()
        {
            if (!m_SongsLoadedSubscribed)
                return;

            m_SongsLoadedSubscribed = false;
            CP_SDK_BS.Game.Levels.OnSongsLoaded -= OnSongsLoadedHandler;
        }

        private void OnSongsLoadedHandler()
        {
            if (!this || !isActiveAndEnabled)
            {
                m_CatalogDirty = true;
                return;
            }

            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                if (this && isActiveAndEnabled)
                    RefreshCatalog();
                else
                    m_CatalogDirty = true;
            });
        }

        private void OnBackToModifiersClicked()
            => SteamMultiplayer.Instance?.SetLeftPanelMode(SteamMultiplayer.ELeftPanelMode.Modifiers);

        private void CollectFromLevelsModel(BeatmapLevelsModel p_Model, HashSet<string> p_Seen)
        {
            if (p_Model == null)
                return;

            var l_Packs = p_Model.GetAllPacks();
            if (l_Packs != null)
            {
                foreach (var l_Pack in l_Packs)
                {
                    if (l_Pack?._allBeatmapLevels == null)
                        continue;

                    foreach (var l_Lvl in l_Pack._allBeatmapLevels)
                    {
                        if (l_Lvl != null && p_Seen.Add(l_Lvl.levelID))
                            m_AllLevels.Add(l_Lvl);
                    }
                }
            }

            if (p_Model._customLevelsRepository?._idToBeatmapLevel != null)
            {
                foreach (var l_Lvl in p_Model._customLevelsRepository._idToBeatmapLevel.Values)
                {
                    if (l_Lvl != null && p_Seen.Add(l_Lvl.levelID))
                        m_AllLevels.Add(l_Lvl);
                }
            }
        }

        public void RefreshCatalog()
        {
            m_CatalogDirty = false;
            m_AllLevels.Clear();

            try
            {
                var l_Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                var l_Model = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>()
                    .FirstOrDefault(x => x._beatmapLevelsModel != null)?._beatmapLevelsModel;

                CollectFromLevelsModel(l_Model, l_Seen);

                // Fallback 1: BeatmapLevelsModel cached inside CP_SDK_BS.Game.Levels
                if (m_AllLevels.Count == 0)
                {
                    var l_LevelsField = typeof(CP_SDK_BS.Game.Levels).GetField("m_BeatmapLevelsModel", BindingFlags.Static | BindingFlags.NonPublic);
                    var l_FallbackModel = l_LevelsField?.GetValue(null) as BeatmapLevelsModel;
                    CollectFromLevelsModel(l_FallbackModel, l_Seen);
                }

                // Fallback 2: Resolve known level IDs via CP_SDK_BS.Game.Levels (played songs + currently selected lobby song)
                if (m_AllLevels.Count == 0)
                {
                    var l_SelectedId = SteamMultiplayer.Instance?.LobbyManager?.SelectedSong?.LevelId;
                    if (!string.IsNullOrEmpty(l_SelectedId)
                        && CP_SDK_BS.Game.Levels.TryGetBeatmapLevelForLevelID(l_SelectedId, out var l_SelLvl, true)
                        && l_SelLvl != null
                        && l_Seen.Add(l_SelLvl.levelID))
                    {
                        m_AllLevels.Add(l_SelLvl);
                    }

                    var l_Stats = Resources.FindObjectsOfTypeAll<PlayerDataModel>()
                        .FirstOrDefault()?._playerData?.levelsStatsData;
                    if (l_Stats != null)
                    {
                        foreach (var l_Key in l_Stats.Keys)
                        {
                            if (string.IsNullOrEmpty(l_Key.levelId) || l_Seen.Contains(l_Key.levelId))
                                continue;

                            if (CP_SDK_BS.Game.Levels.TryGetBeatmapLevelForLevelID(l_Key.levelId, out var l_Lvl, true)
                                && l_Lvl != null
                                && l_Seen.Add(l_Lvl.levelID))
                            {
                                m_AllLevels.Add(l_Lvl);
                            }
                        }
                    }
                }

                m_AllLevels.Sort((a, b) => string.Compare(a.songName, b.songName, StringComparison.OrdinalIgnoreCase));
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
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                if (m_PageText == null || m_PageText.Element == null)
                    return;

                int l_TotalPages = Math.Max(1, (m_FilteredLevels.Count + PageSize - 1) / PageSize);
                m_PageIndex = Mathf.Clamp(m_PageIndex, 0, l_TotalPages - 1);

                var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
                bool l_CanPick = l_Lobby != null && l_Lobby.IsInLobby && (l_Lobby.IsHost || SMConfig.Instance.AllowClientSongSelect);
                string l_SelectedId = l_Lobby?.SelectedSong?.LevelId ?? string.Empty;
                string l_SelectedSanitized = string.IsNullOrEmpty(l_SelectedId) ? string.Empty : CP_SDK_BS.Game.Levels.SanitizeLevelID(l_SelectedId);

                for (int l_I = 0; l_I < PageSize; ++l_I)
                {
                    var l_Btn = m_SongButtons[l_I];
                    if (l_Btn == null || l_Btn.Element == null)
                        continue;

                    int l_Idx = m_PageIndex * PageSize + l_I;
                    if (l_Idx < m_FilteredLevels.Count)
                    {
                        var l_Lvl = m_FilteredLevels[l_Idx];
                        bool l_IsActive = !string.IsNullOrEmpty(l_SelectedSanitized)
                            && string.Equals(CP_SDK_BS.Game.Levels.SanitizeLevelID(l_Lvl.levelID), l_SelectedSanitized, StringComparison.OrdinalIgnoreCase);

                        string l_SongName = l_Lvl.songName ?? string.Empty;
                        string l_Author = l_Lvl.songAuthorName ?? string.Empty;
                        var l_RawLabel = string.IsNullOrEmpty(l_Author)
                            ? l_SongName
                            : $"{l_SongName} - {l_Author}";

                        if (l_RawLabel.Length > 46)
                            l_RawLabel = l_RawLabel.Substring(0, 43) + "...";

                        string l_SafeLabel = ScoreFormatHelper.EscapeTMP(l_RawLabel);
                        if (l_IsActive)
                            l_SafeLabel = $"> {l_SafeLabel}";

                        l_Btn.SetActive(true);
                        l_Btn.SetText(l_SafeLabel);
                        l_Btn.SetInteractable(l_CanPick);
                        l_Btn.SetBackgroundColor(l_IsActive ? s_ActiveBg : s_InactiveBg);
                    }
                    else
                    {
                        l_Btn.SetActive(false);
                    }
                }

                m_PageText.SetText($"{m_PageIndex + 1} / {l_TotalPages} ({m_FilteredLevels.Count})");
                m_PrevBtn?.SetInteractable(m_PageIndex > 0);
                m_NextBtn?.SetInteractable(m_PageIndex < l_TotalPages - 1);
                m_RandomBtn?.SetInteractable(l_CanPick && m_FilteredLevels.Count > 0);
            });
        }

        private void OnRandomClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby)
                return;
            if (!l_Lobby.IsHost && !SMConfig.Instance.AllowClientSongSelect)
                return;

            if (m_FilteredLevels.Count == 0)
                return;

            string l_CurrentId = l_Lobby.SelectedSong?.LevelId ?? string.Empty;
            string l_CurrentSanitized = string.IsNullOrEmpty(l_CurrentId) ? string.Empty : CP_SDK_BS.Game.Levels.SanitizeLevelID(l_CurrentId);

            int l_PickedIdx = UnityEngine.Random.Range(0, m_FilteredLevels.Count);
            if (m_FilteredLevels.Count > 1 && !string.IsNullOrEmpty(l_CurrentSanitized))
            {
                string l_CandidateId = CP_SDK_BS.Game.Levels.SanitizeLevelID(m_FilteredLevels[l_PickedIdx].levelID);
                if (string.Equals(l_CandidateId, l_CurrentSanitized, StringComparison.OrdinalIgnoreCase))
                    l_PickedIdx = (l_PickedIdx + 1 + UnityEngine.Random.Range(0, m_FilteredLevels.Count - 1)) % m_FilteredLevels.Count;
            }

            m_PageIndex = l_PickedIdx / PageSize;
            SelectBeatmapLevel(m_FilteredLevels[l_PickedIdx]);
            RenderPage();
        }

        private void OnSongSlotClicked(int p_Slot)
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby)
                return;
            if (!l_Lobby.IsHost && !SMConfig.Instance.AllowClientSongSelect)
                return;

            int l_Idx = m_PageIndex * PageSize + p_Slot;
            if (l_Idx < 0 || l_Idx >= m_FilteredLevels.Count)
                return;

            SelectBeatmapLevel(m_FilteredLevels[l_Idx]);
        }

        private static void SelectBeatmapLevel(BeatmapLevel p_Level)
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby || p_Level == null)
                return;

            var l_Chars = p_Level.GetCharacteristics(GameplayType.BeatSaber);
            var l_Char = l_Chars != null && l_Chars.Length > 0
                ? (l_Chars.Contains(BeatmapCharacteristic.Standard) ? BeatmapCharacteristic.Standard : l_Chars[0])
                : BeatmapCharacteristic.Standard;

            var l_Diffs = p_Level.GetDifficulties(GameplayType.BeatSaber, l_Char)?.ToList();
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

            l_Lobby.SetSelectedSong(p_Level.levelID, p_Level.songName, l_Char.SerializedName(), (int)l_Diff);
        }
    }
}
