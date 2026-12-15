using CP_SDK.XUI;
using System.Linq;
using System.Text;
using TMPro;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Right-panel view showing lobby players, map availability, and last match results.
    /// </summary>
    internal sealed class PlayersResultsView : CP_SDK.UI.ViewController<PlayersResultsView>
    {
        private XUIText m_PlayersText;
        private XUIText m_ResultsText;

        protected override sealed void OnViewCreation()
        {
            Templates.FullRectLayout(
                Templates.TitleBar("Players & Results"),

                Templates.ScrollableInfos(26f,
                    XUIText.Make("Not in a lobby.")
                        .SetAlign(TextAlignmentOptions.TopLeft)
                        .SetFontSize(3.3f)
                        .Bind(ref m_PlayersText)
                ),

                Templates.TitleBar("Last Match Results"),

                Templates.ScrollableInfos(26f,
                    XUIText.Make("No match finished yet.")
                        .SetAlign(TextAlignmentOptions.TopLeft)
                        .SetFontSize(3.3f)
                        .Bind(ref m_ResultsText)
                )
            )
            .SetSpacing(1.5f)
            .SetPadding(2)
            .SetBackground(true, null, true)
            .BuildUI(transform);

            RefreshUI();
        }

        protected override sealed void OnViewActivation()
        {
            RefreshUI();
        }

        public void RefreshUI()
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                if (m_PlayersText == null || m_PlayersText.Element == null)
                    return;

                var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
                if (l_Lobby == null || !l_Lobby.IsInLobby)
                {
                    m_PlayersText.SetText("Not in a lobby.");
                    m_ResultsText?.SetText("No match finished yet.");
                    return;
                }

                var l_Members = l_Lobby.GetMembersSnapshot();

                var l_PlayersSB = new StringBuilder();
                foreach (var l_M in l_Members)
                {
                    var l_Role = l_M.IsHost ? "<color=#FFD54F>[HOST]</color>" : "<color=#AAAAAA>[CLIENT]</color>";
                    var l_Ready = l_M.InGame
                        ? $"<color=#55CCFF>IN GAME ({l_M.LiveAccuracy:F1}% | {l_M.LiveScore})</color>"
                        : (l_M.IsReady ? "<color=#55FF55>READY</color>" : "<color=#FFAA00>WAIT</color>");
                    var l_Map = l_M.HasSong ? "<color=#55FF55>[MAP OK]</color>" : "<color=#FF5555>[NO MAP]</color>";
                    l_PlayersSB.AppendLine($"- {l_Role} <b>{l_M.Name}</b>  {l_Ready}  {l_Map}");
                }
                m_PlayersText.SetText(l_PlayersSB.ToString());

                var l_LastResults = l_Lobby.GetLastMatchResultsSnapshot();
                if (l_LastResults.Count > 0)
                {
                    var l_ResSB = new StringBuilder();
                    l_ResSB.AppendLine($"<i>{l_LastResults[0].SongName}</i>");
                    int l_TopScore = l_LastResults[0].FinalScore;
                    for (int l_I = 0; l_I < l_LastResults.Count; ++l_I)
                    {
                        var l_R = l_LastResults[l_I];
                        var l_Grade = GetRankLabel(l_R.Accuracy);
                        var l_RankColor = l_I == 0 ? "#FFD700" : (l_I == 1 ? "#E0E0E0" : (l_I == 2 ? "#CD7F32" : "#AAAAAA"));
                        var l_Prefix = l_I == 0 ? "★ #1" : $"#{l_I + 1}";
                        var l_Delta = (l_I > 0 && l_TopScore > l_R.FinalScore) ? $" <color=#FF9966>(-{l_TopScore - l_R.FinalScore:N0})</color>" : "";
                        var l_ComboTag = l_R.Failed ? "" : (l_R.FullCombo ? " <color=#55FF55>FC</color>" : $" <color=#FFAA55>{l_R.Misses}m</color>");
                        var l_State = l_R.Failed ? "<color=#FF5555>FAIL</color>" : (l_R.Finished ? "<color=#55FF55>CLEAR</color>" : "<color=#55CCFF>LIVE</color>");
                        l_ResSB.AppendLine($"<color={l_RankColor}>{l_Prefix}</color> <b>{l_R.Name}</b> [{l_Grade}] {l_R.Accuracy:F1}%  {l_R.FinalScore:N0}{l_Delta} ({l_R.MaxCombo}x){l_ComboTag} [{l_State}]");
                    }
                    m_ResultsText.SetText(l_ResSB.ToString());
                }
                else
                {
                    var l_Finished = l_Members.Where(x => x.Finished || x.LiveScore > 0)
                        .OrderByDescending(x => x.LiveScore)
                        .ToList();

                    if (l_Finished.Count == 0)
                    {
                        m_ResultsText.SetText("No match finished yet.");
                    }
                    else
                    {
                        var l_ResSB = new StringBuilder();
                        int l_TopScore = l_Finished[0].LiveScore;
                        for (int l_I = 0; l_I < l_Finished.Count; ++l_I)
                        {
                            var l_M = l_Finished[l_I];
                            var l_Grade = GetRankLabel(l_M.LiveAccuracy);
                            var l_RankColor = l_I == 0 ? "#FFD700" : (l_I == 1 ? "#E0E0E0" : (l_I == 2 ? "#CD7F32" : "#AAAAAA"));
                            var l_Prefix = l_I == 0 ? "★ #1" : $"#{l_I + 1}";
                            var l_Delta = (l_I > 0 && l_TopScore > l_M.LiveScore) ? $" <color=#FF9966>(-{l_TopScore - l_M.LiveScore:N0})</color>" : "";
                            var l_ComboTag = l_M.Failed ? "" : (l_M.FullCombo ? " <color=#55FF55>FC</color>" : $" <color=#FFAA55>{l_M.LiveMisses}m</color>");
                            var l_State = l_M.Failed ? "<color=#FF5555>FAIL</color>" : (l_M.Finished ? "<color=#55FF55>CLEAR</color>" : "<color=#55CCFF>LIVE</color>");
                            l_ResSB.AppendLine($"<color={l_RankColor}>{l_Prefix}</color> <b>{l_M.Name}</b> [{l_Grade}] {l_M.LiveAccuracy:F1}%  {l_M.LiveScore:N0}{l_Delta} ({l_M.LiveCombo}x){l_ComboTag} [{l_State}]");
                        }
                        m_ResultsText.SetText(l_ResSB.ToString());
                    }
                }
            });
        }

        private static string GetRankLabel(float p_Acc)
        {
            if (p_Acc >= 90f) return "SS";
            if (p_Acc >= 80f) return "S";
            if (p_Acc >= 65f) return "A";
            if (p_Acc >= 50f) return "B";
            if (p_Acc >= 35f) return "C";
            if (p_Acc >= 20f) return "D";
            return "E";
        }
    }
}
