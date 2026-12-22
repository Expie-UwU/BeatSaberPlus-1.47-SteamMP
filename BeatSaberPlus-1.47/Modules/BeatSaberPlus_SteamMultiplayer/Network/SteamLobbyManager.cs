using Newtonsoft.Json;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ChatPlexMod_SteamMultiplayer.Network
{
    internal class LobbyMemberState
    {
        public CSteamID SteamId { get; set; }
        public string Name { get; set; }
        public bool IsHost { get; set; }
        public bool IsReady { get; set; }
        public bool HasSong { get; set; } = true;
        public bool InGame { get; set; }
        public int LiveScore { get; set; }
        public int LiveCombo { get; set; }
        public float LiveAccuracy { get; set; }
        public int LiveMisses { get; set; }
        public bool FullCombo { get; set; } = true;
        public long LoadedMatchId { get; set; }
        public bool Failed { get; set; }
        public bool Finished { get; set; }
        public AvatarSkinPacket AvatarSkin { get; set; }
        public string AvatarSkinSignature { get; set; }
    }

    internal class MatchResultEntry
    {
        public ulong SteamId { get; set; }
        public string Name { get; set; }
        public string SongName { get; set; }
        public int FinalScore { get; set; }
        public int MaxCombo { get; set; }
        public float Accuracy { get; set; }
        public int Misses { get; set; }
        public bool FullCombo { get; set; }
        public bool Failed { get; set; }
        public bool Finished { get; set; }
    }

    internal class SelectedSongInfo
    {
        public string LevelId { get; set; } = string.Empty;
        public string SongName { get; set; } = "No song selected";
        public string CharacteristicSerializedName { get; set; } = "Standard";
        public int Difficulty { get; set; } = (int)BeatmapDifficulty.Normal;
    }

    /// <summary>
    /// Manages Steam Lobbies, friend invites, member ready states, and song sync.
    /// </summary>
    internal class SteamLobbyManager
    {
        private const string KeyLevelId = "bsp_level_id";
        private const string KeySongName = "bsp_song_name";
        private const string KeyCharacteristic = "bsp_char";
        private const string KeyDifficulty = "bsp_diff";
        private const string KeyReady = "bsp_ready";
        private const string KeyHasSong = "bsp_has_song";
        private const string KeyModifiers = "bsp_mods";
        private const string KeyAvatarSkin = "bsp_avatar";
        private const string KeyCountdown = "bsmp_countdown";

        private CallResult<LobbyCreated_t> m_LobbyCreatedCallResult;
        private Callback<GameLobbyJoinRequested_t> m_GameLobbyJoinRequested;
        private Callback<LobbyEnter_t> m_LobbyEnter;
        private Callback<LobbyChatUpdate_t> m_LobbyChatUpdate;
        private Callback<LobbyDataUpdate_t> m_LobbyDataUpdate;
        private bool m_CallbacksRegistered;

        private readonly Dictionary<ulong, LobbyMemberState> m_Members = new Dictionary<ulong, LobbyMemberState>();
        private readonly List<MatchResultEntry> m_LastMatchResults = new List<MatchResultEntry>();
        private readonly object m_Lock = new object();
        private string m_LastCheckedLevelId;
        private bool? m_LastPublishedHasSong;
        private float m_CountdownEndTime;
        private int m_LastPublishedCountdown;
        private long m_PendingBarrierMatchId;
        private float m_PendingBarrierDeadline;
        private BasicUIAudioManager m_UIAudioManager;
        private float m_LastStartRequestSentTime;
        private float m_LastStartRequestReceivedTime;

        internal CSteamID LobbyId { get; private set; } = CSteamID.Nil;
        internal bool IsInLobby => LobbyId != CSteamID.Nil;
        internal bool IsHost => IsInLobby && SteamAPI.IsSteamRunning() && SteamMatchmaking.GetLobbyOwner(LobbyId) == SteamUser.GetSteamID();
        internal bool LocalReady { get; private set; }
        internal bool LocalHasSong { get; private set; } = true;
        internal bool LocalInGame { get; private set; }
        internal bool IsCountingDown { get; private set; }
        internal int CountdownSecondsLeft { get; private set; }
        internal SelectedSongInfo SelectedSong { get; private set; } = new SelectedSongInfo();
        internal RoomModifiers Modifiers { get; private set; } = new RoomModifiers();
        internal string StatusMessage { get; private set; } = "Not in a lobby";

        internal SteamP2PTransport Transport { get; set; }

        internal event Action OnStateChanged;
        internal event Action OnScoreChanged;
        internal event Action<StartSongPacket> OnStartSongReceived;
        internal event Action<long> OnLaunchGoReceived;
        internal event Action<CSteamID, AvatarPosePacket> OnAvatarPoseReceived;
        internal event Action<string, string> OnStartRequested;

        public void Initialize()
        {
            EnsureInitialized();
        }

        public bool EnsureInitialized()
        {
            if (m_CallbacksRegistered)
                return true;

            try
            {
                if (!SteamAPI.IsSteamRunning())
                {
                    StatusMessage = "Steam is not running";
                    return false;
                }

                try
                {
                    SteamUser.GetSteamID();
                }
                catch (InvalidOperationException)
                {
                    if (!SteamAPI.Init())
                    {
                        StatusMessage = "Waiting for Steamworks...";
                        return false;
                    }
                }

                m_LobbyCreatedCallResult = CallResult<LobbyCreated_t>.Create(OnLobbyCreated);
                m_GameLobbyJoinRequested = Callback<GameLobbyJoinRequested_t>.Create(OnGameLobbyJoinRequested);
                m_LobbyEnter = Callback<LobbyEnter_t>.Create(OnLobbyEntered);
                m_LobbyChatUpdate = Callback<LobbyChatUpdate_t>.Create(OnLobbyChatUpdate);
                m_LobbyDataUpdate = Callback<LobbyDataUpdate_t>.Create(OnLobbyDataUpdate);
                m_CallbacksRegistered = true;
                StatusMessage = $"Steam ready ({SteamFriends.GetPersonaName()})";
                OnStateChanged?.Invoke();
                return true;
            }
            catch (Exception l_Ex)
            {
                StatusMessage = $"Waiting for Steam ({l_Ex.Message})";
                return false;
            }
        }

        public void Shutdown()
        {
            LeaveLobby();
            m_LobbyCreatedCallResult?.Dispose();
            m_LobbyCreatedCallResult = null;
            m_GameLobbyJoinRequested?.Dispose();
            m_LobbyEnter?.Dispose();
            m_LobbyChatUpdate?.Dispose();
            m_LobbyDataUpdate?.Dispose();
            m_CallbacksRegistered = false;
        }

        public bool IsMember(CSteamID p_User)
        {
            lock (m_Lock)
                return m_Members.ContainsKey(p_User.m_SteamID);
        }

        public List<LobbyMemberState> GetMembersSnapshot()
        {
            lock (m_Lock)
                return m_Members.Values.ToList();
        }

        public void CreateLobby()
        {
            if (!EnsureInitialized())
            {
                OnStateChanged?.Invoke();
                return;
            }

            if (IsInLobby)
                LeaveLobby();

            StatusMessage = "Creating Steam lobby...";
            OnStateChanged?.Invoke();

            var l_MaxPlayers = Math.Max(2, Math.Min(16, SMConfig.Instance.MaxPlayers));
            var l_Handle = SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, l_MaxPlayers);
            m_LobbyCreatedCallResult.Set(l_Handle);
        }

        public string GetJoinLobbyLink()
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return string.Empty;

            return $"steam://joinlobby/620980/{LobbyId.m_SteamID}/{SteamUser.GetSteamID().m_SteamID}";
        }

        private static void SetClipboardText(string p_Text)
        {
            if (string.IsNullOrEmpty(p_Text))
                return;

            try
            {
                var l_Type = Type.GetType("UnityEngine.GUIUtility, UnityEngine.IMGUIModule")
                    ?? Type.GetType("UnityEngine.GUIUtility, UnityEngine");
                l_Type?.GetProperty("systemCopyBuffer")?.SetValue(null, p_Text);
            }
            catch
            {
            }
        }

        public void CopyJoinLinkToClipboard()
        {
            var l_Link = GetJoinLobbyLink();
            if (string.IsNullOrEmpty(l_Link))
                return;

            SetClipboardText(l_Link);
            StatusMessage = "Join link copied! Send it to your friend.";
            OnStateChanged?.Invoke();
        }


        public void SendStartRequest()
        {
            if (!IsInLobby || IsHost || IsCountingDown || !SteamAPI.IsSteamRunning())
                return;

            var l_Members = GetMembersSnapshot();
            if (l_Members.Any(m => m.InGame) || string.IsNullOrEmpty(SelectedSong.LevelId))
                return;

            if (!l_Members.All(m => m.IsReady && m.HasSong))
                return;

            float l_Now = UnityEngine.Time.realtimeSinceStartup;
            if (l_Now - m_LastStartRequestSentTime < 2.5f)
                return;

            m_LastStartRequestSentTime = l_Now;
            var l_HostId = SteamMatchmaking.GetLobbyOwner(LobbyId);
            Transport?.SendTo(l_HostId, EPacketType.StartRequest, new StartRequestPacket
            {
                SenderName = SteamFriends.GetPersonaName(),
                LevelId = SelectedSong.LevelId,
                SongName = SelectedSong.SongName
            }, true);

            StatusMessage = "Requested Host to start!";
            OnStateChanged?.Invoke();
        }

        internal bool HasAliveRemotePlayer()
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return false;

            ulong l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                return m_Members.Values.Any(m => m.SteamId.m_SteamID != l_LocalId && m.InGame && !m.Failed);
            }
        }

        internal LobbyMemberState GetBestSpectateTarget(ulong p_PreferredId = 0)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return null;

            ulong l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                if (p_PreferredId != 0
                    && p_PreferredId != l_LocalId
                    && m_Members.TryGetValue(p_PreferredId, out var l_Preferred)
                    && l_Preferred.InGame
                    && !l_Preferred.Failed)
                {
                    return l_Preferred;
                }

                return m_Members.Values
                    .Where(m => m.SteamId.m_SteamID != l_LocalId && m.InGame && !m.Failed)
                    .OrderByDescending(m => m.LiveScore)
                    .FirstOrDefault();
            }
        }

        internal List<LobbyMemberState> GetSpectateTargetsSnapshot()
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return new List<LobbyMemberState>();

            ulong l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                return m_Members.Values
                    .Where(m => m.SteamId.m_SteamID != l_LocalId && m.InGame && !m.Failed)
                    .OrderBy(m => m.SteamId.m_SteamID)
                    .ToList();
            }
        }

        public List<(CSteamID SteamId, string Name, bool InBeatSaber)> GetOnlineFriends()
        {
            var l_Result = new List<(CSteamID SteamId, string Name, bool InBeatSaber)>();
            if (!SteamAPI.IsSteamRunning())
                return l_Result;

            int l_Count = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
            for (int l_I = 0; l_I < l_Count; ++l_I)
            {
                var l_FriendId = SteamFriends.GetFriendByIndex(l_I, EFriendFlags.k_EFriendFlagImmediate);
                if (!l_FriendId.IsValid())
                    continue;

                if (SteamFriends.GetFriendPersonaState(l_FriendId) == EPersonaState.k_EPersonaStateOffline)
                    continue;

                var l_Name = SteamFriends.GetFriendPersonaName(l_FriendId);
                if (string.IsNullOrWhiteSpace(l_Name))
                    continue;

                bool l_InBeatSaber = false;
                if (SteamFriends.GetFriendGamePlayed(l_FriendId, out var l_GameInfo))
                    l_InBeatSaber = l_GameInfo.m_gameID.AppID().m_AppId == 620980;

                l_Result.Add((l_FriendId, l_Name, l_InBeatSaber));
            }

            return l_Result
                .OrderByDescending(f => f.InBeatSaber)
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public bool InviteSteamFriend(CSteamID p_FriendId, string p_FriendName)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning() || !p_FriendId.IsValid())
                return false;

            bool l_Sent = SteamMatchmaking.InviteUserToLobby(LobbyId, p_FriendId);
            StatusMessage = l_Sent
                ? $"Invited {p_FriendName} via Steam!"
                : $"Failed to invite {p_FriendName}";
            OnStateChanged?.Invoke();
            return l_Sent;
        }

        public void InviteFriend()
        {
            if (!IsInLobby)
            {
                StatusMessage = "Create or join a lobby first";
                OnStateChanged?.Invoke();
                return;
            }

            var l_Link = GetJoinLobbyLink();
            if (!string.IsNullOrEmpty(l_Link))
                SetClipboardText(l_Link);

            SteamFriends.ActivateGameOverlayInviteDialog(LobbyId);
            StatusMessage = "Opened Steam invite overlay & copied join link";
            OnStateChanged?.Invoke();
        }


        public void LeaveLobby()
        {
            if (IsInLobby && SteamAPI.IsSteamRunning())
            {
                foreach (var l_Member in GetMembersSnapshot())
                {
                    if (l_Member.SteamId != SteamUser.GetSteamID())
                        SteamNetworking.CloseP2PSessionWithUser(l_Member.SteamId);
                }

                SteamMatchmaking.LeaveLobby(LobbyId);
            }

            LobbyId = CSteamID.Nil;
            LocalReady = false;
            LocalHasSong = true;
            LocalInGame = false;
            IsCountingDown = false;
            CountdownSecondsLeft = 0;
            m_CountdownEndTime = 0f;
            m_LastPublishedCountdown = 0;
            m_PendingBarrierMatchId = 0;
            m_PendingBarrierDeadline = 0f;
            m_LastCheckedLevelId = null;
            m_LastPublishedHasSong = null;
            SelectedSong = new SelectedSongInfo();
            Modifiers = new RoomModifiers();
            lock (m_Lock)
            {
                m_Members.Clear();
                m_LastMatchResults.Clear();
            }

            StatusMessage = SteamAPI.IsSteamRunning() ? "Left lobby" : "Steam is not running";
            OnStateChanged?.Invoke();
        }


        public List<MatchResultEntry> GetLastMatchResultsSnapshot()
        {
            lock (m_Lock)
                return m_LastMatchResults.OrderByDescending(x => x.FinalScore).ToList();
        }

        public void SetInGame(bool p_InGame)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            LocalInGame = p_InGame;
            if (!p_InGame)
            {
                LocalReady = IsHost;
                SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyReady, LocalReady ? "1" : "0");
            }

            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                if (m_Members.TryGetValue(l_LocalId, out var l_State))
                {
                    l_State.InGame = p_InGame;
                    if (!p_InGame)
                        l_State.IsReady = LocalReady;
                }
            }

            Transport?.SendToAll(EPacketType.ReadyState, new ReadyStatePacket { Ready = LocalReady, HasSong = LocalHasSong, InGame = LocalInGame });
            OnStateChanged?.Invoke();
        }


        public void ToggleReady()
        {
            if (!IsInLobby)
                return;

            LocalReady = !LocalReady;
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyReady, LocalReady ? "1" : "0");
            Transport?.SendToAll(EPacketType.ReadyState, new ReadyStatePacket { Ready = LocalReady, HasSong = LocalHasSong, InGame = LocalInGame });
            RefreshMembers();
        }

        public void UpdateLocalHasSong()
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            var l_LevelId = SelectedSong.LevelId ?? string.Empty;
            var l_CharName = SelectedSong.CharacteristicSerializedName ?? "Standard";
            int l_Diff = SelectedSong.Difficulty;
            string l_CacheKey = $"{l_LevelId}|{l_CharName}|{l_Diff}";

            if (m_LastCheckedLevelId == l_CacheKey && m_LastPublishedHasSong.HasValue && m_LastPublishedHasSong.Value)
                return;

            bool l_Has = false;
            if (string.IsNullOrEmpty(l_LevelId))
            {
                l_Has = true;
            }
            else if (CP_SDK_BS.Game.Levels.TryGetBeatmapLevelForLevelID(l_LevelId, out var l_Level, true)
                && CP_SDK_BS.Game.Levels.TryGetBeatmapCharacteristicSOBySerializedName(l_CharName, out var l_CharSO))
            {
                l_Has = CP_SDK_BS.Game.Levels.BeatmapLevel_HasDifficulty(l_Level, l_CharSO, (BeatmapDifficulty)l_Diff);
            }

            m_LastCheckedLevelId = l_CacheKey;
            LocalHasSong = l_Has;

            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                if (m_Members.TryGetValue(l_LocalId, out var l_State))
                    l_State.HasSong = l_Has;
            }

            if (m_LastPublishedHasSong != l_Has)
            {
                m_LastPublishedHasSong = l_Has;
                SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyHasSong, l_Has ? "1" : "0");
                Transport?.SendToAll(EPacketType.ReadyState, new ReadyStatePacket { Ready = LocalReady, HasSong = l_Has, InGame = LocalInGame });
            }
        }

        public void SetModifiers(RoomModifiers p_Modifiers)
        {
            if (!IsInLobby || !IsHost || p_Modifiers == null)
                return;

            if (IsCountingDown)
                CancelMatchCountdown("Cancelled (lobby changed)");

            Modifiers = p_Modifiers.Clone();
            try
            {
                SteamMatchmaking.SetLobbyData(LobbyId, KeyModifiers, JsonConvert.SerializeObject(Modifiers));
            }
            catch { }

            Transport?.SendToAll(EPacketType.SongSelect, new SongSelectPacket
            {
                LevelId = SelectedSong.LevelId,
                SongName = SelectedSong.SongName,
                CharacteristicSerializedName = SelectedSong.CharacteristicSerializedName,
                Difficulty = SelectedSong.Difficulty,
                Modifiers = Modifiers.Clone()
            });

            OnStateChanged?.Invoke();
        }


        public void SetSelectedSong(string p_LevelId, string p_SongName, string p_CharacteristicSerializedName, int p_Difficulty)
        {
            if (!IsInLobby)
                return;

            if (IsCountingDown && IsHost)
                CancelMatchCountdown("Cancelled (lobby changed)");

            SelectedSong = new SelectedSongInfo
            {
                LevelId = p_LevelId ?? string.Empty,
                SongName = p_SongName ?? "Unknown",
                CharacteristicSerializedName = p_CharacteristicSerializedName ?? "Standard",
                Difficulty = p_Difficulty
            };

            if (IsHost)
            {
                SteamMatchmaking.SetLobbyData(LobbyId, KeyLevelId, SelectedSong.LevelId);
                SteamMatchmaking.SetLobbyData(LobbyId, KeySongName, SelectedSong.SongName);
                SteamMatchmaking.SetLobbyData(LobbyId, KeyCharacteristic, SelectedSong.CharacteristicSerializedName);
                SteamMatchmaking.SetLobbyData(LobbyId, KeyDifficulty, SelectedSong.Difficulty.ToString());
            }

            Transport?.SendToAll(EPacketType.SongSelect, new SongSelectPacket
            {
                LevelId = SelectedSong.LevelId,
                SongName = SelectedSong.SongName,
                CharacteristicSerializedName = SelectedSong.CharacteristicSerializedName,
                Difficulty = SelectedSong.Difficulty,
                Modifiers = IsHost ? Modifiers.Clone() : null
            });

            UpdateLocalHasSong();
            StatusMessage = IsHost ? $"Selected: {SelectedSong.SongName}" : $"Suggested: {SelectedSong.SongName}";
            OnStateChanged?.Invoke();
        }


        private void PlayCountdownTickSound()
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                try
                {
                    if (m_UIAudioManager == null)
                        m_UIAudioManager = UnityEngine.Resources.FindObjectsOfTypeAll<BasicUIAudioManager>().FirstOrDefault();

                    m_UIAudioManager?.HandleButtonClickEvent();
                }
                catch { }
            });
        }

        public void StartMatchCountdown(int p_Seconds = 3)
        {
            if (!IsInLobby || !IsHost)
                return;

            if (GetMembersSnapshot().Any(m => m.InGame))
            {
                StatusMessage = "Wait for players in game to finish!";
                OnStateChanged?.Invoke();
                return;
            }

            if (string.IsNullOrEmpty(SelectedSong.LevelId))
            {
                StatusMessage = "Select a song first!";
                OnStateChanged?.Invoke();
                return;
            }

            if (p_Seconds <= 0)
            {
                StartMatch();
                return;
            }

            IsCountingDown = true;
            CountdownSecondsLeft = p_Seconds;
            m_CountdownEndTime = UnityEngine.Time.realtimeSinceStartup + p_Seconds;
            m_LastPublishedCountdown = p_Seconds;
            StatusMessage = $"Starting in {p_Seconds}...";

            Transport?.SendToAll(EPacketType.Countdown, new CountdownPacket
            {
                Active = true,
                SecondsLeft = p_Seconds
            }, true);
            PlayCountdownTickSound();

            try
            {
                if (SteamAPI.IsSteamRunning())
                    SteamMatchmaking.SetLobbyData(LobbyId, KeyCountdown, p_Seconds.ToString());
            }
            catch { }

            OnStateChanged?.Invoke();
        }


        public void CancelMatchCountdown(string p_Reason = "Start cancelled")
        {
            if (!IsCountingDown)
                return;

            IsCountingDown = false;
            CountdownSecondsLeft = 0;
            m_CountdownEndTime = 0f;
            m_LastPublishedCountdown = 0;
            StatusMessage = p_Reason;

            if (IsInLobby && IsHost)
            {
                Transport?.SendToAll(EPacketType.Countdown, new CountdownPacket
                {
                    Active = false,
                    SecondsLeft = 0,
                    Reason = p_Reason
                }, true);
            }

            try
            {
                if (IsInLobby && IsHost && SteamAPI.IsSteamRunning())
                    SteamMatchmaking.SetLobbyData(LobbyId, KeyCountdown, string.Empty);
            }
            catch { }

            OnStateChanged?.Invoke();
        }


        public void TickCountdown()
        {
            if (m_PendingBarrierMatchId != 0 && IsInLobby && IsHost
                && UnityEngine.Time.realtimeSinceStartup >= m_PendingBarrierDeadline)
            {
                CheckBarrierAndSendGo(m_PendingBarrierMatchId);
            }

            if (!IsCountingDown || !IsInLobby || !IsHost)
                return;

            float l_RemainingFloat = m_CountdownEndTime - UnityEngine.Time.realtimeSinceStartup;
            int l_Remaining = UnityEngine.Mathf.CeilToInt(l_RemainingFloat);

            if (l_Remaining <= 0)
            {
                IsCountingDown = false;
                CountdownSecondsLeft = 0;
                m_CountdownEndTime = 0f;
                m_LastPublishedCountdown = 0;
                try
                {
                    if (SteamAPI.IsSteamRunning())
                        SteamMatchmaking.SetLobbyData(LobbyId, KeyCountdown, string.Empty);
                }
                catch { }

                StartMatch();
                return;
            }

            if (l_Remaining != m_LastPublishedCountdown)
            {
                m_LastPublishedCountdown = l_Remaining;
                CountdownSecondsLeft = l_Remaining;
                StatusMessage = $"Starting in {l_Remaining}...";

                Transport?.SendToAll(EPacketType.Countdown, new CountdownPacket
                {
                    Active = true,
                    SecondsLeft = l_Remaining
                }, true);
                PlayCountdownTickSound();

                try
                {
                    if (SteamAPI.IsSteamRunning())
                        SteamMatchmaking.SetLobbyData(LobbyId, KeyCountdown, l_Remaining.ToString());
                }
                catch { }

                OnStateChanged?.Invoke();
            }
        }

        public void StartMatch()
        {
            if (!IsInLobby || !IsHost)
                return;

            if (string.IsNullOrEmpty(SelectedSong.LevelId))
            {
                StatusMessage = "Select a song first!";
                OnStateChanged?.Invoke();
                return;
            }

            ResetLiveScores();

            var l_Packet = new StartSongPacket
            {
                LevelId = SelectedSong.LevelId,
                SongName = SelectedSong.SongName,
                CharacteristicSerializedName = SelectedSong.CharacteristicSerializedName,
                Difficulty = SelectedSong.Difficulty,
                StartTimestampUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Modifiers = Modifiers.Clone()
            };

            m_PendingBarrierMatchId = l_Packet.StartTimestampUtcMs;
            m_PendingBarrierDeadline = UnityEngine.Time.realtimeSinceStartup + 3.0f;

            Transport?.SendToAll(EPacketType.StartSong, l_Packet, true);
            StatusMessage = $"Starting {SelectedSong.SongName}...";
            OnStateChanged?.Invoke();
            OnStartSongReceived?.Invoke(l_Packet);
        }

        public void NotifyMapLoaded(long p_MatchId)
        {
            if (!IsInLobby || p_MatchId == 0 || !SteamAPI.IsSteamRunning())
                return;

            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                if (m_Members.TryGetValue(l_LocalId, out var l_State))
                    l_State.LoadedMatchId = p_MatchId;
            }

            if (IsHost)
                CheckBarrierAndSendGo(p_MatchId);
            else
                Transport?.SendToAll(EPacketType.MapLoaded, new MapLoadedPacket { MatchId = p_MatchId }, true);
        }

        private void CheckBarrierAndSendGo(long p_MatchId)
        {
            if (!IsHost || m_PendingBarrierMatchId != p_MatchId || p_MatchId == 0)
                return;

            bool l_AllLoaded;
            lock (m_Lock)
            {
                l_AllLoaded = m_Members.Values
                    .Where(m => m.HasSong)
                    .All(m => m.LoadedMatchId == p_MatchId);
            }

            if (l_AllLoaded || UnityEngine.Time.realtimeSinceStartup >= m_PendingBarrierDeadline)
            {
                m_PendingBarrierMatchId = 0;
                m_PendingBarrierDeadline = 0f;
                Transport?.SendToAll(EPacketType.LaunchGo, new LaunchGoPacket { MatchId = p_MatchId }, true);
                OnLaunchGoReceived?.Invoke(p_MatchId);
            }
        }

        public void BroadcastStartForNativeSolo(BeatmapLevel p_Level, BeatmapKey p_Key)
        {
            if (!IsInLobby || !IsHost || p_Level == null)
                return;

            var l_CharName = p_Key.characteristic.SerializedName();
            int l_Diff = (int)p_Key.difficulty;

            if (SelectedSong.LevelId != p_Level.levelID
                || SelectedSong.CharacteristicSerializedName != l_CharName
                || SelectedSong.Difficulty != l_Diff)
            {
                SetSelectedSong(p_Level.levelID, p_Level.songName, l_CharName, l_Diff);
            }

            ResetLiveScores();

            var l_Packet = new StartSongPacket
            {
                LevelId = p_Level.levelID,
                SongName = p_Level.songName,
                CharacteristicSerializedName = l_CharName,
                Difficulty = l_Diff,
                StartTimestampUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Modifiers = Modifiers.Clone()
            };

            Transport?.SendToAll(EPacketType.StartSong, l_Packet, true);
            StatusMessage = $"Playing {p_Level.songName}";
            OnStateChanged?.Invoke();
        }


        public void UpdateLocalScore(int p_Score, int p_Combo, float p_Accuracy, int p_Misses, bool p_FullCombo, bool p_Failed)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                if (m_Members.TryGetValue(l_LocalId, out var l_State))
                {
                    l_State.LiveScore = p_Score;
                    l_State.LiveCombo = p_Combo;
                    l_State.LiveAccuracy = p_Accuracy;
                    l_State.LiveMisses = p_Misses;
                    l_State.FullCombo = p_FullCombo;
                    l_State.Failed = p_Failed;
                }
            }

            Transport?.SendToAll(EPacketType.ScoreUpdate, new ScoreUpdatePacket
            {
                Score = p_Score,
                Combo = p_Combo,
                Accuracy = p_Accuracy,
                Misses = p_Misses,
                FullCombo = p_FullCombo,
                Failed = p_Failed
            }, false);

            OnScoreChanged?.Invoke();
        }

        public void NotifySongFinished(int p_FinalScore, int p_MaxCombo, float p_Accuracy, int p_Misses, bool p_FullCombo, bool p_Cleared)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                if (m_Members.TryGetValue(l_LocalId, out var l_State))
                {
                    l_State.LiveScore = p_FinalScore;
                    l_State.LiveCombo = p_MaxCombo;
                    l_State.LiveAccuracy = p_Accuracy;
                    l_State.LiveMisses = p_Misses;
                    l_State.FullCombo = p_FullCombo;
                    l_State.Failed = !p_Cleared;
                    l_State.Finished = true;
                }
            }

            Transport?.SendToAll(EPacketType.SongFinished, new SongFinishedPacket
            {
                FinalScore = p_FinalScore,
                MaxCombo = p_MaxCombo,
                Accuracy = p_Accuracy,
                Misses = p_Misses,
                FullCombo = p_FullCombo,
                Cleared = p_Cleared
            }, true);

            SnapshotLastMatchResults();
            OnStateChanged?.Invoke();
        }


        private void SnapshotLastMatchResults()
        {
            var l_SongName = SelectedSong?.SongName ?? "Unknown";
            lock (m_Lock)
            {
                m_LastMatchResults.Clear();
                foreach (var l_M in m_Members.Values.Where(m => m.Finished || m.LiveScore > 0 || m.Failed))
                {
                    m_LastMatchResults.Add(new MatchResultEntry
                    {
                        SteamId = l_M.SteamId.m_SteamID,
                        Name = l_M.Name,
                        SongName = l_SongName,
                        FinalScore = l_M.LiveScore,
                        MaxCombo = l_M.LiveCombo,
                        Accuracy = l_M.LiveAccuracy,
                        Misses = l_M.LiveMisses,
                        FullCombo = l_M.FullCombo,
                        Failed = l_M.Failed,
                        Finished = l_M.Finished
                    });
                }
            }
        }

        public void SendAvatarPose(AvatarPosePacket p_Pose)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            Transport?.SendToAll(EPacketType.AvatarPose, p_Pose, false);
        }

        public void PublishLocalAvatarSkin(AvatarSkinPacket p_Skin)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning() || p_Skin == null)
                return;

            var l_Json = JsonConvert.SerializeObject(p_Skin);
            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                if (m_Members.TryGetValue(l_LocalId, out var l_State))
                {
                    l_State.AvatarSkin = p_Skin;
                    l_State.AvatarSkinSignature = l_Json;
                }
            }

            try
            {
                SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyAvatarSkin, l_Json);
            }
            catch { }

            Transport?.SendToAll(EPacketType.AvatarSkin, p_Skin, true);
        }

        public void HandlePacket(CSteamID p_Sender, PacketEnvelope p_Envelope)
        {
            try
            {
                switch (p_Envelope.Type)
                {
                    case EPacketType.ReadyState:
                        {
                            var l_Pkt = JsonConvert.DeserializeObject<ReadyStatePacket>(p_Envelope.Payload);
                            if (l_Pkt == null)
                                break;
                            lock (m_Lock)
                            {
                                if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State))
                                {
                                    l_State.IsReady = l_Pkt.Ready;
                                    l_State.HasSong = l_Pkt.HasSong;
                                    l_State.InGame = l_Pkt.InGame;
                                }
                            }
                            OnStateChanged?.Invoke();
                            if (IsHost && IsCountingDown && !l_Pkt.Ready)
                                CancelMatchCountdown("Cancelled (player unready)");
                            break;
                        }

                    case EPacketType.Ping:
                        break;

                    case EPacketType.SongSelect:
                        {
                            var l_Pkt = JsonConvert.DeserializeObject<SongSelectPacket>(p_Envelope.Payload);
                            if (l_Pkt == null)
                                break;
                            if (IsHost && IsCountingDown)
                                CancelMatchCountdown("Cancelled (song changed)");
                            SelectedSong = new SelectedSongInfo
                            {
                                LevelId = l_Pkt.LevelId ?? string.Empty,
                                SongName = string.IsNullOrEmpty(l_Pkt.SongName) ? (l_Pkt.LevelId ?? "Unknown") : l_Pkt.SongName,
                                CharacteristicSerializedName = string.IsNullOrEmpty(l_Pkt.CharacteristicSerializedName) ? "Standard" : l_Pkt.CharacteristicSerializedName,
                                Difficulty = l_Pkt.Difficulty
                            };
                            if (!IsHost && l_Pkt.Modifiers != null)
                                Modifiers = l_Pkt.Modifiers;
                            if (IsHost)
                            {
                                SteamMatchmaking.SetLobbyData(LobbyId, KeyLevelId, SelectedSong.LevelId);
                                SteamMatchmaking.SetLobbyData(LobbyId, KeySongName, SelectedSong.SongName);
                                SteamMatchmaking.SetLobbyData(LobbyId, KeyCharacteristic, SelectedSong.CharacteristicSerializedName);
                                SteamMatchmaking.SetLobbyData(LobbyId, KeyDifficulty, SelectedSong.Difficulty.ToString());
                            }
                            UpdateLocalHasSong();
                            var l_SenderName = SteamFriends.GetFriendPersonaName(p_Sender);
                            StatusMessage = $"{l_SenderName} selected: {SelectedSong.SongName}";
                            OnStateChanged?.Invoke();
                            break;
                        }

                    case EPacketType.StartSong:
                        {
                            var l_Pkt = JsonConvert.DeserializeObject<StartSongPacket>(p_Envelope.Payload);
                            if (l_Pkt == null)
                                break;
                            IsCountingDown = false;
                            CountdownSecondsLeft = 0;
                            if (!IsHost && l_Pkt.Modifiers != null)
                                Modifiers = l_Pkt.Modifiers.Clone();
                            if (!IsHost || string.IsNullOrEmpty(SelectedSong.LevelId))
                            {
                                SelectedSong = new SelectedSongInfo
                                {
                                    LevelId = l_Pkt.LevelId ?? string.Empty,
                                    SongName = string.IsNullOrEmpty(l_Pkt.SongName) ? (l_Pkt.LevelId ?? "Unknown") : l_Pkt.SongName,
                                    CharacteristicSerializedName = string.IsNullOrEmpty(l_Pkt.CharacteristicSerializedName) ? "Standard" : l_Pkt.CharacteristicSerializedName,
                                    Difficulty = l_Pkt.Difficulty
                                };
                            }
                            ResetLiveScores();
                            StatusMessage = $"Starting {l_Pkt.SongName}...";
                            OnStateChanged?.Invoke();
                            OnStartSongReceived?.Invoke(l_Pkt);
                            break;
                        }

                    case EPacketType.ScoreUpdate:
                        {
                            var l_Pkt = JsonConvert.DeserializeObject<ScoreUpdatePacket>(p_Envelope.Payload);
                            if (l_Pkt == null)
                                break;
                            lock (m_Lock)
                            {
                                if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State))
                                {
                                    l_State.LiveScore = l_Pkt.Score;
                                    l_State.LiveCombo = l_Pkt.Combo;
                                    l_State.LiveAccuracy = l_Pkt.Accuracy;
                                    l_State.LiveMisses = l_Pkt.Misses;
                                    l_State.FullCombo = l_Pkt.FullCombo;
                                    l_State.Failed = l_Pkt.Failed;
                                }
                            }
                            OnScoreChanged?.Invoke();
                            break;
                        }

                    case EPacketType.SongFinished:
                        {
                            var l_Pkt = JsonConvert.DeserializeObject<SongFinishedPacket>(p_Envelope.Payload);
                            if (l_Pkt == null)
                                break;
                            lock (m_Lock)
                            {
                                if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State))
                                {
                                    l_State.LiveScore = l_Pkt.FinalScore;
                                    l_State.LiveCombo = l_Pkt.MaxCombo;
                                    l_State.LiveAccuracy = l_Pkt.Accuracy;
                                    l_State.LiveMisses = l_Pkt.Misses;
                                    l_State.FullCombo = l_Pkt.FullCombo;
                                    l_State.Failed = !l_Pkt.Cleared;
                                    l_State.Finished = true;
                                    l_State.InGame = false;
                                }
                            }
                            SnapshotLastMatchResults();
                            OnStateChanged?.Invoke();
                            break;
                        }

                    case EPacketType.Countdown:
                        {
                            if (!IsHost)
                            {
                                var l_Pkt = JsonConvert.DeserializeObject<CountdownPacket>(p_Envelope.Payload);
                                if (l_Pkt != null)
                                {
                                    IsCountingDown = l_Pkt.Active && l_Pkt.SecondsLeft > 0;
                                    CountdownSecondsLeft = l_Pkt.Active ? l_Pkt.SecondsLeft : 0;
                                    StatusMessage = l_Pkt.Active
                                        ? $"Host starting in {l_Pkt.SecondsLeft}..."
                                        : (string.IsNullOrEmpty(l_Pkt.Reason) ? "Start cancelled" : l_Pkt.Reason);
                                    if (l_Pkt.Active && l_Pkt.SecondsLeft > 0)
                                        PlayCountdownTickSound();
                                    OnStateChanged?.Invoke();
                                }
                            }
                            break;
                        }

                    case EPacketType.MapLoaded:
                        {
                            if (IsHost)
                            {
                                var l_Pkt = JsonConvert.DeserializeObject<MapLoadedPacket>(p_Envelope.Payload);
                                if (l_Pkt != null)
                                {
                                    lock (m_Lock)
                                    {
                                        if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State))
                                            l_State.LoadedMatchId = l_Pkt.MatchId;
                                    }
                                    if (m_PendingBarrierMatchId == 0 && LocalInGame)
                                    {
                                        Transport?.SendTo(p_Sender, EPacketType.LaunchGo, new LaunchGoPacket { MatchId = l_Pkt.MatchId }, true);
                                    }
                                    else
                                    {
                                        CheckBarrierAndSendGo(l_Pkt.MatchId);
                                    }
                                }
                            }
                            break;
                        }

                    case EPacketType.LaunchGo:
                        {
                            if (!IsHost)
                            {
                                var l_Pkt = JsonConvert.DeserializeObject<LaunchGoPacket>(p_Envelope.Payload);
                                if (l_Pkt != null)
                                    OnLaunchGoReceived?.Invoke(l_Pkt.MatchId);
                            }
                            break;
                        }

                    case EPacketType.AvatarPose:
                        {
                            var l_Pkt = JsonConvert.DeserializeObject<AvatarPosePacket>(p_Envelope.Payload);
                            if (l_Pkt != null)
                                OnAvatarPoseReceived?.Invoke(p_Sender, l_Pkt);
                            break;
                        }

                    case EPacketType.AvatarSkin:
                        {
                            var l_Pkt = JsonConvert.DeserializeObject<AvatarSkinPacket>(p_Envelope.Payload);
                            if (l_Pkt != null)
                            {
                                bool l_Changed = false;
                                lock (m_Lock)
                                {
                                    if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State)
                                        && l_State.AvatarSkinSignature != p_Envelope.Payload)
                                    {
                                        l_State.AvatarSkin = l_Pkt;
                                        l_State.AvatarSkinSignature = p_Envelope.Payload;
                                        l_Changed = true;
                                    }
                                }
                                if (l_Changed)
                                    OnStateChanged?.Invoke();
                            }
                            break;
                        }

                    case EPacketType.StartRequest:
                        {
                            if (IsHost)
                            {
                                var l_Pkt = JsonConvert.DeserializeObject<StartRequestPacket>(p_Envelope.Payload);
                                float l_Now = UnityEngine.Time.realtimeSinceStartup;
                                if (l_Pkt != null
                                    && !IsCountingDown
                                    && !LocalInGame
                                    && !GetMembersSnapshot().Any(m => m.InGame)
                                    && l_Now - m_LastStartRequestReceivedTime >= 2.0f)
                                {
                                    m_LastStartRequestReceivedTime = l_Now;
                                    string l_SenderName = l_Pkt.SenderName;
                                    lock (m_Lock)
                                    {
                                        if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State) && !string.IsNullOrEmpty(l_State.Name))
                                            l_SenderName = l_State.Name;
                                    }
                                    if (string.IsNullOrEmpty(l_SenderName))
                                        l_SenderName = SteamFriends.GetFriendPersonaName(p_Sender);

                                    string l_Song = string.IsNullOrEmpty(l_Pkt.SongName) ? SelectedSong.SongName : l_Pkt.SongName;
                                    OnStartRequested?.Invoke(l_SenderName, l_Song);
                                }
                            }
                            break;
                        }
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error("[SteamLobbyManager.HandlePacket] Error:");
                Logger.Instance?.Error(l_Ex);
            }
        }

        private void ResetLiveScores()
        {
            lock (m_Lock)
            {
                foreach (var l_Member in m_Members.Values)
                {
                    l_Member.LiveScore = 0;
                    l_Member.LiveCombo = 0;
                    l_Member.LiveAccuracy = 100f;
                    l_Member.LiveMisses = 0;
                    l_Member.FullCombo = true;
                    l_Member.LoadedMatchId = 0;
                    l_Member.Failed = false;
                    l_Member.Finished = false;
                }
            }
        }

        private void OnLobbyCreated(LobbyCreated_t p_Callback, bool p_IOFailure)
        {
            if (p_IOFailure || p_Callback.m_eResult != EResult.k_EResultOK)
            {
                StatusMessage = $"Failed to create lobby ({p_Callback.m_eResult})";
                OnStateChanged?.Invoke();
                return;
            }

            LobbyId = new CSteamID(p_Callback.m_ulSteamIDLobby);
            LocalReady = true;
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyReady, "1");
            StatusMessage = "Lobby created! Invite a Steam friend.";
            RefreshMembers();
        }

        private void OnGameLobbyJoinRequested(GameLobbyJoinRequested_t p_Callback)
        {
            Logger.Instance?.Info($"[SteamLobbyManager] Joining lobby {p_Callback.m_steamIDLobby} from invite");
            if (IsInLobby)
                LeaveLobby();

            StatusMessage = "Joining friend's lobby...";
            OnStateChanged?.Invoke();
            SteamMatchmaking.JoinLobby(p_Callback.m_steamIDLobby);
        }

        private void OnLobbyEntered(LobbyEnter_t p_Callback)
        {
            LobbyId = new CSteamID(p_Callback.m_ulSteamIDLobby);
            LocalReady = IsHost;
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyReady, LocalReady ? "1" : "0");
            ReadLobbySongMetadata();
            StatusMessage = IsHost ? "Lobby ready (Host)" : "Joined friend's lobby";
            RefreshMembers();
            OnLobbyEnteredWarmup();
        }

        private void OnLobbyEnteredWarmup()
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            Transport?.SendToAll(EPacketType.ReadyState, new ReadyStatePacket
            {
                Ready = LocalReady,
                HasSong = LocalHasSong,
                InGame = LocalInGame
            }, true);
        }

        private void OnLobbyChatUpdate(LobbyChatUpdate_t p_Callback)
        {
            if (p_Callback.m_ulSteamIDLobby == LobbyId.m_SteamID)
            {
                if (IsHost && IsCountingDown)
                    CancelMatchCountdown("Cancelled (lobby members changed)");
                RefreshMembers();
            }
        }

        private void OnLobbyDataUpdate(LobbyDataUpdate_t p_Callback)
        {
            if (p_Callback.m_ulSteamIDLobby == LobbyId.m_SteamID)
            {
                bool l_MetaChanged = ReadLobbySongMetadata();
                RefreshMembers(l_MetaChanged);
            }
        }

        private bool ReadLobbySongMetadata()
        {
            if (!IsInLobby)
                return false;

            bool l_Changed = false;

            var l_ModsJson = SteamMatchmaking.GetLobbyData(LobbyId, KeyModifiers);
            if (!string.IsNullOrEmpty(l_ModsJson))
            {
                try
                {
                    var l_CurModsJson = Modifiers != null ? JsonConvert.SerializeObject(Modifiers) : string.Empty;
                    if (l_ModsJson != l_CurModsJson)
                    {
                        var l_Parsed = JsonConvert.DeserializeObject<RoomModifiers>(l_ModsJson);
                        if (l_Parsed != null)
                        {
                            Modifiers = l_Parsed;
                            l_Changed = true;
                        }
                    }
                }
                catch { }
            }

            if (!IsHost)
            {
                var l_CountdownStr = SteamMatchmaking.GetLobbyData(LobbyId, KeyCountdown);
                int l_ParsedSec = 0;
                bool l_NewCounting = !string.IsNullOrEmpty(l_CountdownStr) && int.TryParse(l_CountdownStr, out l_ParsedSec) && l_ParsedSec > 0;
                int l_NewSec = l_NewCounting ? l_ParsedSec : 0;
                if (IsCountingDown != l_NewCounting || CountdownSecondsLeft != l_NewSec)
                {
                    IsCountingDown = l_NewCounting;
                    CountdownSecondsLeft = l_NewSec;
                    if (l_NewCounting)
                        StatusMessage = $"Host starting in {l_NewSec}...";
                    l_Changed = true;
                }
            }

            var l_LevelId = SteamMatchmaking.GetLobbyData(LobbyId, KeyLevelId);
            if (string.IsNullOrEmpty(l_LevelId))
                return l_Changed;

            var l_SongName = SteamMatchmaking.GetLobbyData(LobbyId, KeySongName);
            var l_Char = SteamMatchmaking.GetLobbyData(LobbyId, KeyCharacteristic);
            int.TryParse(SteamMatchmaking.GetLobbyData(LobbyId, KeyDifficulty), out int l_Diff);

            var l_ResolvedName = string.IsNullOrEmpty(l_SongName) ? l_LevelId : l_SongName;
            var l_ResolvedChar = string.IsNullOrEmpty(l_Char) ? "Standard" : l_Char;

            if (SelectedSong.LevelId != l_LevelId
                || SelectedSong.SongName != l_ResolvedName
                || SelectedSong.CharacteristicSerializedName != l_ResolvedChar
                || SelectedSong.Difficulty != l_Diff)
            {
                SelectedSong = new SelectedSongInfo
                {
                    LevelId = l_LevelId,
                    SongName = l_ResolvedName,
                    CharacteristicSerializedName = l_ResolvedChar,
                    Difficulty = l_Diff
                };
                l_Changed = true;
            }

            UpdateLocalHasSong();
            return l_Changed;
        }

        private void RefreshMembers(bool p_ForceNotify = true)
        {
            if (!IsInLobby)
                return;

            var l_Owner = SteamMatchmaking.GetLobbyOwner(LobbyId);
            var l_Count = SteamMatchmaking.GetNumLobbyMembers(LobbyId);
            var l_NewJoiners = new List<CSteamID>();
            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            bool l_Changed = p_ForceNotify;

            lock (m_Lock)
            {
                var l_Old = new Dictionary<ulong, LobbyMemberState>(m_Members);
                if (l_Old.Count != l_Count)
                    l_Changed = true;
                m_Members.Clear();

                for (int l_I = 0; l_I < l_Count; ++l_I)
                {
                    var l_MemberId = SteamMatchmaking.GetLobbyMemberByIndex(LobbyId, l_I);
                    var l_ReadyStr = SteamMatchmaking.GetLobbyMemberData(LobbyId, l_MemberId, KeyReady);
                    var l_HasStr = SteamMatchmaking.GetLobbyMemberData(LobbyId, l_MemberId, KeyHasSong);

                    bool l_IsNew = !l_Old.TryGetValue(l_MemberId.m_SteamID, out var l_State);
                    if (l_IsNew)
                    {
                        l_State = new LobbyMemberState
                        {
                            SteamId = l_MemberId,
                            IsReady = l_ReadyStr == "1",
                            HasSong = string.IsNullOrEmpty(l_HasStr) || l_HasStr == "1"
                        };
                        l_Changed = true;
                        if (l_MemberId.m_SteamID != l_LocalId)
                            l_NewJoiners.Add(l_MemberId);
                    }

                    // Only overwrite P2P-synced Ready/HasSong when Steam has actually replicated a value
                    bool l_Ready = !string.IsNullOrEmpty(l_ReadyStr) ? l_ReadyStr == "1" : l_State.IsReady;
                    bool l_HasSong = !string.IsNullOrEmpty(l_HasStr) ? l_HasStr == "1" : l_State.HasSong;

                    var l_Name = SteamFriends.GetFriendPersonaName(l_MemberId);
                    bool l_IsHost = l_MemberId == l_Owner;
                    if (l_State.Name != l_Name || l_State.IsHost != l_IsHost || l_State.IsReady != l_Ready || l_State.HasSong != l_HasSong)
                        l_Changed = true;

                    l_State.Name = l_Name;
                    l_State.IsHost = l_IsHost;
                    l_State.IsReady = l_Ready;
                    l_State.HasSong = l_HasSong;

                    var l_SkinJson = SteamMatchmaking.GetLobbyMemberData(LobbyId, l_MemberId, KeyAvatarSkin);
                    if (!string.IsNullOrEmpty(l_SkinJson) && l_SkinJson != l_State.AvatarSkinSignature)
                    {
                        try
                        {
                            var l_ParsedSkin = JsonConvert.DeserializeObject<AvatarSkinPacket>(l_SkinJson);
                            if (l_ParsedSkin != null)
                            {
                                l_State.AvatarSkin = l_ParsedSkin;
                                l_State.AvatarSkinSignature = l_SkinJson;
                                l_Changed = true;
                            }
                        }
                        catch { }
                    }

                    m_Members[l_MemberId.m_SteamID] = l_State;
                }
            }

            foreach (var l_NewId in l_NewJoiners)
            {
                Transport?.SendTo(l_NewId, EPacketType.ReadyState, new ReadyStatePacket
                {
                    Ready = LocalReady,
                    HasSong = LocalHasSong,
                    InGame = LocalInGame
                }, true);
            }

            if (l_Changed)
                OnStateChanged?.Invoke();
        }

    }
}
