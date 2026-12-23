using ChatPlexMod_SteamMultiplayer.Network;
using CP_SDK.XUI;
using System;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Center lobby view inside BeatSaberPlus (Multiplayer+ style 3-screen layout).
    /// </summary>
    internal sealed class LobbyView : CP_SDK.UI.ViewController<LobbyView>
    {
        private static readonly Color s_ActivePanelBg   = new Color(0.14f, 0.54f, 0.95f, 1.0f);
        private static readonly Color s_InactivePanelBg = new Color(0.19f, 0.21f, 0.27f, 0.92f);

        private XUIText m_StatusText;
        private XUIImage m_SongCover;
        private XUIText m_SongText;
        private XUIText m_SongSubText;
        private XUIText m_ModsText;
        private XUIText m_ChatText;

        private XUIPrimaryButton m_CreateBtn;
        private XUIPrimaryButton m_InviteBtn;
        private XUISecondaryButton m_LeaveBtn;
        private XUISecondaryButton m_QuickSongsBtn;
        private XUISecondaryButton m_SettingsBtn;

        private XUISecondaryButton m_ModeBtn;
        private XUISecondaryButton m_DiffBtn;
        private XUIPrimaryButton m_UseSoloSongBtn;
        private XUIPrimaryButton m_DownloadBtn;

        private XUISecondaryButton m_ReadyBtn;
        private XUIPrimaryButton m_StartBtn;

        private XUISecondaryButton m_PingReadyBtn;
        private XUISecondaryButton m_PingWaitBtn;
        private XUISecondaryButton m_PingGGBtn;
        private XUISecondaryButton m_PingNiceBtn;
        private XUITextInput m_ChatInput;
        private XUIPrimaryButton m_SendChatBtn;

        private string m_LastCoverLevelId;
        private string m_PendingChatText = string.Empty;
        private bool m_IsActivated;
        private SteamLobbyManager m_SubscribedLobby;
        private string m_PendingStartRequestSender;
        private string m_PendingStartRequestSong;

        protected override sealed void OnViewCreation()
        {
            Templates.FullRectLayoutMainView(
                Templates.TitleBar("Steam Multiplayer (Co-op / P2P)"),

                XUIText.Make("Status: Initializing...")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(3.2f)
                    .Bind(ref m_StatusText),

                XUIHLayout.Make(
                    XUIPrimaryButton.Make("Create Lobby", OnCreateLobbyClicked).SetHeight(6.0f).Bind(ref m_CreateBtn),
                    XUIPrimaryButton.Make("Invite Friend", OnInviteClicked).SetHeight(6.0f).Bind(ref m_InviteBtn),
                    XUISecondaryButton.Make("Leave Lobby", OnLeaveClicked).SetHeight(6.0f).Bind(ref m_LeaveBtn),
                    XUISecondaryButton.Make("Quick Songs", OnQuickSongsClicked).SetHeight(6.0f).Bind(ref m_QuickSongsBtn),
                    XUISecondaryButton.Make("Settings", OnSettingsClicked).SetHeight(6.0f).Bind(ref m_SettingsBtn)
                ).SetPadding(0).SetSpacing(1.5f),

                XUIHLayout.Make(
                    XUIImage.Make(CP_SDK_BS.Game.Levels.GetDefaultPackCover())
                        .SetWidth(12f)
                        .SetHeight(12f)
                        .Bind(ref m_SongCover),

                    XUIVLayout.Make(
                        XUIText.Make("Song: Click 'Select Song' to pick a map")
                            .SetAlign(TextAlignmentOptions.Left)
                            .SetFontSize(3.4f)
                            .Bind(ref m_SongText),
                        XUIText.Make("Choose any Beat Saber track via SOLO or Quick Songs")
                            .SetAlign(TextAlignmentOptions.Left)
                            .SetFontSize(2.8f)
                            .SetColor(new Color(0.8f, 0.85f, 0.95f, 0.9f))
                            .Bind(ref m_SongSubText)
                    )
                    .SetWidth(100f)
                    .SetPadding(0)
                    .SetSpacing(0.6f)
                )
                .SetSpacing(2.5f)
                .SetPadding(1)
                .SetBackground(true, new Color(0.08f, 0.10f, 0.16f, 0.7f), true),

                XUIHLayout.Make(
                    XUISecondaryButton.Make("Mode: Standard", OnCycleModeClicked).SetHeight(6.0f).Bind(ref m_ModeBtn),
                    XUISecondaryButton.Make("Diff: Normal", OnCycleDifficultyClicked).SetHeight(6.0f).Bind(ref m_DiffBtn),
                    XUIPrimaryButton.Make("Select Song", OnPickInSoloClicked).SetHeight(6.0f).Bind(ref m_UseSoloSongBtn),
                    XUIPrimaryButton.Make("Download Map", OnDownloadMapClicked).SetHeight(6.0f).Bind(ref m_DownloadBtn)
                ).SetPadding(0).SetSpacing(1.5f),

                XUIText.Make("Modifiers: None (100%)")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(2.9f)
                    .SetColor(new Color(0.75f, 0.9f, 1.0f, 0.95f))
                    .Bind(ref m_ModsText),

                XUIHLayout.Make(
                    XUISecondaryButton.Make("Toggle Ready", OnToggleReadyClicked).SetHeight(6.2f).Bind(ref m_ReadyBtn),
                    XUIPrimaryButton.Make("Start Match", OnStartMatchClicked).SetHeight(6.2f).Bind(ref m_StartBtn)
                ).SetPadding(0).SetSpacing(2f),

                Templates.ScrollableInfos(13f,
                    XUIText.Make("Create a lobby and invite your friend via Steam!")
                        .SetAlign(TextAlignmentOptions.TopLeft)
                        .SetFontSize(2.95f)
                        .Bind(ref m_ChatText)
                ),

                XUIHLayout.Make(
                    XUISecondaryButton.Make("Ready?", () => SendQuickPing("Ready?")).SetFontSize(2.6f).SetWidth(16f).SetHeight(5.2f).Bind(ref m_PingReadyBtn),
                    XUISecondaryButton.Make("Wait",   () => SendQuickPing("Wait")).SetFontSize(2.6f).SetWidth(13f).SetHeight(5.2f).Bind(ref m_PingWaitBtn),
                    XUISecondaryButton.Make("GG",     () => SendQuickPing("GG")).SetFontSize(2.6f).SetWidth(11f).SetHeight(5.2f).Bind(ref m_PingGGBtn),
                    XUISecondaryButton.Make("Nice!",  () => SendQuickPing("Nice!")).SetFontSize(2.6f).SetWidth(14f).SetHeight(5.2f).Bind(ref m_PingNiceBtn),
                    XUITextInput.Make("Type chat message...")
                        .OnValueChanged(OnChatInputChanged)
                        .Bind(ref m_ChatInput),
                    XUIPrimaryButton.Make("Send", OnSendChatClicked).SetFontSize(2.7f).SetWidth(16f).SetHeight(5.2f).Bind(ref m_SendChatBtn)
                ).SetPadding(0).SetSpacing(1.2f)
            )
            .SetSpacing(1.0f)
            .SetPadding(1)
            .SetBackground(true, null, true)
            .BuildUI(transform);

            RefreshUI();
        }

        protected override sealed void OnViewActivation()
        {
            m_IsActivated = true;
            CloseAllModals();
            if (CGroup != null)
                CGroup.blocksRaycasts = true;

            SubscribeChat();
            RefreshUI();
            SteamMultiplayer.Instance?.RefreshAvatarMenuVisibility();

            if (!string.IsNullOrEmpty(m_PendingStartRequestSender))
            {
                var l_Sender = m_PendingStartRequestSender;
                var l_Song = m_PendingStartRequestSong;
                m_PendingStartRequestSender = null;
                m_PendingStartRequestSong = null;

                var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
                if (l_Lobby != null && l_Lobby.IsInLobby && l_Lobby.IsHost && !l_Lobby.IsCountingDown)
                    ShowStartRequestModalImmediate(l_Sender, l_Song);
            }
        }

        protected override sealed void OnViewDeactivation()
        {
            m_IsActivated = false;
            UnsubscribeChat();
            CloseAllModals();
            if (CGroup != null)
                CGroup.blocksRaycasts = true;

            SteamMultiplayer.Instance?.RefreshAvatarMenuVisibility();
        }

        private void SubscribeChat()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (m_SubscribedLobby == l_Lobby)
                return;

            UnsubscribeChat();
            if (l_Lobby != null)
            {
                m_SubscribedLobby = l_Lobby;
                m_SubscribedLobby.OnChatChanged += RefreshChat;
            }
        }

        private void UnsubscribeChat()
        {
            if (m_SubscribedLobby != null)
            {
                m_SubscribedLobby.OnChatChanged -= RefreshChat;
                m_SubscribedLobby = null;
            }
        }

        internal void QueueStartRequestModal(string p_SenderName, string p_SongName)
        {
            m_PendingStartRequestSender = p_SenderName;
            m_PendingStartRequestSong = p_SongName;

            if (m_IsActivated && isActiveAndEnabled)
            {
                m_PendingStartRequestSender = null;
                m_PendingStartRequestSong = null;
                ShowStartRequestModalImmediate(p_SenderName, p_SongName);
            }
        }

        internal void ShowStartRequestModal(string p_SenderName, string p_SongName)
        {
            QueueStartRequestModal(p_SenderName, p_SongName);
        }

        private void ShowStartRequestModalImmediate(string p_SenderName, string p_SongName)
        {
            CloseAllModals();
            if (CGroup != null)
                CGroup.blocksRaycasts = true;

            ShowConfirmationModal(
                $"{p_SenderName} wants to start:\n<b>{p_SongName}</b>\n\nStart 3s match countdown?",
                p_Confirmed =>
                {
                    if (p_Confirmed)
                        SteamMultiplayer.Instance?.LobbyManager?.StartMatchCountdown(3);
                }
            );
        }

        public void RefreshChat()
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                if (m_ChatText == null || m_ChatText.Element == null)
                    return;

                var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
                if (l_Lobby == null || !l_Lobby.IsInLobby)
                {
                    var l_SB = new StringBuilder();
                    l_SB.AppendLine("1. Click 'Create Lobby' and 'Invite Friend' (or join via Steam Friends).");
                    l_SB.AppendLine("2. Pick a map via 'Select Song' (Solo) or 'Quick Songs' on the left panel.");
                    l_SB.AppendLine("3. Configure Modifiers or Settings on the left panel.");
                    m_ChatText.SetText(l_SB.ToString());
                    return;
                }

                var l_Lines = l_Lobby.GetChatLogSnapshot();
                if (l_Lines.Count == 0)
                {
                    m_ChatText.SetText("<color=#AAAAAA>Lobby chat & event feed — use quick pings or type a message below.</color>");
                    return;
                }

                var l_ChatSB = new StringBuilder();
                int l_Start = Math.Max(0, l_Lines.Count - 20);
                for (int l_I = l_Start; l_I < l_Lines.Count; ++l_I)
                    l_ChatSB.AppendLine(l_Lines[l_I]);

                m_ChatText.SetText(l_ChatSB.ToString());
            });
        }

        public void RefreshUI()
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                if (m_StatusText == null || m_StatusText.Element == null)
                    return;

                var l_Mod = SteamMultiplayer.Instance;
                var l_Lobby = l_Mod?.LobbyManager;
                if (l_Lobby == null)
                    return;

                bool l_InLobby = l_Lobby.IsInLobby;
                bool l_IsHost = l_Lobby.IsHost;
                bool l_HasSong = !string.IsNullOrEmpty(l_Lobby.SelectedSong.LevelId);
                bool l_CanSelectSong = l_InLobby && (l_IsHost || SMConfig.Instance.AllowClientSongSelect);
                var l_Mods = l_Lobby.Modifiers;

                m_StatusText.SetText($"Status: {l_Lobby.StatusMessage}" + (l_InLobby ? (l_IsHost ? " [HOST]" : " [CLIENT]") : ""));

                var l_DiffName = ((BeatmapDifficulty)l_Lobby.SelectedSong.Difficulty).ToString();
                var l_LocalMapTag = (!l_InLobby || !l_HasSong) ? "" : (l_Lobby.LocalHasSong ? " <color=#55FF55>[OK]</color>" : " <color=#FF5555>[MISSING]</color>");
                if (!l_HasSong)
                {
                    m_SongText.SetText("<b>No song selected</b>");
                    m_SongSubText?.SetText("Click 'Select Song' (Solo) or 'Quick Songs' to choose a map");
                    if (m_LastCoverLevelId != null)
                    {
                        m_LastCoverLevelId = null;
                        m_SongCover?.SetSprite(CP_SDK_BS.Game.Levels.GetDefaultPackCover());
                    }
                }
                else
                {
                    BeatmapLevel l_Beatmap = null;
                    CP_SDK_BS.Game.Levels.TryGetBeatmapLevelForLevelID(l_Lobby.SelectedSong.LevelId, out l_Beatmap, true);

                    m_SongText.SetText($"<b>{l_Lobby.SelectedSong.SongName}</b>{l_LocalMapTag}");
                    string l_Author = l_Beatmap != null && !string.IsNullOrEmpty(l_Beatmap.songAuthorName)
                        ? l_Beatmap.songAuthorName
                        : "Beat Saber Map";
                    string l_DiffColor = GetDiffColor(l_Lobby.SelectedSong.Difficulty);
                    string l_ExtraInfo = "";
                    if (l_Beatmap != null)
                    {
                        int l_Sec = Mathf.Max(0, Mathf.RoundToInt(l_Beatmap.songDuration));
                        string l_TimeStr = $"{l_Sec / 60}:{l_Sec % 60:00}";
                        int l_Bpm = Mathf.RoundToInt(l_Beatmap.beatsPerMinute);
                        l_ExtraInfo = $"  |  {l_TimeStr}  |  {l_Bpm} BPM";

                        var l_Key = l_Beatmap.GetBeatmapKeys().FirstOrDefault(k =>
                            k.characteristic.SerializedName() == l_Lobby.SelectedSong.CharacteristicSerializedName
                            && (int)k.difficulty == l_Lobby.SelectedSong.Difficulty);
                        if (l_Key.IsValid())
                        {
                            var l_BasicData = l_Beatmap.GetDifficultyBeatmapData(in l_Key);
                            if (l_BasicData != null)
                                l_ExtraInfo += $"  |  {l_BasicData.notesCount} Notes  |  NJS {l_BasicData.noteJumpMovementSpeed:0.#}";
                        }
                    }
                    m_SongSubText?.SetText($"{l_Author}  |  {l_Lobby.SelectedSong.CharacteristicSerializedName} - <color={l_DiffColor}><b>{l_DiffName}</b></color>{l_ExtraInfo}");

                    if (m_LastCoverLevelId != l_Lobby.SelectedSong.LevelId)
                    {
                        m_LastCoverLevelId = l_Lobby.SelectedSong.LevelId;
                        if (l_Beatmap != null)
                        {
                            CP_SDK_BS.Game.Levels.TryLoadBeatmapLevelCoverAsync(l_Beatmap, (p_Ok, p_Sprite) =>
                            {
                                if (m_LastCoverLevelId == l_Lobby.SelectedSong.LevelId && p_Sprite != null)
                                    m_SongCover?.SetSprite(p_Sprite);
                            });
                        }
                        else
                        {
                            m_SongCover?.SetSprite(CP_SDK_BS.Game.Levels.GetDefaultPackCover());
                        }
                    }
                }

                m_ModsText.SetText(l_Mods.GetSummaryText());

                var l_LeftMode = l_Mod != null ? l_Mod.LeftPanelMode : SteamMultiplayer.ELeftPanelMode.Modifiers;
                m_QuickSongsBtn?.SetBackgroundColor(l_LeftMode == SteamMultiplayer.ELeftPanelMode.QuickSongs ? s_ActivePanelBg : s_InactivePanelBg);
                m_SettingsBtn?.SetBackgroundColor(l_LeftMode == SteamMultiplayer.ELeftPanelMode.Settings ? s_ActivePanelBg : s_InactivePanelBg);

                var l_Members = l_Lobby.GetMembersSnapshot();

                m_InviteBtn.SetInteractable(l_InLobby);
                m_LeaveBtn.SetInteractable(l_InLobby);
                m_ModeBtn.SetInteractable(l_CanSelectSong && l_HasSong);
                m_ModeBtn.SetText($"Mode: {l_Lobby.SelectedSong.CharacteristicSerializedName}");
                m_DiffBtn.SetInteractable(l_CanSelectSong && l_HasSong);
                m_DiffBtn.SetText($"Diff: {l_DiffName}");
                m_UseSoloSongBtn.SetInteractable(l_CanSelectSong);
                m_UseSoloSongBtn.SetText(l_IsHost ? "Select Song" : "Suggest Song");

                bool l_ShowDownload = l_InLobby && l_HasSong && (!l_Lobby.LocalHasSong || l_Lobby.IsDownloadingMap) && l_Lobby.CanDownloadSelectedSong();
                if (m_DownloadBtn != null)
                {
                    m_DownloadBtn.SetActive(l_ShowDownload);
                    m_DownloadBtn.SetInteractable(l_ShowDownload && !l_Lobby.IsDownloadingMap && !l_Lobby.LocalHasSong);
                    m_DownloadBtn.SetText(l_Lobby.IsDownloadingMap
                        ? $"Downloading {Mathf.RoundToInt(l_Lobby.DownloadProgress * 100f)}%"
                        : "Download Map");
                }

                bool l_AnyInGame = l_Members.Any(m => m.InGame);
                bool l_AllReadyAndHaveSong = l_Members.Count > 0 && l_Members.All(m => m.IsReady && m.HasSong);
                m_ReadyBtn.SetInteractable(l_InLobby);
                m_ReadyBtn.SetText(l_Lobby.LocalReady ? "Ready: ON" : "Ready: OFF");
                if (l_IsHost)
                {
                    m_StartBtn.SetInteractable(l_InLobby && l_HasSong && (!l_AnyInGame || l_Lobby.IsCountingDown));
                    m_StartBtn.SetText(l_Lobby.IsCountingDown
                        ? $"Cancel ({l_Lobby.CountdownSecondsLeft})"
                        : (l_AnyInGame ? "Match in Progress..." : "Start Match"));
                }
                else
                {
                    m_StartBtn.SetInteractable(l_InLobby && l_HasSong && !l_AnyInGame && !l_Lobby.IsCountingDown && l_AllReadyAndHaveSong);
                    m_StartBtn.SetText(l_Lobby.IsCountingDown
                        ? $"Starting ({l_Lobby.CountdownSecondsLeft})"
                        : (l_AnyInGame ? "Match in Progress..." : (l_AllReadyAndHaveSong ? "Request Start" : "Wait Ready...")));
                }

                m_PingReadyBtn?.SetInteractable(l_InLobby);
                m_PingWaitBtn?.SetInteractable(l_InLobby);
                m_PingGGBtn?.SetInteractable(l_InLobby);
                m_PingNiceBtn?.SetInteractable(l_InLobby);
                m_ChatInput?.SetInteractable(l_InLobby);
                m_SendChatBtn?.SetInteractable(l_InLobby);

                RefreshChat();
            });
        }

        private void OnCreateLobbyClicked()
            => SteamMultiplayer.Instance?.LobbyManager?.CreateLobby();

        private void OnQuickSongsClicked()
        {
            var l_Mod = SteamMultiplayer.Instance;
            if (l_Mod == null)
                return;

            var l_Target = l_Mod.LeftPanelMode == SteamMultiplayer.ELeftPanelMode.QuickSongs
                ? SteamMultiplayer.ELeftPanelMode.Modifiers
                : SteamMultiplayer.ELeftPanelMode.QuickSongs;
            l_Mod.SetLeftPanelMode(l_Target);
        }

        private void OnSettingsClicked()
        {
            var l_Mod = SteamMultiplayer.Instance;
            if (l_Mod == null)
                return;

            var l_Target = l_Mod.LeftPanelMode == SteamMultiplayer.ELeftPanelMode.Settings
                ? SteamMultiplayer.ELeftPanelMode.Modifiers
                : SteamMultiplayer.ELeftPanelMode.Settings;
            l_Mod.SetLeftPanelMode(l_Target);
        }

        private void OnDownloadMapClicked()
            => SteamMultiplayer.Instance?.LobbyManager?.DownloadSelectedSong();

        private void SendQuickPing(string p_Text)
            => SteamMultiplayer.Instance?.LobbyManager?.SendChatMessage(p_Text);

        private void OnChatInputChanged(string p_Text)
            => m_PendingChatText = p_Text ?? string.Empty;

        private void OnSendChatClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby)
                return;

            string l_Text = m_ChatInput?.Element != null ? m_ChatInput.Element.GetValue() : m_PendingChatText;
            if (string.IsNullOrWhiteSpace(l_Text))
                l_Text = m_PendingChatText;
            if (string.IsNullOrWhiteSpace(l_Text))
                return;

            l_Lobby.SendChatMessage(l_Text);
            m_PendingChatText = string.Empty;
            m_ChatInput?.SetValue(string.Empty, false);
        }

        private void OnInviteClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby)
                return;

            var l_Friends = l_Lobby.GetOnlineFriends();
            var l_Map = new System.Collections.Generic.Dictionary<string, (Steamworks.CSteamID Id, string Name)>();
            var l_Options = new System.Collections.Generic.List<string>();

            foreach (var l_Friend in l_Friends)
            {
                var l_Label = l_Friend.InBeatSaber
                    ? $"[BS] {l_Friend.Name}"
                    : l_Friend.Name;

                if (l_Map.ContainsKey(l_Label))
                    l_Label = $"{l_Label} ({l_Friend.SteamId.m_SteamID % 10000})";

                l_Map[l_Label] = (l_Friend.SteamId, l_Friend.Name);
                l_Options.Add(l_Label);
            }

            const string c_CopyLink = "[Copy Join Link]";
            const string c_OpenOverlay = "[Open Steam Overlay]";
            l_Options.Add(c_CopyLink);
            l_Options.Add(c_OpenOverlay);

            ShowDropdownModal(l_Options, null, p_Selected =>
            {
                try
                {
                    if (string.IsNullOrEmpty(p_Selected))
                        return;

                    if (p_Selected == c_CopyLink)
                    {
                        l_Lobby.CopyJoinLinkToClipboard();
                    }
                    else if (p_Selected == c_OpenOverlay)
                    {
                        l_Lobby.InviteFriend();
                    }
                    else if (l_Map.TryGetValue(p_Selected, out var l_Target))
                    {
                        l_Lobby.InviteSteamFriend(l_Target.Id, l_Target.Name);
                    }
                }
                finally
                {
                    CloseAllModals();
                    if (CGroup != null)
                        CGroup.blocksRaycasts = true;
                }
            });
        }

        private void OnLeaveClicked()
            => SteamMultiplayer.Instance?.LobbyManager?.LeaveLobby();

        private void OnToggleReadyClicked()
            => SteamMultiplayer.Instance?.LobbyManager?.ToggleReady();

        private void OnStartMatchClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby)
                return;

            if (!l_Lobby.IsHost)
            {
                l_Lobby.SendStartRequest();
                return;
            }

            if (l_Lobby.IsCountingDown)
            {
                l_Lobby.CancelMatchCountdown();
                return;
            }

            var l_Missing = l_Lobby.GetMembersSnapshot()
                .Where(m => !m.HasSong)
                .Select(m => m.Name)
                .ToList();

            if (l_Missing.Count > 0)
            {
                ShowConfirmationModal(
                    $"Missing song for: {string.Join(", ", l_Missing)}.\nStart match anyway?",
                    p_Confirmed =>
                    {
                        if (p_Confirmed)
                            l_Lobby.StartMatchCountdown(3);
                    }
                );
                return;
            }

            l_Lobby.StartMatchCountdown(3);
        }

        private void OnCycleModeClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby)
                return;
            if (!l_Lobby.IsHost && !SMConfig.Instance.AllowClientSongSelect)
                return;

            if (!CP_SDK_BS.Game.Levels.TryGetBeatmapLevelForLevelID(l_Lobby.SelectedSong.LevelId, out var l_Level, true))
                return;

            var l_Chars = l_Level.GetCharacteristics(GameplayType.BeatSaber);
            if (l_Chars == null || l_Chars.Length == 0)
                return;

            int l_Idx = Array.FindIndex(l_Chars, c => c.SerializedName() == l_Lobby.SelectedSong.CharacteristicSerializedName);
            var l_NextChar = l_Chars[(l_Idx + 1) % l_Chars.Length];
            var l_Diffs = l_Level.GetDifficulties(GameplayType.BeatSaber, l_NextChar).ToList();
            var l_CurrentDiff = (BeatmapDifficulty)l_Lobby.SelectedSong.Difficulty;
            var l_NextDiff = l_Diffs.Contains(l_CurrentDiff) ? l_CurrentDiff : (l_Diffs.Count > 0 ? l_Diffs[0] : BeatmapDifficulty.Normal);

            l_Lobby.SetSelectedSong(l_Level.levelID, l_Level.songName, l_NextChar.SerializedName(), (int)l_NextDiff);
        }

        private void OnCycleDifficultyClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby)
                return;
            if (!l_Lobby.IsHost && !SMConfig.Instance.AllowClientSongSelect)
                return;

            if (!CP_SDK_BS.Game.Levels.TryGetBeatmapLevelForLevelID(l_Lobby.SelectedSong.LevelId, out var l_Level, true))
                return;

            if (!BeatmapCharacteristicExtensions.BeatmapCharacteristicFromSerializedName(l_Lobby.SelectedSong.CharacteristicSerializedName, out var l_Char))
                l_Char = BeatmapCharacteristic.Standard;

            var l_Diffs = l_Level.GetDifficulties(GameplayType.BeatSaber, l_Char).ToList();
            if (l_Diffs.Count == 0)
                return;

            var l_Current = (BeatmapDifficulty)l_Lobby.SelectedSong.Difficulty;
            int l_Idx = l_Diffs.IndexOf(l_Current);
            var l_Next = l_Diffs[(l_Idx + 1) % l_Diffs.Count];

            l_Lobby.SetSelectedSong(l_Level.levelID, l_Level.songName, l_Char.SerializedName(), (int)l_Next);
        }

        private void OnPickInSoloClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby != null && !l_Lobby.IsHost && !SMConfig.Instance.AllowClientSongSelect)
                return;

            SteamMultiplayer.Instance?.OpenNativeSoloSongPicker();
        }

        private static string GetDiffColor(int p_Diff)
        {
            switch ((BeatmapDifficulty)p_Diff)
            {
                case BeatmapDifficulty.Easy: return "#3CB371";
                case BeatmapDifficulty.Normal: return "#59B0F4";
                case BeatmapDifficulty.Hard: return "#FF9800";
                case BeatmapDifficulty.Expert: return "#FF4455";
                case BeatmapDifficulty.ExpertPlus: return "#B565FF";
                default: return "#FFFFFF";
            }
        }
    }
}
