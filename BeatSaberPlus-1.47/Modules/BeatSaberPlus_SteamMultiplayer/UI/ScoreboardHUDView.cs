using CP_SDK.XUI;
using Steamworks;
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
        private XUIText m_HeaderText;
        private XUIText m_BoardText;

        protected override sealed void OnViewCreation()
        {
            Templates.FullRectLayout(
                XUIText.Make("Steam Multiplayer")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(4.2f)
                    .Bind(ref m_HeaderText),

                XUIText.Make("Waiting for scores...")
                    .SetAlign(TextAlignmentOptions.TopLeft)
                    .SetFontSize(3.4f)
                    .Bind(ref m_BoardText)
            )
            .SetSpacing(1f)
            .SetPadding(2)
            .BuildUI(transform);
        }

        public void RefreshScores()
        {
            if (m_BoardText == null || m_BoardText.Element == null)
                return;

            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby)
                return;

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

            var l_SB = new StringBuilder();
            for (int l_I = 0; l_I < l_Members.Count; ++l_I)
            {
                var l_M = l_Members[l_I];
                var l_Status = l_M.Failed
                    ? " <color=#FF5555>[FAIL]</color>"
                    : (l_M.Finished ? " <color=#55FF55>[DONE]</color>" : " <color=#55CCFF>[LIVE]</color>");
                l_SB.AppendLine($"#{l_I + 1} <b>{l_M.Name}</b>  {l_M.LiveAccuracy:F1}%  {l_M.LiveScore} ({l_M.LiveCombo}x){l_Status}");
            }

            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                if (m_HeaderText != null && m_HeaderText.Element != null)
                    m_HeaderText.SetText($"Steam Multiplayer  |  Rank: <b><color=#55CCFF>{l_Rank}/{l_Total}</color></b>");

                if (m_BoardText != null && m_BoardText.Element != null)
                    m_BoardText.SetText(l_SB.ToString());
            });
        }
    }
}
