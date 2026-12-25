using ChatPlexMod_SteamMultiplayer.Network;
using CP_SDK.UI;
using CP_SDK.UI.Data;
using CP_SDK.XUI;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Right-panel view with colored status edge strips, real Steam avatars, [OLD VER]/[REQ!] badges,
    /// and Top-3 highlighted Last Match / Session standings.
    /// </summary>
    internal sealed class PlayersResultsView : CP_SDK.UI.ViewController<PlayersResultsView>
    {
        private const int MaxPlayerRows = 16;

        private static readonly Color s_RowBg       = new Color(0.08f, 0.11f, 0.19f, 0.78f);
        private static readonly Color s_ActiveTabBg = new Color(0.10f, 0.56f, 0.96f, 1.0f);
        private static readonly Color s_HiddenBtnBg = new Color(0.60f, 0.35f, 0.12f, 0.95f);
        private static readonly Color s_NormalBtnBg = new Color(0.16f, 0.19f, 0.26f, 0.92f);
        private static readonly Color s_KickBtnBg   = new Color(0.55f, 0.14f, 0.16f, 0.95f);

        private static readonly Color s_EdgeReady   = new Color(0.18f, 0.88f, 0.48f, 1.0f);
        private static readonly Color s_EdgeWait    = new Color(0.96f, 0.68f, 0.18f, 1.0f);
        private static readonly Color s_EdgePlaying = new Color(0.18f, 0.78f, 1.00f, 1.0f);
        private static readonly Color s_EdgeDanger  = new Color(0.95f, 0.28f, 0.32f, 1.0f);

        private sealed class PlayerRow
        {
            public XUIHLayout Root;
            public XUIHLayout EdgeStrip;
            public XUIImage Avatar;
            public XUIText InfoText;
            public XUISecondaryButton HideBtn;
            public XUISecondaryButton KickBtn;
            public ulong SteamId;
            public string Name;
        }

        private readonly PlayerRow[] m_PlayerRows = new PlayerRow[MaxPlayerRows];
        private XUIText m_HeaderText;
        private XUIText m_EmptyPlayersText;
        private XUISecondaryButton m_LastMatchTabBtn;
        private XUISecondaryButton m_SessionTabBtn;
        private XUISecondaryButton m_ResetSessionBtn;
        private XUIText m_ResultsText;

        private bool m_ShowSessionTab;
        private SteamLobbyManager m_SubscribedLobby;

        protected override sealed void OnViewCreation()
        {
            var l_DefaultAvatar = SteamAvatarCache.GetFallbackSprite();
            var l_PlayerItems = new List<IXUIElement>(MaxPlayerRows + 1)
            {
                XUIText.Make("Not in a lobby.")
                    .SetAlign(TextAlignmentOptions.TopLeft)
                    .SetFontSize(2.9f)
                    .Bind(ref m_EmptyPlayersText)
            };

            for (int l_I = 0; l_I < MaxPlayerRows; ++l_I)
            {
                int l_Slot = l_I;
                var l_Row = new PlayerRow();
                m_PlayerRows[l_Slot] = l_Row;

                // Total row width: Edge(1.4) + Avatar(5.4) + Info(56) + Hide(11.5) + Kick(10.5) + Padding(2) + Spacing(4) = 90.8f <= 96f
                var l_Layout = XUIHLayout.Make(
                    XUIHLayout.Make()
                        .SetWidth(1.4f)
                        .SetHeight(6.2f)
                        .SetPadding(0)
                        .SetBackground(true, s_EdgeReady, false)
                        .Bind(ref l_Row.EdgeStrip),

                    XUIImage.Make(l_DefaultAvatar)
                        .SetWidth(5.4f)
                        .SetHeight(5.4f)
                        .Bind(ref l_Row.Avatar),

                    XUIVLayout.Make(
                        XUIText.Make("")
                            .SetAlign(TextAlignmentOptions.MidlineLeft)
                            .SetFontSize(2.35f)
                            .SetOverflowMode(TextOverflowModes.Ellipsis)
                            .SetWrapping(false)
                            .Bind(ref l_Row.InfoText)
                    )
                    .SetWidth(56f)
                    .SetPadding(0),

                    XUISecondaryButton.Make("Hide", () => OnToggleHideClicked(l_Slot))
                        .SetFontSize(2.2f)
                        .SetWidth(11.5f)
                        .SetHeight(4.8f)
                        .Bind(ref l_Row.HideBtn),

                    XUISecondaryButton.Make("Kick", () => OnKickClicked(l_Slot))
                        .SetFontSize(2.2f)
                        .SetWidth(10.5f)
                        .SetHeight(4.8f)
                        .SetBackgroundColor(s_KickBtnBg)
                        .Bind(ref l_Row.KickBtn)
                )
                .SetWidth(92f)
                .SetHeight(7.4f)
                .SetPadding(1)
                .SetSpacing(1.0f)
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
                XUIHLayout.Make(
                    XUIVLayout.Make(
                        XUIText.Make("Players")
                            .SetAlign(TextAlignmentOptions.Center)
                            .SetFontSize(3.6f)
                            .Bind(ref m_HeaderText)
                    )
                    .SetWidth(88f)
                    .SetPadding(1)
                )
                .SetWidth(92f)
                .SetBackground(true, new Color(0.08f, 0.14f, 0.25f, 0.85f), true),

                Templates.ScrollableInfos(33f, l_PlayerItems.ToArray()),

                XUIHLayout.Make(
                    XUISecondaryButton.Make("Last Match", () => SetResultsTab(false))
                        .SetFontSize(2.55f)
                        .SetWidth(35f)
                        .SetHeight(5.2f)
                        .Bind(ref m_LastMatchTabBtn),

                    XUISecondaryButton.Make("Session", () => SetResultsTab(true))
                        .SetFontSize(2.55f)
                        .SetWidth(29f)
                        .SetHeight(5.2f)
                        .Bind(ref m_SessionTabBtn),

                    XUISecondaryButton.Make("Reset", OnResetSessionClicked)
                        .SetFontSize(2.45f)
                        .SetWidth(18f)
                        .SetHeight(5.2f)
                        .SetBackgroundColor(s_KickBtnBg)
                        .Bind(ref m_ResetSessionBtn)
                )
                .SetPadding(0)
                .SetSpacing(1.8f),

                Templates.ScrollableInfos(23f,
                    XUIText.Make("No match finished yet.")
                        .SetAlign(TextAlignmentOptions.TopLeft)
                        .SetFontSize(2.8f)
                        .Bind(ref m_ResultsText)
                )
            )
            .SetSpacing(1.2f)
            .SetPadding(2)
            .SetBackground(true, new Color(0.05f, 0.08f, 0.14f, 0.72f), true)
            .BuildUI(transform);

            SMLoc.OnLanguageChanged += RefreshUI;
            SteamAvatarCache.OnAvatarLoaded += OnSteamAvatarLoaded;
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
            SMLoc.OnLanguageChanged -= RefreshUI;
            SteamAvatarCache.OnAvatarLoaded -= OnSteamAvatarLoaded;
            UnsubscribeLobby();
        }

        private void OnSteamAvatarLoaded(ulong p_SteamId)
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                for (int l_I = 0; l_I < MaxPlayerRows; ++l_I)
                {
                    var l_Row = m_PlayerRows[l_I];
                    if (l_Row != null && l_Row.SteamId == p_SteamId && l_Row.Avatar != null)
                        l_Row.Avatar.SetSprite(SteamAvatarCache.GetAvatarSprite(p_SteamId));
                }
            });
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
                SMLoc.Pick("Reset session standings for all players?", "Сбросить статистику сессии для всех?"),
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
                SMLoc.Pick($"Kick <b>{l_SafeName}</b> from the lobby?", $"Выгнать <b>{l_SafeName}</b> из лобби?"),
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

                m_LastMatchTabBtn?.SetText(SMLoc.Pick("Last Match", "Матч"));
                m_SessionTabBtn?.SetText(SMLoc.Pick("Session", "Сессия"));
                m_ResetSessionBtn?.SetText(SMLoc.Pick("Reset", "Сброс"));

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
                    m_HeaderText?.SetText($"<b>{SMLoc.Pick("Players & Results", "Игроки и итоги")}</b>");
                    m_EmptyPlayersText.SetActive(true);
                    m_EmptyPlayersText.SetText(SMLoc.Pick(
                        "Join or create a lobby in the center Hub.",
                        "Создайте или войдите в лобби в центре."));
                    for (int l_I = 0; l_I < MaxPlayerRows; ++l_I)
                        m_PlayerRows[l_I].Root?.SetActive(false);

                    m_ResultsText?.SetText(m_ShowSessionTab
                        ? SMLoc.Pick("No session matches recorded yet.", "За эту сессию ещё нет матчей.")
                        : SMLoc.Pick("No match finished yet.", "Ещё не сыграно ни одного матча."));
                    return;
                }

                var l_Members = l_Lobby.GetMembersSnapshot();
                m_HeaderText?.SetText($"<b>{SMLoc.Pick("Players", "Игроки")} ({l_Members.Count})</b>");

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
                    l_Row.Avatar?.SetSprite(SteamAvatarCache.GetAvatarSprite(l_M.SteamId));

                    var l_VerStatus = l_Lobby.GetMemberVersionStatus(l_M);
                    Color l_EdgeCol;
                    if (!l_M.HasSong || l_M.HasMissingRequirements || l_VerStatus == EMemberVersionStatus.Older || (l_M.InGame && (l_M.Failed || l_M.Quit)))
                        l_EdgeCol = s_EdgeDanger;
                    else if (l_M.InGame)
                        l_EdgeCol = l_M.IsPaused ? s_EdgeWait : s_EdgePlaying;
                    else if (l_M.IsReady)
                        l_EdgeCol = s_EdgeReady;
                    else
                        l_EdgeCol = s_EdgeWait;

                    l_Row.EdgeStrip?.SetBackgroundColor(l_EdgeCol);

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
                            l_State = $"<color=#FFCC33>[{SMLoc.Pick("PAUSED", "ПАУЗА")}]</color>";
                        else
                            l_State = $"<color=#55CCFF>{SMLoc.Pick("IN GAME", "В ИГРЕ")} ({l_M.LiveAccuracy:F1}%)</color>";
                    }
                    else if (l_M.IsReady)
                    {
                        l_State = $"<color=#55FF55>{SMLoc.Pick("READY", "ГОТОВ")}</color>";
                    }
                    else
                    {
                        l_State = $"<color=#FFAA00>{SMLoc.Pick("WAIT", "ЖДЕТ")}</color>";
                    }

                    string l_Map = l_M.HasSong ? "<color=#55FF55>[MAP]</color>" : "<color=#FF5555>[NO MAP]</color>";
                    string l_ReqBadge = l_M.HasMissingRequirements ? " <color=#FF5555>[REQ!]</color>" : string.Empty;
                    string l_VerBadge = l_VerStatus == EMemberVersionStatus.Older
                        ? " <color=#FF5555>[OLD VER]</color>"
                        : (l_VerStatus == EMemberVersionStatus.Newer ? " <color=#FFAA33>[NEW VER]</color>" : string.Empty);

                    l_Row.InfoText?.SetText($"{l_Role} <b>{l_SafeName}</b>{l_Ping}\n<size=88%>{l_State}{l_DiffBadge} {l_Map}{l_ReqBadge}{l_VerBadge}</size>");

                    if (l_Row.HideBtn != null)
                    {
                        l_Row.HideBtn.SetActive(!l_IsLocal);
                        if (!l_IsLocal)
                        {
                            bool l_Hidden = l_AvatarSync != null && l_AvatarSync.IsPlayerHidden(l_M.SteamId.m_SteamID);
                            l_Row.HideBtn.SetText(l_Hidden ? SMLoc.Pick("Show", "Пок.") : SMLoc.Pick("Hide", "Скр."));
                            l_Row.HideBtn.SetBackgroundColor(l_Hidden ? s_HiddenBtnBg : s_NormalBtnBg);
                        }
                    }

                    if (l_Row.KickBtn != null)
                    {
                        l_Row.KickBtn.SetText(SMLoc.Pick("Kick", "Кик"));
                        l_Row.KickBtn.SetActive(l_LocalIsHost && !l_IsLocal);
                    }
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
                m_ResultsText?.SetText(SMLoc.Pick("No session matches recorded yet.", "За эту сессию ещё нет матчей."));
                return;
            }

            var l_SB = new StringBuilder();
            for (int l_I = 0; l_I < l_Standings.Count; ++l_I)
            {
                var l_S = l_Standings[l_I];
                string l_RankColor = ScoreFormatHelper.GetRankColor(l_I);
                string l_SafeName = ScoreFormatHelper.EscapeTMP(l_S.Name);
                string l_FcPart = l_S.FullCombos > 0 ? $" | {l_S.FullCombos} FC" : string.Empty;
                l_SB.AppendLine($"<color={l_RankColor}><b>#{l_I + 1}</b></color> <b>{l_SafeName}</b>  <color=#FFD700>{l_S.Wins}W</color>/{l_S.MatchesPlayed}M | {l_S.AvgAccuracy:F1}% | {l_S.BestCombo}x{l_FcPart}");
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
                    l_ResSB.AppendLine($"<i>{SMLoc.Pick("Live Match", "Текущий матч")}</i>");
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
                m_ResultsText?.SetText(SMLoc.Pick("No match finished yet.", "Ещё не сыграно ни одного матча."));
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
