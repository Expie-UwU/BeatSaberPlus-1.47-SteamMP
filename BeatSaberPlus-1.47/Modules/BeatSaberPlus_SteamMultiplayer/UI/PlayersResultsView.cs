using ChatPlexMod_SteamMultiplayer.Network;
using CP_SDK.XUI;
using Steamworks;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Right-panel view showing lobby players (with ping, status, diff/req badges, hide avatar & host kick controls)
    /// and Last Match / Session standings.
    /// </summary>
    internal sealed class PlayersResultsView : CP_SDK.UI.ViewController<PlayersResultsView>
    {
        private const int MaxPlayerRows = 16;

        private static readonly Color s_RowBg       = new Color(0.10f, 0.12f, 0.18f, 0.65f);
        private static readonly Color s_ActiveTabBg = new Color(0.14f, 0.54f, 0.95f, 1.0f);
        private static readonly Color s_HiddenBtnBg = new Color(0.60f, 0.35f, 0.12f, 0.95f);
        private static readonly Color s_NormalBtnBg = new Color(0.19f, 0.21f, 0.27f, 0.92f);
        private static readonly Color s_KickBtnBg   = new Color(0.55f, 0.14f, 0.16f, 0.95f);

        private sealed class PlayerRow
        {
            public XUIHLayout Root;
            public XUIText InfoText;
            public XUISecondaryButton HideBtn;
            public XUISecondaryButton KickBtn;
            public ulong SteamId;
            public string Name;
        }

        private readonly PlayerRow[] m_PlayerRows = new PlayerRow[MaxPlayerRows];
        private XUIText m_EmptyPlayersText;
        private XUISecondaryButton m_LastMatchTabBtn;
        private XUISecondaryButton m_SessionTabBtn;
        private XUISecondaryButton m_ResetSessionBtn;
        private XUIText m_ResultsText;

        private bool m_ShowSessionTab;
        private SteamLobbyManager m_SubscribedLobby;

        protected override sealed void OnViewCreation()
        {
            var l_PlayerItems = new List<IXUIElement>(MaxPlayerRows + 1)
            {
                XUIText.Make("Not in a lobby.")
                    .SetAlign(TextAlignmentOptions.TopLeft)
                    .SetFontSize(3.2f)
                    .Bind(ref m_EmptyPlayersText)
            };

            for (int l_I = 0; l_I < MaxPlayerRows; ++l_I)
            {
                int l_Slot = l_I;
                var l_Row = new PlayerRow();
                m_PlayerRows[l_Slot] = l_Row;

                // Total row width: InfoText(64) + HideBtn(12) + KickBtn(11) + Padding(2) + Spacing(2) = 91f <= 96f viewport
                var l_Layout = XUIHLayout.Make(
                    XUIVLayout.Make(
                        XUIText.Make("")
                            .SetAlign(TextAlignmentOptions.MidlineLeft)
                            .SetFontSize(2.6f)
                            .SetOverflowMode(TextOverflowModes.Ellipsis)
                            .SetWrapping(false)
                            .Bind(ref l_Row.InfoText)
                    )
                    .SetWidth(64f)
                    .SetPadding(0),

                    XUISecondaryButton.Make("Hide", () => OnToggleHideClicked(l_Slot))
                        .SetFontSize(2.3f)
                        .SetWidth(12f)
                        .SetHeight(4.8f)
                        .Bind(ref l_Row.HideBtn),

                    XUISecondaryButton.Make("Kick", () => OnKickClicked(l_Slot))
                        .SetFontSize(2.3f)
                        .SetWidth(11f)
                        .SetHeight(4.8f)
                        .SetBackgroundColor(s_KickBtnBg)
                        .Bind(ref l_Row.KickBtn)
                )
                .SetWidth(91f)
                .SetPadding(1)
                .SetSpacing(1f)
                .SetBackground(true, s_RowBg, true)
                .OnReady(x =>
                {
                    if (x.HOrVLayoutGroup != null)
                        x.HOrVLayoutGroup.childAlignment = TextAnchor.MiddleLeft;
                })
                .Bind(ref l_Row.Root);

                l_PlayerItems.Add(l_Layout);
            }

            Templates.FullRectLayout(
                Templates.TitleBar("Players & Controls"),

                Templates.ScrollableInfos(30f, l_PlayerItems.ToArray()),

                XUIHLayout.Make(
                    XUISecondaryButton.Make("Last Match", () => SetResultsTab(false))
                        .SetFontSize(2.6f)
                        .SetWidth(34f)
                        .SetHeight(5.4f)
                        .Bind(ref m_LastMatchTabBtn),

                    XUISecondaryButton.Make("Session", () => SetResultsTab(true))
                        .SetFontSize(2.6f)
                        .SetWidth(28f)
                        .SetHeight(5.4f)
                        .Bind(ref m_SessionTabBtn),

                    XUISecondaryButton.Make("Reset", OnResetSessionClicked)
                        .SetFontSize(2.5f)
                        .SetWidth(18f)
                        .SetHeight(5.4f)
                        .SetBackgroundColor(s_KickBtnBg)
                        .Bind(ref m_ResetSessionBtn)
                )
                .SetPadding(0)
                .SetSpacing(1.8f),

                Templates.ScrollableInfos(23f,
                    XUIText.Make("No match finished yet.")
                        .SetAlign(TextAlignmentOptions.TopLeft)
                        .SetFontSize(3.0f)
                        .Bind(ref m_ResultsText)
                )
            )
            .SetSpacing(1.4f)
            .SetPadding(2)
            .SetBackground(true, null, true)
            .BuildUI(transform);

            RefreshUI();
        }

        protected override sealed void OnViewActivation()
        {
            SubscribeLobby();
            RefreshUI();
        }

        protected override sealed void OnViewDeactivation()
        {
            UnsubscribeLobby();
        }

        protected override sealed void OnViewDestruction()
        {
            UnsubscribeLobby();
        }

        private void SubscribeLobby()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (m_SubscribedLobby == l_Lobby)
                return;

            UnsubscribeLobby();
            if (l_Lobby != null)
            {
                m_SubscribedLobby = l_Lobby;
                m_SubscribedLobby.OnSessionStatsChanged += RefreshUI;
            }
        }

        private void UnsubscribeLobby()
        {
            if (m_SubscribedLobby != null)
            {
                m_SubscribedLobby.OnSessionStatsChanged -= RefreshUI;
                m_SubscribedLobby = null;
            }
        }

        private void SetResultsTab(bool p_Session)
        {
            if (m_ShowSessionTab == p_Session)
                return;

            m_ShowSessionTab = p_Session;
            RefreshUI();
        }

        private void OnResetSessionClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby || !l_Lobby.IsHost)
                return;

            ShowConfirmationModal(
                "Reset session standings for all players?",
                p_Confirmed =>
                {
                    if (p_Confirmed)
                        SteamMultiplayer.Instance?.LobbyManager?.ResetSessionStats();
                }
            );
        }

        private void OnToggleHideClicked(int p_Slot)
        {
            if (p_Slot < 0 || p_Slot >= MaxPlayerRows)
                return;

            ulong l_Id = m_PlayerRows[p_Slot].SteamId;
            if (l_Id == 0)
                return;

            SteamMultiplayer.Instance?.AvatarSync?.ToggleHidePlayer(l_Id);
            RefreshUI();
        }

        private void OnKickClicked(int p_Slot)
        {
            if (p_Slot < 0 || p_Slot >= MaxPlayerRows)
                return;

            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby || !l_Lobby.IsHost)
                return;

            ulong l_Id = m_PlayerRows[p_Slot].SteamId;
            string l_Name = m_PlayerRows[p_Slot].Name;
            if (l_Id == 0)
                return;

            string l_SafeName = ScoreFormatHelper.EscapeTMP(l_Name);
            ShowConfirmationModal(
                $"Kick <b>{l_SafeName}</b> from the lobby?",
                p_Confirmed =>
                {
                    if (p_Confirmed)
                        SteamMultiplayer.Instance?.LobbyManager?.KickMember(new CSteamID(l_Id));
                }
            );
        }

        public void RefreshUI()
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                if (m_EmptyPlayersText == null || m_EmptyPlayersText.Element == null)
                    return;

                var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
                var l_AvatarSync = SteamMultiplayer.Instance?.AvatarSync;
                bool l_InLobby = l_Lobby != null && l_Lobby.IsInLobby;
                bool l_LocalIsHost = l_InLobby && l_Lobby.IsHost;

                m_LastMatchTabBtn?.SetBackgroundColor(!m_ShowSessionTab ? s_ActiveTabBg : s_NormalBtnBg);
                m_SessionTabBtn?.SetBackgroundColor(m_ShowSessionTab ? s_ActiveTabBg : s_NormalBtnBg);
                if (m_ResetSessionBtn != null)
                {
                    bool l_ShowReset = m_ShowSessionTab && l_InLobby && l_LocalIsHost;
                    m_ResetSessionBtn.SetActive(l_ShowReset);
                    m_ResetSessionBtn.SetInteractable(l_ShowReset);
                }

                if (!l_InLobby)
                {
                    m_EmptyPlayersText.SetActive(true);
                    m_EmptyPlayersText.SetText("Not in a lobby.");
                    for (int l_I = 0; l_I < MaxPlayerRows; ++l_I)
                        m_PlayerRows[l_I].Root?.SetActive(false);

                    m_ResultsText?.SetText(m_ShowSessionTab ? "No session matches recorded yet." : "No match finished yet.");
                    return;
                }

                var l_Members = l_Lobby.GetMembersSnapshot();
                ulong l_LocalId = SteamAPI.IsSteamRunning() ? SteamUser.GetSteamID().m_SteamID : 0;
                bool l_FreeDiff = l_Lobby.FreeDifficulty;
                int l_RoomDiff = l_Lobby.SelectedSong?.Difficulty ?? (int)BeatmapDifficulty.Normal;

                m_EmptyPlayersText.SetActive(l_Members.Count == 0);

                for (int l_I = 0; l_I < MaxPlayerRows; ++l_I)
                {
                    var l_Row = m_PlayerRows[l_I];
                    if (l_Row?.Root == null || l_Row.Root.Element == null)
                        continue;

                    if (l_I >= l_Members.Count)
                    {
                        l_Row.SteamId = 0;
                        l_Row.Name = null;
                        l_Row.Root.SetActive(false);
                        continue;
                    }

                    var l_M = l_Members[l_I];
                    bool l_IsLocal = l_LocalId != 0 && l_M.SteamId.m_SteamID == l_LocalId;
                    l_Row.SteamId = l_M.SteamId.m_SteamID;
                    l_Row.Name = l_M.Name;
                    l_Row.Root.SetActive(true);

                    string l_Role = l_M.IsHost ? "<color=#FFD54F>[H]</color>" : "<color=#AAAAAA>[C]</color>";
                    string l_SafeName = ScoreFormatHelper.EscapeTMP(l_M.Name);
                    string l_Ping = (!l_IsLocal && l_M.PingMs >= 0) ? $" {ScoreFormatHelper.FormatPing(l_M.PingMs)}" : string.Empty;
                    string l_DiffBadge = l_FreeDiff
                        ? $" {ScoreFormatHelper.FormatDiffBadge(l_M.SelectedDifficulty >= 0 ? l_M.SelectedDifficulty : l_RoomDiff)}"
                        : string.Empty;

                    string l_State;
                    if (l_M.InGame)
                    {
                        if (l_M.Quit)
                            l_State = "<color=#FF8844>[QUIT]</color>";
                        else if (l_M.Failed)
                            l_State = "<color=#FF5555>[FAIL]</color>";
                        else if (l_M.IsPaused)
                            l_State = "<color=#FFCC33>[PAUSED]</color>";
                        else
                            l_State = $"<color=#55CCFF>IN GAME ({l_M.LiveAccuracy:F1}% | {l_M.LiveScore:N0})</color>";
                    }
                    else if (l_M.IsReady)
                    {
                        l_State = "<color=#55FF55>READY</color>";
                    }
                    else
                    {
                        l_State = "<color=#FFAA00>WAIT</color>";
                    }

                    string l_Map = l_M.HasSong ? "<color=#55FF55>[MAP]</color>" : "<color=#FF5555>[NO MAP]</color>";
                    string l_ReqBadge = l_M.HasMissingRequirements ? " <color=#FF5555>[REQ!]</color>" : string.Empty;
                    var l_VerStatus = l_Lobby.GetMemberVersionStatus(l_M);
                    string l_VerBadge = l_VerStatus == EMemberVersionStatus.Older
                        ? " <color=#FF5555>[OLD VER]</color>"
                        : (l_VerStatus == EMemberVersionStatus.Newer ? " <color=#FFAA33>[NEW VER]</color>" : string.Empty);

                    l_Row.InfoText?.SetText($"{l_Role} <b>{l_SafeName}</b>{l_Ping}{l_DiffBadge} {l_State} {l_Map}{l_ReqBadge}{l_VerBadge}");

                    if (l_Row.HideBtn != null)
                    {
                        l_Row.HideBtn.SetActive(!l_IsLocal);
                        if (!l_IsLocal)
                        {
                            bool l_Hidden = l_AvatarSync != null && l_AvatarSync.IsPlayerHidden(l_M.SteamId.m_SteamID);
                            l_Row.HideBtn.SetText(l_Hidden ? "Show" : "Hide");
                            l_Row.HideBtn.SetBackgroundColor(l_Hidden ? s_HiddenBtnBg : s_NormalBtnBg);
                        }
                    }

                    l_Row.KickBtn?.SetActive(l_LocalIsHost && !l_IsLocal);
                }

                if (m_ShowSessionTab)
                {
                    RenderSessionStandings(l_Lobby);
                    return;
                }

                RenderLastMatchResults(l_Lobby, l_Members);
            });
        }

        private void RenderSessionStandings(SteamLobbyManager p_Lobby)
        {
            var l_Standings = p_Lobby.GetSessionStandingsSnapshot();
            if (l_Standings.Count == 0)
            {
                m_ResultsText?.SetText("No session matches recorded yet.");
                return;
            }

            var l_SB = new StringBuilder();
            for (int l_I = 0; l_I < l_Standings.Count; ++l_I)
            {
                var l_S = l_Standings[l_I];
                string l_RankColor = ScoreFormatHelper.GetRankColor(l_I);
                string l_SafeName = ScoreFormatHelper.EscapeTMP(l_S.Name);
                string l_FcPart = l_S.FullCombos > 0 ? $" | {l_S.FullCombos} FC" : string.Empty;
                l_SB.AppendLine($"<color={l_RankColor}>#{l_I + 1}</color> <b>{l_SafeName}</b>  <color=#FFD700>{l_S.Wins}W</color>/{l_S.MatchesPlayed}M  |  {l_S.AvgAccuracy:F1}% avg  |  Best {l_S.BestCombo}x{l_FcPart}");
            }

            m_ResultsText?.SetText(l_SB.ToString());
        }

        private void RenderLastMatchResults(SteamLobbyManager p_Lobby, List<LobbyMemberState> p_Members)
        {
            var l_LastResults = p_Lobby.GetLastMatchResultsSnapshot();
            if (l_LastResults.Count > 0)
            {
                var l_ResSB = new StringBuilder();
                l_ResSB.AppendLine($"<i>{ScoreFormatHelper.EscapeTMP(l_LastResults[0].SongName)}</i>");
                int l_TopScore = l_LastResults[0].FinalScore;
                for (int l_I = 0; l_I < l_LastResults.Count; ++l_I)
                {
                    var l_R = l_LastResults[l_I];
                    l_ResSB.AppendLine(ScoreFormatHelper.FormatResultLine(
                        l_I, l_R.Name, l_R.Accuracy, l_R.FinalScore, l_TopScore,
                        l_R.MaxCombo, l_R.Misses, l_R.FullCombo,
                        false, l_R.Quit, l_R.Failed, l_R.Finished));
                }
                m_ResultsText?.SetText(l_ResSB.ToString());
                return;
            }

            bool l_AnyInGame = p_Members.Any(m => m.InGame);
            if (l_AnyInGame)
            {
                var l_Live = p_Members
                    .Where(x => x.InGame || x.Finished || x.Failed || x.Quit)
                    .OrderByDescending(x => x.LiveScore)
                    .ToList();

                if (l_Live.Count > 0)
                {
                    var l_ResSB = new StringBuilder();
                    l_ResSB.AppendLine("<i>Live Match</i>");
                    int l_TopScore = l_Live[0].LiveScore;
                    for (int l_I = 0; l_I < l_Live.Count; ++l_I)
                    {
                        var l_M = l_Live[l_I];
                        l_ResSB.AppendLine(ScoreFormatHelper.FormatResultLine(
                            l_I, l_M.Name, l_M.LiveAccuracy, l_M.LiveScore, l_TopScore,
                            l_M.LiveCombo, l_M.LiveMisses, l_M.FullCombo,
                            l_M.IsPaused, l_M.Quit, l_M.Failed, l_M.Finished));
                    }
                    m_ResultsText?.SetText(l_ResSB.ToString());
                    return;
                }
            }

            var l_Finished = p_Members
                .Where(x => x.Finished)
                .OrderByDescending(x => x.LiveScore)
                .ToList();

            if (l_Finished.Count == 0)
            {
                m_ResultsText?.SetText("No match finished yet.");
            }
            else
            {
                var l_ResSB = new StringBuilder();
                int l_TopScore = l_Finished[0].LiveScore;
                for (int l_I = 0; l_I < l_Finished.Count; ++l_I)
                {
                    var l_M = l_Finished[l_I];
                    l_ResSB.AppendLine(ScoreFormatHelper.FormatResultLine(
                        l_I, l_M.Name, l_M.LiveAccuracy, l_M.LiveScore, l_TopScore,
                        l_M.LiveCombo, l_M.LiveMisses, l_M.FullCombo,
                        l_M.IsPaused, l_M.Quit, l_M.Failed, l_M.Finished));
                }
                m_ResultsText?.SetText(l_ResSB.ToString());
            }
        }
    }
}
