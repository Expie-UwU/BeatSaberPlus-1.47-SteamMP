using CP_SDK.XUI;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Floating in-game scoreboard HUD using 7 pooled rank-row cards with horizontal progress fill bars.
    /// Zero per-frame heap churn when throttled at 10 Hz with dirty-checking.
    /// </summary>
    internal sealed class ScoreboardHUDView : CP_SDK.UI.ViewController<ScoreboardHUDView>
    {
        private const long MinRefreshIntervalTicks = 100 * TimeSpan.TicksPerMillisecond; // 10 Hz
        private const int MaxTopRows = 6;
        private const int MaxPooledRows = MaxTopRows + 1;

        private static readonly Color s_RowNormalBg = new Color(0.06f, 0.09f, 0.17f, 0.72f);
        private static readonly Color s_RowLocalBg  = new Color(0.08f, 0.30f, 0.52f, 0.88f);
        private static readonly Color s_FillNormal  = new Color(0.32f, 0.44f, 0.62f, 0.28f);
        private static readonly Color s_FillLocal   = new Color(0.18f, 0.72f, 1.00f, 0.36f);

        private sealed class HudRowCard
        {
            public XUIHLayout Root;
            public XUIHLayout FillBar;
            public XUIText Text;
            public string LastText;
            public bool LastIsLocal;
            public float LastFill = -1f;
            public bool LastActive;
        }

        private readonly HudRowCard[] m_Rows = new HudRowCard[MaxPooledRows];
        private XUIText m_HeaderText;
        private XUIText m_EmptyText;

        private long m_LastRefreshTicks;
        private string m_LastHeaderText;
        private bool m_LastCompact;

        protected override sealed void OnViewCreation()
        {
            var l_Items = new List<IXUIElement>(MaxPooledRows + 2)
            {
                XUIHLayout.Make(
                    XUIVLayout.Make(
                        XUIText.Make("Steam Multiplayer")
                            .SetAlign(TextAlignmentOptions.Center)
                            .SetFontSize(3.8f)
                            .Bind(ref m_HeaderText)
                    )
                    .SetWidth(94f)
                    .SetPadding(0)
                )
                .SetWidth(96f)
                .SetPadding(1)
                .SetBackground(true, new Color(0.08f, 0.16f, 0.28f, 0.82f), true),

                XUIText.Make("Waiting for active players...")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(2.8f)
                    .Bind(ref m_EmptyText)
            };

            for (int l_I = 0; l_I < MaxPooledRows; ++l_I)
            {
                var l_Card = new HudRowCard();
                m_Rows[l_I] = l_Card;

                l_Items.Add(
                    XUIHLayout.Make(
                        XUIHLayout.Make()
                            .SetWidth(92f)
                            .SetHeight(4.0f)
                            .SetPadding(0)
                            .SetBackground(true, s_FillNormal, false)
                            .SetBackgroundFillMethod(Image.FillMethod.Horizontal)
                            .SetBackgroundFillAmount(0f)
                            .OnReady(x =>
                            {
                                var l_LE = x.GetComponent<LayoutElement>() ?? x.gameObject.AddComponent<LayoutElement>();
                                l_LE.ignoreLayout = true;
                                var l_RT = x.RTransform;
                                if (l_RT != null)
                                {
                                    l_RT.anchorMin = Vector2.zero;
                                    l_RT.anchorMax = Vector2.one;
                                    l_RT.offsetMin = Vector2.zero;
                                    l_RT.offsetMax = Vector2.zero;
                                }
                            })
                            .Bind(ref l_Card.FillBar),

                        XUIVLayout.Make(
                            XUIText.Make("")
                                .SetAlign(TextAlignmentOptions.MidlineLeft)
                                .SetFontSize(SMConfig.Instance.CompactHUD ? 2.65f : 3.05f)
                                .SetOverflowMode(TextOverflowModes.Ellipsis)
                                .SetWrapping(false)
                                .Bind(ref l_Card.Text)
                        )
                        .SetWidth(92f)
                        .SetPadding(0)
                    )
                    .SetWidth(96f)
                    .SetHeight(4.6f)
                    .SetPadding(1)
                    .SetSpacing(0)
                    .SetBackground(true, s_RowNormalBg, false)
                    .Bind(ref l_Card.Root)
                );
            }

            Templates.FullRectLayout(l_Items.ToArray())
                .SetSpacing(0.65f)
                .SetPadding(2)
                .BuildUI(transform);

            for (int l_I = 0; l_I < MaxPooledRows; ++l_I)
                m_Rows[l_I].Root?.SetActive(false);

            m_LastCompact = SMConfig.Instance.CompactHUD;
        }

        public void RefreshScores(bool p_Force = false)
        {
            if (m_HeaderText == null)
                return;

            long l_NowTicks = DateTime.UtcNow.Ticks;
            if (!p_Force && l_NowTicks - m_LastRefreshTicks < MinRefreshIntervalTicks)
                return;

            var l_Mod = SteamMultiplayer.Instance;
            var l_Lobby = l_Mod?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby)
                return;

            m_LastRefreshTicks = l_NowTicks;

            var l_Members = l_Lobby.GetMembersSnapshot()
                .Where(x => x.InGame || x.Finished || x.Failed)
                .OrderByDescending(x => x.LiveScore)
                .ToList();

            ulong l_LocalId = SteamAPI.IsSteamRunning() ? SteamUser.GetSteamID().m_SteamID : 0;
            int l_LocalIdx = l_LocalId != 0
                ? l_Members.FindIndex(x => x.SteamId.m_SteamID == l_LocalId)
                : -1;
            int l_Rank = l_LocalIdx >= 0 ? l_LocalIdx + 1 : 1;
            int l_Total = l_Members.Count;

            float l_Drift = l_Mod?.GameplaySync != null ? l_Mod.GameplaySync.CurrentSyncDriftSeconds : 0f;
            string l_DriftBadge = string.Empty;
            if (Mathf.Abs(l_Drift) > 0.30f)
            {
                string l_Sign = l_Drift >= 0f ? "+" : string.Empty;
                l_DriftBadge = $"  <size=78%><color=#FFCC66>[{l_Sign}{l_Drift:F1}s]</color></size>";
            }

            bool l_Compact = SMConfig.Instance.CompactHUD;
            string l_HeaderStr;
            if (l_Total == 0)
            {
                l_HeaderStr = l_Compact
                    ? $"<b><color=#55CCFF>Co-op</color></b>{l_DriftBadge}"
                    : $"Steam Multiplayer{l_DriftBadge}";
            }
            else if (l_LocalIdx >= 0)
            {
                l_HeaderStr = l_Compact
                    ? $"<b><color=#55CCFF>#{l_Rank}/{l_Total}</color></b>{l_DriftBadge}"
                    : $"{SMLoc.Pick("Rank", "Ранг")} <b><color=#55CCFF>#{l_Rank}/{l_Total}</color></b>{l_DriftBadge}";
            }
            else
            {
                l_HeaderStr = l_Compact
                    ? $"<b><color=#55CCFF>[SPEC] {l_Total}p</color></b>{l_DriftBadge}"
                    : $"<b><color=#55CCFF>[SPEC]</color></b> ({l_Total}p){l_DriftBadge}";
            }

            bool l_CompactChanged = m_LastCompact != l_Compact;
            if (p_Force || l_CompactChanged)
            {
                m_LastCompact = l_Compact;
                float l_FontSize = l_Compact ? 2.65f : 3.05f;
                for (int l_I = 0; l_I < MaxPooledRows; ++l_I)
                    m_Rows[l_I].Text?.SetFontSize(l_FontSize);
            }

            if (p_Force || l_HeaderStr != m_LastHeaderText)
            {
                m_LastHeaderText = l_HeaderStr;
                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
                {
                    if (m_HeaderText != null && m_HeaderText.Element != null)
                        m_HeaderText.SetText(l_HeaderStr);
                });
            }

            if (l_Total == 0)
            {
                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
                {
                    m_EmptyText?.SetActive(true);
                    m_EmptyText?.SetText(SMLoc.Pick("Waiting for active players...", "Ожидание активных игроков..."));
                    for (int l_I = 0; l_I < MaxPooledRows; ++l_I)
                    {
                        if (m_Rows[l_I].LastActive)
                        {
                            m_Rows[l_I].LastActive = false;
                            m_Rows[l_I].Root?.SetActive(false);
                        }
                    }
                });
                return;
            }

            bool l_FreeDiff = l_Lobby.FreeDifficulty;
            int l_RoomDiff = l_Lobby.SelectedSong?.Difficulty ?? (int)BeatmapDifficulty.Normal;
            int l_TopScore = Math.Max(1, l_Members[0].LiveScore);

            int l_TopCount = Math.Min(MaxTopRows, l_Members.Count);
            var l_DisplayIndices = new List<int>(MaxPooledRows);
            for (int l_I = 0; l_I < l_TopCount; ++l_I)
                l_DisplayIndices.Add(l_I);
            if (l_LocalIdx >= MaxTopRows)
                l_DisplayIndices.Add(l_LocalIdx);

            var l_Updates = new (bool Active, string Text, bool IsLocal, float Fill)[MaxPooledRows];
            for (int l_D = 0; l_D < l_DisplayIndices.Count && l_D < MaxPooledRows; ++l_D)
            {
                int l_I = l_DisplayIndices[l_D];
                var l_M = l_Members[l_I];
                bool l_IsLocal = l_LocalId != 0 && l_M.SteamId.m_SteamID == l_LocalId;
                string l_RankColor = ScoreFormatHelper.GetRankColor(l_I);
                string l_DiffBadge = l_FreeDiff
                    ? " " + ScoreFormatHelper.FormatDiffBadge(l_M.SelectedDifficulty >= 0 ? l_M.SelectedDifficulty : l_RoomDiff)
                    : string.Empty;

                string l_RowText;
                if (l_Compact)
                {
                    string l_ShortName = l_M.Name ?? string.Empty;
                    if (l_ShortName.Length > 14)
                        l_ShortName = l_ShortName.Substring(0, 12) + "..";
                    l_ShortName = ScoreFormatHelper.EscapeTMP(l_ShortName);

                    string l_Status = ScoreFormatHelper.GetStatusTag(l_M.IsPaused, l_M.Quit, l_M.Failed, l_M.Finished, true);
                    l_RowText = $"<color={l_RankColor}><b>#{l_I + 1}</b></color> <b>{l_ShortName}</b>{l_DiffBadge}  {l_M.LiveAccuracy:F1}%  {l_Status}";
                }
                else
                {
                    string l_Name = ScoreFormatHelper.EscapeTMP(l_M.Name);
                    string l_Status = ScoreFormatHelper.GetStatusTag(l_M.IsPaused, l_M.Quit, l_M.Failed, l_M.Finished);
                    string l_Combo = ScoreFormatHelper.FormatComboTag(l_M.Failed, l_M.Quit, l_M.FullCombo, l_M.LiveMisses);
                    string l_Delta = ScoreFormatHelper.FormatScoreDelta(l_I, l_TopScore, l_M.LiveScore);
                    l_RowText = $"<color={l_RankColor}><b>#{l_I + 1}</b></color> <b>{l_Name}</b>{l_DiffBadge}  {l_M.LiveAccuracy:F1}%  {l_M.LiveScore:N0}{l_Delta}{l_Combo}  {l_Status}";
                }

                float l_Fill = Mathf.Clamp01(l_M.LiveScore / (float)l_TopScore);
                l_Updates[l_D] = (true, l_RowText, l_IsLocal, l_Fill);
            }

            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                m_EmptyText?.SetActive(false);

                for (int l_I = 0; l_I < MaxPooledRows; ++l_I)
                {
                    var l_Card = m_Rows[l_I];
                    var l_U = l_Updates[l_I];

                    if (p_Force || l_Card.LastActive != l_U.Active)
                    {
                        l_Card.LastActive = l_U.Active;
                        l_Card.Root?.SetActive(l_U.Active);
                    }

                    if (!l_U.Active)
                        continue;

                    if (p_Force || l_Card.LastIsLocal != l_U.IsLocal)
                    {
                        l_Card.LastIsLocal = l_U.IsLocal;
                        l_Card.Root?.SetBackgroundColor(l_U.IsLocal ? s_RowLocalBg : s_RowNormalBg);
                        l_Card.FillBar?.SetBackgroundColor(l_U.IsLocal ? s_FillLocal : s_FillNormal);
                    }

                    if (p_Force || Mathf.Abs(l_Card.LastFill - l_U.Fill) > 0.005f)
                    {
                        l_Card.LastFill = l_U.Fill;
                        l_Card.FillBar?.SetBackgroundFillAmount(l_U.Fill);
                    }

                    if (p_Force || l_Card.LastText != l_U.Text)
                    {
                        l_Card.LastText = l_U.Text;
                        l_Card.Text?.SetText(l_U.Text);
                    }
                }
            });
        }
    }
}
