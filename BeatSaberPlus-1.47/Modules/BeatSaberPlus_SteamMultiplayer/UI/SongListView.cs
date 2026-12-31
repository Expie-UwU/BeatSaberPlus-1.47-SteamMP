using ChatPlexMod_SteamMultiplayer.Core;
using ChatPlexMod_SteamMultiplayer.UI.Toolkit;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Left-panel quick song browser with unified tabs, All/Custom/Recent filters, cover art cards, and difficulty chips.
    /// </summary>
    internal sealed class SongListView : SteamMPViewController
    {
        private const int PageSize = 5;

        private enum ESongFilter
        {
            All = 0,
            Custom = 1,
            Recent = 2
        }

        private static readonly Color s_CardBg         = new Color(0.08f, 0.11f, 0.19f, 0.78f);
        private static readonly Color s_SelectedCardBg = new Color(0.09f, 0.28f, 0.48f, 0.92f);
        private static readonly Color s_ActiveChipBg   = new Color(0.10f, 0.56f, 0.96f, 1.0f);
        private static readonly Color s_IdleChipBg     = new Color(0.16f, 0.19f, 0.26f, 0.92f);

        private sealed class SongCardSlot
        {
            public UIHLayout Root;
            public UIImage Cover;
            public UIText InfoText;
            public UISecondaryButton PickBtn;
            public string BoundLevelId;
            public int RequestSeq;
        }

        private readonly List<BeatmapLevel> m_AllLevels = new List<BeatmapLevel>();
        private readonly List<BeatmapLevel> m_Filtered = new List<BeatmapLevel>();
        private readonly SongCardSlot[] m_Slots = new SongCardSlot[PageSize];

        private LeftPanelTabsStrip m_Tabs;
        private UITextInput m_SearchInput;
        private UISecondaryButton m_RefreshBtn;
        private UISecondaryButton m_RandomBtn;

        private UISecondaryButton m_AllFilterBtn;
        private UISecondaryButton m_CustomFilterBtn;
        private UISecondaryButton m_RecentFilterBtn;

        private UIText m_PageText;
        private UISecondaryButton m_PrevBtn;
        private UISecondaryButton m_NextBtn;

        private string m_SearchQuery = string.Empty;
        private ESongFilter m_Filter = ESongFilter.All;
        private int m_PageIndex;
        private bool m_SongsLoadedSubscribed;
        private bool m_CatalogDirty;

        protected override sealed void OnViewCreation()
        {
            m_Tabs = LeftPanelTabsStrip.Build(SteamMultiplayer.ELeftPanelMode.QuickSongs, out var l_TabsLayout);

            var l_Rows = new List<IUIElement>
            {
                l_TabsLayout,

                UIHLayout.Make(
                    UITextInput.Make("Search song...")
                        .OnValueChanged(OnSearchChanged)
                        .OnReady(x =>
                        {
                            if (x.LElement != null)
                            {
                                x.LElement.minWidth = 56f;
                                x.LElement.preferredWidth = 64f;
                                x.LElement.flexibleWidth = 1f;
                            }
                        })
                        .Bind(ref m_SearchInput),

                    UISecondaryButton.Make("Refresh", RefreshCatalog)
                        .SetFontSize(2.5f)
                        .SetWidth(19f)
                        .SetHeight(5.4f)
                        .Bind(ref m_RefreshBtn),

                    UISecondaryButton.Make("Random", OnRandomClicked)
                        .SetFontSize(2.5f)
                        .SetWidth(19f)
                        .SetHeight(5.4f)
                        .Bind(ref m_RandomBtn)
                )
                .SetWidth(110f)
                .SetPadding(0)
                .SetSpacing(1.5f)
                .OnReady(x =>
                {
                    if (x.CSizeFitter != null)
                        x.CSizeFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                }),

                UIHLayout.Make(
                    UISecondaryButton.Make("All", () => SetFilter(ESongFilter.All))
                        .SetFontSize(2.55f)
                        .SetWidth(34f)
                        .SetHeight(4.8f)
                        .Bind(ref m_AllFilterBtn),

                    UISecondaryButton.Make("Custom", () => SetFilter(ESongFilter.Custom))
                        .SetFontSize(2.55f)
                        .SetWidth(34f)
                        .SetHeight(4.8f)
                        .Bind(ref m_CustomFilterBtn),

                    UISecondaryButton.Make("Recent", () => SetFilter(ESongFilter.Recent))
                        .SetFontSize(2.55f)
                        .SetWidth(34f)
                        .SetHeight(4.8f)
                        .Bind(ref m_RecentFilterBtn)
                )
                .SetWidth(110f)
                .SetPadding(0)
                .SetSpacing(2f)
            };

            var l_DefaultCover = LevelHelper.GetDefaultPackCover();
            for (int l_I = 0; l_I < PageSize; ++l_I)
            {
                int l_SlotIdx = l_I;
                var l_Slot = new SongCardSlot();
                m_Slots[l_SlotIdx] = l_Slot;

                // Row width: Cover(7.4) + Info(77) + Pick(17) + Padding(2) + Spacing(3) = 106.4f <= 110f
                l_Rows.Add(
                    UIHLayout.Make(
                        UIImage.Make(l_DefaultCover)
                            .SetWidth(7.4f)
                            .SetHeight(7.4f)
                            .Bind(ref l_Slot.Cover),

                        UIVLayout.Make(
                            UIText.Make("")
                                .SetAlign(TextAlignmentOptions.MidlineLeft)
                                .SetFontSize(2.45f)
                                .SetOverflowMode(TextOverflowModes.Ellipsis)
                                .SetWrapping(false)
                                .Bind(ref l_Slot.InfoText)
                        )
                        .SetWidth(77f)
                        .SetPadding(0),

                        UISecondaryButton.Make("Pick", () => OnSongSlotClicked(l_SlotIdx))
                            .SetFontSize(2.45f)
                            .SetWidth(17f)
                            .SetHeight(6.0f)
                            .Bind(ref l_Slot.PickBtn)
                    )
                    .SetWidth(108f)
                    .SetHeight(9.0f)
                    .SetPadding(1)
                    .SetSpacing(1.5f)
                    .SetBackground(true, s_CardBg, true)
                    .OnReady(x =>
                    {
                        if (x.HOrVLayoutGroup != null)
                            x.HOrVLayoutGroup.childAlignment = TextAnchor.MiddleLeft;
                    })
                    .Bind(ref l_Slot.Root)
                );
            }

            l_Rows.Add(
                UIHLayout.Make(
                    UISecondaryButton.Make("<", () => ChangePage(-1)).SetWidth(14f).SetHeight(5.2f).Bind(ref m_PrevBtn),
                    UIVLayout.Make(
                        UIText.Make("Page 1 / 1")
                            .SetAlign(TextAlignmentOptions.Center)
                            .SetFontSize(2.9f)
                            .Bind(ref m_PageText)
                    )
                    .SetWidth(42f)
                    .SetPadding(0),
                    UISecondaryButton.Make(">", () => ChangePage(1)).SetWidth(14f).SetHeight(5.2f).Bind(ref m_NextBtn)
                )
                .SetPadding(0)
                .SetSpacing(2f)
            );

            UITemplates.FullRectLayout(l_Rows.ToArray())
                .SetSpacing(0.95f)
                .SetPadding(2)
                .SetBackground(true, new Color(0.05f, 0.08f, 0.14f, 0.72f), true)
                .BuildUI(transform);

            SubscribeSongsLoaded();
            SMLoc.OnLanguageChanged += OnLanguageChanged;
            RefreshLocalization();
            RefreshCatalog();
        }

        protected override sealed void OnViewActivation()
        {
            SubscribeSongsLoaded();
            RefreshLocalization();
            if (m_AllLevels.Count == 0 || m_CatalogDirty)
                RefreshCatalog();
            else
                RenderPage();
        }

        protected override sealed void OnViewDestruction()
        {
            SMLoc.OnLanguageChanged -= OnLanguageChanged;
            UnsubscribeSongsLoaded();
        }

        private void OnLanguageChanged()
        {
            MainThreadDispatcher.Enqueue(() =>
            {
                RefreshLocalization();
                RenderPage();
            });
        }

        private void RefreshLocalization()
        {
            m_Tabs?.Refresh();
            m_RefreshBtn?.SetText(SMLoc.Pick("Refresh", "Обновить"));
            m_RandomBtn?.SetText(SMLoc.Pick("Random", "Рандом"));
            m_AllFilterBtn?.SetText(SMLoc.Pick("All", "Все"));
            m_CustomFilterBtn?.SetText(SMLoc.Pick("Custom", "Кастом"));
            m_RecentFilterBtn?.SetText(SMLoc.Pick("Recent", "Недавние"));
            UpdateFilterChips();
        }

        private void UpdateFilterChips()
        {
            m_AllFilterBtn?.SetBackgroundColor(m_Filter == ESongFilter.All ? s_ActiveChipBg : s_IdleChipBg);
            m_CustomFilterBtn?.SetBackgroundColor(m_Filter == ESongFilter.Custom ? s_ActiveChipBg : s_IdleChipBg);
            m_RecentFilterBtn?.SetBackgroundColor(m_Filter == ESongFilter.Recent ? s_ActiveChipBg : s_IdleChipBg);
        }

        private void SetFilter(ESongFilter p_Filter)
        {
            if (m_Filter == p_Filter)
                return;

            m_Filter = p_Filter;
            UpdateFilterChips();
            ApplyFilter();
        }

        private void SubscribeSongsLoaded()
        {
            if (m_SongsLoadedSubscribed)
                return;

            m_SongsLoadedSubscribed = true;
            Game.SongsLoadedBridge.OnSongsLoaded += OnSongsLoadedHandler;
        }

        private void UnsubscribeSongsLoaded()
        {
            if (!m_SongsLoadedSubscribed)
                return;

            m_SongsLoadedSubscribed = false;
            Game.SongsLoadedBridge.OnSongsLoaded -= OnSongsLoadedHandler;
        }

        private void OnSongsLoadedHandler()
        {
            if (!this || !isActiveAndEnabled)
            {
                m_CatalogDirty = true;
                return;
            }

            MainThreadDispatcher.Enqueue(() =>
            {
                if (this && isActiveAndEnabled)
                    RefreshCatalog();
                else
                    m_CatalogDirty = true;
            });
        }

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

                if (m_AllLevels.Count == 0)
                {
                    var l_FallbackModel = LevelHelper.GetLevelsModel();
                    CollectFromLevelsModel(l_FallbackModel, l_Seen);
                }

                if (m_AllLevels.Count == 0)
                {
                    var l_SelectedId = SteamMultiplayer.Instance?.LobbyManager?.SelectedSong?.LevelId;
                    if (!string.IsNullOrEmpty(l_SelectedId)
                        && LevelHelper.TryGetBeatmapLevel(l_SelectedId, out var l_SelLvl)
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

                            if (LevelHelper.TryGetBeatmapLevel(l_Key.levelId, out var l_Lvl)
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
                Logger.Instance?.Error($"[SongListView.RefreshCatalog] {l_Ex}");
            }

            ApplyFilter();
        }

        private void OnSearchChanged(string p_Text)
        {
            m_SearchQuery = (p_Text ?? string.Empty).Trim();
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            m_Filtered.Clear();

            if (m_Filter == ESongFilter.Recent)
            {
                var l_Recent = SMConfig.Instance?.RecentSongIds;
                if (l_Recent != null)
                {
                    var l_ById = new Dictionary<string, BeatmapLevel>(StringComparer.OrdinalIgnoreCase);
                    for (int l_I = 0; l_I < m_AllLevels.Count; ++l_I)
                    {
                        var l_Lvl = m_AllLevels[l_I];
                        if (!string.IsNullOrEmpty(l_Lvl?.levelID) && !l_ById.ContainsKey(l_Lvl.levelID))
                            l_ById[l_Lvl.levelID] = l_Lvl;
                    }

                    for (int l_I = 0; l_I < l_Recent.Count; ++l_I)
                    {
                        if (l_ById.TryGetValue(l_Recent[l_I], out var l_Lvl) && MatchesSearch(l_Lvl))
                            m_Filtered.Add(l_Lvl);
                    }
                }
            }
            else
            {
                for (int l_I = 0; l_I < m_AllLevels.Count; ++l_I)
                {
                    var l_Lvl = m_AllLevels[l_I];
                    if (m_Filter == ESongFilter.Custom && (l_Lvl?.levelID == null || !l_Lvl.levelID.StartsWith("custom_level_", StringComparison.OrdinalIgnoreCase)))
                        continue;

                    if (MatchesSearch(l_Lvl))
                        m_Filtered.Add(l_Lvl);
                }
            }

            m_PageIndex = 0;
            RenderPage();
        }

        private bool MatchesSearch(BeatmapLevel p_Lvl)
        {
            if (p_Lvl == null)
                return false;
            if (string.IsNullOrEmpty(m_SearchQuery))
                return true;

            return (p_Lvl.songName != null && p_Lvl.songName.IndexOf(m_SearchQuery, StringComparison.OrdinalIgnoreCase) >= 0)
                || (p_Lvl.songAuthorName != null && p_Lvl.songAuthorName.IndexOf(m_SearchQuery, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private void OnRandomClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby)
                return;
            if (!l_Lobby.IsHost && !SMConfig.Instance.AllowClientSongSelect)
                return;
            if (m_Filtered.Count == 0)
                return;

            int l_Idx = UnityEngine.Random.Range(0, m_Filtered.Count);
            if (m_Filtered.Count > 1 && string.Equals(m_Filtered[l_Idx].levelID, l_Lobby.SelectedSong?.LevelId, StringComparison.OrdinalIgnoreCase))
                l_Idx = (l_Idx + 1) % m_Filtered.Count;

            SelectLevel(m_Filtered[l_Idx]);
        }

        private void ChangePage(int p_Delta)
        {
            int l_TotalPages = Math.Max(1, (m_Filtered.Count + PageSize - 1) / PageSize);
            m_PageIndex = Mathf.Clamp(m_PageIndex + p_Delta, 0, l_TotalPages - 1);
            RenderPage();
        }

        public void RenderPage()
        {
            MainThreadDispatcher.Enqueue(() =>
            {
                if (m_PageText == null || m_PageText.Element == null)
                    return;

                var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
                bool l_CanPick = l_Lobby != null && l_Lobby.IsInLobby && (l_Lobby.IsHost || SMConfig.Instance.AllowClientSongSelect);
                string l_SelectedId = l_Lobby?.SelectedSong?.LevelId ?? string.Empty;
                var l_DefaultCover = LevelHelper.GetDefaultPackCover();

                int l_TotalPages = Math.Max(1, (m_Filtered.Count + PageSize - 1) / PageSize);
                if (m_PageIndex >= l_TotalPages)
                    m_PageIndex = l_TotalPages - 1;

                m_PageText.SetText($"{SMLoc.Pick("Page", "Стр.")} {m_PageIndex + 1} / {l_TotalPages} ({m_Filtered.Count})");
                m_PrevBtn?.SetInteractable(m_PageIndex > 0);
                m_NextBtn?.SetInteractable(m_PageIndex < l_TotalPages - 1);
                m_RandomBtn?.SetInteractable(l_CanPick && m_Filtered.Count > 0);

                for (int l_I = 0; l_I < PageSize; ++l_I)
                {
                    var l_Slot = m_Slots[l_I];
                    if (l_Slot?.Root == null)
                        continue;

                    int l_Idx = m_PageIndex * PageSize + l_I;
                    if (l_Idx >= m_Filtered.Count)
                    {
                        l_Slot.BoundLevelId = null;
                        l_Slot.RequestSeq++;
                        l_Slot.Root.SetActive(false);
                        continue;
                    }

                    var l_Lvl = m_Filtered[l_Idx];
                    bool l_IsSelected = !string.IsNullOrEmpty(l_SelectedId)
                        && string.Equals(l_SelectedId, l_Lvl.levelID, StringComparison.OrdinalIgnoreCase);

                    l_Slot.Root.SetActive(true);
                    l_Slot.Root.SetBackgroundColor(l_IsSelected ? s_SelectedCardBg : s_CardBg);

                    string l_RawName = l_Lvl.songName ?? "Unknown";
                    if (l_RawName.Length > 34)
                        l_RawName = l_RawName.Substring(0, 31) + "...";

                    string l_RawAuthor = string.IsNullOrEmpty(l_Lvl.songAuthorName) ? "Beat Saber" : l_Lvl.songAuthorName;
                    if (l_RawAuthor.Length > 24)
                        l_RawAuthor = l_RawAuthor.Substring(0, 21) + "...";

                    int l_Sec = Mathf.Max(0, Mathf.RoundToInt(l_Lvl.songDuration));
                    string l_TimeStr = $"{l_Sec / 60}:{l_Sec % 60:00}";
                    int l_Bpm = Mathf.RoundToInt(l_Lvl.beatsPerMinute);
                    string l_NpsStr = BuildNpsLabel(l_Lvl);
                    string l_DiffChips = BuildDiffChips(l_Lvl);

                    string l_SafeName = ScoreFormatHelper.EscapeTMP(l_RawName);
                    string l_SafeAuthor = ScoreFormatHelper.EscapeTMP(l_RawAuthor);
                    string l_NpsPart = string.IsNullOrEmpty(l_NpsStr) ? string.Empty : $" | <color=#7DD3FC>{l_NpsStr}</color>";
                    l_Slot.InfoText?.SetText($"<b>{l_SafeName}</b>\n<size=86%><color=#B8C6DB>{l_SafeAuthor} | {l_TimeStr} | {l_Bpm} BPM</color>{l_NpsPart}  {l_DiffChips}</size>");

                    if (l_Slot.PickBtn != null)
                    {
                        l_Slot.PickBtn.SetText(l_IsSelected ? SMLoc.Pick("Active", "Выбр.") : SMLoc.Pick("Pick", "Выбрать"));
                        l_Slot.PickBtn.SetInteractable(l_CanPick);
                        l_Slot.PickBtn.SetBackgroundColor(l_IsSelected ? s_ActiveChipBg : s_IdleChipBg);
                    }

                    if (!string.Equals(l_Slot.BoundLevelId, l_Lvl.levelID, StringComparison.OrdinalIgnoreCase))
                    {
                        l_Slot.BoundLevelId = l_Lvl.levelID;
                        int l_Req = ++l_Slot.RequestSeq;
                        l_Slot.Cover?.SetSprite(l_DefaultCover);

                        LevelHelper.TryLoadCoverAsync(l_Lvl, (p_Ok, p_Sprite) =>
                        {
                            MainThreadDispatcher.Enqueue(() =>
                            {
                                if (l_Slot.RequestSeq == l_Req && p_Ok && p_Sprite != null && l_Slot.Cover != null)
                                    l_Slot.Cover.SetSprite(p_Sprite);
                            });
                        });
                    }
                }
            });
        }

        private static string BuildNpsLabel(BeatmapLevel p_Level)
        {
            if (p_Level == null || p_Level.songDuration <= 0.1f)
                return string.Empty;

            try
            {
                var l_Chars = p_Level.GetCharacteristics(GameplayType.BeatSaber);
                if (l_Chars == null || l_Chars.Length == 0)
                    return string.Empty;

                var l_Char = l_Chars.Contains(BeatmapCharacteristic.Standard) ? BeatmapCharacteristic.Standard : l_Chars[0];
                float l_MinNps = float.MaxValue;
                float l_MaxNps = 0f;

                foreach (var l_Key in p_Level.GetBeatmapKeys())
                {
                    if (l_Key.characteristic != l_Char)
                        continue;

                    var l_Data = p_Level.GetDifficultyBeatmapData(in l_Key);
                    if (l_Data == null || l_Data.notesCount <= 0)
                        continue;

                    float l_Nps = l_Data.notesCount / p_Level.songDuration;
                    if (l_Nps < l_MinNps) l_MinNps = l_Nps;
                    if (l_Nps > l_MaxNps) l_MaxNps = l_Nps;
                }

                if (l_MaxNps <= 0.01f)
                    return string.Empty;

                string l_Unit = SMLoc.Pick("NPS", "куб/с");
                if (l_MaxNps - l_MinNps < 0.15f)
                    return $"{l_MaxNps:0.0} {l_Unit}";
                return $"{l_MinNps:0.0}-{l_MaxNps:0.0} {l_Unit}";
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string BuildDiffChips(BeatmapLevel p_Level)
        {
            if (p_Level == null)
                return string.Empty;

            var l_SB = new StringBuilder();
            try
            {
                var l_Chars = p_Level.GetCharacteristics(GameplayType.BeatSaber);
                if (l_Chars != null && l_Chars.Length > 0)
                {
                    var l_Char = l_Chars.Contains(BeatmapCharacteristic.Standard) ? BeatmapCharacteristic.Standard : l_Chars[0];
                    var l_Diffs = p_Level.GetDifficulties(GameplayType.BeatSaber, l_Char);
                    if (l_Diffs != null)
                    {
                        foreach (var l_D in l_Diffs.OrderBy(d => (int)d))
                        {
                            int l_Int = (int)l_D;
                            l_SB.Append($"<color={ScoreFormatHelper.GetDiffColor(l_Int)}>[{ScoreFormatHelper.GetShortDiffCode(l_Int)}]</color>");
                        }
                    }
                }
            }
            catch
            {
            }

            return l_SB.ToString();
        }

        private void OnSongSlotClicked(int p_Slot)
        {
            int l_Idx = m_PageIndex * PageSize + p_Slot;
            if (l_Idx < 0 || l_Idx >= m_Filtered.Count)
                return;

            SelectLevel(m_Filtered[l_Idx]);
        }

        private void SelectLevel(BeatmapLevel p_Level)
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (p_Level == null || l_Lobby == null || !l_Lobby.IsInLobby)
                return;
            if (!l_Lobby.IsHost && !SMConfig.Instance.AllowClientSongSelect)
                return;

            var l_Chars = p_Level.GetCharacteristics(GameplayType.BeatSaber);
            var l_Char = l_Chars != null && l_Chars.Length > 0
                ? (l_Chars.Contains(BeatmapCharacteristic.Standard) ? BeatmapCharacteristic.Standard : l_Chars[0])
                : BeatmapCharacteristic.Standard;

            var l_Diffs = p_Level.GetDifficulties(GameplayType.BeatSaber, l_Char).ToList();
            BeatmapDifficulty l_Diff = BeatmapDifficulty.Normal;
            if (l_Diffs.Count > 0)
                l_Diff = l_Diffs.Contains(BeatmapDifficulty.Expert) ? BeatmapDifficulty.Expert : l_Diffs[l_Diffs.Count - 1];

            l_Lobby.SetSelectedSong(p_Level.levelID, p_Level.songName, l_Char.SerializedName(), (int)l_Diff);
            RenderPage();
        }
    }
}
