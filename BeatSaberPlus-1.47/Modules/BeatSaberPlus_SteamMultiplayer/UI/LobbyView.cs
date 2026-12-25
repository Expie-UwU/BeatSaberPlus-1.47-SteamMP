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
    /// Center lobby view inside BeatSaberPlus (Multiplayer+ style 3-screen layout).
    /// </summary>
    internal sealed class LobbyView : CP_SDK.UI.ViewController<LobbyView>
    {
        private static readonly Color s_ActivePanelBg   = new Color(0.14f, 0.54f, 0.95f, 1.0f);
        private static readonly Color s_InactivePanelBg = new Color(0.19f, 0.21f, 0.27f, 0.92f);

        private sealed class FriendLobbyListItem : TextListItem
        {
            public readonly FriendLobbyEntry Entry;

            public FriendLobbyListItem(FriendLobbyEntry p_Entry, string p_Text)
                : base(p_Text, null, TextAlignmentOptions.MidlineLeft)
            {
                Entry = p_Entry;
            }
        }

        private sealed class FriendsLobbyModal : IModal
        {
            private XUIText m_StatusText;
            private XUIVVList m_List;
            private XUIPrimaryButton m_JoinBtn;
            private FriendLobbyEntry m_SelectedEntry;
            private bool m_Built;

            public override void OnShow()
            {
                if (!m_Built)
                {
                    m_Built = true;
                    Templates.ModalRectLayout(
                        Templates.TitleBar("Friends Lobbies"),

                        XUIText.Make("Checking Steam friends...")
                            .SetAlign(TextAlignmentOptions.Center)
                            .SetFontSize(2.9f)
                            .SetColor(new Color(0.8f, 0.88f, 0.98f, 0.95f))
                            .Bind(ref m_StatusText),

                        XUIHLayout.Make(
                            XUIVVList.Make()
                                .SetListCellPrefab(ListCellPrefabs<TextListCell>.Get())
                                .OnListItemSelected(OnListItemSelected)
                                .Bind(ref m_List)
                        )
                        .SetHeight(32f)
                        .SetSpacing(0)
                        .SetPadding(0)
                        .SetBackground(true, UISystem.ListBGColor)
                        .OnReady(x =>
                        {
                            x.CSizeFitter.horizontalFit = x.CSizeFitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;
                            x.HOrVLayoutGroup.childForceExpandWidth = true;
                            x.HOrVLayoutGroup.childForceExpandHeight = true;
                        }),

                        XUIHLayout.Make(
                            XUISecondaryButton.Make("Refresh", OnRefreshClicked).SetFontSize(2.8f).SetWidth(24f).SetHeight(6.0f),
                            XUIPrimaryButton.Make("Join Lobby", OnJoinClicked).SetFontSize(2.8f).SetWidth(28f).SetHeight(6.0f).Bind(ref m_JoinBtn),
                            XUISecondaryButton.Make("Close", OnCloseClicked).SetFontSize(2.8f).SetWidth(22f).SetHeight(6.0f)
                        )
                        .SetPadding(0)
                        .SetSpacing(2f)
                    )
                    .SetWidth(112f)
                    .SetHeight(58f)
                    .SetSpacing(1.5f)
                    .SetPadding(2)
                    .BuildUI(transform);
                }

                m_SelectedEntry = null;
                RefreshList();
                SteamMultiplayer.Instance?.LobbyManager?.RequestFriendLobbies();
            }

            public override void OnClose()
            {
                m_SelectedEntry = null;
            }

            public void RefreshList()
            {
                if (!m_Built || m_List == null || m_List.Element == null)
                    return;

                var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
                var l_Entries = l_Lobby != null ? l_Lobby.GetFriendLobbiesSnapshot() : new List<FriendLobbyEntry>();
                ulong l_PrevId = m_SelectedEntry != null ? m_SelectedEntry.LobbyId.m_SteamID : 0;

                var l_Items = new List<IListItem>(l_Entries.Count);
                FriendLobbyListItem l_ItemToSelect = null;
                FriendLobbyEntry l_NewSelected = null;

                for (int l_I = 0; l_I < l_Entries.Count; ++l_I)
                {
                    var l_E = l_Entries[l_I];
                    string l_RawHost = !string.IsNullOrEmpty(l_E.HostName) ? l_E.HostName : (l_E.FriendName ?? "Friend");
                    if (l_RawHost.Length > 22)
                        l_RawHost = l_RawHost.Substring(0, 19) + "...";
                    string l_Host = ScoreFormatHelper.EscapeTMP(l_RawHost);

                    string l_RawSong = string.IsNullOrEmpty(l_E.SongName) ? "No song" : l_E.SongName;
                    if (l_RawSong.Length > 34)
                        l_RawSong = l_RawSong.Substring(0, 31) + "...";
                    string l_Song = ScoreFormatHelper.EscapeTMP(l_RawSong);

                    string l_Label;
                    if (l_E.IsBsmpLobby)
                    {
                        string l_Players = string.IsNullOrEmpty(l_E.PlayersText) ? "?/?" : l_E.PlayersText;
                        string l_State = string.IsNullOrEmpty(l_E.State) ? "Lobby" : l_E.State;
                        var l_VerStatus = l_Lobby != null ? l_Lobby.GetFriendLobbyVersionStatus(l_E) : EMemberVersionStatus.Unknown;
                        string l_VerTag = l_VerStatus == EMemberVersionStatus.Older
                            ? " <color=#FF5555>[OLD VER]</color>"
                            : (l_VerStatus == EMemberVersionStatus.Newer
                                ? " <color=#FFAA33>[NEW VER]</color>"
                                : (string.IsNullOrEmpty(l_E.ModVersion) ? string.Empty : $" v{ScoreFormatHelper.EscapeTMP(l_E.ModVersion)}"));
                        l_Label = $"[BSMP] {l_Host} ({l_Players}){l_VerTag} - {l_Song} [{l_State}]";
                    }
                    else
                    {
                        string l_RawFriend = string.IsNullOrEmpty(l_E.FriendName) ? l_RawHost : l_E.FriendName;
                        if (l_RawFriend.Length > 22)
                            l_RawFriend = l_RawFriend.Substring(0, 19) + "...";
                        string l_Friend = ScoreFormatHelper.EscapeTMP(l_RawFriend);
                        l_Label = $"[Steam] {l_Friend} - {l_Song}";
                    }

                    var l_Item = new FriendLobbyListItem(l_E, l_Label);
                    l_Items.Add(l_Item);

                    if (l_PrevId != 0 && l_E.LobbyId.m_SteamID == l_PrevId)
                    {
                        l_ItemToSelect = l_Item;
                        l_NewSelected = l_E;
                    }
                }

                if (l_NewSelected == null && l_Items.Count == 1 && l_Items[0] is FriendLobbyListItem l_Single)
                {
                    l_ItemToSelect = l_Single;
                    l_NewSelected = l_Single.Entry;
                }

                m_SelectedEntry = l_NewSelected;
                m_List.OnListItemSelected(OnListItemSelected, false);
                m_List.SetListItems(l_Items);
                if (l_ItemToSelect != null)
                    m_List.SetSelectedListItem(l_ItemToSelect, false);
                m_List.OnListItemSelected(OnListItemSelected, true);

                if (l_Entries.Count == 0)
                    m_StatusText?.SetText("No Steam friends in Beat Saber lobbies right now.");
                else
                    m_StatusText?.SetText($"Found {l_Entries.Count} friend lobby(s). Select a lobby and click Join.");

                m_JoinBtn?.SetInteractable(m_SelectedEntry != null);
            }

            private void OnListItemSelected(IListItem p_Item)
            {
                m_SelectedEntry = (p_Item as FriendLobbyListItem)?.Entry;
                m_JoinBtn?.SetInteractable(m_SelectedEntry != null);
            }

            private void OnRefreshClicked()
            {
                m_StatusText?.SetText("Refreshing friend lobbies...");
                SteamMultiplayer.Instance?.LobbyManager?.RequestFriendLobbies();
            }

            private void OnJoinClicked()
            {
                if (m_SelectedEntry == null || !m_SelectedEntry.LobbyId.IsValid())
                    return;

                CSteamID l_TargetLobby = m_SelectedEntry.LobbyId;
                VController?.CloseModal(this);
                SteamMultiplayer.Instance?.LobbyManager?.JoinLobby(l_TargetLobby);
            }

            private void OnCloseClicked()
            {
                VController?.CloseModal(this);
            }
        }

        private XUIHLayout m_UpdateBanner;
        private XUIText m_UpdateBannerText;
        private bool m_UpdateBannerDismissed;

        private XUIText m_StatusText;
        private XUIImage m_SongCover;
        private XUIText m_SongText;
        private XUIText m_SongSubText;
        private XUIText m_ModsText;
        private XUIText m_ChatText;

        private XUIPrimaryButton m_CreateBtn;
        private XUIPrimaryButton m_JoinFriendBtn;
        private XUIPrimaryButton m_InviteBtn;
        private XUISecondaryButton m_LeaveBtn;
        private XUISecondaryButton m_QuickSongsBtn;
        private XUISecondaryButton m_SettingsBtn;
        private XUISecondaryButton m_AvatarBtn;

        private XUISecondaryButton m_ModeBtn;
        private XUISecondaryButton m_DiffBtn;
        private XUIPrimaryButton m_UseSoloSongBtn;
        private XUIPrimaryButton m_DownloadBtn;

        private XUISecondaryButton m_ReadyBtn;
        private XUIPrimaryButton m_StartBtn;
        private XUIPrimaryButton m_RematchBtn;

        private XUISecondaryButton m_PingReadyBtn;
        private XUISecondaryButton m_PingWaitBtn;
        private XUISecondaryButton m_PingGGBtn;
        private XUISecondaryButton m_PingNiceBtn;
        private XUITextInput m_ChatInput;
        private XUIPrimaryButton m_SendChatBtn;

        private FriendsLobbyModal m_FriendsModal;
        private string m_LastCoverLevelId;
        private string m_PendingChatText = string.Empty;
        private bool m_IsActivated;
        private SteamLobbyManager m_SubscribedLobby;
        private string m_PendingStartRequestSender;
        private string m_PendingStartRequestSong;

        protected override sealed void OnViewCreation()
        {
            Templates.FullRectLayoutMainView(
                Templates.TitleBar($"Steam Multiplayer v{SteamLobbyManager.LocalModVersion}"),

                XUIHLayout.Make(
                    XUIVLayout.Make(
                        XUIText.Make("")
                            .SetAlign(TextAlignmentOptions.MidlineLeft)
                            .SetFontSize(2.65f)
                            .SetOverflowMode(TextOverflowModes.Ellipsis)
                            .SetWrapping(false)
                            .Bind(ref m_UpdateBannerText)
                    )
                    .SetWidth(100f)
                    .SetPadding(0),

                    XUISecondaryButton.Make("Open GitHub", OnOpenUpdateUrlClicked)
                        .SetFontSize(2.45f)
                        .SetWidth(20f)
                        .SetHeight(4.0f),

                    XUISecondaryButton.Make("Hide", OnHideUpdateBannerClicked)
                        .SetFontSize(2.45f)
                        .SetWidth(12f)
                        .SetHeight(4.0f)
                )
                .SetWidth(138f)
                .SetHeight(4.6f)
                .SetPadding(0)
                .SetSpacing(1.5f)
                .SetBackground(true, new Color(0.42f, 0.25f, 0.04f, 0.88f), true)
                .Bind(ref m_UpdateBanner),

                XUIText.Make("Status: Initializing...")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(3.2f)
                    .Bind(ref m_StatusText),

                XUIHLayout.Make(
                    XUIPrimaryButton.Make("Create Lobby", OnCreateLobbyClicked).SetFontSize(2.55f).SetWidth(22f).SetHeight(6.0f).Bind(ref m_CreateBtn),
                    XUIPrimaryButton.Make("Join Friend", OnJoinFriendClicked).SetFontSize(2.55f).SetWidth(26f).SetHeight(6.0f).Bind(ref m_JoinFriendBtn),
                    XUIPrimaryButton.Make("Invite", OnInviteClicked).SetFontSize(2.55f).SetWidth(16f).SetHeight(6.0f).Bind(ref m_InviteBtn),
                    XUISecondaryButton.Make("Leave", OnLeaveClicked).SetFontSize(2.55f).SetWidth(15f).SetHeight(6.0f).Bind(ref m_LeaveBtn),
                    XUISecondaryButton.Make("Quick Songs", OnQuickSongsClicked).SetFontSize(2.55f).SetWidth(21f).SetHeight(6.0f).Bind(ref m_QuickSongsBtn),
                    XUISecondaryButton.Make("Settings", OnSettingsClicked).SetFontSize(2.55f).SetWidth(18f).SetHeight(6.0f).Bind(ref m_SettingsBtn),
                    XUISecondaryButton.Make("Avatar", OnAvatarClicked).SetFontSize(2.55f).SetWidth(16f).SetHeight(6.0f).Bind(ref m_AvatarBtn)
                ).SetPadding(0).SetSpacing(1.2f),

                XUIHLayout.Make(
                    XUIImage.Make(CP_SDK_BS.Game.Levels.GetDefaultPackCover())
                        .SetWidth(12f)
                        .SetHeight(12f)
                        .Bind(ref m_SongCover),

                    XUIVLayout.Make(
                        XUIText.Make("Song: Click 'Select Song' to pick a map")
                            .SetAlign(TextAlignmentOptions.Left)
                            .SetFontSize(3.3f)
                            .Bind(ref m_SongText),
                        XUIText.Make("Choose any Beat Saber track via SOLO or Quick Songs")
                            .SetAlign(TextAlignmentOptions.Left)
                            .SetFontSize(2.65f)
                            .SetColor(new Color(0.8f, 0.85f, 0.95f, 0.9f))
                            .Bind(ref m_SongSubText)
                    )
                    .SetWidth(108f)
                    .SetPadding(0)
                    .SetSpacing(0.5f)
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
                    XUIPrimaryButton.Make("Start Match", OnStartMatchClicked).SetHeight(6.2f).Bind(ref m_StartBtn),
                    XUIPrimaryButton.Make("Rematch", OnRematchClicked).SetHeight(6.2f).Bind(ref m_RematchBtn)
                ).SetPadding(0).SetSpacing(2f),

                Templates.ScrollableInfos(11.5f,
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

            m_UpdateBanner?.SetActive(false);
            RefreshUI();
        }

        protected override sealed void OnViewActivation()
        {
            m_IsActivated = true;
            CloseAllModals();
            if (CGroup != null)
                CGroup.blocksRaycasts = true;

            SubscribeLobbyEvents();
            GitHubUpdateChecker.OnUpdateStatusChanged += OnUpdateStatusChanged;
            GitHubUpdateChecker.CheckForUpdatesIfNeeded();
            SteamMultiplayer.Instance?.LobbyManager?.RequestFriendLobbies();
            RefreshUpdateBanner();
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
            GitHubUpdateChecker.OnUpdateStatusChanged -= OnUpdateStatusChanged;
            UnsubscribeLobbyEvents();
            CloseAllModals();
            if (CGroup != null)
                CGroup.blocksRaycasts = true;

            SteamMultiplayer.Instance?.RefreshAvatarMenuVisibility();
        }

        protected override sealed void OnViewDestruction()
        {
            GitHubUpdateChecker.OnUpdateStatusChanged -= OnUpdateStatusChanged;
            UnsubscribeLobbyEvents();
        }

        private void OnUpdateStatusChanged()
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                RefreshUpdateBanner();
                RefreshChat();
            });
        }

        private void RefreshUpdateBanner()
        {
            if (m_UpdateBanner == null || m_UpdateBanner.Element == null)
                return;

            bool l_Show = GitHubUpdateChecker.IsUpdateAvailable && !m_UpdateBannerDismissed;
            m_UpdateBanner.SetActive(l_Show);
            if (l_Show && m_UpdateBannerText != null && m_UpdateBannerText.Element != null)
            {
                m_UpdateBannerText.SetText($"<color=#FFD54F><b>[!] Update available: {ScoreFormatHelper.EscapeTMP(GitHubUpdateChecker.LatestVersionTag)}</b></color> (current: v{SteamLobbyManager.LocalModVersion})");
            }
        }

        private void OnOpenUpdateUrlClicked()
        {
            string l_Url = GitHubUpdateChecker.ReleaseUrl;
            if (string.IsNullOrEmpty(l_Url))
                l_Url = GitHubUpdateChecker.DefaultReleasePageUrl;

            SteamLobbyManager.SetClipboardText(l_Url);
            try { Application.OpenURL(l_Url); } catch { }

            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            l_Lobby?.SetStatusMessage("Opened GitHub release URL (also copied to clipboard).");

            RefreshUI();
        }

        private void OnHideUpdateBannerClicked()
        {
            m_UpdateBannerDismissed = true;
            m_UpdateBanner?.SetActive(false);
        }

        private void SubscribeLobbyEvents()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (m_SubscribedLobby == l_Lobby)
                return;

            UnsubscribeLobbyEvents();
            if (l_Lobby != null)
            {
                m_SubscribedLobby = l_Lobby;
                m_SubscribedLobby.OnChatChanged += RefreshChat;
                m_SubscribedLobby.OnFriendLobbiesChanged += OnFriendLobbiesChanged;
            }
        }

        private void UnsubscribeLobbyEvents()
        {
            if (m_SubscribedLobby != null)
            {
                m_SubscribedLobby.OnChatChanged -= RefreshChat;
                m_SubscribedLobby.OnFriendLobbiesChanged -= OnFriendLobbiesChanged;
                m_SubscribedLobby = null;
            }
        }

        private void OnFriendLobbiesChanged()
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                UpdateFriendLobbyBadge();
                if (m_FriendsModal != null && m_FriendsModal.gameObject.activeSelf)
                    m_FriendsModal.RefreshList();
            });
        }

        private void UpdateFriendLobbyBadge()
        {
            if (m_JoinFriendBtn == null || m_JoinFriendBtn.Element == null)
                return;

            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            int l_Count = l_Lobby != null ? l_Lobby.GetFriendLobbiesSnapshot().Count : 0;
            m_JoinFriendBtn.SetText(l_Count > 0 ? $"Join Friend ({l_Count})" : "Join Friend");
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

            string l_SafeSender = ScoreFormatHelper.EscapeTMP(p_SenderName);
            string l_SafeSong = ScoreFormatHelper.EscapeTMP(p_SongName);
            ShowConfirmationModal(
                $"{l_SafeSender} wants to start:\n<b>{l_SafeSong}</b>\n\nStart 3s match countdown?",
                p_Confirmed =>
                {
                    if (p_Confirmed)
                        TryHostStartMatchCountdown();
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
                    l_SB.AppendLine("1. Click 'Create Lobby' or 'Join Friend' (or accept a Steam invite).");
                    l_SB.AppendLine("2. Pick a map via 'Select Song' (Solo) or 'Quick Songs' on the left panel.");
                    l_SB.AppendLine("3. Configure Modifiers, Free Diff, or Settings on the left panel.");
                    m_ChatText.SetText(l_SB.ToString());
                    return;
                }

                var l_Lines = l_Lobby.GetChatLogSnapshot();
                if (l_Lines.Count == 0)
                {
                    m_ChatText.SetText("<color=#AAAAAA>Lobby chat & event feed - use quick pings or type a message below.</color>");
                    return;
                }

                var l_ChatSB = new StringBuilder();
                int l_Start = Math.Max(0, l_Lines.Count - 20);
                for (int l_I = l_Start; l_I < l_Lines.Count; ++l_I)
                    l_ChatSB.AppendLine(ScoreFormatHelper.EscapeTMP(l_Lines[l_I]));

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
                bool l_FreeDiff = l_InLobby && l_Lobby.FreeDifficulty;
                var l_Mods = l_Lobby.Modifiers;

                RefreshUpdateBanner();

                string l_RoleTag = l_InLobby ? (l_IsHost ? " [HOST]" : " [CLIENT]") : string.Empty;
                string l_FreeDiffTag = l_FreeDiff ? " <color=#55FF88>[FREE DIFF]</color>" : string.Empty;
                m_StatusText.SetText($"Status: {ScoreFormatHelper.EscapeTMP(l_Lobby.StatusMessage)}{l_RoleTag}{l_FreeDiffTag}");

                var l_HostDiffName = ((BeatmapDifficulty)l_Lobby.SelectedSong.Difficulty).ToString();
                var l_MyDiff = l_Lobby.GetEffectiveLocalDifficulty();
                var l_MyDiffName = l_MyDiff.ToString();
                var l_LocalMapTag = (!l_InLobby || !l_HasSong) ? string.Empty : (l_Lobby.LocalHasSong ? " <color=#55FF55>[OK]</color>" : " <color=#FF5555>[MISSING]</color>");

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

                    string l_SafeSongName = ScoreFormatHelper.EscapeTMP(l_Lobby.SelectedSong.SongName);
                    m_SongText.SetText($"<b>{l_SafeSongName}</b>{l_LocalMapTag}");

                    string l_Author = l_Beatmap != null && !string.IsNullOrEmpty(l_Beatmap.songAuthorName)
                        ? ScoreFormatHelper.EscapeTMP(l_Beatmap.songAuthorName)
                        : "Beat Saber Map";

                    string l_HostDiffColor = ScoreFormatHelper.GetDiffColor(l_Lobby.SelectedSong.Difficulty);
                    string l_DiffDisplay;
                    int l_StatsDiff = l_Lobby.SelectedSong.Difficulty;
                    if (l_FreeDiff)
                    {
                        l_StatsDiff = (int)l_MyDiff;
                        string l_MyDiffColor = ScoreFormatHelper.GetDiffColor((int)l_MyDiff);
                        l_DiffDisplay = $"Host: <color={l_HostDiffColor}><b>{l_HostDiffName}</b></color> | My: <color={l_MyDiffColor}><b>{l_MyDiffName}</b></color>";
                    }
                    else
                    {
                        l_DiffDisplay = $"<color={l_HostDiffColor}><b>{l_HostDiffName}</b></color>";
                    }

                    string l_ExtraInfo = string.Empty;
                    if (l_Beatmap != null)
                    {
                        int l_Sec = Mathf.Max(0, Mathf.RoundToInt(l_Beatmap.songDuration));
                        string l_TimeStr = $"{l_Sec / 60}:{l_Sec % 60:00}";
                        int l_Bpm = Mathf.RoundToInt(l_Beatmap.beatsPerMinute);
                        l_ExtraInfo = $"  |  {l_TimeStr}  |  {l_Bpm} BPM";

                        var l_Key = l_Beatmap.GetBeatmapKeys().FirstOrDefault(k =>
                            k.characteristic.SerializedName() == l_Lobby.SelectedSong.CharacteristicSerializedName
                            && (int)k.difficulty == l_StatsDiff);
                        if (l_Key.IsValid())
                        {
                            var l_BasicData = l_Beatmap.GetDifficultyBeatmapData(in l_Key);
                            if (l_BasicData != null)
                                l_ExtraInfo += $"  |  {l_BasicData.notesCount} Notes  |  NJS {l_BasicData.noteJumpMovementSpeed:0.#}";
                        }
                    }

                    string l_SubLine = $"{l_Author}  |  {l_Lobby.SelectedSong.CharacteristicSerializedName} - {l_DiffDisplay}{l_ExtraInfo}";
                    if (l_Lobby.LocalHasMissingRequirements && l_Lobby.LocalMissingRequirements != null && l_Lobby.LocalMissingRequirements.Count > 0)
                    {
                        string l_MissingStr = string.Join(", ", l_Lobby.LocalMissingRequirements.Select(ScoreFormatHelper.EscapeTMP));
                        l_SubLine += $"\n<color=#FF5555><b>[!] REQUIRES: {l_MissingStr}</b></color>";
                    }

                    m_SongSubText?.SetText(l_SubLine);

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
                UpdateFriendLobbyBadge();

                var l_Members = l_Lobby.GetMembersSnapshot();

                m_InviteBtn.SetInteractable(l_InLobby);
                m_LeaveBtn.SetInteractable(l_InLobby);
                m_ModeBtn.SetInteractable(l_CanSelectSong && l_HasSong);
                m_ModeBtn.SetText($"Mode: {l_Lobby.SelectedSong.CharacteristicSerializedName}");

                if (l_FreeDiff)
                {
                    m_DiffBtn.SetInteractable(l_InLobby && l_HasSong);
                    m_DiffBtn.SetText($"My Diff: {l_MyDiffName}");
                }
                else
                {
                    m_DiffBtn.SetInteractable(l_CanSelectSong && l_HasSong);
                    m_DiffBtn.SetText($"Diff: {l_HostDiffName}");
                }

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
                bool l_CanSpectate = l_Lobby.CanRequestLateJoinSpectate();
                bool l_AllReadyAndHaveSong = l_Members.Count > 0 && l_Members.All(m => m.IsReady && m.HasSong);

                m_ReadyBtn.SetInteractable(l_InLobby);
                m_ReadyBtn.SetText(l_Lobby.LocalReady ? "Ready: ON" : "Ready: OFF");

                if (l_CanSpectate)
                {
                    m_StartBtn.SetInteractable(true);
                    m_StartBtn.SetText("Spectate Match");
                }
                else if (l_IsHost)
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

                if (m_RematchBtn != null)
                {
                    bool l_ShowRematch = l_InLobby
                        && l_IsHost
                        && l_HasSong
                        && !l_AnyInGame
                        && !l_Lobby.IsCountingDown
                        && l_Lobby.GetLastMatchResultsSnapshot().Count > 0;
                    m_RematchBtn.SetActive(l_ShowRematch);
                    m_RematchBtn.SetInteractable(l_ShowRematch);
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

        private void OnJoinFriendClicked()
        {
            if (m_FriendsModal == null)
                m_FriendsModal = CreateModal<FriendsLobbyModal>();

            ShowModal(m_FriendsModal);
        }

        private void OnAvatarClicked()
            => SteamMultiplayer.Instance?.OpenNativeAvatarEditor();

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
            var l_Map = new Dictionary<string, (CSteamID Id, string Name)>();
            var l_Options = new List<string>();

            foreach (var l_Friend in l_Friends)
            {
                string l_SafeName = ScoreFormatHelper.EscapeTMP(l_Friend.Name);
                var l_Label = l_Friend.InBeatSaber
                    ? $"[BS] {l_SafeName}"
                    : l_SafeName;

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

            if (l_Lobby.CanRequestLateJoinSpectate())
            {
                l_Lobby.RequestLateJoinSpectate();
                return;
            }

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

            TryHostStartMatchCountdown();
        }

        private void OnRematchClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby || !l_Lobby.IsHost || l_Lobby.IsCountingDown)
                return;

            TryHostStartMatchCountdown();
        }

        private void TryHostStartMatchCountdown()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby || !l_Lobby.IsHost)
                return;

            var l_Snapshot = l_Lobby.GetMembersSnapshot();
            var l_MissingSong = l_Snapshot
                .Where(m => !m.HasSong)
                .Select(m => ScoreFormatHelper.EscapeTMP(m.Name))
                .ToList();

            var l_MissingReqs = l_Snapshot
                .Where(m => m.HasMissingRequirements)
                .Select(m =>
                {
                    string l_Name = ScoreFormatHelper.EscapeTMP(m.Name);
                    if (m.MissingRequirements != null && m.MissingRequirements.Count > 0)
                    {
                        string l_Reqs = string.Join(", ", m.MissingRequirements.Select(ScoreFormatHelper.EscapeTMP));
                        return $"{l_Name} ({l_Reqs})";
                    }
                    return l_Name;
                })
                .ToList();

            var l_VersionMismatch = l_Snapshot
                .Select(m => (Member: m, Status: l_Lobby.GetMemberVersionStatus(m)))
                .Where(x => x.Status == EMemberVersionStatus.Older || x.Status == EMemberVersionStatus.Newer)
                .Select(x =>
                {
                    string l_Name = ScoreFormatHelper.EscapeTMP(x.Member.Name);
                    string l_Tag = x.Status == EMemberVersionStatus.Older ? "[OLD VER]" : "[NEW VER]";
                    return $"{l_Name} {l_Tag}";
                })
                .ToList();

            if (l_MissingSong.Count > 0 || l_MissingReqs.Count > 0 || l_VersionMismatch.Count > 0)
            {
                var l_WarnSB = new StringBuilder();
                if (l_MissingSong.Count > 0)
                    l_WarnSB.AppendLine($"Missing song for: {string.Join(", ", l_MissingSong)}");
                if (l_MissingReqs.Count > 0)
                    l_WarnSB.AppendLine($"[!] Missing map requirements for: {string.Join(", ", l_MissingReqs)}");
                if (l_VersionMismatch.Count > 0)
                    l_WarnSB.AppendLine($"[!] Version mismatch: {string.Join(", ", l_VersionMismatch)}");
                l_WarnSB.Append("Start match anyway?");

                ShowConfirmationModal(
                    l_WarnSB.ToString(),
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
            if (l_Lobby == null || !l_Lobby.IsInLobby || string.IsNullOrEmpty(l_Lobby.SelectedSong.LevelId))
                return;

            if (l_Lobby.FreeDifficulty)
            {
                BeatmapDifficulty l_CurrentMy = l_Lobby.GetEffectiveLocalDifficulty();
                if (CP_SDK_BS.Game.Levels.TryGetBeatmapLevelForLevelID(l_Lobby.SelectedSong.LevelId, out var l_LocalLevel, true))
                {
                    if (!BeatmapCharacteristicExtensions.BeatmapCharacteristicFromSerializedName(l_Lobby.SelectedSong.CharacteristicSerializedName, out var l_LocalChar))
                        l_LocalChar = BeatmapCharacteristic.Standard;

                    var l_AvailDiffs = l_LocalLevel.GetDifficulties(GameplayType.BeatSaber, l_LocalChar)?.ToList();
                    if (l_AvailDiffs != null && l_AvailDiffs.Count > 0)
                    {
                        int l_MyIdx = l_AvailDiffs.IndexOf(l_CurrentMy);
                        var l_NextMy = l_AvailDiffs[(l_MyIdx + 1) % l_AvailDiffs.Count];
                        l_Lobby.SetLocalDifficulty((int)l_NextMy);
                        return;
                    }
                }

                l_Lobby.SetLocalDifficulty(((int)l_CurrentMy + 1) % 5);
                return;
            }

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
    }
}
