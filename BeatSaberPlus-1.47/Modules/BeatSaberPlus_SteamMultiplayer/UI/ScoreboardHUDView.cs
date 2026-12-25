using CP_SDK.XUI;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Floating in-game scoreboard HUD showing live scores and rank for active match participants.
    /// </summary>
    internal sealed class ScoreboardHUDView : CP_SDK.UI.ViewController<ScoreboardHUDView>
    {
        private const long MinRefreshIntervalTicks = 100 * TimeSpan.TicksPerMillisecond; // 0.1s (10 Hz)
        private const int MaxTopRows = 6;

        private XUIText m_HeaderText;
        private XUIText m_BoardText;

        private long m_LastRefreshTicks;
        private string m_LastHeaderText;
        private string m_LastBoardText;
        private bool m_LastCompact;

        protected override sealed void OnViewCreation()
        {
            Templates.FullRectLayout(
                XUIText.Make("Steam Multiplayer")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(4.2f)
                    .Bind(ref m_HeaderText),

                XUIText.Make("Waiting for scores...")
                    .SetAlign(TextAlignmentOptions.TopLeft)
                    .SetFontSize(SMConfig.Instance.CompactHUD ? 2.9f : 3.4f)
                    .Bind(ref m_BoardText)
            )
            .SetSpacing(1f)
            .SetPadding(2)
            .BuildUI(transform);

            m_LastCompact = SMConfig.Instance.CompactHUD;
        }

        public void RefreshScores(bool p_Force = false)
        {
            if (m_BoardText == null)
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
                l_DriftBadge = $"  <size=75%><color=#FFCC66>[{l_Sign}{l_Drift:F1}s]</color></size>";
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
                    : $"Steam Multiplayer  |  Rank: <b><color=#55CCFF>{l_Rank}/{l_Total}</color></b>{l_DriftBadge}";
            }
            else
            {
                l_HeaderStr = l_Compact
                    ? $"<b><color=#55CCFF>[SPEC] {l_Total}p</color></b>{l_DriftBadge}"
                    : $"Steam Multiplayer  |  <b><color=#55CCFF>[SPEC]</color></b> ({l_Total}p){l_DriftBadge}";
            }

            var l_SB = new StringBuilder();
            if (l_Total == 0)
            {
                l_SB.Append("Waiting for active players...");
            }
            else
            {
                bool l_FreeDiff = l_Lobby.FreeDifficulty;
                int l_RoomDiff = l_Lobby.SelectedSong?.Difficulty ?? (int)BeatmapDifficulty.Normal;
                int l_TopScore = l_Members[0].LiveScore;

                int l_TopCount = Math.Min(MaxTopRows, l_Members.Count);
                var l_DisplayIndices = new List<int>(MaxTopRows + 1);
                for (int l_I = 0; l_I < l_TopCount; ++l_I)
                    l_DisplayIndices.Add(l_I);
                if (l_LocalIdx >= MaxTopRows)
                    l_DisplayIndices.Add(l_LocalIdx);

                for (int l_D = 0; l_D < l_DisplayIndices.Count; ++l_D)
                {
                    int l_I = l_DisplayIndices[l_D];
                    var l_M = l_Members[l_I];
                    bool l_IsLocal = l_LocalId != 0 && l_M.SteamId.m_SteamID == l_LocalId;
                    string l_RankColor = ScoreFormatHelper.GetRankColor(l_I);
                    string l_Arrow = l_IsLocal ? "<color=#55CCFF>></color> " : "  ";
                    string l_DiffBadge = l_FreeDiff
                        ? " " + ScoreFormatHelper.FormatDiffBadge(l_M.SelectedDifficulty >= 0 ? l_M.SelectedDifficulty : l_RoomDiff)
                        : string.Empty;

                    if (l_Compact)
                    {
                        string l_ShortName = l_M.Name ?? string.Empty;
                        if (l_ShortName.Length > 14)
                            l_ShortName = l_ShortName.Substring(0, 12) + "..";
                        l_ShortName = ScoreFormatHelper.EscapeTMP(l_ShortName);

                        string l_ShortStatus = (l_M.Quit || l_M.Failed || l_M.Finished || l_M.IsPaused)
                            ? " " + ScoreFormatHelper.GetStatusTag(l_M.IsPaused, l_M.Quit, l_M.Failed, l_M.Finished, true)
                            : string.Empty;

                        l_SB.AppendLine($"{l_Arrow}<color={l_RankColor}>#{l_I + 1}</color> <b>{l_ShortName}</b>{l_DiffBadge} {l_M.LiveAccuracy:F1}% {l_M.LiveScore:N0}{l_ShortStatus}");
                    }
                    else
                    {
                        string l_SafeName = ScoreFormatHelper.EscapeTMP(l_M.Name);
                        string l_Grade = ScoreFormatHelper.GetRankLabel(l_M.LiveAccuracy);
                        string l_Delta = ScoreFormatHelper.FormatScoreDelta(l_I, l_TopScore, l_M.LiveScore);
                        string l_Combo = ScoreFormatHelper.FormatComboTag(l_M.Failed, l_M.Quit, l_M.FullCombo, l_M.LiveMisses);
                        string l_Status = ScoreFormatHelper.GetStatusTag(l_M.IsPaused, l_M.Quit, l_M.Failed, l_M.Finished, true);
                        l_SB.AppendLine($"{l_Arrow}<color={l_RankColor}>#{l_I + 1}</color> <b>{l_SafeName}</b>{l_DiffBadge} [{l_Grade}] {l_M.LiveAccuracy:F1}%  {l_M.LiveScore:N0}{l_Delta} ({l_M.LiveCombo}x){l_Combo} {l_Status}");
                    }
                }
            }

            string l_BoardStr = l_SB.ToString();
            bool l_HeaderChanged = !string.Equals(l_HeaderStr, m_LastHeaderText, StringComparison.Ordinal);
            bool l_BoardChanged = !string.Equals(l_BoardStr, m_LastBoardText, StringComparison.Ordinal);
            bool l_CompactChanged = l_Compact != m_LastCompact;

            if (!p_Force && !l_HeaderChanged && !l_BoardChanged && !l_CompactChanged)
                return;

            m_LastHeaderText = l_HeaderStr;
            m_LastBoardText = l_BoardStr;
            m_LastCompact = l_Compact;

            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                if (m_HeaderText != null && m_HeaderText.Element != null && (p_Force || l_HeaderChanged || l_CompactChanged))
                    m_HeaderText.SetText(l_HeaderStr);

                if (m_BoardText != null && m_BoardText.Element != null)
                {
                    if (p_Force || l_CompactChanged)
                        m_BoardText.SetFontSize(l_Compact ? 2.9f : 3.4f);
                    if (p_Force || l_BoardChanged || l_CompactChanged)
                        m_BoardText.SetText(l_BoardStr);
                }
            });
        }
    }
}
