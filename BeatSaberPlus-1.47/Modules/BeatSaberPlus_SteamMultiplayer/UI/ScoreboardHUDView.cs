using CP_SDK.XUI;
using Steamworks;
using System;
using System.Linq;
using System.Text;
using TMPro;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Floating in-game scoreboard HUD showing live scores and rank for all lobby players.
    /// </summary>
    internal sealed class ScoreboardHUDView : CP_SDK.UI.ViewController<ScoreboardHUDView>
    {
        private const long MinRefreshIntervalTicks = 100 * TimeSpan.TicksPerMillisecond; // 0.1s (10 Hz)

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

            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby)
                return;

            m_LastRefreshTicks = l_NowTicks;

            var l_Members = l_Lobby.GetMembersSnapshot()
                .OrderByDescending(x => x.LiveScore)
                .ToList();

            ulong l_LocalId = SteamAPI.IsSteamRunning() ? SteamUser.GetSteamID().m_SteamID : 0;
            int l_Rank = 1;
            int l_Total = l_Members.Count;
            if (l_LocalId != 0)
            {
                int l_Idx = l_Members.FindIndex(x => x.SteamId.m_SteamID == l_LocalId);
                if (l_Idx >= 0)
                    l_Rank = l_Idx + 1;
            }

            bool l_Compact = SMConfig.Instance.CompactHUD;
            string l_HeaderStr = l_Compact
                ? $"<b><color=#55CCFF>#{l_Rank}/{l_Total}</color></b>"
                : $"Steam Multiplayer  |  Rank: <b><color=#55CCFF>{l_Rank}/{l_Total}</color></b>";

            var l_SB = new StringBuilder();
            int l_TopScore = l_Members.Count > 0 ? l_Members[0].LiveScore : 0;
            for (int l_I = 0; l_I < l_Members.Count; ++l_I)
            {
                var l_M = l_Members[l_I];
                bool l_IsLocal = l_LocalId != 0 && l_M.SteamId.m_SteamID == l_LocalId;
                string l_RankColor = ScoreFormatHelper.GetRankColor(l_I);
                string l_Arrow = l_IsLocal ? "<color=#55CCFF>►</color> " : "  ";

                if (l_Compact)
                {
                    string l_ShortName = l_M.Name ?? string.Empty;
                    if (l_ShortName.Length > 14)
                        l_ShortName = l_ShortName.Substring(0, 12) + "..";

                    string l_ShortStatus = (l_M.Quit || l_M.Failed || l_M.Finished || l_M.IsPaused)
                        ? " " + ScoreFormatHelper.GetStatusTag(l_M.IsPaused, l_M.Quit, l_M.Failed, l_M.Finished, true)
                        : string.Empty;

                    l_SB.AppendLine($"{l_Arrow}<color={l_RankColor}>#{l_I + 1}</color> <b>{l_ShortName}</b> {l_M.LiveAccuracy:F1}% {l_M.LiveScore:N0}{l_ShortStatus}");
                }
                else
                {
                    string l_Grade = ScoreFormatHelper.GetRankLabel(l_M.LiveAccuracy);
                    string l_Delta = ScoreFormatHelper.FormatScoreDelta(l_I, l_TopScore, l_M.LiveScore);
                    string l_Combo = ScoreFormatHelper.FormatComboTag(l_M.Failed, l_M.Quit, l_M.FullCombo, l_M.LiveMisses);
                    string l_Status = ScoreFormatHelper.GetStatusTag(l_M.IsPaused, l_M.Quit, l_M.Failed, l_M.Finished, true);
                    l_SB.AppendLine($"{l_Arrow}<color={l_RankColor}>#{l_I + 1}</color> <b>{l_M.Name}</b> [{l_Grade}] {l_M.LiveAccuracy:F1}%  {l_M.LiveScore:N0}{l_Delta} ({l_M.LiveCombo}x){l_Combo} {l_Status}");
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
