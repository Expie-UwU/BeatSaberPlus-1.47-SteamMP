using ChatPlexMod_SteamMultiplayer.Network;
using ChatPlexMod_SteamMultiplayer.Core;
using ChatPlexMod_SteamMultiplayer.UI.Toolkit;
using Steamworks;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Center lobby view with two-state Hub / Active Lobby layout, Hero Song Card, audio preview,
    /// BeatSaver download progress bar, GitHub update banner, and EN/RU live localization.
    /// </summary>
    internal sealed class LobbyView : SteamMPViewController
    {
        private static readonly Color s_ReadyOnBg    = new Color(0.10f, 0.72f, 0.42f, 0.84f);
        private static readonly Color s_ReadyOffBg   = new Color(0.16f, 0.20f, 0.28f, 0.48f);
        private static readonly Color s_StartCyanBg  = new Color(0.08f, 0.58f, 0.96f, 0.85f);
        private static readonly Color s_StartAmberBg = new Color(0.88f, 0.58f, 0.10f, 0.85f);
        private static readonly Color s_LeaveBg      = new Color(0.58f, 0.16f, 0.18f, 0.78f);
        private static readonly Color s_UtilBtnBg    = new Color(0.14f, 0.18f, 0.26f, 0.48f);
        private static readonly Color s_HeroCardBg   = new Color(0.05f, 0.09f, 0.18f, 0.34f);
        private static readonly Color s_BannerBg     = new Color(0.45f, 0.26f, 0.04f, 0.62f);

        private sealed class FriendLobbyListItem : UITextListItem
        {
            public readonly FriendLobbyEntry Entry;

            public FriendLobbyListItem(FriendLobbyEntry p_Entry, string p_Text)
                : base(p_Text, null, TextAlignmentOptions.MidlineLeft)
            {
                Entry = p_Entry;
            }
        }

        private sealed class FriendsLobbyModal : SteamMPModal
        {
            private UIText m_StatusText;
            private UIVerticalList m_List;
            private UISecondaryButton m_RefreshBtn;
            private UIPrimaryButton m_JoinBtn;
            private UISecondaryButton m_CloseBtn;
            private FriendLobbyEntry m_SelectedEntry;
            private bool m_Built;

            public override void OnShow()
            {
                if (!m_Built)
                {
                    m_Built = true;
                    UITemplates.ModalRectLayout(
                        UITemplates.TitleBar(SMLoc.Pick("Friends Lobbies", "Комнаты друзей")),

                        UIText.Make("Checking Steam friends...")
                            .SetAlign(TextAlignmentOptions.Center)
                            .SetFontSize(2.8f)
                            .SetColor(new Color(0.8f, 0.88f, 0.98f, 0.95f))
                            .Bind(ref m_StatusText),

                        UIHLayout.Make(
                            UIVerticalList.Make()
                                .OnListItemSelected(OnListItemSelected)
                                .Bind(ref m_List)
                        )
                        .SetHeight(32f)
                        .SetSpacing(0)
                        .SetPadding(0)
                        .SetBackground(true, UIStyles.ListBGColor)
                        .OnReady(x =>
                        {
                            x.CSizeFitter.horizontalFit = x.CSizeFitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;
                            x.HOrVLayoutGroup.childForceExpandWidth = true;
                            x.HOrVLayoutGroup.childForceExpandHeight = true;
                        }),

                        UIHLayout.Make(
                            UISecondaryButton.Make(SMLoc.Pick("Refresh", "Обновить"), OnRefreshClicked).SetFontSize(2.7f).SetWidth(24f).SetHeight(5.8f).Bind(ref m_RefreshBtn),
                            UIPrimaryButton.Make(SMLoc.Pick("Join Lobby", "Войти"), OnJoinClicked).SetFontSize(2.7f).SetWidth(28f).SetHeight(5.8f).Bind(ref m_JoinBtn),
                            UISecondaryButton.Make(SMLoc.Pick("Close", "Закрыть"), OnCloseClicked).SetFontSize(2.7f).SetWidth(22f).SetHeight(5.8f).Bind(ref m_CloseBtn)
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

                m_RefreshBtn?.SetText(SMLoc.Pick("Refresh", "Обновить"));
                m_JoinBtn?.SetText(SMLoc.Pick("Join Lobby", "Войти"));
                m_CloseBtn?.SetText(SMLoc.Pick("Close", "Закрыть"));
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

                BuildFriendLobbyItems(l_Lobby, l_Entries, l_PrevId, out var l_Items, out var l_ItemToSelect, out var l_NewSelected);

                m_SelectedEntry = l_NewSelected;
                m_List.OnListItemSelected(OnListItemSelected, false);
                m_List.SetListItems(l_Items);
                if (l_ItemToSelect != null)
                    m_List.SetSelectedListItem(l_ItemToSelect, false);
                m_List.OnListItemSelected(OnListItemSelected, true);

                m_StatusText?.SetText(l_Entries.Count == 0
                    ? SMLoc.Pick("No Steam friends in Beat Saber lobbies right now.", "Сейчас нет друзей в лобби Beat Saber.")
                    : SMLoc.Pick($"Found {l_Entries.Count} friend lobby(s). Select and click Join.", $"Найдено лобби друзей: {l_Entries.Count}. Выберите и нажмите Войти."));

                m_JoinBtn?.SetInteractable(m_SelectedEntry != null);
            }

            private void OnListItemSelected(UIListItem p_Item)
            {
                m_SelectedEntry = (p_Item as FriendLobbyListItem)?.Entry;
                m_JoinBtn?.SetInteractable(m_SelectedEntry != null);
            }

            private void OnRefreshClicked()
            {
                m_StatusText?.SetText(SMLoc.Pick("Refreshing friend lobbies...", "Обновление списка лобби..."));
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

        // Root state containers
        private UIVLayout m_HubRoot;
        private UIVLayout m_ActiveLobbyRoot;

        // Hub widgets
        private UIText m_HubTitleText;
        private UISecondaryButton m_HubAvatarBtn;
        private UISecondaryButton m_HubLangBtn;
        private UIHLayout m_HubUpdateBanner;
        private UIText m_HubUpdateBannerText;
        private UISecondaryButton m_HubOpenGhBtn;
        private UISecondaryButton m_HubHideBannerBtn;
        private UIText m_HubCreateTitle;
        private UIText m_HubCreateDesc;
        private UIPrimaryButton m_HubCreateBtn;
        private UIText m_HubCreateHint;
        private UIText m_HubFriendsTitle;
        private UISecondaryButton m_HubRefreshFriendsBtn;
        private UIVerticalList m_HubFriendsList;
        private UIText m_HubFriendsStatus;
        private UIPrimaryButton m_HubJoinSelectedBtn;
        private FriendLobbyEntry m_HubSelectedEntry;

        // Active Lobby widgets
        private UIText m_ActiveHeaderText;
        private UISecondaryButton m_InviteBtn;
        private UISecondaryButton m_FriendsModalBtn;
        private UISecondaryButton m_ActiveAvatarBtn;
        private UISecondaryButton m_ActiveLangBtn;
        private UISecondaryButton m_LeaveBtn;

        private UIHLayout m_ActiveUpdateBanner;
        private UIText m_ActiveUpdateBannerText;
        private UISecondaryButton m_ActiveOpenGhBtn;
        private UISecondaryButton m_ActiveHideBannerBtn;

        private UIImage m_SongCover;
        private UIText m_SongTitleText;
        private UIText m_SongMetaText;
        private UIText m_SongReqText;
        private UIHLayout m_DownloadBarTrack;
        private UIHLayout m_DownloadBarFill;

        private UIPrimaryButton m_SelectSongBtn;
        private UISecondaryButton m_ModeBtn;
        private UISecondaryButton m_DiffBtn;
        private UISecondaryButton m_PreviewBtn;
        private UIPrimaryButton m_DownloadBtn;

        private UISecondaryButton m_ReadyBtn;
        private UIPrimaryButton m_StartBtn;
        private UIPrimaryButton m_RematchBtn;

        private UIText m_ChatText;
        private UIScrollableBox m_ChatScrollBox;
        private UISecondaryButton m_PingReadyBtn;
        private UISecondaryButton m_PingWaitBtn;
        private UISecondaryButton m_PingGGBtn;
        private UISecondaryButton m_PingNiceBtn;
        private UITextInput m_ChatInput;
        private UIPrimaryButton m_SendChatBtn;

        private FriendsLobbyModal m_FriendsModal;
        private bool m_UpdateBannerDismissed;
        private string m_LastCoverLevelId;
        private bool m_LastCoverLoadedFromMap;
        private string m_PendingChatText = string.Empty;
        private bool m_IsActivated;
        private SteamLobbyManager m_SubscribedLobby;
        private string m_PendingStartRequestSender;
        private string m_PendingStartRequestSong;

        // Audio preview state
        private SongPreviewPlayer m_SongPreviewPlayer;
        private Coroutine m_PreviewCoroutine;
        private string m_PreviewingLevelId;
        private AudioClip m_LoadedPreviewClip;

        private static void BuildFriendLobbyItems(
            SteamLobbyManager p_Lobby,
            List<FriendLobbyEntry> p_Entries,
            ulong p_PrevId,
            out List<UIListItem> p_Items,
            out FriendLobbyListItem p_ItemToSelect,
            out FriendLobbyEntry p_NewSelected)
        {
            p_Items = new List<UIListItem>(p_Entries.Count);
            p_ItemToSelect = null;
            p_NewSelected = null;

            for (int l_I = 0; l_I < p_Entries.Count; ++l_I)
            {
                var l_E = p_Entries[l_I];
                string l_RawHost = !string.IsNullOrEmpty(l_E.HostName) ? l_E.HostName : (l_E.FriendName ?? "Friend");
                if (l_RawHost.Length > 20)
                    l_RawHost = l_RawHost.Substring(0, 17) + "...";
                string l_Host = ScoreFormatHelper.EscapeTMP(l_RawHost);

                string l_RawSong = string.IsNullOrEmpty(l_E.SongName) ? SMLoc.Pick("No song", "Нет песни") : l_E.SongName;
                if (l_RawSong.Length > 30)
                    l_RawSong = l_RawSong.Substring(0, 27) + "...";
                string l_Song = ScoreFormatHelper.EscapeTMP(l_RawSong);

                string l_Label;
                if (l_E.IsBsmpLobby)
                {
                    string l_Players = string.IsNullOrEmpty(l_E.PlayersText) ? "?/?" : l_E.PlayersText;
                    string l_State = string.IsNullOrEmpty(l_E.State) ? "Lobby" : l_E.State;
                    var l_VerStatus = p_Lobby != null ? p_Lobby.GetFriendLobbyVersionStatus(l_E) : EMemberVersionStatus.Unknown;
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
                    if (l_RawFriend.Length > 20)
                        l_RawFriend = l_RawFriend.Substring(0, 17) + "...";
                    l_Label = $"[Steam] {ScoreFormatHelper.EscapeTMP(l_RawFriend)} - {l_Song}";
                }

                var l_Item = new FriendLobbyListItem(l_E, l_Label);
                p_Items.Add(l_Item);

                if (p_PrevId != 0 && l_E.LobbyId.m_SteamID == p_PrevId)
                {
                    p_ItemToSelect = l_Item;
                    p_NewSelected = l_E;
                }
            }

            if (p_NewSelected == null && p_Items.Count == 1 && p_Items[0] is FriendLobbyListItem l_Single)
            {
                p_ItemToSelect = l_Single;
                p_NewSelected = l_Single.Entry;
            }
        }

        private UIHLayout MakeUpdateBanner(ref UIHLayout p_Root, ref UIText p_Text, ref UISecondaryButton p_OpenBtn, ref UISecondaryButton p_HideBtn)
            => UIHLayout.Make(
                UIVLayout.Make(
                    UIText.Make("")
                        .SetAlign(TextAlignmentOptions.MidlineLeft)
                        .SetFontSize(2.55f)
                        .SetOverflowMode(TextOverflowModes.Ellipsis)
                        .SetWrapping(false)
                        .Bind(ref p_Text)
                )
                .SetWidth(102f)
                .SetPadding(0),

                UISecondaryButton.Make("Open GitHub", OnOpenUpdateUrlClicked)
                    .SetFontSize(2.35f)
                    .SetWidth(20f)
                    .SetHeight(3.8f)
                    .Bind(ref p_OpenBtn),

                UISecondaryButton.Make("Hide", OnHideUpdateBannerClicked)
                    .SetFontSize(2.35f)
                    .SetWidth(12f)
                    .SetHeight(3.8f)
                    .Bind(ref p_HideBtn)
            )
            .SetWidth(140f)
            .SetHeight(4.4f)
            .SetPadding(0)
            .SetSpacing(1.5f)
            .SetBackground(true, s_BannerBg, true)
            .Bind(ref p_Root);

        protected override sealed void OnViewCreation()
        {
            var l_HubLayout = UIVLayout.Make(
                // Hub top bar
                UIHLayout.Make(
                    UIVLayout.Make(
                        UIText.Make($"<b>Steam Co-op Hub</b> <color=#55CCFF>v{SteamLobbyManager.LocalModVersion}</color>")
                            .SetAlign(TextAlignmentOptions.MidlineLeft)
                            .SetFontSize(4.1f)
                            .Bind(ref m_HubTitleText)
                    )
                    .SetWidth(98f)
                    .SetPadding(0),

                    UISecondaryButton.Make("Avatar", OnAvatarClicked)
                        .SetFontSize(2.8f)
                        .SetWidth(18f)
                        .SetHeight(5.8f)
                        .SetBackgroundColor(s_UtilBtnBg)
                        .Bind(ref m_HubAvatarBtn),

                    UISecondaryButton.Make(SMLoc.Code, () => SMLoc.ToggleLanguage())
                        .SetFontSize(2.8f)
                        .SetWidth(14f)
                        .SetHeight(5.8f)
                        .SetBackgroundColor(s_UtilBtnBg)
                        .Bind(ref m_HubLangBtn)
                )
                .SetWidth(136f)
                .SetPadding(1)
                .SetSpacing(1.8f)
                .SetBackground(true, new Color(0.07f, 0.13f, 0.24f, 0.38f), true),

                MakeUpdateBanner(ref m_HubUpdateBanner, ref m_HubUpdateBannerText, ref m_HubOpenGhBtn, ref m_HubHideBannerBtn),

                // Two-column Hub content
                UIHLayout.Make(
                    // Left: Create Lobby Hero Card
                    UIVLayout.Make(
                        UIText.Make("Host a Match")
                            .SetAlign(TextAlignmentOptions.Center)
                            .SetFontSize(4.6f)
                            .Bind(ref m_HubCreateTitle),

                        UIText.Make("Create a Steam Friends-Only room (up to 16 players) with zero-lag P2P sync.")
                            .SetAlign(TextAlignmentOptions.Center)
                            .SetFontSize(3.05f)
                            .SetColor(new Color(0.84f, 0.90f, 0.98f, 0.94f))
                            .Bind(ref m_HubCreateDesc),

                        UIPrimaryButton.Make("Create Lobby", OnCreateLobbyClicked)
                            .SetFontSize(3.6f)
                            .SetWidth(39f)
                            .SetHeight(10.5f)
                            .SetBackgroundColor(s_StartCyanBg)
                            .Bind(ref m_HubCreateBtn),

                        UIText.Make("Invite friends via Steam Overlay or copy join link inside the lobby.")
                            .SetAlign(TextAlignmentOptions.Center)
                            .SetFontSize(2.65f)
                            .SetColor(new Color(0.76f, 0.84f, 0.94f, 0.88f))
                            .Bind(ref m_HubCreateHint)
                    )
                    .SetWidth(48f)
                    .SetHeight(50f)
                    .SetPadding(3)
                    .SetSpacing(2.6f)
                    .SetBackground(true, new Color(0.06f, 0.16f, 0.30f, 0.36f), true),

                    // Right: Embedded Live Friends Lobbies Browser
                    UIVLayout.Make(
                        UIHLayout.Make(
                            UIVLayout.Make(
                                UIText.Make("Friends Lobbies")
                                    .SetAlign(TextAlignmentOptions.MidlineLeft)
                                    .SetFontSize(3.2f)
                                    .Bind(ref m_HubFriendsTitle)
                            )
                            .SetWidth(64f)
                            .SetPadding(0),

                            UISecondaryButton.Make("Refresh", () => SteamMultiplayer.Instance?.LobbyManager?.RequestFriendLobbies())
                                .SetFontSize(2.5f)
                                .SetWidth(19f)
                                .SetHeight(4.8f)
                                .Bind(ref m_HubRefreshFriendsBtn)
                        )
                        .SetWidth(86f)
                        .SetPadding(0)
                        .SetSpacing(1.5f),

                        UIHLayout.Make(
                            UIVerticalList.Make()
                                .OnListItemSelected(OnHubFriendLobbySelected)
                                .Bind(ref m_HubFriendsList)
                        )
                        .SetWidth(86f)
                        .SetHeight(30f)
                        .SetSpacing(0)
                        .SetPadding(0)
                        .SetBackground(true, UIStyles.ListBGColor)
                        .OnReady(x =>
                        {
                            x.CSizeFitter.horizontalFit = x.CSizeFitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;
                            x.HOrVLayoutGroup.childForceExpandWidth = true;
                            x.HOrVLayoutGroup.childForceExpandHeight = true;
                        }),

                        UIHLayout.Make(
                            UIVLayout.Make(
                                UIText.Make("Checking Steam friends...")
                                    .SetAlign(TextAlignmentOptions.MidlineLeft)
                                    .SetFontSize(2.45f)
                                    .SetOverflowMode(TextOverflowModes.Ellipsis)
                                    .SetWrapping(false)
                                    .Bind(ref m_HubFriendsStatus)
                            )
                            .SetWidth(54f)
                            .SetPadding(0),

                            UIPrimaryButton.Make("Join Lobby", OnHubJoinSelectedClicked)
                                .SetFontSize(2.7f)
                                .SetWidth(28f)
                                .SetHeight(5.8f)
                                .Bind(ref m_HubJoinSelectedBtn)
                        )
                        .SetWidth(86f)
                        .SetPadding(0)
                        .SetSpacing(2f)
                    )
                    .SetWidth(90f)
                    .SetHeight(48f)
                    .SetPadding(2)
                    .SetSpacing(1.6f)
                    .SetBackground(true, s_HeroCardBg, true)
                )
                .SetWidth(140f)
                .SetPadding(0)
                .SetSpacing(2f)
            )
            .SetWidth(142f)
            .SetPadding(0)
            .SetSpacing(1.5f)
            .Bind(ref m_HubRoot);

            var l_ActiveLayout = UIVLayout.Make(
                // Compact top utility bar
                UIHLayout.Make(
                    UIVLayout.Make(
                        UIText.Make($"SteamMP v{SteamLobbyManager.LocalModVersion}")
                            .SetAlign(TextAlignmentOptions.MidlineLeft)
                            .SetFontSize(3.05f)
                            .SetOverflowMode(TextOverflowModes.Ellipsis)
                            .SetWrapping(false)
                            .Bind(ref m_ActiveHeaderText)
                    )
                    .SetWidth(58f)
                    .SetPadding(0),

                    UISecondaryButton.Make("Invite", OnInviteClicked).SetFontSize(2.55f).SetWidth(14.5f).SetHeight(5.2f).SetBackgroundColor(s_UtilBtnBg).Bind(ref m_InviteBtn),
                    UISecondaryButton.Make("Friends", OnJoinFriendClicked).SetFontSize(2.55f).SetWidth(17.5f).SetHeight(5.2f).SetBackgroundColor(s_UtilBtnBg).Bind(ref m_FriendsModalBtn),
                    UISecondaryButton.Make("Avatar", OnAvatarClicked).SetFontSize(2.55f).SetWidth(14.5f).SetHeight(5.2f).SetBackgroundColor(s_UtilBtnBg).Bind(ref m_ActiveAvatarBtn),
                    UISecondaryButton.Make(SMLoc.Code, () => SMLoc.ToggleLanguage()).SetFontSize(2.55f).SetWidth(10.5f).SetHeight(5.2f).SetBackgroundColor(s_UtilBtnBg).Bind(ref m_ActiveLangBtn),
                    UISecondaryButton.Make("Leave", OnLeaveClicked).SetFontSize(2.55f).SetWidth(14.5f).SetHeight(5.2f).SetBackgroundColor(s_LeaveBg).Bind(ref m_LeaveBtn)
                )
                .SetWidth(138f)
                .SetHeight(6.4f)
                .SetPadding(1)
                .SetSpacing(1.2f)
                .SetBackground(true, new Color(0.07f, 0.13f, 0.24f, 0.38f), true),

                MakeUpdateBanner(ref m_ActiveUpdateBanner, ref m_ActiveUpdateBannerText, ref m_ActiveOpenGhBtn, ref m_ActiveHideBannerBtn),

                // Hero Song Card
                UIHLayout.Make(
                    UIImage.Make(LevelHelper.GetDefaultPackCover())
                        .SetWidth(20f)
                        .SetHeight(20f)
                        .Bind(ref m_SongCover),

                    UIVLayout.Make(
                        UIText.Make("<b>No song selected</b>")
                            .SetAlign(TextAlignmentOptions.MidlineLeft)
                            .SetFontSize(3.9f)
                            .SetOverflowMode(TextOverflowModes.Ellipsis)
                            .SetWrapping(false)
                            .Bind(ref m_SongTitleText),

                        UIText.Make("Pick a song via Select Song or Quick Songs tab")
                            .SetAlign(TextAlignmentOptions.MidlineLeft)
                            .SetFontSize(2.8f)
                            .SetColor(new Color(0.84f, 0.90f, 0.98f, 0.95f))
                            .SetOverflowMode(TextOverflowModes.Ellipsis)
                            .SetWrapping(false)
                            .Bind(ref m_SongMetaText),

                        UIText.Make("")
                            .SetAlign(TextAlignmentOptions.MidlineLeft)
                            .SetFontSize(2.6f)
                            .SetColor(new Color(1f, 0.38f, 0.38f, 1f))
                            .Bind(ref m_SongReqText),

                        // BeatSaver horizontal progress bar
                        UIHLayout.Make(
                            UIHLayout.Make()
                                .SetWidth(108f)
                                .SetHeight(1.8f)
                                .SetPadding(0)
                                .SetBackground(true, new Color(0.14f, 0.72f, 1.0f, 1.0f), false)
                                .SetBackgroundFillMethod(Image.FillMethod.Horizontal)
                                .SetBackgroundFillAmount(0f)
                                .Bind(ref m_DownloadBarFill)
                        )
                        .SetWidth(108f)
                        .SetHeight(1.8f)
                        .SetPadding(0)
                        .SetBackground(true, new Color(0.14f, 0.18f, 0.28f, 0.95f), false)
                        .Bind(ref m_DownloadBarTrack),

                        UIHLayout.Make(
                            UIPrimaryButton.Make("Select Song", OnPickInSoloClicked).SetFontSize(2.65f).SetWidth(23.5f).SetHeight(5.6f).Bind(ref m_SelectSongBtn),
                            UISecondaryButton.Make("Mode", OnCycleModeClicked).SetFontSize(2.6f).SetWidth(20.5f).SetHeight(5.6f).Bind(ref m_ModeBtn),
                            UISecondaryButton.Make("Diff", OnCycleDifficultyClicked).SetFontSize(2.6f).SetWidth(23.5f).SetHeight(5.6f).Bind(ref m_DiffBtn),
                            UISecondaryButton.Make("Preview", OnPreviewClicked).SetFontSize(2.6f).SetWidth(16.5f).SetHeight(5.6f).Bind(ref m_PreviewBtn),
                            UIPrimaryButton.Make("Download", OnDownloadMapClicked).SetFontSize(2.6f).SetWidth(20.5f).SetHeight(5.6f).Bind(ref m_DownloadBtn)
                        )
                        .SetWidth(110f)
                        .SetPadding(0)
                        .SetSpacing(1.2f)
                    )
                    .SetWidth(112f)
                    .SetPadding(0)
                    .SetSpacing(0.9f)
                )
                .SetWidth(138f)
                .SetPadding(2)
                .SetSpacing(2.5f)
                .SetBackground(true, s_HeroCardBg, true),

                // Primary CTA row
                UIHLayout.Make(
                    UISecondaryButton.Make("READY", OnToggleReadyClicked).SetFontSize(3.4f).SetWidth(54f).SetHeight(7.2f).SetBackgroundColor(s_ReadyOffBg).Bind(ref m_ReadyBtn),
                    UIPrimaryButton.Make("START MATCH", OnStartMatchClicked).SetFontSize(3.4f).SetWidth(58f).SetHeight(7.2f).SetBackgroundColor(s_StartCyanBg).Bind(ref m_StartBtn),
                    UIPrimaryButton.Make("Rematch", OnRematchClicked).SetFontSize(2.9f).SetWidth(22f).SetHeight(7.2f).Bind(ref m_RematchBtn)
                )
                .SetWidth(138f)
                .SetPadding(0)
                .SetSpacing(2f),

                // Compact chat & quick pings
                UITemplates.ScrollableInfos(11.0f,
                    UIText.Make("")
                        .SetAlign(TextAlignmentOptions.TopLeft)
                        .SetFontSize(2.9f)
                        .Bind(ref m_ChatText)
                ).Bind(ref m_ChatScrollBox),

                UIHLayout.Make(
                    UISecondaryButton.Make("Ready?", () => SendQuickPing("Ready?")).SetFontSize(2.55f).SetWidth(15f).SetHeight(5.0f).Bind(ref m_PingReadyBtn),
                    UISecondaryButton.Make("Wait",   () => SendQuickPing("Wait")).SetFontSize(2.55f).SetWidth(12f).SetHeight(5.0f).Bind(ref m_PingWaitBtn),
                    UISecondaryButton.Make("GG",     () => SendQuickPing("GG")).SetFontSize(2.55f).SetWidth(10f).SetHeight(5.0f).Bind(ref m_PingGGBtn),
                    UISecondaryButton.Make("Nice!",  () => SendQuickPing("Nice!")).SetFontSize(2.55f).SetWidth(13f).SetHeight(5.0f).Bind(ref m_PingNiceBtn),
                    UITextInput.Make("Type chat message...")
                        .OnValueChanged(OnChatInputChanged)
                        .Bind(ref m_ChatInput),
                    UIPrimaryButton.Make("Send", OnSendChatClicked).SetFontSize(2.65f).SetWidth(15f).SetHeight(5.0f).Bind(ref m_SendChatBtn)
                )
                .SetWidth(138f)
                .SetPadding(0)
                .SetSpacing(1.2f)
            )
            .SetWidth(140f)
            .SetPadding(0)
            .SetSpacing(1.1f)
            .Bind(ref m_ActiveLobbyRoot);

            UITemplates.FullRectLayoutMainView(
                l_HubLayout,
                l_ActiveLayout
            )
            .SetSpacing(0)
            .SetPadding(1)
            .SetBackground(true, new Color(0.04f, 0.07f, 0.13f, 0.22f), true)
            .BuildUI(transform);

            m_HubUpdateBanner?.SetActive(false);
            m_ActiveUpdateBanner?.SetActive(false);
            m_DownloadBarTrack?.SetActive(false);
            m_SongReqText?.SetActive(false);

            SMLoc.OnLanguageChanged += OnLanguageChanged;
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
            StopSongPreview();
            GitHubUpdateChecker.OnUpdateStatusChanged -= OnUpdateStatusChanged;
            UnsubscribeLobbyEvents();
            CloseAllModals();
            if (CGroup != null)
                CGroup.blocksRaycasts = true;

            SteamMultiplayer.Instance?.RefreshAvatarMenuVisibility();
        }

        protected override sealed void OnViewDestruction()
        {
            StopSongPreview();
            DestroyLoadedPreviewClip();
            SMLoc.OnLanguageChanged -= OnLanguageChanged;
            GitHubUpdateChecker.OnUpdateStatusChanged -= OnUpdateStatusChanged;
            UnsubscribeLobbyEvents();
        }

        private void OnLanguageChanged()
        {
            MainThreadDispatcher.Enqueue(() =>
            {
                RefreshUI();
                if (m_FriendsModal != null && m_FriendsModal.gameObject.activeSelf)
                    m_FriendsModal.RefreshList();
            });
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

        private void OnUpdateStatusChanged()
        {
            MainThreadDispatcher.Enqueue(() =>
            {
                RefreshUpdateBanners();
                RefreshChat();
            });
        }

        private void OnFriendLobbiesChanged()
        {
            MainThreadDispatcher.Enqueue(() =>
            {
                RefreshHubFriendsList();
                UpdateFriendLobbyBadge();
                if (m_FriendsModal != null && m_FriendsModal.gameObject.activeSelf)
                    m_FriendsModal.RefreshList();
            });
        }

        private void RefreshHubFriendsList()
        {
            if (m_HubFriendsList == null || m_HubFriendsList.Element == null)
                return;

            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            var l_Entries = l_Lobby != null ? l_Lobby.GetFriendLobbiesSnapshot() : new List<FriendLobbyEntry>();
            ulong l_PrevId = m_HubSelectedEntry != null ? m_HubSelectedEntry.LobbyId.m_SteamID : 0;

            BuildFriendLobbyItems(l_Lobby, l_Entries, l_PrevId, out var l_Items, out var l_ItemToSelect, out var l_NewSelected);
            m_HubSelectedEntry = l_NewSelected;

            m_HubFriendsList.OnListItemSelected(OnHubFriendLobbySelected, false);
            m_HubFriendsList.SetListItems(l_Items);
            if (l_ItemToSelect != null)
                m_HubFriendsList.SetSelectedListItem(l_ItemToSelect, false);
            m_HubFriendsList.OnListItemSelected(OnHubFriendLobbySelected, true);

            m_HubFriendsTitle?.SetText($"{SMLoc.Pick("Friends Lobbies", "Комнаты друзей")} ({l_Entries.Count})");
            m_HubFriendsStatus?.SetText(l_Entries.Count == 0
                ? SMLoc.Pick("No Steam friends in lobbies right now.", "Нет друзей в открытых лобби.")
                : SMLoc.Pick($"Found {l_Entries.Count} lobby(s). Select and click Join.", $"Найдено комнат: {l_Entries.Count}."));
            m_HubJoinSelectedBtn?.SetInteractable(m_HubSelectedEntry != null);
        }

        private void OnHubFriendLobbySelected(UIListItem p_Item)
        {
            m_HubSelectedEntry = (p_Item as FriendLobbyListItem)?.Entry;
            m_HubJoinSelectedBtn?.SetInteractable(m_HubSelectedEntry != null);
        }

        private void OnHubJoinSelectedClicked()
        {
            if (m_HubSelectedEntry == null || !m_HubSelectedEntry.LobbyId.IsValid())
                return;

            SteamMultiplayer.Instance?.LobbyManager?.JoinLobby(m_HubSelectedEntry.LobbyId);
        }

        private void RefreshUpdateBanners()
        {
            bool l_Show = GitHubUpdateChecker.IsUpdateAvailable && !m_UpdateBannerDismissed;
            string l_Text = l_Show
                ? $"<color=#FFD54F><b>[!] {SMLoc.Pick("Update available", "Доступно обновление")}: {ScoreFormatHelper.EscapeTMP(GitHubUpdateChecker.LatestVersionTag)}</b></color> ({SMLoc.Pick("current", "текущая")}: v{SteamLobbyManager.LocalModVersion})"
                : string.Empty;

            if (m_HubUpdateBanner != null && m_HubUpdateBanner.Element != null)
            {
                m_HubUpdateBanner.SetActive(l_Show);
                if (l_Show)
                {
                    m_HubUpdateBannerText?.SetText(l_Text);
                    m_HubOpenGhBtn?.SetText(SMLoc.Pick("Open GitHub", "GitHub"));
                    m_HubHideBannerBtn?.SetText(SMLoc.Pick("Hide", "Скрыть"));
                }
            }

            if (m_ActiveUpdateBanner != null && m_ActiveUpdateBanner.Element != null)
            {
                m_ActiveUpdateBanner.SetActive(l_Show);
                if (l_Show)
                {
                    m_ActiveUpdateBannerText?.SetText(l_Text);
                    m_ActiveOpenGhBtn?.SetText(SMLoc.Pick("Open GitHub", "GitHub"));
                    m_ActiveHideBannerBtn?.SetText(SMLoc.Pick("Hide", "Скрыть"));
                }
            }
        }

        private void OnOpenUpdateUrlClicked()
        {
            string l_Url = GitHubUpdateChecker.ReleaseUrl;
            if (string.IsNullOrEmpty(l_Url))
                l_Url = GitHubUpdateChecker.DefaultReleasePageUrl;

            SteamLobbyManager.SetClipboardText(l_Url);
            try { Application.OpenURL(l_Url); } catch { }

            SteamMultiplayer.Instance?.LobbyManager?.SetStatusMessage(
                SMLoc.Pick("Opened GitHub release URL (copied to clipboard).", "Открыт релиз на GitHub (ссылка скопирована)."));
            RefreshUI();
        }

        private void OnHideUpdateBannerClicked()
        {
            m_UpdateBannerDismissed = true;
            m_HubUpdateBanner?.SetActive(false);
            m_ActiveUpdateBanner?.SetActive(false);
        }

        private void UpdateFriendLobbyBadge()
        {
            if (m_FriendsModalBtn == null || m_FriendsModalBtn.Element == null)
                return;

            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            int l_Count = l_Lobby != null ? l_Lobby.GetFriendLobbiesSnapshot().Count : 0;
            string l_Base = SMLoc.Pick("Friends", "Друзья");
            m_FriendsModalBtn.SetText(l_Count > 0 ? $"{l_Base} ({l_Count})" : l_Base);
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
            => QueueStartRequestModal(p_SenderName, p_SongName);

        private void ShowStartRequestModalImmediate(string p_SenderName, string p_SongName)
        {
            CloseNonConfirmModals();
            if (CGroup != null)
                CGroup.blocksRaycasts = true;

            string l_SafeSender = ScoreFormatHelper.EscapeTMP(p_SenderName);
            string l_SafeSong = ScoreFormatHelper.EscapeTMP(p_SongName);
            ShowConfirmationModal(
                SMLoc.Pick(
                    $"{l_SafeSender} wants to start:\n<b>{l_SafeSong}</b>\n\nStart 3s match countdown?",
                    $"{l_SafeSender} предлагает начать:\n<b>{l_SafeSong}</b>\n\nЗапустить отсчёт 3 с?"),
                p_Confirmed =>
                {
                    if (p_Confirmed)
                        TryHostStartMatchCountdown();
                }
            );
        }

        public void RefreshChat()
        {
            MainThreadDispatcher.Enqueue(() =>
            {
                if (m_ChatText == null || m_ChatText.Element == null)
                    return;

                var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
                if (l_Lobby == null || !l_Lobby.IsInLobby)
                    return;

                var l_Lines = l_Lobby.GetChatLogSnapshot();
                if (l_Lines.Count == 0)
                {
                    m_ChatText.SetText($"<color=#AAAAAA>{SMLoc.Pick("Lobby chat ready. Use quick pings or type a message below.", "Чат лобби готов. Используйте быстрые пинги или введите сообщение.")}</color>");
                    m_ChatScrollBox?.ScrollToBottom();
                    return;
                }

                var l_ChatSB = new StringBuilder();
                int l_Start = Math.Max(0, l_Lines.Count - 16);
                for (int l_I = l_Start; l_I < l_Lines.Count; ++l_I)
                    l_ChatSB.AppendLine(ScoreFormatHelper.EscapeTMP(l_Lines[l_I]));

                m_ChatText.SetText(l_ChatSB.ToString());
                m_ChatScrollBox?.ScrollToBottom();
            });
        }

        public void RefreshUI()
        {
            MainThreadDispatcher.Enqueue(() =>
            {
                if (m_HubRoot == null || m_ActiveLobbyRoot == null)
                    return;

                var l_Mod = SteamMultiplayer.Instance;
                var l_Lobby = l_Mod?.LobbyManager;
                if (l_Lobby == null)
                    return;

                bool l_InLobby = l_Lobby.IsInLobby;
                m_HubRoot.SetActive(!l_InLobby);
                m_ActiveLobbyRoot.SetActive(l_InLobby);
                l_Mod?.RefreshAvatarMenuVisibility();

                RefreshUpdateBanners();

                if (!l_InLobby)
                {
                    m_HubTitleText?.SetText($"<b>{SMLoc.Pick("Steam Co-op Hub", "Steam Co-op Хаб")}</b>  <color=#55CCFF>v{SteamLobbyManager.LocalModVersion}</color>");
                    m_HubAvatarBtn?.SetText(SMLoc.Pick("Avatar", "Аватар"));
                    m_HubLangBtn?.SetText(SMLoc.Code);
                    m_HubCreateTitle?.SetText(SMLoc.Pick("Host a Match", "Создать комнату"));
                    m_HubCreateDesc?.SetText(SMLoc.Pick(
                        "Create a Steam Friends-Only room (up to 16 players) with direct P2P sync.",
                        "Комната Steam Friends-Only (до 16 игроков) с прямой P2P-синхронизацией."));
                    m_HubCreateBtn?.SetText(SMLoc.Pick("Create Lobby", "Создать лобби"));
                    m_HubCreateHint?.SetText(SMLoc.Pick(
                        "Invite friends via Steam Overlay or copy join link inside the lobby.",
                        "Приглашайте друзей через Steam или ссылку прямо из лобби."));
                    m_HubRefreshFriendsBtn?.SetText(SMLoc.Pick("Refresh", "Обновить"));
                    m_HubJoinSelectedBtn?.SetText(SMLoc.Pick("Join Lobby", "Войти"));
                    RefreshHubFriendsList();
                    return;
                }

                bool l_IsHost = l_Lobby.IsHost;
                bool l_HasSong = !string.IsNullOrEmpty(l_Lobby.SelectedSong.LevelId);
                bool l_CanSelectSong = l_Lobby.CanLocalSelectSong;
                bool l_FreeDiff = l_Lobby.FreeDifficulty;
                var l_Members = l_Lobby.GetMembersSnapshot();
                bool l_AnyInGame = l_Members.Any(m => m.InGame);
                bool l_AllReady = l_Members.Count > 0 && l_Members.All(m => m.IsReady && m.HasSong);

                string l_Pill;
                if (l_Lobby.IsCountingDown)
                    l_Pill = $"<color=#FFD54F>[{SMLoc.Pick("START", "СТАРТ")} {l_Lobby.CountdownSecondsLeft}]</color>";
                else if (l_AnyInGame)
                    l_Pill = $"<color=#55CCFF>[{SMLoc.Pick("IN GAME", "В ИГРЕ")}]</color>";
                else if (l_AllReady)
                    l_Pill = $"<color=#55FF88>[{SMLoc.Pick("ALL READY", "ВСЕ ГОТОВЫ")}]</color>";
                else
                    l_Pill = isHostLabel(l_IsHost);

                string l_FreeDiffTag = l_FreeDiff ? $" <color=#55FF88>[{SMLoc.Pick("FREE DIFF", "СВОЯ СЛОЖН.")}]</color>" : string.Empty;
                string l_FreeModsTag = l_Lobby.FreeModifiers ? $" <color=#55CCFF>[{SMLoc.Pick("FREE MODS", "СВОИ МОДЫ")}]</color>" : string.Empty;
                m_ActiveHeaderText?.SetText($"<b>SteamMP</b> <color=#55CCFF>v{SteamLobbyManager.LocalModVersion}</color>  {l_Pill}  <color=#B8C6DB>({l_Members.Count}/{l_Lobby.MaxLobbyPlayers})</color>{l_FreeDiffTag}{l_FreeModsTag}");

                m_InviteBtn?.SetText(SMLoc.Pick("Invite", "Инвайт"));
                m_ActiveAvatarBtn?.SetText(SMLoc.Pick("Avatar", "Аватар"));
                m_ActiveLangBtn?.SetText(SMLoc.Code);
                m_LeaveBtn?.SetText(SMLoc.Pick("Leave", "Выйти"));
                UpdateFriendLobbyBadge();

                var l_HostDiffName = ((BeatmapDifficulty)l_Lobby.SelectedSong.Difficulty).ToString();
                var l_MyDiff = l_Lobby.GetEffectiveLocalDifficulty();
                var l_MyDiffName = l_MyDiff.ToString();

                if (!l_HasSong)
                {
                    m_SongTitleText?.SetText($"<b>{SMLoc.Pick("No song selected", "Песня не выбрана")}</b>");
                    m_SongMetaText?.SetText(SMLoc.Pick("Click Select Song or pick a map in Quick Songs tab", "Нажмите Выбрать песню или выберите трек слева во вкладке Песни"));
                    m_SongReqText?.SetActive(false);
                    if (m_LastCoverLevelId != null || m_LastCoverLoadedFromMap)
                    {
                        m_LastCoverLevelId = null;
                        m_LastCoverLoadedFromMap = false;
                        m_SongCover?.SetSprite(LevelHelper.GetDefaultPackCover());
                    }
                    if (!string.IsNullOrEmpty(m_PreviewingLevelId))
                        StopSongPreview();
                }
                else
                {
                    if (!string.IsNullOrEmpty(m_PreviewingLevelId)
                        && !string.Equals(m_PreviewingLevelId, l_Lobby.SelectedSong.LevelId, StringComparison.OrdinalIgnoreCase))
                    {
                        StopSongPreview();
                    }

                    BeatmapLevel l_Beatmap = null;
                    LevelHelper.TryGetBeatmapLevel(l_Lobby.SelectedSong.LevelId, out l_Beatmap);

                    string l_LocalMapTag = l_Lobby.LocalHasSong ? " <color=#55FF88>[OK]</color>" : $" <color=#FF5555>[{SMLoc.Pick("MISSING", "НЕТ КАРТЫ")}]</color>";
                    m_SongTitleText?.SetText($"<b>{ScoreFormatHelper.EscapeTMP(l_Lobby.SelectedSong.SongName)}</b>{l_LocalMapTag}");

                    string l_Author = l_Beatmap != null && !string.IsNullOrEmpty(l_Beatmap.songAuthorName)
                        ? ScoreFormatHelper.EscapeTMP(l_Beatmap.songAuthorName)
                        : "Beat Saber Map";

                    string l_HostDiffColor = ScoreFormatHelper.GetDiffColor(l_Lobby.SelectedSong.Difficulty);
                    int l_StatsDiff = l_FreeDiff ? (int)l_MyDiff : l_Lobby.SelectedSong.Difficulty;
                    string l_DiffDisplay = l_FreeDiff
                        ? $"{SMLoc.Pick("Host", "Хост")}: <color={l_HostDiffColor}><b>{l_HostDiffName}</b></color> | {SMLoc.Pick("My", "Моя")}: <color={ScoreFormatHelper.GetDiffColor((int)l_MyDiff)}><b>{l_MyDiffName}</b></color>"
                        : $"<color={l_HostDiffColor}><b>{l_HostDiffName}</b></color>";

                    string l_Extra = string.Empty;
                    if (l_Beatmap != null)
                    {
                        int l_Sec = Mathf.Max(0, Mathf.RoundToInt(l_Beatmap.songDuration));
                        int l_Bpm = Mathf.RoundToInt(l_Beatmap.beatsPerMinute);
                        l_Extra = $" | {l_Sec / 60}:{l_Sec % 60:00} | {l_Bpm} BPM";

                        var l_Key = l_Beatmap.GetBeatmapKeys().FirstOrDefault(k =>
                            k.characteristic.SerializedName() == l_Lobby.SelectedSong.CharacteristicSerializedName
                            && (int)k.difficulty == l_StatsDiff);
                        if (l_Key.IsValid())
                        {
                            var l_BasicData = l_Beatmap.GetDifficultyBeatmapData(in l_Key);
                            if (l_BasicData != null)
                            {
                                if (l_BasicData.notesCount > 0)
                                {
                                    l_Extra += $" | {l_BasicData.notesCount} {SMLoc.Pick("Notes", "куб.")}";
                                    if (l_Beatmap.songDuration > 0.1f)
                                    {
                                        float l_Nps = l_BasicData.notesCount / l_Beatmap.songDuration;
                                        l_Extra += $" | <color=#7DD3FC>{l_Nps:0.0} {SMLoc.Pick("NPS", "куб/с")}</color>";
                                    }
                                }
                                if (l_BasicData.noteJumpMovementSpeed > 0.01f)
                                    l_Extra += $" | NJS {l_BasicData.noteJumpMovementSpeed:0.#}";
                            }
                        }
                    }

                    m_SongMetaText?.SetText($"{l_Author} | {l_Lobby.SelectedSong.CharacteristicSerializedName} - {l_DiffDisplay}{l_Extra}");

                    bool l_ShowReqs = l_Lobby.LocalHasMissingRequirements && l_Lobby.LocalMissingRequirements != null && l_Lobby.LocalMissingRequirements.Count > 0;
                    m_SongReqText?.SetActive(l_ShowReqs);
                    if (l_ShowReqs)
                    {
                        string l_MissingStr = string.Join(", ", l_Lobby.LocalMissingRequirements.Select(ScoreFormatHelper.EscapeTMP));
                        m_SongReqText?.SetText($"<b>[!] {SMLoc.Pick("REQUIRES", "ТРЕБУЕТСЯ")}: {l_MissingStr}</b>");
                    }

                    bool l_NeedCoverLoad = m_LastCoverLevelId != l_Lobby.SelectedSong.LevelId
                        || (l_Beatmap != null && !m_LastCoverLoadedFromMap);
                    if (l_NeedCoverLoad)
                    {
                        string l_RequestedLevelId = l_Lobby.SelectedSong.LevelId;
                        m_LastCoverLevelId = l_RequestedLevelId;
                        if (l_Beatmap != null)
                        {
                            m_LastCoverLoadedFromMap = true;
                            LevelHelper.TryLoadCoverAsync(l_Beatmap, (p_Ok, p_Sprite) =>
                            {
                                if (m_LastCoverLevelId == l_RequestedLevelId && p_Sprite != null)
                                    m_SongCover?.SetSprite(p_Sprite);
                            });
                        }
                        else
                        {
                            m_LastCoverLoadedFromMap = false;
                            m_SongCover?.SetSprite(LevelHelper.GetDefaultPackCover());
                        }
                    }
                }

                // Download progress bar
                bool l_Downloading = l_Lobby.IsDownloadingMap;
                m_DownloadBarTrack?.SetActive(l_Downloading);
                if (l_Downloading)
                    m_DownloadBarFill?.SetBackgroundFillAmount(Mathf.Clamp01(l_Lobby.DownloadProgress));

                // Song card actions
                m_SelectSongBtn?.SetInteractable(l_CanSelectSong);
                m_SelectSongBtn?.SetText(l_IsHost ? SMLoc.Pick("Select Song", "Выбрать песню") : SMLoc.Pick("Suggest Song", "Предложить"));
                m_ModeBtn?.SetInteractable(l_CanSelectSong && l_HasSong);
                m_ModeBtn?.SetText(l_Lobby.SelectedSong.CharacteristicSerializedName);

                if (l_FreeDiff)
                {
                    m_DiffBtn?.SetInteractable(l_HasSong);
                    m_DiffBtn?.SetText($"{SMLoc.Pick("My Diff", "Моя")}: {l_MyDiffName}");
                }
                else
                {
                    m_DiffBtn?.SetInteractable(l_CanSelectSong && l_HasSong);
                    m_DiffBtn?.SetText($"{SMLoc.Pick("Diff", "Сложн.")}: {l_HostDiffName}");
                }

                bool l_IsPreviewing = l_HasSong && string.Equals(m_PreviewingLevelId, l_Lobby.SelectedSong.LevelId, StringComparison.OrdinalIgnoreCase);
                m_PreviewBtn?.SetInteractable(l_HasSong && l_Lobby.LocalHasSong);
                m_PreviewBtn?.SetText(l_IsPreviewing ? SMLoc.Pick("Stop", "Стоп") : SMLoc.Pick("Preview", "Превью"));

                bool l_ShowDownload = l_HasSong && (!l_Lobby.LocalHasSong || l_Downloading) && l_Lobby.CanDownloadSelectedSong();
                if (m_DownloadBtn != null)
                {
                    m_DownloadBtn.SetActive(l_ShowDownload);
                    m_DownloadBtn.SetInteractable(l_ShowDownload && !l_Downloading && !l_Lobby.LocalHasSong);
                    m_DownloadBtn.SetText(l_Downloading
                        ? $"{Mathf.RoundToInt(l_Lobby.DownloadProgress * 100f)}%"
                        : SMLoc.Pick("Download", "Скачать"));
                }

                // Primary CTAs
                bool l_CanSpectate = l_Lobby.CanRequestLateJoinSpectate();
                m_ReadyBtn?.SetInteractable(true);
                m_ReadyBtn?.SetText(l_Lobby.LocalReady ? SMLoc.Pick("READY", "ГОТОВ") : SMLoc.Pick("NOT READY", "НЕ ГОТОВ"));
                m_ReadyBtn?.SetBackgroundColor(l_Lobby.LocalReady ? s_ReadyOnBg : s_ReadyOffBg);

                if (l_CanSpectate)
                {
                    m_StartBtn?.SetInteractable(true);
                    m_StartBtn?.SetText(SMLoc.Pick("SPECTATE MATCH", "СМОТРЕТЬ МАТЧ"));
                    m_StartBtn?.SetBackgroundColor(s_StartCyanBg);
                }
                else if (l_IsHost)
                {
                    m_StartBtn?.SetInteractable(l_HasSong && (!l_AnyInGame || l_Lobby.IsCountingDown));
                    m_StartBtn?.SetText(l_Lobby.IsCountingDown
                        ? $"{SMLoc.Pick("CANCEL", "ОТМЕНА")} ({l_Lobby.CountdownSecondsLeft})"
                        : (l_AnyInGame ? SMLoc.Pick("IN PROGRESS...", "ИДЕТ МАТЧ...") : SMLoc.Pick("START MATCH", "НАЧАТЬ МАТЧ")));
                    m_StartBtn?.SetBackgroundColor(l_Lobby.IsCountingDown ? s_StartAmberBg : s_StartCyanBg);
                }
                else
                {
                    m_StartBtn?.SetInteractable(l_HasSong && !l_AnyInGame && !l_Lobby.IsCountingDown && l_AllReady);
                    m_StartBtn?.SetText(l_Lobby.IsCountingDown
                        ? $"{SMLoc.Pick("STARTING", "СТАРТ")} ({l_Lobby.CountdownSecondsLeft})"
                        : (l_AnyInGame ? SMLoc.Pick("IN PROGRESS...", "ИДЕТ МАТЧ...") : (l_AllReady ? SMLoc.Pick("REQUEST START", "ЗАПРОС СТАРТА") : SMLoc.Pick("WAIT READY...", "ЖДЕМ ВСЕХ..."))));
                    m_StartBtn?.SetBackgroundColor(l_Lobby.IsCountingDown ? s_StartAmberBg : s_StartCyanBg);
                }

                if (m_RematchBtn != null)
                {
                    bool l_ShowRematch = l_IsHost && l_HasSong && !l_AnyInGame && !l_Lobby.IsCountingDown && l_Lobby.GetLastMatchResultsSnapshot().Count > 0;
                    m_RematchBtn.SetActive(l_ShowRematch);
                    m_RematchBtn.SetInteractable(l_ShowRematch);
                    m_RematchBtn.SetText(SMLoc.Pick("Rematch", "Реванш"));
                }

                m_ChatInput?.SetPlaceHolder(SMLoc.Pick("Type chat message...", "Введите сообщение..."));
                m_SendChatBtn?.SetText(SMLoc.Pick("Send", "Отпр."));
                RefreshChat();
            });
        }

        private static string isHostLabel(bool p_IsHost)
            => p_IsHost
                ? $"<color=#FFD54F>[{SMLoc.Pick("HOST", "ХОСТ")}]</color>"
                : $"<color=#AAAAAA>[{SMLoc.Pick("CLIENT", "ИГРОК")}]</color>";

        private void OnPreviewClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || string.IsNullOrEmpty(l_Lobby.SelectedSong?.LevelId))
                return;

            string l_LevelId = l_Lobby.SelectedSong.LevelId;
            if (string.Equals(m_PreviewingLevelId, l_LevelId, StringComparison.OrdinalIgnoreCase))
            {
                StopSongPreview();
                RefreshUI();
                return;
            }

            StopSongPreview();
            if (!LevelHelper.TryGetBeatmapLevel(l_LevelId, out var l_Level) || l_Level == null)
                return;

            m_PreviewingLevelId = l_LevelId;
            m_PreviewCoroutine = StartCoroutine(Coroutine_PlayPreview(l_Level));
            RefreshUI();
        }

        private IEnumerator Coroutine_PlayPreview(BeatmapLevel p_Level)
        {
            string l_TargetLevelId = p_Level?.levelID;
            bool l_StartedPlayback = false;
            try
            {
                if (m_SongPreviewPlayer == null)
                    m_SongPreviewPlayer = Resources.FindObjectsOfTypeAll<SongPreviewPlayer>().FirstOrDefault();

                if (m_SongPreviewPlayer == null || p_Level?.previewMediaData == null)
                    yield break;

                if (p_Level.previewMediaData is FileSystemPreviewMediaData l_FsData && !string.IsNullOrEmpty(l_FsData._previewAudioClipPath))
                {
                    string l_Uri;
                    try { l_Uri = new Uri(l_FsData._previewAudioClipPath).AbsoluteUri; }
                    catch { l_Uri = "file:///" + l_FsData._previewAudioClipPath.Replace('\\', '/'); }

                    using (var l_Req = UnityWebRequestMultimedia.GetAudioClip(l_Uri, AudioType.OGGVORBIS))
                    {
                        yield return l_Req.SendWebRequest();
                        if (l_Req.result == UnityWebRequest.Result.Success)
                        {
                            var l_Clip = DownloadHandlerAudioClip.GetContent(l_Req);
                            if (l_Clip != null)
                            {
                                if (m_SongPreviewPlayer != null && string.Equals(m_PreviewingLevelId, l_TargetLevelId, StringComparison.OrdinalIgnoreCase))
                                {
                                    m_LoadedPreviewClip = l_Clip;
                                    l_StartedPlayback = true;
                                    m_SongPreviewPlayer.CrossfadeTo(l_Clip, -3f, p_Level.previewStartTime, p_Level.previewDuration, () =>
                                    {
                                        if (m_LoadedPreviewClip == l_Clip)
                                            m_LoadedPreviewClip = null;
                                        if (l_Clip != null)
                                        {
                                            try { UnityEngine.Object.Destroy(l_Clip); } catch { }
                                        }
                                    });
                                }
                                else
                                {
                                    try { UnityEngine.Object.Destroy(l_Clip); } catch { }
                                }
                            }
                        }
                    }
                }
                else
                {
                    var l_Task = p_Level.previewMediaData.GetPreviewAudioClip();
                    while (!l_Task.IsCompleted)
                        yield return null;

                    if (l_Task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion
                        && l_Task.Result != null
                        && m_SongPreviewPlayer != null
                        && string.Equals(m_PreviewingLevelId, l_TargetLevelId, StringComparison.OrdinalIgnoreCase))
                    {
                        l_StartedPlayback = true;
                        m_SongPreviewPlayer.CrossfadeTo(l_Task.Result, -3f, p_Level.previewStartTime, p_Level.previewDuration, () => { });
                    }
                }
            }
            finally
            {
                m_PreviewCoroutine = null;
                if (!l_StartedPlayback && string.Equals(m_PreviewingLevelId, l_TargetLevelId, StringComparison.OrdinalIgnoreCase))
                {
                    m_PreviewingLevelId = null;
                    RefreshUI();
                }
            }
        }

        private void DestroyLoadedPreviewClip()
        {
            if (m_LoadedPreviewClip != null)
            {
                var l_Clip = m_LoadedPreviewClip;
                m_LoadedPreviewClip = null;
                try { UnityEngine.Object.Destroy(l_Clip); } catch { }
            }
        }

        private void StopSongPreview()
        {
            if (m_PreviewCoroutine != null)
            {
                StopCoroutine(m_PreviewCoroutine);
                m_PreviewCoroutine = null;
            }

            if (!string.IsNullOrEmpty(m_PreviewingLevelId))
            {
                m_PreviewingLevelId = null;
                if (m_SongPreviewPlayer != null && m_SongPreviewPlayer.isActiveAndEnabled)
                {
                    try { m_SongPreviewPlayer.CrossfadeToDefault(); } catch { DestroyLoadedPreviewClip(); }
                }
                else
                {
                    DestroyLoadedPreviewClip();
                }
            }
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
        {
            StopSongPreview();
            SteamMultiplayer.Instance?.OpenNativeAvatarEditor();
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
                var l_Label = l_Friend.InBeatSaber ? $"[BS] {l_SafeName}" : l_SafeName;
                if (l_Map.ContainsKey(l_Label))
                    l_Label = $"{l_Label} ({l_Friend.SteamId.m_SteamID % 10000})";

                l_Map[l_Label] = (l_Friend.SteamId, l_Friend.Name);
                l_Options.Add(l_Label);
            }

            string c_CopyLink = SMLoc.Pick("[Copy Join Link]", "[Копировать ссылку]");
            string c_OpenOverlay = SMLoc.Pick("[Open Steam Overlay]", "[Оверлей Steam]");
            l_Options.Add(c_CopyLink);
            l_Options.Add(c_OpenOverlay);

            ShowDropdownModal(l_Options, null, p_Selected =>
            {
                try
                {
                    if (string.IsNullOrEmpty(p_Selected))
                        return;

                    if (p_Selected == c_CopyLink)
                        l_Lobby.CopyJoinLinkToClipboard();
                    else if (p_Selected == c_OpenOverlay)
                        l_Lobby.InviteFriend();
                    else if (l_Map.TryGetValue(p_Selected, out var l_Target))
                        l_Lobby.InviteSteamFriend(l_Target.Id, l_Target.Name);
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
        {
            StopSongPreview();
            SteamMultiplayer.Instance?.LobbyManager?.LeaveLobby();
        }

        private void OnToggleReadyClicked()
            => SteamMultiplayer.Instance?.LobbyManager?.ToggleReady();

        private void OnStartMatchClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby == null || !l_Lobby.IsInLobby)
                return;

            StopSongPreview();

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

            StopSongPreview();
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
                        return $"{l_Name} ({string.Join(", ", m.MissingRequirements.Select(ScoreFormatHelper.EscapeTMP))})";
                    return l_Name;
                })
                .ToList();

            var l_VersionMismatch = l_Snapshot
                .Select(m => (Member: m, Status: l_Lobby.GetMemberVersionStatus(m)))
                .Where(x => x.Status == EMemberVersionStatus.Older || x.Status == EMemberVersionStatus.Newer)
                .Select(x => $"{ScoreFormatHelper.EscapeTMP(x.Member.Name)} {(x.Status == EMemberVersionStatus.Older ? "[OLD VER]" : "[NEW VER]")}")
                .ToList();

            if (l_MissingSong.Count > 0 || l_MissingReqs.Count > 0 || l_VersionMismatch.Count > 0)
            {
                var l_WarnSB = new StringBuilder();
                if (l_MissingSong.Count > 0)
                    l_WarnSB.AppendLine($"{SMLoc.Pick("Missing song", "Нет карты")}: {string.Join(", ", l_MissingSong)}");
                if (l_MissingReqs.Count > 0)
                    l_WarnSB.AppendLine($"[!] {SMLoc.Pick("Missing requirements", "Нет модов")}: {string.Join(", ", l_MissingReqs)}");
                if (l_VersionMismatch.Count > 0)
                    l_WarnSB.AppendLine($"[!] {SMLoc.Pick("Version mismatch", "Разные версии")}: {string.Join(", ", l_VersionMismatch)}");
                l_WarnSB.Append(SMLoc.Pick("Start match anyway?", "Все равно начать матч?"));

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
            if (!l_Lobby.CanLocalSelectSong)
                return;

            if (!LevelHelper.TryGetBeatmapLevel(l_Lobby.SelectedSong.LevelId, out var l_Level))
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
                if (LevelHelper.TryGetBeatmapLevel(l_Lobby.SelectedSong.LevelId, out var l_LocalLevel))
                {
                    if (!BeatmapCharacteristicExtensions.BeatmapCharacteristicFromSerializedName(l_Lobby.SelectedSong.CharacteristicSerializedName, out var l_LocalChar))
                        l_LocalChar = BeatmapCharacteristic.Standard;

                    var l_AvailDiffs = l_LocalLevel.GetDifficulties(GameplayType.BeatSaber, l_LocalChar)?.ToList();
                    if (l_AvailDiffs != null && l_AvailDiffs.Count > 0)
                    {
                        int l_MyIdx = l_AvailDiffs.IndexOf(l_CurrentMy);
                        l_Lobby.SetLocalDifficulty((int)l_AvailDiffs[(l_MyIdx + 1) % l_AvailDiffs.Count]);
                        return;
                    }
                }

                l_Lobby.SetLocalDifficulty(((int)l_CurrentMy + 1) % 5);
                return;
            }

            if (!l_Lobby.CanLocalSelectSong)
                return;

            if (!LevelHelper.TryGetBeatmapLevel(l_Lobby.SelectedSong.LevelId, out var l_Level))
                return;

            if (!BeatmapCharacteristicExtensions.BeatmapCharacteristicFromSerializedName(l_Lobby.SelectedSong.CharacteristicSerializedName, out var l_Char))
                l_Char = BeatmapCharacteristic.Standard;

            var l_Diffs = l_Level.GetDifficulties(GameplayType.BeatSaber, l_Char).ToList();
            if (l_Diffs.Count == 0)
                return;

            var l_Current = (BeatmapDifficulty)l_Lobby.SelectedSong.Difficulty;
            int l_Idx = l_Diffs.IndexOf(l_Current);
            l_Lobby.SetSelectedSong(l_Level.levelID, l_Level.songName, l_Char.SerializedName(), (int)l_Diffs[(l_Idx + 1) % l_Diffs.Count]);
        }

        private void OnPickInSoloClicked()
        {
            var l_Lobby = SteamMultiplayer.Instance?.LobbyManager;
            if (l_Lobby != null && !l_Lobby.CanLocalSelectSong)
                return;

            StopSongPreview();
            SteamMultiplayer.Instance?.OpenNativeSoloSongPicker();
        }
    }
}
