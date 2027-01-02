using Newtonsoft.Json;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ChatPlexMod_SteamMultiplayer.Network
{
    internal enum EMemberVersionStatus
    {
        Unknown = 0,
        Match = 1,
        Older = 2,
        Newer = 3
    }

    internal class LobbyMemberState
    {
        public CSteamID SteamId { get; set; }
        public string Name { get; set; }
        public bool IsHost { get; set; }
        public bool IsReady { get; set; }
        public bool HasSong { get; set; } = true;
        public bool InGame { get; set; }
        public bool IsPaused { get; set; }
        public int PingMs { get; set; } = -1;
        public float LastPacketTime { get; set; }
        public float LastP2PReadyStateTime { get; set; } = -100f;
        public int LiveScore { get; set; }
        public int LiveCombo { get; set; }
        public float LiveAccuracy { get; set; }
        public int LiveMisses { get; set; }
        public bool FullCombo { get; set; } = true;
        public long LoadedMatchId { get; set; }
        public long SceneReadyMatchId { get; set; }
        public bool Failed { get; set; }
        public bool Quit { get; set; }
        public bool Finished { get; set; }
        public int SelectedDifficulty { get; set; } = -1; // -1 = host/room default, 0..4 = Easy..ExpertPlus
        public bool HasMissingRequirements { get; set; }
        public List<string> MissingRequirements { get; set; } = new List<string>();
        public float LastSongTime { get; set; }
        public float LastSongTimeLocalRxTime { get; set; }
        public float SongTimeScale { get; set; } = 1.0f;
        public AvatarSkinPacket AvatarSkin { get; set; }
        public string AvatarSkinSignature { get; set; }
        public string ModVersion { get; set; } = string.Empty;
        public int ProtocolVersion { get; set; } = -1; // -1 = unknown, 0 = legacy <1.4.1, >0 = protocol
        public float JoinedLocalTime { get; set; }
        public bool VersionMismatchNotified { get; set; }
    }

    internal class FriendLobbyEntry
    {
        public CSteamID LobbyId { get; set; }
        public CSteamID FriendSteamId { get; set; }
        public string FriendName { get; set; }
        public string HostName { get; set; }
        public string SongName { get; set; }
        public string PlayersText { get; set; }
        public string State { get; set; } = "Lobby";
        public string ModVersion { get; set; } = string.Empty;
        public int ProtocolVersion { get; set; } = -1;
        public bool IsBsmpLobby { get; set; }
        public bool MetadataLoaded { get; set; }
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
        public bool Quit { get; set; }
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
    /// Manages Steam Lobbies, friend invites/browser, member ready states, song sync, requirements, and session standings.
    /// </summary>
    internal class SteamLobbyManager
    {
        private const string KeyLevelId = "bsp_level_id";
        private const string KeySongName = "bsp_song_name";
        private const string KeyCharacteristic = "bsp_char";
        private const string KeyDifficulty = "bsp_diff";
        private const string KeyFreeDifficulty = "bsp_free_diff";
        private const string KeyFreeModifiers = "bsp_free_mods";
        private const string KeyAllowClientSongSelect = "bsp_client_pick";
        private const string KeyRequirements = "bsp_reqs";
        private const string KeyReady = "bsp_ready";
        private const string KeyHasSong = "bsp_has_song";
        private const string KeyInGame = "bsp_ingame";
        private const string KeyMemberDifficulty = "bsp_my_diff";
        private const string KeyMemberMissingReqs = "bsp_missing_reqs";
        private const string KeyMemberModVersion = "bsp_mod_ver";
        private const string KeyMemberProtocol = "bsp_proto";
        private const string KeyModifiers = "bsp_mods";
        private const string KeyAvatarSkin = "bsp_avatar";
        private const string KeyCountdown = "bsmp_countdown";

        // Public discovery / Friends Lobby Browser metadata keys
        private const string KeyBsmpMod = "bsmp_mod";
        private const string KeyBsmpVer = "bsmp_ver";
        private const string KeyBsmpProto = "bsmp_proto";
        private const string KeyBsmpHost = "bsmp_host";
        private const string KeyBsmpPlayers = "bsmp_players";
        private const string KeyBsmpState = "bsmp_state";
        private const string KeyBsmpSong = "bsmp_song";

        public const int LocalProtocolVersion = 14;
        public static readonly string LocalModVersion = ResolveLocalModVersion();
        private const float VersionGraceSeconds = 4.5f;
        private const float P2PStateGraceSeconds = 4.0f;

        private static string ResolveLocalModVersion()
        {
            try
            {
                var l_Ver = typeof(SteamLobbyManager).Assembly.GetName().Version;
                if (l_Ver != null)
                    return $"{l_Ver.Major}.{l_Ver.Minor}.{Math.Max(0, l_Ver.Build)}";
            }
            catch { }

            return "1.5.0";
        }

        private const int MaxChatMessages = 50;

        private sealed class ActionProgress<T> : IProgress<T>
        {
            private readonly Action<T> m_Handler;
            public ActionProgress(Action<T> p_Handler) => m_Handler = p_Handler;
            public void Report(T p_Value) => m_Handler?.Invoke(p_Value);
        }

        private CallResult<LobbyCreated_t> m_LobbyCreatedCallResult;
        private Callback<GameLobbyJoinRequested_t> m_GameLobbyJoinRequested;
        private Callback<LobbyEnter_t> m_LobbyEnter;
        private Callback<LobbyChatUpdate_t> m_LobbyChatUpdate;
        private Callback<LobbyDataUpdate_t> m_LobbyDataUpdate;
        private bool m_CallbacksRegistered;
        private bool m_SongsLoadedSubscribed;
        private bool m_UpdateSubscribed;
        private bool m_UpdateChatNotifiedForLobby;

        private readonly Dictionary<ulong, LobbyMemberState> m_Members = new Dictionary<ulong, LobbyMemberState>();
        private readonly Dictionary<ulong, FriendLobbyEntry> m_FriendLobbies = new Dictionary<ulong, FriendLobbyEntry>();
        private readonly Dictionary<ulong, SessionPlayerStats> m_SessionStats = new Dictionary<ulong, SessionPlayerStats>();
        private readonly Dictionary<string, bool> m_DlcOwnershipCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> m_DlcChecksInFlight = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string[]> m_BeatSaverReqsCache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> m_BeatSaverReqsInFlight = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<MatchResultEntry> m_LastMatchResults = new List<MatchResultEntry>();
        private readonly List<string> m_ChatLog = new List<string>();
        private readonly object m_Lock = new object();

        // Pre-allocated zero-alloc Channel 1 scratch buffers
        private readonly byte[] m_PoseSendBuf = new byte[BinaryPacketCodec.AvatarPoseSize];
        private readonly byte[] m_ScoreSendBuf = new byte[BinaryPacketCodec.ScoreUpdateSize];
        private readonly byte[] m_SongTimeSendBuf = new byte[BinaryPacketCodec.SongTimeSyncSize];
        private readonly AvatarPosePacket m_RecvPoseScratch = new AvatarPosePacket();

        private string m_LastCheckedLevelId;
        private bool? m_LastPublishedHasSong;
        private bool? m_LastPublishedMissingReqs;
        private float m_CountdownEndTime;
        private int m_LastPublishedCountdown;
        private long m_PendingBarrierMatchId;
        private float m_PendingBarrierDeadline;
        private long m_ReleasedBarrierMatchId;
        private long m_PendingAudioBarrierMatchId;
        private float m_PendingAudioBarrierDeadline;
        private long m_ReleasedAudioBarrierMatchId;
        private long m_PendingMatchAwardMatchId;
        private float m_PendingMatchAwardDeadline;
        private long m_LastAwardedSessionMatchId;
        private string[] m_HostDeclaredRequirements = Array.Empty<string>();
        private CSteamID m_LastKnownOwner = CSteamID.Nil;
        private int m_MaxLobbyPlayers = 8;
        private float m_LastStartRequestSentTime;
        private float m_LastStartRequestReceivedTime;
        private bool m_WasHost;
        private bool m_HasInitialMemberSync;
        private float m_LastPingSentTime;
        private long m_LastDownloadProgressNotifyUtcMs;
        private CancellationTokenSource m_DownloadCts;
        private SteamP2PTransport m_Transport;

        internal CSteamID LobbyId { get; private set; } = CSteamID.Nil;
        internal bool IsInLobby => LobbyId != CSteamID.Nil;
        internal bool IsHost => IsInLobby && SteamAPI.IsSteamRunning() && SteamMatchmaking.GetLobbyOwner(LobbyId) == SteamUser.GetSteamID();
        internal bool LocalReady { get; private set; }
        internal bool LocalHasSong { get; private set; } = true;
        internal bool LocalInGame { get; private set; }
        internal bool FreeDifficulty { get; private set; }
        internal bool FreeModifiers { get; private set; }
        internal bool AllowClientSongSelect { get; private set; } = true;
        internal bool CanLocalSelectSong => IsInLobby && (IsHost || AllowClientSongSelect);
        internal int MaxLobbyPlayers
        {
            get
            {
                if (IsInLobby && SteamAPI.IsSteamRunning())
                {
                    try
                    {
                        int l_Limit = SteamMatchmaking.GetLobbyMemberLimit(LobbyId);
                        if (l_Limit > 0)
                            return l_Limit;
                    }
                    catch { }
                }
                return Math.Max(2, m_MaxLobbyPlayers);
            }
        }
        internal int LocalDifficulty { get; private set; } = -1;
        internal RoomModifiers LocalModifiers { get; private set; } = new RoomModifiers();
        internal long CurrentMatchId { get; private set; }
        internal string ActiveMatchSongName { get; private set; } = string.Empty;
        internal bool SkipAudioBarrierForCurrentMatch { get; private set; }
        internal bool IsCountingDown { get; private set; }
        internal int CountdownSecondsLeft { get; private set; }
        internal bool IsDownloadingMap { get; private set; }
        internal float DownloadProgress { get; private set; }
        internal string DownloadStatus { get; private set; } = string.Empty;
        internal SelectedSongInfo SelectedSong { get; private set; } = new SelectedSongInfo();
        internal RoomModifiers Modifiers { get; private set; } = new RoomModifiers();
        internal string StatusMessage { get; private set; } = "Not in a lobby";
        internal IReadOnlyList<string> CurrentSongRequirements { get; private set; } = Array.Empty<string>();
        internal IReadOnlyList<string> LocalMissingRequirements { get; private set; } = Array.Empty<string>();
        internal bool LocalHasMissingRequirements => LocalMissingRequirements != null && LocalMissingRequirements.Count > 0;

        internal SteamP2PTransport Transport
        {
            get => m_Transport;
            set
            {
                if (m_Transport == value)
                    return;
                if (m_Transport != null)
                    m_Transport.OnBinaryPacketReceived -= HandleBinaryPacket;
                m_Transport = value;
                if (m_Transport != null)
                    m_Transport.OnBinaryPacketReceived += HandleBinaryPacket;
            }
        }

        internal event Action OnStateChanged;
        internal event Action OnScoreChanged;
        internal event Action<LobbyMemberState, int> OnRemotePlayerScoreUpdated;
        internal event Action OnChatChanged;
        internal event Action OnFriendLobbiesChanged;
        internal event Action OnSessionStatsChanged;
        internal event Action<StartSongPacket> OnStartSongReceived;
        internal event Action<long> OnLaunchGoReceived;
        internal event Action<long, int> OnAudioStartGoReceived;
        internal event Action<CSteamID, float, float> OnSongTimeSyncReceived;
        internal event Action<SpectateSyncResponsePacket> OnSpectateSyncResponseReceived;
        internal Func<SpectateSyncRequestPacket, SpectateSyncResponsePacket> OnBuildSpectateSyncResponse;
        internal event Action<CSteamID, AvatarPosePacket> OnAvatarPoseReceived;
        internal event Action<string, string> OnStartRequested;

        public void Initialize()
        {
            if (!m_SongsLoadedSubscribed)
            {
                m_SongsLoadedSubscribed = true;
                Game.SongsLoadedBridge.OnSongsLoaded += OnSongsLoadedHandler;
            }

            if (!m_UpdateSubscribed)
            {
                m_UpdateSubscribed = true;
                GitHubUpdateChecker.OnUpdateStatusChanged += OnGitHubUpdateStatusChanged;
            }

            EnsureInitialized();
        }

        private void OnGitHubUpdateStatusChanged()
        {
            if (IsInLobby)
                MaybePostUpdateChatLine();
        }

        private void MaybePostUpdateChatLine()
        {
            if (!IsInLobby || m_UpdateChatNotifiedForLobby || !GitHubUpdateChecker.IsUpdateAvailable)
                return;

            m_UpdateChatNotifiedForLobby = true;
            AppendChatMessage($"[Update] New version {GitHubUpdateChecker.LatestVersionTag} is available on GitHub (current: v{LocalModVersion}).");
        }

        public EMemberVersionStatus GetMemberVersionStatus(LobbyMemberState p_Member)
        {
            if (p_Member == null)
                return EMemberVersionStatus.Unknown;

            if (SteamAPI.IsSteamRunning() && p_Member.SteamId == SteamUser.GetSteamID())
                return EMemberVersionStatus.Match;

            if (p_Member.ProtocolVersion > 0)
            {
                if (p_Member.ProtocolVersion == LocalProtocolVersion)
                    return EMemberVersionStatus.Match;
                return p_Member.ProtocolVersion < LocalProtocolVersion
                    ? EMemberVersionStatus.Older
                    : EMemberVersionStatus.Newer;
            }

            if (p_Member.ProtocolVersion == 0)
                return EMemberVersionStatus.Older;

            if (p_Member.JoinedLocalTime > 0f && (UnityEngine.Time.realtimeSinceStartup - p_Member.JoinedLocalTime) >= VersionGraceSeconds)
                return EMemberVersionStatus.Older;

            return EMemberVersionStatus.Unknown;
        }

        public EMemberVersionStatus GetFriendLobbyVersionStatus(FriendLobbyEntry p_Entry)
        {
            if (p_Entry == null || !p_Entry.IsBsmpLobby || !p_Entry.MetadataLoaded)
                return EMemberVersionStatus.Unknown;

            if (p_Entry.ProtocolVersion > 0)
            {
                if (p_Entry.ProtocolVersion == LocalProtocolVersion)
                    return EMemberVersionStatus.Match;
                return p_Entry.ProtocolVersion < LocalProtocolVersion
                    ? EMemberVersionStatus.Older
                    : EMemberVersionStatus.Newer;
            }

            return EMemberVersionStatus.Older;
        }

        private bool TryNotifyVersionMismatch(LobbyMemberState p_Member)
        {
            if (p_Member == null || p_Member.VersionMismatchNotified)
                return false;

            var l_Status = GetMemberVersionStatus(p_Member);
            if (l_Status != EMemberVersionStatus.Older && l_Status != EMemberVersionStatus.Newer)
                return false;

            p_Member.VersionMismatchNotified = true;
            string l_Name = string.IsNullOrEmpty(p_Member.Name) ? "Player" : p_Member.Name;
            string l_VerLabel = !string.IsNullOrEmpty(p_Member.ModVersion) ? $" (v{p_Member.ModVersion})" : string.Empty;
            if (l_Status == EMemberVersionStatus.Older)
                AppendChatMessage($"[System] {l_Name}{l_VerLabel} is running an older mod version ([OLD VER]). Ask them to update to v{LocalModVersion}.");
            else
                AppendChatMessage($"[System] {l_Name}{l_VerLabel} is running a newer protocol ([NEW VER]). Please update your mod!");

            return true;
        }

        private void OnSongsLoadedHandler()
        {
            if (!IsInLobby)
                return;

            m_LastCheckedLevelId = null;
            UpdateLocalHasSong(true);
            OnStateChanged?.Invoke();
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
            if (m_SongsLoadedSubscribed)
            {
                m_SongsLoadedSubscribed = false;
                Game.SongsLoadedBridge.OnSongsLoaded -= OnSongsLoadedHandler;
            }

            if (m_UpdateSubscribed)
            {
                m_UpdateSubscribed = false;
                GitHubUpdateChecker.OnUpdateStatusChanged -= OnGitHubUpdateStatusChanged;
            }

            LeaveLobby();
            if (m_Transport != null)
                m_Transport.OnBinaryPacketReceived -= HandleBinaryPacket;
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

        internal void CopyPeerSteamIds(List<CSteamID> p_Target)
        {
            p_Target.Clear();
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            ulong l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                foreach (var l_Kv in m_Members)
                {
                    if (l_Kv.Key != l_LocalId)
                        p_Target.Add(l_Kv.Value.SteamId);
                }
            }
        }

        internal bool TryGetMember(ulong p_SteamId, out LobbyMemberState p_Member)
        {
            lock (m_Lock)
                return m_Members.TryGetValue(p_SteamId, out p_Member);
        }

        internal int GetPeerHalfRttMs(CSteamID p_Peer)
        {
            if (!p_Peer.IsValid())
                return 0;

            lock (m_Lock)
            {
                if (m_Members.TryGetValue(p_Peer.m_SteamID, out var l_State) && l_State.PingMs > 0)
                    return l_State.PingMs / 2;
            }

            return 25;
        }

        internal int GetHostHalfRttMs()
        {
            if (!IsInLobby || IsHost || !SteamAPI.IsSteamRunning())
                return 0;

            return GetPeerHalfRttMs(SteamMatchmaking.GetLobbyOwner(LobbyId));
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

            m_MaxLobbyPlayers = Math.Max(2, Math.Min(16, SMConfig.Instance.MaxPlayers));
            var l_Handle = SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, m_MaxLobbyPlayers);
            m_LobbyCreatedCallResult.Set(l_Handle);
        }

        public void JoinLobby(CSteamID p_LobbyId)
        {
            if (!EnsureInitialized())
            {
                OnStateChanged?.Invoke();
                return;
            }

            if (!p_LobbyId.IsValid())
                return;

            if (IsInLobby)
            {
                if (LobbyId == p_LobbyId)
                    return;
                LeaveLobby();
            }

            StatusMessage = "Joining friend's lobby...";
            OnStateChanged?.Invoke();
            SteamMatchmaking.JoinLobby(p_LobbyId);
        }

        public List<FriendLobbyEntry> GetFriendLobbiesSnapshot()
        {
            lock (m_Lock)
            {
                return m_FriendLobbies.Values
                    .OrderByDescending(e => e.IsBsmpLobby)
                    .ThenBy(e => e.HostName ?? e.FriendName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }

        public void RequestFriendLobbies()
        {
            if (!EnsureInitialized() || !SteamAPI.IsSteamRunning())
                return;

            var l_ActiveLobbyIds = new HashSet<ulong>();
            var l_ToRequest = new List<CSteamID>();

            int l_Count = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
            for (int l_I = 0; l_I < l_Count; ++l_I)
            {
                var l_FriendId = SteamFriends.GetFriendByIndex(l_I, EFriendFlags.k_EFriendFlagImmediate);
                if (!l_FriendId.IsValid())
                    continue;

                if (!SteamFriends.GetFriendGamePlayed(l_FriendId, out var l_GameInfo))
                    continue;

                if (l_GameInfo.m_gameID.AppID().m_AppId != 620980 || !l_GameInfo.m_steamIDLobby.IsValid())
                    continue;

                var l_FriendLobbyId = l_GameInfo.m_steamIDLobby;
                if (IsInLobby && l_FriendLobbyId == LobbyId)
                    continue;

                if (!l_ActiveLobbyIds.Add(l_FriendLobbyId.m_SteamID))
                    continue;

                string l_FriendName = SteamFriends.GetFriendPersonaName(l_FriendId);
                lock (m_Lock)
                {
                    if (!m_FriendLobbies.TryGetValue(l_FriendLobbyId.m_SteamID, out var l_Entry))
                    {
                        l_Entry = new FriendLobbyEntry
                        {
                            LobbyId = l_FriendLobbyId,
                            FriendSteamId = l_FriendId,
                            FriendName = l_FriendName,
                            HostName = l_FriendName,
                            SongName = "Loading...",
                            PlayersText = "?/?",
                            State = "Lobby"
                        };
                        m_FriendLobbies[l_FriendLobbyId.m_SteamID] = l_Entry;
                    }
                    else
                    {
                        l_Entry.FriendSteamId = l_FriendId;
                        l_Entry.FriendName = l_FriendName;
                    }
                }

                l_ToRequest.Add(l_FriendLobbyId);
            }

            lock (m_Lock)
            {
                var l_Stale = m_FriendLobbies.Keys.Where(id => !l_ActiveLobbyIds.Contains(id)).ToList();
                for (int l_I = 0; l_I < l_Stale.Count; ++l_I)
                    m_FriendLobbies.Remove(l_Stale[l_I]);
            }

            for (int l_I = 0; l_I < l_ToRequest.Count; ++l_I)
            {
                try { SteamMatchmaking.RequestLobbyData(l_ToRequest[l_I]); }
                catch { }
            }

            OnFriendLobbiesChanged?.Invoke();
        }

        private void PublishHostDiscoveryMetadata()
        {
            if (!IsInLobby || !IsHost || !SteamAPI.IsSteamRunning())
                return;

            try
            {
                int l_MemberCount;
                bool l_AnyInGame;
                lock (m_Lock)
                {
                    l_MemberCount = Math.Max(1, m_Members.Count);
                    l_AnyInGame = m_Members.Values.Any(m => m.InGame);
                }

                int l_Limit = SteamMatchmaking.GetLobbyMemberLimit(LobbyId);
                if (l_Limit <= 0)
                    l_Limit = Math.Max(2, m_MaxLobbyPlayers);

                string l_SongLabel = string.IsNullOrEmpty(SelectedSong?.LevelId)
                    ? "No song selected"
                    : (SelectedSong.SongName ?? "Unknown");

                SteamMatchmaking.SetLobbyData(LobbyId, KeyBsmpMod, "1");
                SteamMatchmaking.SetLobbyData(LobbyId, KeyBsmpVer, LocalModVersion);
                SteamMatchmaking.SetLobbyData(LobbyId, KeyBsmpProto, LocalProtocolVersion.ToString());
                SteamMatchmaking.SetLobbyData(LobbyId, KeyBsmpHost, SteamFriends.GetPersonaName() ?? "Host");
                SteamMatchmaking.SetLobbyData(LobbyId, KeyBsmpPlayers, $"{l_MemberCount}/{l_Limit}");
                SteamMatchmaking.SetLobbyData(LobbyId, KeyBsmpState, l_AnyInGame ? "InGame" : "Lobby");
                SteamMatchmaking.SetLobbyData(LobbyId, KeyBsmpSong, l_SongLabel);
            }
            catch
            {
            }
        }

        private void UpdateRichPresence()
        {
            if (!SteamAPI.IsSteamRunning())
                return;

            try
            {
                if (!IsInLobby)
                {
                    SteamFriends.ClearRichPresence();
                    return;
                }

                int l_MemberCount;
                bool l_AnyInGame;
                lock (m_Lock)
                {
                    l_MemberCount = Math.Max(1, m_Members.Count);
                    l_AnyInGame = m_Members.Values.Any(m => m.InGame);
                }

                int l_Limit = SteamMatchmaking.GetLobbyMemberLimit(LobbyId);
                if (l_Limit <= 0)
                    l_Limit = Math.Max(2, m_MaxLobbyPlayers);

                string l_SongPart = string.IsNullOrEmpty(SelectedSong?.LevelId)
                    ? string.Empty
                    : $" - {SelectedSong.SongName}";

                string l_Status = LocalInGame || l_AnyInGame
                    ? $"Playing Steam Co-op ({l_MemberCount}/{l_Limit}){l_SongPart}"
                    : $"In Steam Co-op Lobby ({l_MemberCount}/{l_Limit}){l_SongPart}";

                SteamFriends.SetRichPresence("status", l_Status);
                SteamFriends.SetRichPresence("steam_player_group", LobbyId.m_SteamID.ToString());
                SteamFriends.SetRichPresence("steam_player_group_size", l_MemberCount.ToString());
                SteamFriends.SetRichPresence("connect", $"+joinlobby {LobbyId.m_SteamID}");
            }
            catch
            {
            }
        }

        public string GetJoinLobbyLink()
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return string.Empty;

            return $"steam://joinlobby/620980/{LobbyId.m_SteamID}/{SteamUser.GetSteamID().m_SteamID}";
        }

        internal static void SetClipboardText(string p_Text)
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

        internal void SetStatusMessage(string p_Message)
        {
            StatusMessage = p_Message ?? string.Empty;
            OnStateChanged?.Invoke();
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

        public bool CanRequestLateJoinSpectate()
            => IsInLobby
                && !LocalInGame
                && LocalHasSong
                && !string.IsNullOrEmpty(SelectedSong?.LevelId)
                && HasAliveRemotePlayer();

        public void RequestLateJoinSpectate(ulong p_PreferredTargetSteamId = 0)
        {
            if (!IsInLobby || LocalInGame || !SteamAPI.IsSteamRunning())
                return;

            if (!LocalHasSong || string.IsNullOrEmpty(SelectedSong?.LevelId))
            {
                StatusMessage = "Download the map before spectating";
                OnStateChanged?.Invoke();
                return;
            }

            CSteamID l_QueryPeer = CSteamID.Nil;
            var l_Owner = SteamMatchmaking.GetLobbyOwner(LobbyId);
            ulong l_LocalId = SteamUser.GetSteamID().m_SteamID;

            lock (m_Lock)
            {
                if (l_Owner.IsValid()
                    && l_Owner.m_SteamID != l_LocalId
                    && m_Members.TryGetValue(l_Owner.m_SteamID, out var l_HostState)
                    && l_HostState.InGame)
                {
                    l_QueryPeer = l_Owner;
                }
            }

            if (!l_QueryPeer.IsValid())
            {
                var l_Best = GetBestSpectateTarget(p_PreferredTargetSteamId);
                if (l_Best != null)
                    l_QueryPeer = l_Best.SteamId;
            }

            if (!l_QueryPeer.IsValid())
            {
                StatusMessage = "No active player to spectate";
                OnStateChanged?.Invoke();
                return;
            }

            Transport?.SendTo(l_QueryPeer, EPacketType.SpectateSyncRequest, new SpectateSyncRequestPacket
            {
                PreferredTargetSteamId = p_PreferredTargetSteamId
            }, true);

            StatusMessage = "Syncing with active match...";
            OnStateChanged?.Invoke();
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

        public void CancelActiveDownload(string p_Reason = null)
        {
            bool l_WasDownloading = IsDownloadingMap || m_DownloadCts != null;
            if (m_DownloadCts != null)
            {
                try { m_DownloadCts.Cancel(); } catch { }
                try { m_DownloadCts.Dispose(); } catch { }
                m_DownloadCts = null;
            }

            IsDownloadingMap = false;
            DownloadProgress = 0f;
            if (l_WasDownloading)
                DownloadStatus = p_Reason ?? string.Empty;
        }

        public void LeaveLobby()
        {
            bool l_WasInLobby = IsInLobby;
            if (l_WasInLobby && SteamAPI.IsSteamRunning())
            {
                foreach (var l_Member in GetMembersSnapshot())
                {
                    if (l_Member.SteamId != SteamUser.GetSteamID())
                        SteamNetworking.CloseP2PSessionWithUser(l_Member.SteamId);
                }

                SteamMatchmaking.LeaveLobby(LobbyId);
            }

            CancelActiveDownload();

            LobbyId = CSteamID.Nil;
            m_LastKnownOwner = CSteamID.Nil;
            m_WasHost = false;
            m_HasInitialMemberSync = false;
            m_UpdateChatNotifiedForLobby = false;
            m_LastPingSentTime = 0f;
            LocalReady = false;
            LocalHasSong = true;
            LocalInGame = false;
            FreeDifficulty = false;
            FreeModifiers = false;
            AllowClientSongSelect = true;
            LocalDifficulty = -1;
            LocalModifiers = new RoomModifiers();
            CurrentMatchId = 0;
            ActiveMatchSongName = string.Empty;
            SkipAudioBarrierForCurrentMatch = false;
            IsCountingDown = false;
            CountdownSecondsLeft = 0;
            m_CountdownEndTime = 0f;
            m_LastPublishedCountdown = 0;
            m_PendingBarrierMatchId = 0;
            m_PendingBarrierDeadline = 0f;
            m_ReleasedBarrierMatchId = 0;
            m_PendingAudioBarrierMatchId = 0;
            m_PendingAudioBarrierDeadline = 0f;
            m_ReleasedAudioBarrierMatchId = 0;
            m_PendingMatchAwardMatchId = 0;
            m_PendingMatchAwardDeadline = 0f;
            m_LastAwardedSessionMatchId = 0;
            m_LastCheckedLevelId = null;
            m_LastPublishedHasSong = null;
            m_LastPublishedMissingReqs = null;
            m_HostDeclaredRequirements = Array.Empty<string>();
            CurrentSongRequirements = Array.Empty<string>();
            LocalMissingRequirements = Array.Empty<string>();
            SelectedSong = new SelectedSongInfo();
            Modifiers = new RoomModifiers();

            lock (m_Lock)
            {
                m_Members.Clear();
                m_LastMatchResults.Clear();
                m_SessionStats.Clear();
                m_ChatLog.Clear();
            }

            UpdateRichPresence();
            StatusMessage = SteamAPI.IsSteamRunning() ? "Left lobby" : "Steam is not running";

            if (l_WasInLobby)
                SteamMultiplayer.NotifyCamera2StateChanged();

            OnSessionStatsChanged?.Invoke();
            OnChatChanged?.Invoke();
            OnStateChanged?.Invoke();
        }

        public List<string> GetChatLogSnapshot()
        {
            lock (m_Lock)
                return new List<string>(m_ChatLog);
        }

        private void AppendChatMessage(string p_Line)
        {
            if (string.IsNullOrEmpty(p_Line))
                return;

            lock (m_Lock)
            {
                m_ChatLog.Add(p_Line);
                while (m_ChatLog.Count > MaxChatMessages)
                    m_ChatLog.RemoveAt(0);
            }

            OnChatChanged?.Invoke();
        }

        public void SendChatMessage(string p_Text)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning() || string.IsNullOrWhiteSpace(p_Text))
                return;

            string l_Trimmed = p_Text.Trim();
            if (l_Trimmed.Length > 200)
                l_Trimmed = l_Trimmed.Substring(0, 200);

            string l_Name = SteamFriends.GetPersonaName();
            Transport?.SendToAll(EPacketType.ChatMessage, new ChatMessagePacket
            {
                SenderName = l_Name,
                Text = l_Trimmed
            }, true);

            AppendChatMessage($"[{DateTime.Now:HH:mm}] {l_Name}: {l_Trimmed}");
        }

        public void KickMember(CSteamID p_Target, string p_Reason = "Kicked by host")
        {
            if (!IsInLobby || !IsHost || !SteamAPI.IsSteamRunning() || !p_Target.IsValid() || p_Target == SteamUser.GetSteamID())
                return;

            string l_Reason = string.IsNullOrWhiteSpace(p_Reason) ? "Kicked by host" : p_Reason;
            string l_TargetName = null;
            lock (m_Lock)
            {
                if (m_Members.TryGetValue(p_Target.m_SteamID, out var l_State))
                    l_TargetName = l_State.Name;
            }
            if (string.IsNullOrEmpty(l_TargetName))
                l_TargetName = SteamFriends.GetFriendPersonaName(p_Target);

            Transport?.SendTo(p_Target, EPacketType.KickPlayer, new KickPlayerPacket
            {
                Reason = l_Reason
            }, true);

            StatusMessage = $"Kicked {l_TargetName}";
            OnStateChanged?.Invoke();
        }

        public void SetLocalPaused(bool p_Paused)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                if (m_Members.TryGetValue(l_LocalId, out var l_State))
                    l_State.IsPaused = p_Paused;
            }

            Transport?.SendToAll(EPacketType.PlayerPause, new PlayerPausePacket { Paused = p_Paused }, true);
            OnScoreChanged?.Invoke();
            OnStateChanged?.Invoke();
        }

        private static bool TryExtractCustomLevelHash(string p_LevelId, out string p_Hash)
        {
            p_Hash = string.Empty;
            if (string.IsNullOrEmpty(p_LevelId) || !p_LevelId.StartsWith("custom_level_", StringComparison.OrdinalIgnoreCase))
                return false;

            string l_Tail = p_LevelId.Substring(13);
            if (l_Tail.Length < 40)
                return false;

            string l_Candidate = l_Tail.Substring(0, 40);
            for (int l_I = 0; l_I < 40; ++l_I)
            {
                char l_C = l_Candidate[l_I];
                bool l_IsHex = (l_C >= '0' && l_C <= '9')
                    || (l_C >= 'a' && l_C <= 'f')
                    || (l_C >= 'A' && l_C <= 'F');
                if (!l_IsHex)
                    return false;
            }

            p_Hash = l_Candidate.ToUpperInvariant();
            return true;
        }

        public bool CanDownloadSelectedSong()
            => TryExtractCustomLevelHash(SelectedSong?.LevelId, out _);

        public void DownloadSelectedSong()
        {
            if (!IsInLobby || IsDownloadingMap || LocalHasSong)
                return;

            string l_LevelId = SelectedSong?.LevelId;
            if (!TryExtractCustomLevelHash(l_LevelId, out var l_Hash))
                return;

            CancelActiveDownload();
            m_DownloadCts = new CancellationTokenSource();
            var l_Token = m_DownloadCts.Token;

            IsDownloadingMap = true;
            DownloadProgress = 0f;
            DownloadStatus = "Looking up BeatSaver...";
            Interlocked.Exchange(ref m_LastDownloadProgressNotifyUtcMs, 0);
            StatusMessage = $"Downloading {SelectedSong.SongName}...";
            OnStateChanged?.Invoke();

            Core.BeatSaverApiClient.GetMapByHash(l_Hash, (p_Success, p_MapDetail) =>
            {
                if (l_Token.IsCancellationRequested)
                    return;

                if (!p_Success || p_MapDetail == null)
                {
                    Core.MainThreadDispatcher.Enqueue(() =>
                    {
                        if (l_Token.IsCancellationRequested)
                            return;

                        IsDownloadingMap = false;
                        DownloadProgress = 0f;
                        DownloadStatus = "Not found on BeatSaver";
                        StatusMessage = "Map not found on BeatSaver";
                        OnStateChanged?.Invoke();
                    });
                    return;
                }

                var l_ExactVersion = p_MapDetail.Versions?.FirstOrDefault(v => string.Equals(v.Hash, l_Hash, StringComparison.OrdinalIgnoreCase));
                var l_Version = l_ExactVersion ?? p_MapDetail.SelectMapVersion();

                if (l_Version == null)
                {
                    Core.MainThreadDispatcher.Enqueue(() =>
                    {
                        if (l_Token.IsCancellationRequested)
                            return;

                        IsDownloadingMap = false;
                        DownloadProgress = 0f;
                        DownloadStatus = "No map version available";
                        StatusMessage = "No downloadable version found on BeatSaver";
                        OnStateChanged?.Invoke();
                    });
                    return;
                }

                // Verify BeatSaver version hash matches the exact custom level hash requested by the lobby
                if (!string.Equals(l_Version.Hash, l_Hash, StringComparison.OrdinalIgnoreCase))
                {
                    Core.MainThreadDispatcher.Enqueue(() =>
                    {
                        if (l_Token.IsCancellationRequested)
                            return;

                        IsDownloadingMap = false;
                        DownloadProgress = 0f;
                        DownloadStatus = "Map version/hash mismatch";
                        StatusMessage = "Map was re-uploaded on BeatSaver (hash mismatch)";
                        OnStateChanged?.Invoke();
                    });
                    return;
                }

                // Extract BeatSaver difficulty requirements metadata immediately if available
                CacheBeatSaverRequirements(l_LevelId, l_Version);

                var l_Progress = new ActionProgress<float>(p_Pct =>
                {
                    if (l_Token.IsCancellationRequested)
                        return;

                    float l_Clamped = Math.Max(0f, Math.Min(1f, p_Pct));
                    long l_NowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    long l_LastMs = Interlocked.Read(ref m_LastDownloadProgressNotifyUtcMs);
                    if (l_NowMs - l_LastMs >= 150 || l_Clamped >= 1f)
                    {
                        Interlocked.Exchange(ref m_LastDownloadProgressNotifyUtcMs, l_NowMs);
                        string l_Status = $"Downloading {(int)Math.Round(l_Clamped * 100f)}%...";
                        Core.MainThreadDispatcher.Enqueue(() =>
                        {
                            if (l_Token.IsCancellationRequested || !IsDownloadingMap)
                                return;

                            DownloadProgress = l_Clamped;
                            DownloadStatus = l_Status;
                            OnStateChanged?.Invoke();
                        });
                    }
                });

                Core.BeatSaverApiClient.DownloadSong(p_MapDetail, l_Version, l_Token, (p_DlSuccess, p_Folder) =>
                {
                    if (l_Token.IsCancellationRequested)
                        return;

                    if (!p_DlSuccess)
                    {
                        Core.MainThreadDispatcher.Enqueue(() =>
                        {
                            if (l_Token.IsCancellationRequested)
                                return;

                            IsDownloadingMap = false;
                            DownloadProgress = 0f;
                            DownloadStatus = "Download failed";
                            StatusMessage = "Failed to download map";
                            OnStateChanged?.Invoke();
                        });
                        return;
                    }

                    Core.MainThreadDispatcher.Enqueue(() =>
                    {
                        if (l_Token.IsCancellationRequested)
                            return;

                        DownloadProgress = 1f;
                        DownloadStatus = "Refreshing songs...";
                        OnStateChanged?.Invoke();

                        Core.LevelHelper.ReloadSongs(false, () =>
                        {
                            Game.SongsLoadedBridge.NotifySongsLoaded();
                            Core.MainThreadDispatcher.Enqueue(() =>
                            {
                                if (l_Token.IsCancellationRequested)
                                    return;

                                IsDownloadingMap = false;
                                m_LastCheckedLevelId = null;
                                UpdateLocalHasSong(true);

                                bool l_FoundExactHash = Core.LevelHelper.TryGetBeatmapLevel(l_LevelId, out _);
                                if (LocalHasSong)
                                {
                                    DownloadStatus = "Downloaded!";
                                    StatusMessage = $"Downloaded: {SelectedSong.SongName}";
                                }
                                else if (!l_FoundExactHash)
                                {
                                    DownloadStatus = "Hash mismatch after reload";
                                    StatusMessage = "Downloaded map hash did not match lobby version";
                                }
                                else
                                {
                                    DownloadStatus = "Downloaded (difficulty missing)";
                                    StatusMessage = "Downloaded map, but selected difficulty was not found";
                                }

                                OnStateChanged?.Invoke();
                            });
                        });
                    });
                }, l_Progress);
            });
        }

        public List<MatchResultEntry> GetLastMatchResultsSnapshot()
        {
            lock (m_Lock)
                return m_LastMatchResults.OrderByDescending(x => x.FinalScore).ToList();
        }

        public List<SessionPlayerStats> GetSessionStandingsSnapshot()
        {
            lock (m_Lock)
            {
                return m_SessionStats.Values
                    .OrderByDescending(x => x.Wins)
                    .ThenByDescending(x => x.Points)
                    .ThenByDescending(x => x.TotalScore)
                    .Select(x => x.Clone())
                    .ToList();
            }
        }

        public void ResetSessionStats()
        {
            if (!IsInLobby || !IsHost || !SteamAPI.IsSteamRunning())
                return;

            lock (m_Lock)
                m_SessionStats.Clear();
            m_LastAwardedSessionMatchId = 0;

            Transport?.SendToAll(EPacketType.SessionStandings, new SessionStandingsPacket
            {
                LastAwardedMatchId = 0,
                Standings = new List<SessionPlayerStats>()
            }, true);

            StatusMessage = "Session leaderboard reset";
            OnSessionStatsChanged?.Invoke();
            OnStateChanged?.Invoke();
        }

        private ReadyStatePacket BuildLocalReadyPacket()
            => new ReadyStatePacket
            {
                Ready = LocalReady,
                HasSong = LocalHasSong,
                InGame = LocalInGame,
                SelectedDifficulty = LocalDifficulty,
                HasMissingRequirements = LocalHasMissingRequirements,
                MissingRequirements = LocalHasMissingRequirements ? LocalMissingRequirements.ToArray() : Array.Empty<string>(),
                ModVersion = LocalModVersion,
                ProtocolVersion = LocalProtocolVersion
            };

        public void SetInGame(bool p_InGame)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            LocalInGame = p_InGame;
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyInGame, p_InGame ? "1" : "0");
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
                    if (p_InGame)
                    {
                        l_State.Failed = false;
                        l_State.Quit = false;
                        l_State.Finished = false;
                        l_State.IsPaused = false;
                    }
                    else
                    {
                        l_State.IsReady = LocalReady;
                        l_State.IsPaused = false;
                    }
                }
            }

            Transport?.SendToAll(EPacketType.ReadyState, BuildLocalReadyPacket(), true);
            if (!p_InGame)
            {
                if (IsHost && m_PendingAudioBarrierMatchId != 0)
                    CheckAudioBarrierAndSendGo(m_PendingAudioBarrierMatchId);
                TryAwardSessionStatsForCompletedMatch();
            }
            PublishHostDiscoveryMetadata();
            UpdateRichPresence();
            OnStateChanged?.Invoke();
        }

        public void ToggleReady()
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            LocalReady = !LocalReady;
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyReady, LocalReady ? "1" : "0");

            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                if (m_Members.TryGetValue(l_LocalId, out var l_State))
                    l_State.IsReady = LocalReady;
            }

            Transport?.SendToAll(EPacketType.ReadyState, BuildLocalReadyPacket(), true);
            RefreshMembers();
        }

        public void SetAllowClientSongSelect(bool p_Enabled)
        {
            if (!IsInLobby || !IsHost || !SteamAPI.IsSteamRunning())
                return;

            if (AllowClientSongSelect == p_Enabled)
                return;

            AllowClientSongSelect = p_Enabled;
            try
            {
                SteamMatchmaking.SetLobbyData(LobbyId, KeyAllowClientSongSelect, p_Enabled ? "1" : "0");
            }
            catch { }

            OnStateChanged?.Invoke();
        }

        public void SetFreeDifficulty(bool p_Enabled)
        {
            if (!IsInLobby || !IsHost || !SteamAPI.IsSteamRunning())
                return;

            if (FreeDifficulty == p_Enabled)
                return;

            if (IsCountingDown)
                CancelMatchCountdown("Cancelled (lobby changed)");

            FreeDifficulty = p_Enabled;
            try
            {
                SteamMatchmaking.SetLobbyData(LobbyId, KeyFreeDifficulty, p_Enabled ? "1" : "0");
            }
            catch { }

            m_LastCheckedLevelId = null;
            UpdateLocalHasSong(true);

            Transport?.SendToAll(EPacketType.SongSelect, new SongSelectPacket
            {
                LevelId = SelectedSong.LevelId,
                SongName = SelectedSong.SongName,
                CharacteristicSerializedName = SelectedSong.CharacteristicSerializedName,
                Difficulty = SelectedSong.Difficulty,
                FreeDifficulty = FreeDifficulty,
                FreeModifiers = FreeModifiers,
                Requirements = CurrentSongRequirements.ToArray(),
                Modifiers = Modifiers.Clone()
            }, true);

            StatusMessage = FreeDifficulty ? "Free Difficulty: ON (pick your own)" : "Free Difficulty: OFF (host difficulty)";
            OnStateChanged?.Invoke();
        }

        public void SetFreeModifiers(bool p_Enabled)
        {
            if (!IsInLobby || !IsHost || !SteamAPI.IsSteamRunning())
                return;

            if (FreeModifiers == p_Enabled)
                return;

            if (IsCountingDown)
                CancelMatchCountdown("Cancelled (lobby changed)");

            FreeModifiers = p_Enabled;
            if (p_Enabled)
                LocalModifiers = (Modifiers ?? new RoomModifiers()).Clone();

            try
            {
                SteamMatchmaking.SetLobbyData(LobbyId, KeyFreeModifiers, p_Enabled ? "1" : "0");
            }
            catch { }

            Transport?.SendToAll(EPacketType.SongSelect, new SongSelectPacket
            {
                LevelId = SelectedSong.LevelId,
                SongName = SelectedSong.SongName,
                CharacteristicSerializedName = SelectedSong.CharacteristicSerializedName,
                Difficulty = SelectedSong.Difficulty,
                FreeDifficulty = FreeDifficulty,
                FreeModifiers = FreeModifiers,
                Requirements = CurrentSongRequirements.ToArray(),
                Modifiers = Modifiers.Clone()
            }, true);

            StatusMessage = FreeModifiers ? "Free Modifiers: ON (pick your own)" : "Free Modifiers: OFF (host modifiers)";
            OnStateChanged?.Invoke();
        }

        public void SetLocalModifiers(RoomModifiers p_Modifiers)
        {
            if (!IsInLobby || p_Modifiers == null)
                return;

            var l_Next = p_Modifiers.Clone();
            // Song speed always stays synced to the room so everyone plays at the same tempo
            l_Next.SongSpeed = Modifiers?.SongSpeed ?? 0;
            LocalModifiers = l_Next;
            OnStateChanged?.Invoke();
        }

        public RoomModifiers GetEffectiveLocalModifiers(RoomModifiers p_RoomFallback = null)
        {
            var l_Room = p_RoomFallback ?? Modifiers ?? new RoomModifiers();
            if (!FreeModifiers)
                return l_Room.Clone();

            var l_Eff = (LocalModifiers ?? new RoomModifiers()).Clone();
            l_Eff.SongSpeed = l_Room.SongSpeed;
            return l_Eff;
        }

        public void SetLocalDifficulty(int p_Difficulty)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            int l_Clamped = p_Difficulty < 0 ? -1 : Math.Max(0, Math.Min(4, p_Difficulty));
            if (LocalDifficulty == l_Clamped)
                return;

            LocalDifficulty = l_Clamped;
            try
            {
                SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyMemberDifficulty, LocalDifficulty.ToString());
            }
            catch { }

            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                if (m_Members.TryGetValue(l_LocalId, out var l_State))
                    l_State.SelectedDifficulty = LocalDifficulty;
            }

            m_LastCheckedLevelId = null;
            UpdateLocalHasSong(true);
            Transport?.SendToAll(EPacketType.ReadyState, BuildLocalReadyPacket(), true);
            OnStateChanged?.Invoke();
        }

        public BeatmapDifficulty GetEffectiveLocalDifficulty()
        {
            var l_RoomDiff = (BeatmapDifficulty)Math.Max(0, Math.Min(4, SelectedSong?.Difficulty ?? (int)BeatmapDifficulty.Normal));
            if (!FreeDifficulty || LocalDifficulty < 0)
                return l_RoomDiff;

            string l_LevelId = SelectedSong?.LevelId ?? string.Empty;
            string l_CharName = SelectedSong?.CharacteristicSerializedName ?? "Standard";
            if (!string.IsNullOrEmpty(l_LevelId)
                && Core.LevelHelper.TryGetBeatmapLevel(l_LevelId, out var l_Level)
                && Core.LevelHelper.TryGetCharacteristic(l_CharName, out var l_CharSO))
            {
                return GetEffectiveLocalDifficulty(l_Level, l_CharSO, l_RoomDiff);
            }

            return (BeatmapDifficulty)Math.Max(0, Math.Min(4, LocalDifficulty));
        }

        public BeatmapDifficulty GetEffectiveLocalDifficulty(BeatmapLevel p_Level, BeatmapCharacteristicSO p_CharSO, BeatmapDifficulty p_RoomDefault)
        {
            if (!FreeDifficulty || LocalDifficulty < 0)
                return p_RoomDefault;

            var l_Preferred = (BeatmapDifficulty)Math.Max(0, Math.Min(4, LocalDifficulty));
            if (p_Level == null || p_CharSO == null)
                return l_Preferred;

            if (Core.LevelHelper.HasDifficulty(p_Level, p_CharSO, l_Preferred))
                return l_Preferred;

            // Clamp to nearest available difficulty for this characteristic
            BeatmapDifficulty l_Best = p_RoomDefault;
            int l_BestDist = int.MaxValue;
            for (int l_D = 0; l_D <= 4; ++l_D)
            {
                var l_Candidate = (BeatmapDifficulty)l_D;
                if (!Core.LevelHelper.HasDifficulty(p_Level, p_CharSO, l_Candidate))
                    continue;

                int l_Dist = Math.Abs(l_D - (int)l_Preferred);
                if (l_Dist < l_BestDist)
                {
                    l_BestDist = l_Dist;
                    l_Best = l_Candidate;
                }
            }

            return l_Best;
        }

        private static bool BeatmapLevelHasAnyDifficulty(BeatmapLevel p_Level, BeatmapCharacteristicSO p_CharSO)
        {
            if (p_Level == null || p_CharSO == null)
                return false;

            for (int l_D = 0; l_D <= 4; ++l_D)
            {
                if (Core.LevelHelper.HasDifficulty(p_Level, p_CharSO, (BeatmapDifficulty)l_D))
                    return true;
            }

            return false;
        }

        public void UpdateLocalHasSong(bool p_Force = false)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            var l_LevelId = SelectedSong.LevelId ?? string.Empty;
            var l_CharName = SelectedSong.CharacteristicSerializedName ?? "Standard";
            int l_Diff = SelectedSong.Difficulty;
            string l_CacheKey = $"{l_LevelId}|{l_CharName}|{l_Diff}|{(FreeDifficulty ? 1 : 0)}|{LocalDifficulty}";

            if (!p_Force && m_LastCheckedLevelId == l_CacheKey && m_LastPublishedHasSong.HasValue && m_LastPublishedHasSong.Value)
                return;

            bool l_Has = false;
            BeatmapLevel l_Level = null;
            BeatmapCharacteristicSO l_CharSO = null;
            bool l_IsCustom = Core.LevelHelper.IsCustomLevelId(l_LevelId);

            if (string.IsNullOrEmpty(l_LevelId))
            {
                l_Has = true;
            }
            else if (Core.LevelHelper.TryGetBeatmapLevel(l_LevelId, out l_Level)
                && Core.LevelHelper.TryGetCharacteristic(l_CharName, out l_CharSO))
            {
                if (FreeDifficulty)
                    l_Has = BeatmapLevelHasAnyDifficulty(l_Level, l_CharSO);
                else
                    l_Has = Core.LevelHelper.HasDifficulty(l_Level, l_CharSO, (BeatmapDifficulty)l_Diff);

                // For non-custom levels (OST / DLC), verify actual DLC entitlement asynchronously
                if (l_Has && !l_IsCustom)
                {
                    bool l_CachedOwned;
                    bool l_HasCached;
                    lock (m_Lock)
                        l_HasCached = m_DlcOwnershipCache.TryGetValue(l_LevelId, out l_CachedOwned);

                    if (l_HasCached)
                        l_Has = l_CachedOwned;
                    else
                        StartAsyncDlcOwnershipCheck(l_LevelId);
                }
            }

            m_LastCheckedLevelId = l_CacheKey;
            LocalHasSong = l_Has;

            RefreshSongRequirements(l_Level, l_CharSO, l_LevelId, l_CharName, l_Diff);

            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            bool l_MissingReqs = LocalHasMissingRequirements;
            lock (m_Lock)
            {
                if (m_Members.TryGetValue(l_LocalId, out var l_State))
                {
                    l_State.HasSong = l_Has;
                    l_State.HasMissingRequirements = l_MissingReqs;
                    l_State.MissingRequirements = new List<string>(LocalMissingRequirements);
                }
            }

            if (m_LastPublishedHasSong != l_Has || m_LastPublishedMissingReqs != l_MissingReqs)
            {
                m_LastPublishedHasSong = l_Has;
                m_LastPublishedMissingReqs = l_MissingReqs;
                SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyHasSong, l_Has ? "1" : "0");
                SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyMemberMissingReqs, l_MissingReqs ? "1" : "0");
                Transport?.SendToAll(EPacketType.ReadyState, BuildLocalReadyPacket(), true);
            }
        }

        private void StartAsyncDlcOwnershipCheck(string p_LevelId)
        {
            if (string.IsNullOrEmpty(p_LevelId))
                return;

            lock (m_Lock)
            {
                if (!m_DlcChecksInFlight.Add(p_LevelId))
                    return;
            }

            Core.MainThreadDispatcher.Enqueue(() =>
            {
                Task<bool> l_Task;
                try
                {
                    l_Task = Core.LevelHelper.OwnsDlcLevelAsync(p_LevelId);
                }
                catch
                {
                    FinishAsyncDlcOwnershipCheck(p_LevelId, false);
                    return;
                }

                if (l_Task == null)
                {
                    FinishAsyncDlcOwnershipCheck(p_LevelId, false);
                    return;
                }

                l_Task.ContinueWith(p_Completed =>
                {
                    bool l_Owned = p_Completed.Status == TaskStatus.RanToCompletion && p_Completed.Result;
                    FinishAsyncDlcOwnershipCheck(p_LevelId, l_Owned);
                }, TaskScheduler.Default);
            });
        }

        private void FinishAsyncDlcOwnershipCheck(string p_LevelId, bool p_Owned)
        {
            lock (m_Lock)
            {
                m_DlcChecksInFlight.Remove(p_LevelId);
                m_DlcOwnershipCache[p_LevelId] = p_Owned;
            }

            Core.MainThreadDispatcher.Enqueue(() =>
            {
                if (!IsInLobby || !string.Equals(SelectedSong?.LevelId, p_LevelId, StringComparison.OrdinalIgnoreCase))
                    return;

                m_LastCheckedLevelId = null;
                UpdateLocalHasSong(true);
                OnStateChanged?.Invoke();
            });
        }

        private void RefreshSongRequirements(BeatmapLevel p_Level, BeatmapCharacteristicSO p_CharSO, string p_LevelId, string p_CharName, int p_RoomDiff)
        {
            var l_AllReqs = new List<string>();
            var l_Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddReq(string p_Req)
            {
                if (string.IsNullOrWhiteSpace(p_Req))
                    return;
                var l_Trim = p_Req.Trim();
                if (l_Seen.Add(l_Trim))
                    l_AllReqs.Add(l_Trim);
            }

            if (string.IsNullOrEmpty(p_LevelId) || !Core.LevelHelper.IsCustomLevelId(p_LevelId))
            {
                CurrentSongRequirements = Array.Empty<string>();
                LocalMissingRequirements = Array.Empty<string>();
                return;
            }

            var l_EffDiff = (p_Level != null && p_CharSO != null)
                ? GetEffectiveLocalDifficulty(p_Level, p_CharSO, (BeatmapDifficulty)Math.Max(0, Math.Min(4, p_RoomDiff)))
                : (BeatmapDifficulty)Math.Max(0, Math.Min(4, p_RoomDiff));

            bool l_CheckedLocally = false;
            if (p_Level != null && p_CharSO != null)
            {
                l_CheckedLocally = true;
                if (Core.LevelHelper.TryGetCustomRequirements(p_Level, p_CharSO, l_EffDiff, out var l_LocalReqs) && l_LocalReqs != null)
                {
                    for (int l_I = 0; l_I < l_LocalReqs.Count; ++l_I)
                        AddReq(l_LocalReqs[l_I]);
                }
            }

            // Include host-declared requirements (useful before local download finishes)
            if (m_HostDeclaredRequirements != null && m_HostDeclaredRequirements.Length > 0)
            {
                for (int l_I = 0; l_I < m_HostDeclaredRequirements.Length; ++l_I)
                    AddReq(m_HostDeclaredRequirements[l_I]);
            }

            // Include BeatSaver cached requirements fallback when map is not installed locally
            string l_BsKey = $"{p_LevelId}|{p_CharName}|{(int)l_EffDiff}";
            if (!l_CheckedLocally)
            {
                string[] l_CachedBsReqs;
                bool l_HasCachedBs;
                lock (m_Lock)
                    l_HasCachedBs = m_BeatSaverReqsCache.TryGetValue(l_BsKey, out l_CachedBsReqs);

                if (l_HasCachedBs && l_CachedBsReqs != null)
                {
                    for (int l_I = 0; l_I < l_CachedBsReqs.Length; ++l_I)
                        AddReq(l_CachedBsReqs[l_I]);
                }
                else
                {
                    RequestBeatSaverRequirementsFallback(p_LevelId, p_CharName, (int)l_EffDiff);
                }
            }

            var l_Missing = new List<string>();
            for (int l_I = 0; l_I < l_AllReqs.Count; ++l_I)
            {
                if (!Core.LevelHelper.HasMappingCapability(l_AllReqs[l_I]))
                    l_Missing.Add(l_AllReqs[l_I]);
            }

            CurrentSongRequirements = l_AllReqs.Count > 0 ? l_AllReqs.ToArray() : Array.Empty<string>();
            LocalMissingRequirements = l_Missing.Count > 0 ? l_Missing.ToArray() : Array.Empty<string>();

            if (IsHost && l_CheckedLocally)
            {
                m_HostDeclaredRequirements = CurrentSongRequirements.ToArray();
                try
                {
                    SteamMatchmaking.SetLobbyData(LobbyId, KeyRequirements, m_HostDeclaredRequirements.Length > 0
                        ? JsonConvert.SerializeObject(m_HostDeclaredRequirements)
                        : string.Empty);
                }
                catch { }
            }
        }

        private void CacheBeatSaverRequirements(string p_LevelId, Core.BeatSaverMapVersion p_Version)
        {
            if (string.IsNullOrEmpty(p_LevelId) || p_Version?.Diffs == null)
                return;

            lock (m_Lock)
            {
                for (int l_I = 0; l_I < p_Version.Diffs.Count; ++l_I)
                {
                    var l_D = p_Version.Diffs[l_I];
                    if (l_D == null)
                        continue;

                    var l_DiffEnum = Core.LevelHelper.ParseDifficulty(l_D.Difficulty ?? string.Empty);
                    string l_Char = Core.LevelHelper.SanitizeCharacteristicName(l_D.Characteristic ?? "Standard");
                    string l_Key = $"{p_LevelId}|{l_Char}|{(int)l_DiffEnum}";

                    var l_Reqs = new List<string>(4);
                    if (l_D.NoodleExtensions)  l_Reqs.Add("Noodle Extensions");
                    if (l_D.MappingExtensions) l_Reqs.Add("Mapping Extensions");
                    if (l_D.Chroma)            l_Reqs.Add("Chroma");
                    if (l_D.Cinema)            l_Reqs.Add("Cinema");

                    m_BeatSaverReqsCache[l_Key] = l_Reqs.ToArray();
                }
            }
        }

        private void RequestBeatSaverRequirementsFallback(string p_LevelId, string p_CharName, int p_Diff)
        {
            if (!TryExtractCustomLevelHash(p_LevelId, out var l_Hash))
                return;

            string l_ReqKey = $"{p_LevelId}|{p_CharName}|{p_Diff}";
            lock (m_Lock)
            {
                if (!m_BeatSaverReqsInFlight.Add(l_Hash))
                    return;
            }

            Core.BeatSaverApiClient.GetMapByHash(l_Hash, (p_Ok, p_MapDetail) =>
            {
                lock (m_Lock)
                    m_BeatSaverReqsInFlight.Remove(l_Hash);

                if (!p_Ok || p_MapDetail == null)
                    return;

                var l_Version = p_MapDetail.Versions?.FirstOrDefault(v => string.Equals(v.Hash, l_Hash, StringComparison.OrdinalIgnoreCase))
                    ?? p_MapDetail.SelectMapVersion();
                if (l_Version == null)
                    return;

                CacheBeatSaverRequirements(p_LevelId, l_Version);
                lock (m_Lock)
                {
                    if (!m_BeatSaverReqsCache.ContainsKey(l_ReqKey))
                        m_BeatSaverReqsCache[l_ReqKey] = Array.Empty<string>();
                }

                Core.MainThreadDispatcher.Enqueue(() =>
                {
                    if (!IsInLobby || !string.Equals(SelectedSong?.LevelId, p_LevelId, StringComparison.OrdinalIgnoreCase))
                        return;

                    m_LastCheckedLevelId = null;
                    UpdateLocalHasSong(true);
                    OnStateChanged?.Invoke();
                });
            });
        }

        public void SetModifiers(RoomModifiers p_Modifiers)
        {
            if (!IsInLobby || !IsHost || p_Modifiers == null)
                return;

            if (IsCountingDown)
                CancelMatchCountdown("Cancelled (lobby changed)");

            Modifiers = p_Modifiers.Clone();
            if (LocalModifiers != null)
                LocalModifiers.SongSpeed = Modifiers.SongSpeed;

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
                FreeDifficulty = FreeDifficulty,
                FreeModifiers = FreeModifiers,
                Requirements = CurrentSongRequirements.ToArray(),
                Modifiers = Modifiers.Clone()
            });

            OnStateChanged?.Invoke();
        }

        public void SetSelectedSong(string p_LevelId, string p_SongName, string p_CharacteristicSerializedName, int p_Difficulty)
        {
            if (!IsInLobby)
                return;

            string l_NewLevelId = p_LevelId ?? string.Empty;
            string l_SongName = p_SongName ?? "Unknown";
            string l_CharName = p_CharacteristicSerializedName ?? "Standard";

            // Non-host suggestions go ONLY to the lobby owner so other clients never apply an unapproved song
            // or cancel an active map download when the host has AllowClientSongSelect disabled.
            if (!IsHost)
            {
                var l_Owner = SteamMatchmaking.GetLobbyOwner(LobbyId);
                if (l_Owner != CSteamID.Nil)
                {
                    Transport?.SendTo(l_Owner, EPacketType.SongSelect, new SongSelectPacket
                    {
                        LevelId = l_NewLevelId,
                        SongName = l_SongName,
                        CharacteristicSerializedName = l_CharName,
                        Difficulty = p_Difficulty,
                        FreeDifficulty = FreeDifficulty,
                        FreeModifiers = FreeModifiers,
                        Requirements = Array.Empty<string>(),
                        Modifiers = null
                    }, true);
                }

                StatusMessage = $"Suggested: {l_SongName}";
                OnStateChanged?.Invoke();
                return;
            }

            bool l_LevelChanged = !string.Equals(SelectedSong?.LevelId ?? string.Empty, l_NewLevelId, StringComparison.OrdinalIgnoreCase);

            if (l_LevelChanged)
                CancelActiveDownload("Cancelled (song changed)");

            if (IsCountingDown)
                CancelMatchCountdown("Cancelled (lobby changed)");

            m_HostDeclaredRequirements = Array.Empty<string>();

            SelectedSong = new SelectedSongInfo
            {
                LevelId = l_NewLevelId,
                SongName = l_SongName,
                CharacteristicSerializedName = l_CharName,
                Difficulty = p_Difficulty
            };

            if (!string.IsNullOrEmpty(l_NewLevelId))
                SMConfig.Instance.RecordRecentSong(l_NewLevelId);

            m_LastCheckedLevelId = null;
            UpdateLocalHasSong(true);

            SteamMatchmaking.SetLobbyData(LobbyId, KeyLevelId, SelectedSong.LevelId);
            SteamMatchmaking.SetLobbyData(LobbyId, KeySongName, SelectedSong.SongName);
            SteamMatchmaking.SetLobbyData(LobbyId, KeyCharacteristic, SelectedSong.CharacteristicSerializedName);
            SteamMatchmaking.SetLobbyData(LobbyId, KeyDifficulty, SelectedSong.Difficulty.ToString());
            SteamMatchmaking.SetLobbyData(LobbyId, KeyFreeDifficulty, FreeDifficulty ? "1" : "0");
            SteamMatchmaking.SetLobbyData(LobbyId, KeyFreeModifiers, FreeModifiers ? "1" : "0");
            SteamMatchmaking.SetLobbyData(LobbyId, KeyRequirements, CurrentSongRequirements.Count > 0
                ? JsonConvert.SerializeObject(CurrentSongRequirements)
                : string.Empty);
            PublishHostDiscoveryMetadata();

            Transport?.SendToAll(EPacketType.SongSelect, new SongSelectPacket
            {
                LevelId = SelectedSong.LevelId,
                SongName = SelectedSong.SongName,
                CharacteristicSerializedName = SelectedSong.CharacteristicSerializedName,
                Difficulty = SelectedSong.Difficulty,
                FreeDifficulty = FreeDifficulty,
                FreeModifiers = FreeModifiers,
                Requirements = CurrentSongRequirements.ToArray(),
                Modifiers = Modifiers.Clone()
            });

            UpdateRichPresence();
            StatusMessage = $"Selected: {SelectedSong.SongName}";
            OnStateChanged?.Invoke();
        }

        public void PlaySoundCue(ESoundCue p_Cue, int p_CountdownSecond = 0)
        {
            if (!SMConfig.Instance.EnableSoundCues)
                return;

            Audio.LobbySoundPlayer.Play(p_Cue, p_CountdownSecond);
        }

        private void PlayCountdownTickSound(int p_SecondsLeft)
            => PlaySoundCue(ESoundCue.CountdownTick, p_SecondsLeft);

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
            PlayCountdownTickSound(p_Seconds);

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

            PlaySoundCue(ESoundCue.CountdownCancel);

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
            if (IsInLobby && SteamAPI.IsSteamRunning())
            {
                float l_Now = UnityEngine.Time.realtimeSinceStartup;
                ulong l_LocalId = SteamUser.GetSteamID().m_SteamID;
                bool l_VersionStateChanged = false;
                List<LobbyMemberState> l_NewlyExpired = null;

                lock (m_Lock)
                {
                    foreach (var l_Kv in m_Members)
                    {
                        var l_M = l_Kv.Value;
                        if (l_Kv.Key == l_LocalId || l_M.ProtocolVersion >= 0 || l_M.VersionMismatchNotified)
                            continue;

                        if (l_M.JoinedLocalTime > 0f && (l_Now - l_M.JoinedLocalTime) >= VersionGraceSeconds)
                        {
                            if (l_NewlyExpired == null)
                                l_NewlyExpired = new List<LobbyMemberState>();
                            l_NewlyExpired.Add(l_M);
                        }
                    }
                }

                if (l_NewlyExpired != null)
                {
                    for (int l_I = 0; l_I < l_NewlyExpired.Count; ++l_I)
                    {
                        if (TryNotifyVersionMismatch(l_NewlyExpired[l_I]))
                            l_VersionStateChanged = true;
                    }
                    if (l_VersionStateChanged)
                        OnStateChanged?.Invoke();
                }

                if (l_Now - m_LastPingSentTime >= 2.0f)
                {
                    m_LastPingSentTime = l_Now;
                    bool l_HasPeers;
                    lock (m_Lock)
                        l_HasPeers = m_Members.Count > 1;

                    if (l_HasPeers)
                    {
                        Transport?.SendToAll(EPacketType.Ping, new PingPacket
                        {
                            SentUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                            IsPong = false
                        }, false);
                    }
                }
            }

            if (m_PendingBarrierMatchId != 0 && IsInLobby && IsHost
                && UnityEngine.Time.realtimeSinceStartup >= m_PendingBarrierDeadline)
            {
                CheckBarrierAndSendGo(m_PendingBarrierMatchId);
            }

            if (m_PendingAudioBarrierMatchId != 0 && IsInLobby && IsHost
                && UnityEngine.Time.realtimeSinceStartup >= m_PendingAudioBarrierDeadline)
            {
                CheckAudioBarrierAndSendGo(m_PendingAudioBarrierMatchId);
            }

            if (m_PendingMatchAwardMatchId != 0 && IsInLobby && IsHost
                && UnityEngine.Time.realtimeSinceStartup >= m_PendingMatchAwardDeadline)
            {
                m_PendingMatchAwardMatchId = 0;
                m_PendingMatchAwardDeadline = 0f;
                TryAwardSessionStatsForCompletedMatch(p_Force: true);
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

                PlaySoundCue(ESoundCue.CountdownGo);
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
                PlayCountdownTickSound(l_Remaining);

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

            CancelActiveDownload("Match started");
            ResetLiveScores();

            long l_MatchId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            CurrentMatchId = l_MatchId;
            ActiveMatchSongName = SelectedSong.SongName ?? "Unknown";
            SMConfig.Instance.RecordRecentSong(SelectedSong.LevelId);
            SkipAudioBarrierForCurrentMatch = false;
            m_ReleasedBarrierMatchId = 0;
            m_ReleasedAudioBarrierMatchId = 0;
            m_PendingMatchAwardMatchId = 0;
            m_PendingMatchAwardDeadline = 0f;

            var l_Packet = new StartSongPacket
            {
                LevelId = SelectedSong.LevelId,
                SongName = SelectedSong.SongName,
                CharacteristicSerializedName = SelectedSong.CharacteristicSerializedName,
                Difficulty = SelectedSong.Difficulty,
                FreeDifficulty = FreeDifficulty,
                FreeModifiers = FreeModifiers,
                StartTimestampUtcMs = l_MatchId,
                Modifiers = Modifiers.Clone()
            };

            m_PendingBarrierMatchId = l_MatchId;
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
                m_ReleasedBarrierMatchId = p_MatchId;
                Transport?.SendToAll(EPacketType.LaunchGo, new LaunchGoPacket { MatchId = p_MatchId }, true);
                OnLaunchGoReceived?.Invoke(p_MatchId);
            }
        }

        public void NotifySceneReady(long p_MatchId)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            long l_MatchId = p_MatchId != 0 ? p_MatchId : CurrentMatchId;
            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            lock (m_Lock)
            {
                if (m_Members.TryGetValue(l_LocalId, out var l_State))
                    l_State.SceneReadyMatchId = l_MatchId;
            }

            if (IsHost)
            {
                if (m_ReleasedAudioBarrierMatchId == l_MatchId && l_MatchId != 0)
                {
                    OnAudioStartGoReceived?.Invoke(l_MatchId, 0);
                    return;
                }

                if (m_PendingAudioBarrierMatchId != l_MatchId)
                {
                    m_PendingAudioBarrierMatchId = l_MatchId;
                    m_PendingAudioBarrierDeadline = UnityEngine.Time.realtimeSinceStartup + 3.5f;
                }

                CheckAudioBarrierAndSendGo(l_MatchId);
            }
            else
            {
                var l_HostId = SteamMatchmaking.GetLobbyOwner(LobbyId);
                Transport?.SendTo(l_HostId, EPacketType.SceneReady, new SceneReadyPacket { MatchId = l_MatchId }, true);
            }
        }

        private void CheckAudioBarrierAndSendGo(long p_MatchId)
        {
            if (!IsHost || m_PendingAudioBarrierMatchId != p_MatchId)
                return;

            bool l_AllReady;
            int l_MaxHalfRttMs = 0;
            int l_PeerCount = 0;
            ulong l_LocalId = SteamUser.GetSteamID().m_SteamID;

            lock (m_Lock)
            {
                var l_Participants = m_Members.Values
                    .Where(m => m.HasSong && !m.Failed && !m.Quit && (m.InGame || m.LoadedMatchId == p_MatchId || m.SteamId.m_SteamID == l_LocalId))
                    .ToList();

                l_AllReady = l_Participants.All(m => m.SceneReadyMatchId == p_MatchId);

                foreach (var l_M in l_Participants)
                {
                    if (l_M.SteamId.m_SteamID == l_LocalId)
                        continue;
                    l_PeerCount++;
                    int l_Half = l_M.PingMs > 0 ? l_M.PingMs / 2 : 40;
                    if (l_Half > l_MaxHalfRttMs)
                        l_MaxHalfRttMs = l_Half;
                }
            }

            if (l_AllReady || UnityEngine.Time.realtimeSinceStartup >= m_PendingAudioBarrierDeadline)
            {
                m_PendingAudioBarrierMatchId = 0;
                m_PendingAudioBarrierDeadline = 0f;
                m_ReleasedAudioBarrierMatchId = p_MatchId;

                int l_DelayMs = l_PeerCount > 0 ? Math.Min(350, l_MaxHalfRttMs + 100) : 0;
                Transport?.SendToAll(EPacketType.AudioStartGo, new AudioStartGoPacket
                {
                    MatchId = p_MatchId,
                    DelayMs = l_DelayMs
                }, true);

                OnAudioStartGoReceived?.Invoke(p_MatchId, l_DelayMs);
            }
        }

        public void SendSongTimeSync(float p_SongTime, float p_TimeScale)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            int l_Written = BinaryPacketCodec.WriteSongTimeSync(p_SongTime, p_TimeScale, m_SongTimeSendBuf);
            if (l_Written > 0)
                Transport?.SendBinaryToAll(m_SongTimeSendBuf, l_Written, false);
        }

        internal void ClearSkipAudioBarrierForCurrentMatch()
            => SkipAudioBarrierForCurrentMatch = false;

        public void BroadcastStartForNativeSolo(BeatmapLevel p_Level, BeatmapKey p_Key, GameplayModifiers p_Modifiers = null)
        {
            if (!IsInLobby || !IsHost || p_Level == null)
                return;

            CancelActiveDownload("Match started");

            var l_CharName = p_Key.characteristic.SerializedName();
            int l_Diff = (int)p_Key.difficulty;

            if (p_Modifiers != null)
            {
                Modifiers = RoomModifiers.FromGameplayModifiers(p_Modifiers);
                try { SteamMatchmaking.SetLobbyData(LobbyId, KeyModifiers, JsonConvert.SerializeObject(Modifiers)); } catch { }
            }

            if (SelectedSong.LevelId != p_Level.levelID
                || SelectedSong.CharacteristicSerializedName != l_CharName
                || SelectedSong.Difficulty != l_Diff)
            {
                SetSelectedSong(p_Level.levelID, p_Level.songName, l_CharName, l_Diff);
            }

            ResetLiveScores();
            long l_MatchId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            CurrentMatchId = l_MatchId;
            ActiveMatchSongName = p_Level.songName ?? "Unknown";
            SkipAudioBarrierForCurrentMatch = true;
            m_ReleasedBarrierMatchId = 0;
            m_ReleasedAudioBarrierMatchId = 0;
            m_PendingMatchAwardMatchId = 0;
            m_PendingMatchAwardDeadline = 0f;

            var l_Packet = new StartSongPacket
            {
                LevelId = p_Level.levelID,
                SongName = p_Level.songName,
                CharacteristicSerializedName = l_CharName,
                Difficulty = l_Diff,
                FreeDifficulty = FreeDifficulty,
                FreeModifiers = FreeModifiers,
                StartTimestampUtcMs = l_MatchId,
                Modifiers = Modifiers.Clone(),
                SkipBarrier = true
            };

            Transport?.SendToAll(EPacketType.StartSong, l_Packet, true);
            StatusMessage = $"Playing {p_Level.songName}";
            OnStateChanged?.Invoke();
        }

        public void UpdateLocalScore(int p_Score, int p_Combo, float p_Accuracy, int p_Misses, bool p_FullCombo, bool p_Failed, bool p_Finished = false, bool p_ForceReliable = false)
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
                    if (p_Finished)
                        l_State.Finished = true;
                }
            }

            bool l_Reliable = p_ForceReliable || p_Failed || p_Finished;
            int l_Len = BinaryPacketCodec.WriteScoreUpdate(p_Score, p_Combo, p_Accuracy, p_Misses, p_FullCombo, p_Failed, p_Finished, m_ScoreSendBuf);
            if (l_Len > 0)
                Transport?.SendBinaryToAll(m_ScoreSendBuf, l_Len, l_Reliable);

            OnScoreChanged?.Invoke();
        }

        public void NotifySongFinished(int p_FinalScore, int p_MaxCombo, float p_Accuracy, int p_Misses, bool p_FullCombo, bool p_Cleared, bool p_Quit = false)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            bool l_Failed = !p_Cleared && !p_Quit;

            lock (m_Lock)
            {
                if (m_Members.TryGetValue(l_LocalId, out var l_State))
                {
                    l_State.LiveScore = p_FinalScore;
                    l_State.LiveCombo = p_MaxCombo;
                    l_State.LiveAccuracy = p_Accuracy;
                    l_State.LiveMisses = p_Misses;
                    l_State.FullCombo = p_FullCombo;
                    l_State.Failed = l_Failed;
                    l_State.Quit = p_Quit;
                    l_State.IsPaused = false;
                    l_State.Finished = true;
                }
            }

            // Send final score reliably on Channel 1 as well so Finished/Failed state is guaranteed
            int l_Len = BinaryPacketCodec.WriteScoreUpdate(p_FinalScore, p_MaxCombo, p_Accuracy, p_Misses, p_FullCombo, l_Failed, true, m_ScoreSendBuf);
            if (l_Len > 0)
                Transport?.SendBinaryToAll(m_ScoreSendBuf, l_Len, true);

            Transport?.SendToAll(EPacketType.SongFinished, new SongFinishedPacket
            {
                FinalScore = p_FinalScore,
                MaxCombo = p_MaxCombo,
                Accuracy = p_Accuracy,
                Misses = p_Misses,
                FullCombo = p_FullCombo,
                Cleared = p_Cleared,
                Quit = p_Quit
            }, true);

            SnapshotLastMatchResults();
            TryAwardSessionStatsForCompletedMatch();
            OnStateChanged?.Invoke();
        }

        private void SnapshotLastMatchResults()
        {
            lock (m_Lock)
                SnapshotLastMatchResultsLocked();
        }

        private void SnapshotLastMatchResultsLocked()
        {
            var l_SongName = !string.IsNullOrEmpty(ActiveMatchSongName)
                ? ActiveMatchSongName
                : (SelectedSong?.SongName ?? "Unknown");

            m_LastMatchResults.Clear();
            foreach (var l_M in m_Members.Values.Where(m => m.Finished || m.LiveScore > 0 || m.Failed || m.Quit))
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
                    Quit = l_M.Quit,
                    Finished = l_M.Finished
                });
            }
        }

        internal static void ApplyMatchResultsToSessionStats(
            Dictionary<ulong, SessionPlayerStats> p_SessionStats,
            List<MatchResultEntry> p_Results)
        {
            if (p_SessionStats == null || p_Results == null || p_Results.Count == 0)
                return;

            var l_OrderedResults = p_Results
                .OrderByDescending(r => r.FinalScore)
                .ToList();

            int l_PlacementRank = 0;
            for (int l_I = 0; l_I < l_OrderedResults.Count; ++l_I)
            {
                var l_R = l_OrderedResults[l_I];
                if (!p_SessionStats.TryGetValue(l_R.SteamId, out var l_Stat))
                {
                    l_Stat = new SessionPlayerStats
                    {
                        SteamId = l_R.SteamId,
                        Name = l_R.Name
                    };
                    p_SessionStats[l_R.SteamId] = l_Stat;
                }

                if (!string.IsNullOrEmpty(l_R.Name))
                    l_Stat.Name = l_R.Name;

                l_Stat.MatchesPlayed++;
                l_Stat.TotalScore += Math.Max(0, l_R.FinalScore);
                l_Stat.AccuracySum += l_R.Accuracy;
                l_Stat.AvgAccuracy = l_Stat.MatchesPlayed > 0 ? l_Stat.AccuracySum / l_Stat.MatchesPlayed : 0f;
                if (l_R.MaxCombo > l_Stat.BestCombo)
                    l_Stat.BestCombo = l_R.MaxCombo;

                if (l_R.FullCombo && !l_R.Failed && !l_R.Quit)
                {
                    l_Stat.FullCombos++;
                    l_Stat.Points += 1;
                }

                if (!l_R.Quit && l_R.FinalScore > 0)
                {
                    if (l_PlacementRank == 0)
                    {
                        l_Stat.Wins++;
                        l_Stat.Points += 3;
                    }
                    else if (l_PlacementRank == 1)
                    {
                        l_Stat.Points += 2;
                    }
                    else if (l_PlacementRank == 2)
                    {
                        l_Stat.Points += 1;
                    }
                    l_PlacementRank++;
                }
            }
        }

        private void TryAwardSessionStatsForCompletedMatch(bool p_Force = false)
        {
            if (!IsInLobby || !IsHost || CurrentMatchId == 0 || m_LastAwardedSessionMatchId == CurrentMatchId)
                return;

            lock (m_Lock)
            {
                if (m_Members.Values.Any(m => m.InGame))
                {
                    m_PendingMatchAwardMatchId = 0;
                    m_PendingMatchAwardDeadline = 0f;
                    return;
                }

                // Wait briefly if any match participant left InGame before their SongFinished packet arrived
                // (e.g. legacy v1.6.0 peer or P2P race), with a 1.5s fallback in Tick().
                bool l_WaitingForFinisher = !p_Force && m_Members.Values.Any(m =>
                    !m.Finished && (m.LoadedMatchId == CurrentMatchId || m.SceneReadyMatchId == CurrentMatchId));
                if (l_WaitingForFinisher)
                {
                    if (m_PendingMatchAwardMatchId != CurrentMatchId)
                    {
                        m_PendingMatchAwardMatchId = CurrentMatchId;
                        m_PendingMatchAwardDeadline = UnityEngine.Time.realtimeSinceStartup + 1.5f;
                    }
                    return;
                }

                m_PendingMatchAwardMatchId = 0;
                m_PendingMatchAwardDeadline = 0f;

                SnapshotLastMatchResultsLocked();

                if (m_LastMatchResults.Count == 0 || !m_LastMatchResults.Any(r => r.Finished || r.Failed || r.Quit))
                    return;

                m_LastAwardedSessionMatchId = CurrentMatchId;
                ApplyMatchResultsToSessionStats(m_SessionStats, m_LastMatchResults);
            }

            var l_Standings = GetSessionStandingsSnapshot();
            Transport?.SendToAll(EPacketType.SessionStandings, new SessionStandingsPacket
            {
                LastAwardedMatchId = m_LastAwardedSessionMatchId,
                Standings = l_Standings
            }, true);

            OnSessionStatsChanged?.Invoke();
        }

        public void SendAvatarPose(AvatarPosePacket p_Pose)
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning() || p_Pose == null)
                return;

            int l_Len = BinaryPacketCodec.WriteAvatarPose(p_Pose, m_PoseSendBuf);
            if (l_Len > 0)
                Transport?.SendBinaryToAll(m_PoseSendBuf, l_Len, false);
        }

        public void HandleBinaryPacket(CSteamID p_Sender, byte[] p_Data, int p_Length)
        {
            if (p_Data == null || p_Length <= 0 || p_Length > p_Data.Length)
                return;

            try
            {
                switch (p_Data[0])
                {
                    case BinaryPacketCodec.TagAvatarPose:
                        {
                            if (BinaryPacketCodec.TryReadAvatarPose(p_Data, p_Length, m_RecvPoseScratch))
                                OnAvatarPoseReceived?.Invoke(p_Sender, m_RecvPoseScratch);
                            break;
                        }

                    case BinaryPacketCodec.TagScoreUpdate:
                        {
                            if (!BinaryPacketCodec.TryReadScoreUpdate(
                                p_Data, p_Length,
                                out var l_Score, out var l_Combo, out var l_Accuracy,
                                out var l_Misses, out var l_FullCombo, out var l_Failed, out var l_Finished))
                            {
                                break;
                            }

                            LobbyMemberState l_Updated = null;
                            int l_MissDelta = 0;
                            lock (m_Lock)
                            {
                                if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State))
                                {
                                    l_MissDelta = Math.Max(0, l_Misses - l_State.LiveMisses);
                                    l_State.LiveScore = l_Score;
                                    l_State.LiveCombo = l_Combo;
                                    l_State.LiveAccuracy = l_Accuracy;
                                    l_State.LiveMisses = l_Misses;
                                    l_State.FullCombo = l_FullCombo;
                                    l_State.Failed = l_Failed;
                                    if (l_Finished)
                                        l_State.Finished = true;
                                    l_State.LastPacketTime = UnityEngine.Time.realtimeSinceStartup;
                                    l_Updated = l_State;
                                }
                            }

                            OnScoreChanged?.Invoke();
                            if (l_Updated != null)
                                OnRemotePlayerScoreUpdated?.Invoke(l_Updated, l_MissDelta);
                            break;
                        }

                    case BinaryPacketCodec.TagSongTimeSync:
                        {
                            if (!BinaryPacketCodec.TryReadSongTimeSync(p_Data, p_Length, out var l_SongTime, out var l_TimeScale))
                                break;

                            if (float.IsNaN(l_SongTime) || float.IsInfinity(l_SongTime) || l_SongTime < 0f)
                                break;
                            if (float.IsNaN(l_TimeScale) || float.IsInfinity(l_TimeScale) || l_TimeScale <= 0.05f || l_TimeScale > 4.0f)
                                l_TimeScale = 1.0f;

                            float l_Now = UnityEngine.Time.realtimeSinceStartup;
                            lock (m_Lock)
                            {
                                if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State))
                                {
                                    l_State.LastSongTime = l_SongTime;
                                    l_State.LastSongTimeLocalRxTime = l_Now;
                                    l_State.SongTimeScale = l_TimeScale;
                                    l_State.LastPacketTime = l_Now;
                                }
                            }

                            OnSongTimeSyncReceived?.Invoke(p_Sender, l_SongTime, l_TimeScale);
                            break;
                        }
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error("[SteamLobbyManager.HandleBinaryPacket] Error:");
                Logger.Instance?.Error(l_Ex);
            }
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
                            bool l_ReadyChanged = false;
                            bool l_LeftGame = false;
                            LobbyMemberState l_NotifyMember = null;
                            lock (m_Lock)
                            {
                                if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State))
                                {
                                    l_ReadyChanged = l_State.IsReady != l_Pkt.Ready;
                                    l_LeftGame = l_State.InGame && !l_Pkt.InGame;
                                    l_State.IsReady = l_Pkt.Ready;
                                    l_State.HasSong = l_Pkt.HasSong;
                                    l_State.InGame = l_Pkt.InGame;
                                    l_State.SelectedDifficulty = l_Pkt.SelectedDifficulty;
                                    l_State.HasMissingRequirements = l_Pkt.HasMissingRequirements;
                                    l_State.MissingRequirements = l_Pkt.MissingRequirements != null
                                        ? new List<string>(l_Pkt.MissingRequirements)
                                        : new List<string>();
                                    l_State.ProtocolVersion = l_Pkt.ProtocolVersion;
                                    if (!string.IsNullOrEmpty(l_Pkt.ModVersion))
                                        l_State.ModVersion = l_Pkt.ModVersion;
                                    if (!l_Pkt.InGame)
                                    {
                                        l_State.IsPaused = false;
                                    }
                                    float l_Now = UnityEngine.Time.realtimeSinceStartup;
                                    l_State.LastPacketTime = l_Now;
                                    l_State.LastP2PReadyStateTime = l_Now;
                                    l_NotifyMember = l_State;
                                }
                            }
                            if (l_NotifyMember != null)
                                TryNotifyVersionMismatch(l_NotifyMember);
                            if (l_ReadyChanged)
                                PlaySoundCue(ESoundCue.ReadyChanged);
                            if (l_LeftGame)
                                TryAwardSessionStatsForCompletedMatch();
                            PublishHostDiscoveryMetadata();
                            UpdateRichPresence();
                            OnStateChanged?.Invoke();
                            if (IsHost && IsCountingDown && !l_Pkt.Ready)
                                CancelMatchCountdown("Cancelled (player unready)");
                            break;
                        }

                    case EPacketType.Ping:
                        {
                            var l_Pkt = JsonConvert.DeserializeObject<PingPacket>(p_Envelope.Payload);
                            if (l_Pkt == null)
                                break;

                            if (!l_Pkt.IsPong)
                            {
                                Transport?.SendTo(p_Sender, EPacketType.Ping, new PingPacket
                                {
                                    SentUtcMs = l_Pkt.SentUtcMs,
                                    IsPong = true
                                }, false);
                            }
                            else
                            {
                                long l_NowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                                int l_Rtt = (int)Math.Max(0, Math.Min(9999, l_NowMs - l_Pkt.SentUtcMs));
                                lock (m_Lock)
                                {
                                    if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State))
                                    {
                                        l_State.PingMs = l_State.PingMs < 0
                                            ? l_Rtt
                                            : (int)Math.Round(l_State.PingMs * 0.7 + l_Rtt * 0.3);
                                        l_State.LastPacketTime = UnityEngine.Time.realtimeSinceStartup;
                                    }
                                }
                                OnScoreChanged?.Invoke();
                            }
                            break;
                        }

                    case EPacketType.SongSelect:
                        {
                            var l_Pkt = JsonConvert.DeserializeObject<SongSelectPacket>(p_Envelope.Payload);
                            if (l_Pkt == null)
                                break;

                            var l_Owner = SteamMatchmaking.GetLobbyOwner(LobbyId);
                            bool l_FromHost = p_Sender == l_Owner;

                            // Non-host clients only accept authoritative SongSelect packets from the lobby owner.
                            if (!IsHost && !l_FromHost)
                                break;

                            if (!l_FromHost && IsHost && !AllowClientSongSelect)
                            {
                                Transport?.SendTo(p_Sender, EPacketType.SongSelect, new SongSelectPacket
                                {
                                    LevelId = SelectedSong?.LevelId ?? string.Empty,
                                    SongName = SelectedSong?.SongName ?? "No song selected",
                                    CharacteristicSerializedName = SelectedSong?.CharacteristicSerializedName ?? "Standard",
                                    Difficulty = SelectedSong?.Difficulty ?? (int)BeatmapDifficulty.Normal,
                                    FreeDifficulty = FreeDifficulty,
                                    FreeModifiers = FreeModifiers,
                                    Requirements = CurrentSongRequirements.ToArray(),
                                    Modifiers = Modifiers?.Clone()
                                }, true);
                                break;
                            }

                            string l_NewLevelId = l_Pkt.LevelId ?? string.Empty;
                            if (!l_FromHost && string.IsNullOrWhiteSpace(l_NewLevelId))
                                break;

                            if (!string.Equals(SelectedSong?.LevelId ?? string.Empty, l_NewLevelId, StringComparison.OrdinalIgnoreCase))
                                CancelActiveDownload("Cancelled (song changed)");

                            if (IsHost && IsCountingDown)
                                CancelMatchCountdown("Cancelled (song changed)");

                            SelectedSong = new SelectedSongInfo
                            {
                                LevelId = l_NewLevelId,
                                SongName = string.IsNullOrEmpty(l_Pkt.SongName) ? (string.IsNullOrEmpty(l_NewLevelId) ? "No song selected" : l_NewLevelId) : l_Pkt.SongName,
                                CharacteristicSerializedName = string.IsNullOrEmpty(l_Pkt.CharacteristicSerializedName) ? "Standard" : l_Pkt.CharacteristicSerializedName,
                                Difficulty = l_Pkt.Difficulty
                            };

                            if (!IsHost && l_FromHost)
                            {
                                if (l_Pkt.Modifiers != null)
                                {
                                    Modifiers = l_Pkt.Modifiers;
                                    if (LocalModifiers != null)
                                        LocalModifiers.SongSpeed = Modifiers.SongSpeed;
                                }
                                FreeDifficulty = l_Pkt.FreeDifficulty;
                                if (!FreeModifiers && l_Pkt.FreeModifiers && Modifiers != null)
                                    LocalModifiers = Modifiers.Clone();
                                FreeModifiers = l_Pkt.FreeModifiers;
                            }

                            m_HostDeclaredRequirements = l_Pkt.Requirements ?? Array.Empty<string>();
                            m_LastCheckedLevelId = null;
                            UpdateLocalHasSong(true);

                            if (IsHost)
                            {
                                SteamMatchmaking.SetLobbyData(LobbyId, KeyLevelId, SelectedSong.LevelId);
                                SteamMatchmaking.SetLobbyData(LobbyId, KeySongName, SelectedSong.SongName);
                                SteamMatchmaking.SetLobbyData(LobbyId, KeyCharacteristic, SelectedSong.CharacteristicSerializedName);
                                SteamMatchmaking.SetLobbyData(LobbyId, KeyDifficulty, SelectedSong.Difficulty.ToString());
                                SteamMatchmaking.SetLobbyData(LobbyId, KeyFreeDifficulty, FreeDifficulty ? "1" : "0");
                                SteamMatchmaking.SetLobbyData(LobbyId, KeyFreeModifiers, FreeModifiers ? "1" : "0");
                                SteamMatchmaking.SetLobbyData(LobbyId, KeyRequirements, CurrentSongRequirements.Count > 0
                                    ? JsonConvert.SerializeObject(CurrentSongRequirements)
                                    : string.Empty);
                                PublishHostDiscoveryMetadata();

                                // Re-broadcast host-authoritative selection so all clients (including the suggester) apply it.
                                if (!l_FromHost)
                                {
                                    Transport?.SendToAll(EPacketType.SongSelect, new SongSelectPacket
                                    {
                                        LevelId = SelectedSong.LevelId,
                                        SongName = SelectedSong.SongName,
                                        CharacteristicSerializedName = SelectedSong.CharacteristicSerializedName,
                                        Difficulty = SelectedSong.Difficulty,
                                        FreeDifficulty = FreeDifficulty,
                                        FreeModifiers = FreeModifiers,
                                        Requirements = CurrentSongRequirements.ToArray(),
                                        Modifiers = Modifiers?.Clone()
                                    }, true);
                                }
                            }

                            UpdateRichPresence();
                            var l_SenderName = SteamFriends.GetFriendPersonaName(p_Sender);
                            StatusMessage = $"{l_SenderName} selected: {SelectedSong.SongName}";
                            OnStateChanged?.Invoke();
                            break;
                        }

                    case EPacketType.StartSong:
                        {
                            // Only accept StartSong from the current lobby owner
                            if (!IsInLobby || p_Sender != SteamMatchmaking.GetLobbyOwner(LobbyId))
                                break;

                            var l_Pkt = JsonConvert.DeserializeObject<StartSongPacket>(p_Envelope.Payload);
                            if (l_Pkt == null)
                                break;

                            CancelActiveDownload("Match started");
                            IsCountingDown = false;
                            CountdownSecondsLeft = 0;
                            CurrentMatchId = l_Pkt.StartTimestampUtcMs;
                            ActiveMatchSongName = string.IsNullOrEmpty(l_Pkt.SongName) ? (l_Pkt.LevelId ?? "Unknown") : l_Pkt.SongName;
                            SkipAudioBarrierForCurrentMatch = l_Pkt.SkipBarrier;
                            m_ReleasedAudioBarrierMatchId = 0;

                            if (!IsHost)
                            {
                                if (l_Pkt.Modifiers != null)
                                {
                                    Modifiers = l_Pkt.Modifiers.Clone();
                                    if (LocalModifiers != null)
                                        LocalModifiers.SongSpeed = Modifiers.SongSpeed;
                                }
                                FreeDifficulty = l_Pkt.FreeDifficulty;
                                FreeModifiers = l_Pkt.FreeModifiers;
                            }

                            if (!IsHost || string.IsNullOrEmpty(SelectedSong.LevelId))
                            {
                                SelectedSong = new SelectedSongInfo
                                {
                                    LevelId = l_Pkt.LevelId ?? string.Empty,
                                    SongName = ActiveMatchSongName,
                                    CharacteristicSerializedName = string.IsNullOrEmpty(l_Pkt.CharacteristicSerializedName) ? "Standard" : l_Pkt.CharacteristicSerializedName,
                                    Difficulty = l_Pkt.Difficulty
                                };
                            }

                            m_PendingMatchAwardMatchId = 0;
                            m_PendingMatchAwardDeadline = 0f;
                            ResetLiveScores();
                            StatusMessage = $"Starting {l_Pkt.SongName}...";
                            PlaySoundCue(ESoundCue.CountdownGo);
                            OnStateChanged?.Invoke();
                            OnStartSongReceived?.Invoke(l_Pkt);
                            break;
                        }

                    case EPacketType.ScoreUpdate:
                        {
                            var l_Pkt = JsonConvert.DeserializeObject<ScoreUpdatePacket>(p_Envelope.Payload);
                            if (l_Pkt == null)
                                break;

                            LobbyMemberState l_Updated = null;
                            int l_MissDelta = 0;
                            lock (m_Lock)
                            {
                                if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State))
                                {
                                    l_MissDelta = Math.Max(0, l_Pkt.Misses - l_State.LiveMisses);
                                    l_State.LiveScore = l_Pkt.Score;
                                    l_State.LiveCombo = l_Pkt.Combo;
                                    l_State.LiveAccuracy = l_Pkt.Accuracy;
                                    l_State.LiveMisses = l_Pkt.Misses;
                                    l_State.FullCombo = l_Pkt.FullCombo;
                                    l_State.Failed = l_Pkt.Failed;
                                    if (l_Pkt.Finished)
                                        l_State.Finished = true;
                                    l_State.LastPacketTime = UnityEngine.Time.realtimeSinceStartup;
                                    l_Updated = l_State;
                                }
                            }
                            OnScoreChanged?.Invoke();
                            if (l_Updated != null)
                                OnRemotePlayerScoreUpdated?.Invoke(l_Updated, l_MissDelta);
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
                                    l_State.Failed = !l_Pkt.Cleared && !l_Pkt.Quit;
                                    l_State.Quit = l_Pkt.Quit;
                                    l_State.IsPaused = false;
                                    l_State.Finished = true;
                                    l_State.InGame = false;
                                    float l_Now = UnityEngine.Time.realtimeSinceStartup;
                                    l_State.LastPacketTime = l_Now;
                                    l_State.LastP2PReadyStateTime = l_Now;
                                }
                            }
                            SnapshotLastMatchResults();
                            TryAwardSessionStatsForCompletedMatch();
                            PublishHostDiscoveryMetadata();
                            UpdateRichPresence();
                            OnStateChanged?.Invoke();
                            break;
                        }

                    case EPacketType.Countdown:
                        {
                            if (!IsHost && p_Sender == SteamMatchmaking.GetLobbyOwner(LobbyId))
                            {
                                var l_Pkt = JsonConvert.DeserializeObject<CountdownPacket>(p_Envelope.Payload);
                                if (l_Pkt != null)
                                {
                                    bool l_WasCounting = IsCountingDown;
                                    IsCountingDown = l_Pkt.Active && l_Pkt.SecondsLeft > 0;
                                    CountdownSecondsLeft = l_Pkt.Active ? l_Pkt.SecondsLeft : 0;
                                    StatusMessage = l_Pkt.Active
                                        ? $"Host starting in {l_Pkt.SecondsLeft}..."
                                        : (string.IsNullOrEmpty(l_Pkt.Reason) ? "Start cancelled" : l_Pkt.Reason);
                                    if (l_Pkt.Active && l_Pkt.SecondsLeft > 0)
                                        PlayCountdownTickSound(l_Pkt.SecondsLeft);
                                    else if (!l_Pkt.Active && l_WasCounting)
                                        PlaySoundCue(ESoundCue.CountdownCancel);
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
                                    if (m_PendingBarrierMatchId == 0
                                        && l_Pkt.MatchId != 0
                                        && (m_ReleasedBarrierMatchId == l_Pkt.MatchId || (LocalInGame && l_Pkt.MatchId == CurrentMatchId)))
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
                            if (!IsHost && p_Sender == SteamMatchmaking.GetLobbyOwner(LobbyId))
                            {
                                var l_Pkt = JsonConvert.DeserializeObject<LaunchGoPacket>(p_Envelope.Payload);
                                if (l_Pkt != null)
                                    OnLaunchGoReceived?.Invoke(l_Pkt.MatchId);
                            }
                            break;
                        }

                    case EPacketType.SceneReady:
                        {
                            if (IsHost)
                            {
                                var l_Pkt = JsonConvert.DeserializeObject<SceneReadyPacket>(p_Envelope.Payload);
                                if (l_Pkt != null)
                                {
                                    lock (m_Lock)
                                    {
                                        if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State))
                                            l_State.SceneReadyMatchId = l_Pkt.MatchId;
                                    }

                                    if (m_PendingAudioBarrierMatchId == 0 && m_ReleasedAudioBarrierMatchId == l_Pkt.MatchId && l_Pkt.MatchId != 0)
                                    {
                                        Transport?.SendTo(p_Sender, EPacketType.AudioStartGo, new AudioStartGoPacket
                                        {
                                            MatchId = l_Pkt.MatchId,
                                            DelayMs = 0
                                        }, true);
                                    }
                                    else
                                    {
                                        if (m_PendingAudioBarrierMatchId == 0 && l_Pkt.MatchId != 0)
                                        {
                                            m_PendingAudioBarrierMatchId = l_Pkt.MatchId;
                                            m_PendingAudioBarrierDeadline = UnityEngine.Time.realtimeSinceStartup + 3.5f;
                                        }
                                        CheckAudioBarrierAndSendGo(l_Pkt.MatchId);
                                    }
                                }
                            }
                            break;
                        }

                    case EPacketType.AudioStartGo:
                        {
                            if (!IsHost && p_Sender == SteamMatchmaking.GetLobbyOwner(LobbyId))
                            {
                                var l_Pkt = JsonConvert.DeserializeObject<AudioStartGoPacket>(p_Envelope.Payload);
                                if (l_Pkt != null)
                                    OnAudioStartGoReceived?.Invoke(l_Pkt.MatchId, l_Pkt.DelayMs);
                            }
                            break;
                        }

                    case EPacketType.SpectateSyncRequest:
                        {
                            var l_Req = JsonConvert.DeserializeObject<SpectateSyncRequestPacket>(p_Envelope.Payload)
                                ?? new SpectateSyncRequestPacket();

                            SpectateSyncResponsePacket l_Resp = null;
                            try
                            {
                                l_Resp = OnBuildSpectateSyncResponse?.Invoke(l_Req);
                            }
                            catch (Exception l_Ex)
                            {
                                Logger.Instance?.Warning($"[SteamLobbyManager] BuildSpectateSyncResponse failed: {l_Ex.Message}");
                            }

                            if (l_Resp == null)
                            {
                                l_Resp = new SpectateSyncResponsePacket
                                {
                                    Accepted = false,
                                    RejectReason = "No active match to spectate"
                                };
                            }

                            Transport?.SendTo(p_Sender, EPacketType.SpectateSyncResponse, l_Resp, true);
                            break;
                        }

                    case EPacketType.SpectateSyncResponse:
                        {
                            var l_Resp = JsonConvert.DeserializeObject<SpectateSyncResponsePacket>(p_Envelope.Payload);
                            if (l_Resp == null)
                                break;

                            if (!l_Resp.Accepted)
                            {
                                StatusMessage = string.IsNullOrEmpty(l_Resp.RejectReason)
                                    ? "Cannot spectate match right now"
                                    : l_Resp.RejectReason;
                                OnStateChanged?.Invoke();
                            }
                            else
                            {
                                OnSpectateSyncResponseReceived?.Invoke(l_Resp);
                            }
                            break;
                        }

                    case EPacketType.SessionStandings:
                        {
                            if (!IsInLobby || p_Sender != SteamMatchmaking.GetLobbyOwner(LobbyId))
                                break;

                            var l_Pkt = JsonConvert.DeserializeObject<SessionStandingsPacket>(p_Envelope.Payload);
                            if (l_Pkt == null)
                                break;

                            lock (m_Lock)
                            {
                                m_SessionStats.Clear();
                                if (l_Pkt.Standings != null)
                                {
                                    for (int l_I = 0; l_I < l_Pkt.Standings.Count; ++l_I)
                                    {
                                        var l_S = l_Pkt.Standings[l_I];
                                        if (l_S != null && l_S.SteamId != 0)
                                            m_SessionStats[l_S.SteamId] = l_S.Clone();
                                    }
                                }
                            }

                            m_LastAwardedSessionMatchId = l_Pkt.LastAwardedMatchId;
                            OnSessionStatsChanged?.Invoke();
                            OnStateChanged?.Invoke();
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
                                    PlaySoundCue(ESoundCue.StartRequest);
                                    OnStartRequested?.Invoke(l_SenderName, l_Song);
                                }
                            }
                            break;
                        }

                    case EPacketType.PlayerPause:
                        {
                            var l_Pkt = JsonConvert.DeserializeObject<PlayerPausePacket>(p_Envelope.Payload);
                            if (l_Pkt == null)
                                break;

                            lock (m_Lock)
                            {
                                if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State))
                                {
                                    l_State.IsPaused = l_Pkt.Paused;
                                    l_State.LastPacketTime = UnityEngine.Time.realtimeSinceStartup;
                                }
                            }
                            OnScoreChanged?.Invoke();
                            OnStateChanged?.Invoke();
                            break;
                        }

                    case EPacketType.ChatMessage:
                        {
                            var l_Pkt = JsonConvert.DeserializeObject<ChatMessagePacket>(p_Envelope.Payload);
                            if (l_Pkt == null || string.IsNullOrWhiteSpace(l_Pkt.Text))
                                break;

                            string l_SenderName = l_Pkt.SenderName;
                            lock (m_Lock)
                            {
                                if (m_Members.TryGetValue(p_Sender.m_SteamID, out var l_State))
                                {
                                    if (!string.IsNullOrEmpty(l_State.Name))
                                        l_SenderName = l_State.Name;
                                    l_State.LastPacketTime = UnityEngine.Time.realtimeSinceStartup;
                                }
                            }
                            if (string.IsNullOrEmpty(l_SenderName))
                                l_SenderName = SteamFriends.GetFriendPersonaName(p_Sender);

                            string l_Text = l_Pkt.Text.Trim();
                            if (l_Text.Length > 200)
                                l_Text = l_Text.Substring(0, 200);

                            AppendChatMessage($"[{DateTime.Now:HH:mm}] {l_SenderName}: {l_Text}");
                            PlaySoundCue(ESoundCue.ChatMessage);
                            break;
                        }

                    case EPacketType.KickPlayer:
                        {
                            if (!IsInLobby || p_Sender != SteamMatchmaking.GetLobbyOwner(LobbyId))
                                break;

                            var l_Pkt = JsonConvert.DeserializeObject<KickPlayerPacket>(p_Envelope.Payload);
                            string l_Reason = !string.IsNullOrWhiteSpace(l_Pkt?.Reason) ? l_Pkt.Reason : "Kicked by host";
                            LeaveLobby();
                            StatusMessage = l_Reason;
                            OnStateChanged?.Invoke();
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
                    l_Member.SceneReadyMatchId = 0;
                    l_Member.LastSongTime = 0f;
                    l_Member.LastSongTimeLocalRxTime = 0f;
                    l_Member.SongTimeScale = 1.0f;
                    l_Member.IsPaused = false;
                    l_Member.Failed = false;
                    l_Member.Quit = false;
                    l_Member.Finished = false;
                }
            }
        }

        private static string FormatEnterResponse(EChatRoomEnterResponse p_Resp)
        {
            switch (p_Resp)
            {
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseFull: return "Lobby is full";
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseDoesntExist: return "Lobby no longer exists";
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseNotAllowed: return "Not allowed to join";
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseBanned: return "Banned from lobby";
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseLimited: return "Account limited";
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseMemberBlockedYou: return "Blocked by lobby member";
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseYouBlockedMember: return "You blocked a lobby member";
                case EChatRoomEnterResponse.k_EChatRoomEnterResponseRatelimitExceeded: return "Rate limit exceeded";
                default: return p_Resp.ToString();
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
            m_LastKnownOwner = SteamUser.GetSteamID();
            m_WasHost = true;
            m_HasInitialMemberSync = false;
            m_UpdateChatNotifiedForLobby = false;
            m_LastPingSentTime = 0f;
            LocalReady = true;
            LocalDifficulty = -1;
            FreeDifficulty = false;
            FreeModifiers = false;
            AllowClientSongSelect = SMConfig.Instance == null || SMConfig.Instance.AllowClientSongSelect;
            LocalModifiers = new RoomModifiers();
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyReady, "1");
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyInGame, "0");
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyMemberDifficulty, "-1");
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyMemberMissingReqs, "0");
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyMemberModVersion, LocalModVersion);
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyMemberProtocol, LocalProtocolVersion.ToString());
            SteamMatchmaking.SetLobbyData(LobbyId, KeyFreeDifficulty, "0");
            SteamMatchmaking.SetLobbyData(LobbyId, KeyFreeModifiers, "0");
            SteamMatchmaking.SetLobbyData(LobbyId, KeyAllowClientSongSelect, AllowClientSongSelect ? "1" : "0");
            StatusMessage = "Lobby created! Invite a Steam friend.";
            RefreshMembers();
            PublishHostDiscoveryMetadata();
            UpdateRichPresence();
            m_HasInitialMemberSync = true;
            GitHubUpdateChecker.CheckForUpdatesIfNeeded();
            MaybePostUpdateChatLine();
            SteamMultiplayer.NotifyCamera2StateChanged();
        }

        private void OnGameLobbyJoinRequested(GameLobbyJoinRequested_t p_Callback)
        {
            Logger.Instance?.Info($"[SteamLobbyManager] Joining lobby {p_Callback.m_steamIDLobby} from invite");
            JoinLobby(p_Callback.m_steamIDLobby);
        }

        private void OnLobbyEntered(LobbyEnter_t p_Callback)
        {
            var l_Resp = (EChatRoomEnterResponse)p_Callback.m_EChatRoomEnterResponse;
            if (l_Resp != EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                Logger.Instance?.Warning($"[SteamLobbyManager] OnLobbyEntered failed: {l_Resp}");
                LobbyId = CSteamID.Nil;
                m_LastKnownOwner = CSteamID.Nil;
                m_WasHost = false;
                m_HasInitialMemberSync = false;
                lock (m_Lock)
                    m_Members.Clear();
                UpdateRichPresence();
                StatusMessage = $"Failed to join lobby: {FormatEnterResponse(l_Resp)}";
                OnStateChanged?.Invoke();
                return;
            }

            LobbyId = new CSteamID(p_Callback.m_ulSteamIDLobby);
            m_LastKnownOwner = SteamMatchmaking.GetLobbyOwner(LobbyId);
            m_WasHost = IsHost;
            m_HasInitialMemberSync = false;
            m_UpdateChatNotifiedForLobby = false;
            m_LastPingSentTime = 0f;
            LocalReady = IsHost;
            LocalDifficulty = -1;
            AllowClientSongSelect = IsHost ? (SMConfig.Instance == null || SMConfig.Instance.AllowClientSongSelect) : true;
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyReady, LocalReady ? "1" : "0");
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyInGame, "0");
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyMemberDifficulty, "-1");
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyMemberMissingReqs, "0");
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyMemberModVersion, LocalModVersion);
            SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyMemberProtocol, LocalProtocolVersion.ToString());
            if (IsHost)
                SteamMatchmaking.SetLobbyData(LobbyId, KeyAllowClientSongSelect, AllowClientSongSelect ? "1" : "0");
            ReadLobbySongMetadata();
            StatusMessage = IsHost ? "Lobby ready (Host)" : "Joined friend's lobby";
            RefreshMembers();
            PublishHostDiscoveryMetadata();
            UpdateRichPresence();
            m_HasInitialMemberSync = true;
            OnLobbyEnteredWarmup();
            GitHubUpdateChecker.CheckForUpdatesIfNeeded();
            MaybePostUpdateChatLine();
            SteamMultiplayer.NotifyCamera2StateChanged();
        }

        private void OnLobbyEnteredWarmup()
        {
            if (!IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            Transport?.SendToAll(EPacketType.ReadyState, BuildLocalReadyPacket(), true);
        }

        private void OnLobbyChatUpdate(LobbyChatUpdate_t p_Callback)
        {
            if (p_Callback.m_ulSteamIDLobby == LobbyId.m_SteamID)
            {
                var l_Change = (EChatMemberStateChange)p_Callback.m_rgfChatMemberStateChange;
                bool l_Left = (l_Change & (EChatMemberStateChange.k_EChatMemberStateChangeLeft
                    | EChatMemberStateChange.k_EChatMemberStateChangeDisconnected
                    | EChatMemberStateChange.k_EChatMemberStateChangeKicked
                    | EChatMemberStateChange.k_EChatMemberStateChangeBanned)) != 0;

                if (l_Left && SteamAPI.IsSteamRunning())
                {
                    var l_DepartedId = new CSteamID(p_Callback.m_ulSteamIDUserChanged);
                    if (l_DepartedId.IsValid() && l_DepartedId != SteamUser.GetSteamID())
                        SteamNetworking.CloseP2PSessionWithUser(l_DepartedId);
                }

                if (IsHost && IsCountingDown)
                    CancelMatchCountdown("Cancelled (lobby members changed)");
                RefreshMembers();
            }
        }

        private void OnLobbyDataUpdate(LobbyDataUpdate_t p_Callback)
        {
            if (IsInLobby && p_Callback.m_ulSteamIDLobby == LobbyId.m_SteamID)
            {
                bool l_MetaChanged = ReadLobbySongMetadata();
                RefreshMembers(l_MetaChanged);
                return;
            }

            // Update Friend Lobby Browser metadata if this callback matches a queried friend lobby
            if (p_Callback.m_bSuccess != 0)
            {
                bool l_UpdatedFriendLobby = false;
                var l_QueryId = new CSteamID(p_Callback.m_ulSteamIDLobby);
                lock (m_Lock)
                {
                    if (m_FriendLobbies.TryGetValue(p_Callback.m_ulSteamIDLobby, out var l_Entry))
                    {
                        string l_ModFlag = SteamMatchmaking.GetLobbyData(l_QueryId, KeyBsmpMod);
                        string l_Ver = SteamMatchmaking.GetLobbyData(l_QueryId, KeyBsmpVer);
                        string l_ProtoStr = SteamMatchmaking.GetLobbyData(l_QueryId, KeyBsmpProto);
                        string l_Host = SteamMatchmaking.GetLobbyData(l_QueryId, KeyBsmpHost);
                        string l_Players = SteamMatchmaking.GetLobbyData(l_QueryId, KeyBsmpPlayers);
                        string l_State = SteamMatchmaking.GetLobbyData(l_QueryId, KeyBsmpState);
                        string l_Song = SteamMatchmaking.GetLobbyData(l_QueryId, KeyBsmpSong);
                        if (string.IsNullOrEmpty(l_Song))
                            l_Song = SteamMatchmaking.GetLobbyData(l_QueryId, KeySongName);

                        l_Entry.IsBsmpLobby = l_ModFlag == "1" || !string.IsNullOrEmpty(l_Song);
                        l_Entry.ModVersion = l_Ver ?? string.Empty;
                        if (!string.IsNullOrEmpty(l_ProtoStr) && int.TryParse(l_ProtoStr, out int l_ParsedProto) && l_ParsedProto > 0)
                            l_Entry.ProtocolVersion = l_ParsedProto;
                        else if (l_Entry.IsBsmpLobby)
                            l_Entry.ProtocolVersion = 0; // Legacy BSMP lobby without bsmp_proto
                        else
                            l_Entry.ProtocolVersion = -1;
                        l_Entry.HostName = !string.IsNullOrEmpty(l_Host) ? l_Host : (l_Entry.FriendName ?? "Host");
                        l_Entry.PlayersText = !string.IsNullOrEmpty(l_Players) ? l_Players : "?/?";
                        l_Entry.State = !string.IsNullOrEmpty(l_State) ? l_State : "Lobby";
                        l_Entry.SongName = !string.IsNullOrEmpty(l_Song) ? l_Song : "No song selected";
                        l_Entry.MetadataLoaded = true;
                        l_UpdatedFriendLobby = true;
                    }
                }

                if (l_UpdatedFriendLobby)
                    OnFriendLobbiesChanged?.Invoke();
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
                            if (LocalModifiers != null)
                                LocalModifiers.SongSpeed = Modifiers.SongSpeed;
                            l_Changed = true;
                        }
                    }
                }
                catch { }
            }

            if (!IsHost)
            {
                var l_FreeDiffStr = SteamMatchmaking.GetLobbyData(LobbyId, KeyFreeDifficulty);
                bool l_NewFreeDiff = l_FreeDiffStr == "1";
                if (FreeDifficulty != l_NewFreeDiff)
                {
                    FreeDifficulty = l_NewFreeDiff;
                    m_LastCheckedLevelId = null;
                    l_Changed = true;
                }

                var l_FreeModsStr = SteamMatchmaking.GetLobbyData(LobbyId, KeyFreeModifiers);
                bool l_NewFreeMods = l_FreeModsStr == "1";
                if (FreeModifiers != l_NewFreeMods)
                {
                    if (!FreeModifiers && l_NewFreeMods && Modifiers != null)
                        LocalModifiers = Modifiers.Clone();
                    FreeModifiers = l_NewFreeMods;
                    l_Changed = true;
                }

                var l_ClientPickStr = SteamMatchmaking.GetLobbyData(LobbyId, KeyAllowClientSongSelect);
                bool l_NewClientPick = string.IsNullOrEmpty(l_ClientPickStr) || l_ClientPickStr == "1";
                if (AllowClientSongSelect != l_NewClientPick)
                {
                    AllowClientSongSelect = l_NewClientPick;
                    l_Changed = true;
                }

                var l_ReqsJson = SteamMatchmaking.GetLobbyData(LobbyId, KeyRequirements);
                string[] l_NewReqs = Array.Empty<string>();
                if (!string.IsNullOrEmpty(l_ReqsJson))
                {
                    try { l_NewReqs = JsonConvert.DeserializeObject<string[]>(l_ReqsJson) ?? Array.Empty<string>(); }
                    catch { l_NewReqs = Array.Empty<string>(); }
                }
                if (!l_NewReqs.SequenceEqual(m_HostDeclaredRequirements, StringComparer.OrdinalIgnoreCase))
                {
                    m_HostDeclaredRequirements = l_NewReqs;
                    m_LastCheckedLevelId = null;
                    l_Changed = true;
                }

                var l_CountdownStr = SteamMatchmaking.GetLobbyData(LobbyId, KeyCountdown);
                int l_ParsedSec = 0;
                bool l_NewCounting = !string.IsNullOrEmpty(l_CountdownStr) && int.TryParse(l_CountdownStr, out l_ParsedSec) && l_ParsedSec > 0;
                int l_NewSec = l_NewCounting ? l_ParsedSec : 0;
                if (IsCountingDown != l_NewCounting || CountdownSecondsLeft != l_NewSec)
                {
                    bool l_WasCounting = IsCountingDown;
                    IsCountingDown = l_NewCounting;
                    CountdownSecondsLeft = l_NewSec;
                    if (l_NewCounting)
                        StatusMessage = $"Host starting in {l_NewSec}...";
                    else if (l_WasCounting && StatusMessage != null && StatusMessage.StartsWith("Host starting in", StringComparison.Ordinal))
                        StatusMessage = "Start cancelled";
                    l_Changed = true;
                }
            }

            // On the host, in-memory SelectedSong is authoritative; ignore delayed Steam LobbyData
            // callbacks from earlier rapid song changes unless we don't have a song selected yet.
            if (IsHost && !string.IsNullOrEmpty(SelectedSong?.LevelId))
            {
                if (l_Changed)
                    UpdateLocalHasSong(true);
                return l_Changed;
            }

            var l_LevelId = SteamMatchmaking.GetLobbyData(LobbyId, KeyLevelId);
            if (string.IsNullOrEmpty(l_LevelId))
            {
                if (l_Changed)
                    UpdateLocalHasSong(true);
                return l_Changed;
            }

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
                if (!string.Equals(SelectedSong.LevelId, l_LevelId, StringComparison.OrdinalIgnoreCase))
                    CancelActiveDownload("Cancelled (song changed)");

                SelectedSong = new SelectedSongInfo
                {
                    LevelId = l_LevelId,
                    SongName = l_ResolvedName,
                    CharacteristicSerializedName = l_ResolvedChar,
                    Difficulty = l_Diff
                };
                m_LastCheckedLevelId = null;
                l_Changed = true;
            }

            UpdateLocalHasSong(l_Changed);
            if (l_Changed)
                UpdateRichPresence();
            return l_Changed;
        }

        internal static bool ShouldTrustRecentP2PState(bool p_IsNew, bool p_IsLocalMember, float p_Now, float p_LastP2PReadyStateTime)
            => !p_IsNew && !p_IsLocalMember && p_LastP2PReadyStateTime > 0f && (p_Now - p_LastP2PReadyStateTime) < P2PStateGraceSeconds;

        private void RefreshMembers(bool p_ForceNotify = true)
        {
            if (!IsInLobby)
                return;

            var l_Owner = SteamMatchmaking.GetLobbyOwner(LobbyId);
            bool l_OwnerChanged = m_LastKnownOwner.IsValid() && l_Owner.IsValid() && l_Owner != m_LastKnownOwner;
            m_LastKnownOwner = l_Owner;

            var l_Count = SteamMatchmaking.GetNumLobbyMembers(LobbyId);
            var l_NewJoiners = new List<CSteamID>();
            var l_Departed = new List<CSteamID>();
            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            bool l_Changed = p_ForceNotify || l_OwnerChanged;
            bool l_CurrentIsHost = IsHost;
            bool l_PromotedToHost = !m_WasHost && l_CurrentIsHost;
            m_WasHost = l_CurrentIsHost;
            float l_Now = UnityEngine.Time.realtimeSinceStartup;
            List<LobbyMemberState> l_MismatchToNotify = null;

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
                    var l_InGameStr = SteamMatchmaking.GetLobbyMemberData(LobbyId, l_MemberId, KeyInGame);
                    var l_MyDiffStr = SteamMatchmaking.GetLobbyMemberData(LobbyId, l_MemberId, KeyMemberDifficulty);
                    var l_MissingReqsStr = SteamMatchmaking.GetLobbyMemberData(LobbyId, l_MemberId, KeyMemberMissingReqs);
                    var l_ModVerStr = SteamMatchmaking.GetLobbyMemberData(LobbyId, l_MemberId, KeyMemberModVersion);
                    var l_ProtoStr = SteamMatchmaking.GetLobbyMemberData(LobbyId, l_MemberId, KeyMemberProtocol);

                    bool l_IsLocalMember = l_MemberId.m_SteamID == l_LocalId;
                    bool l_IsNew = !l_Old.TryGetValue(l_MemberId.m_SteamID, out var l_State);
                    if (l_IsNew)
                    {
                        l_State = new LobbyMemberState
                        {
                            SteamId = l_MemberId,
                            IsReady = l_IsLocalMember ? LocalReady : (l_ReadyStr == "1"),
                            HasSong = l_IsLocalMember ? LocalHasSong : (string.IsNullOrEmpty(l_HasStr) || l_HasStr == "1"),
                            InGame = l_IsLocalMember ? LocalInGame : (l_InGameStr == "1"),
                            SelectedDifficulty = l_IsLocalMember ? LocalDifficulty : (int.TryParse(l_MyDiffStr, out var l_InitDiff) ? l_InitDiff : -1),
                            HasMissingRequirements = l_IsLocalMember ? LocalHasMissingRequirements : (l_MissingReqsStr == "1"),
                            JoinedLocalTime = l_Now,
                            ModVersion = l_IsLocalMember ? LocalModVersion : string.Empty,
                            ProtocolVersion = l_IsLocalMember ? LocalProtocolVersion : -1
                        };
                        l_Changed = true;
                        if (!l_IsLocalMember)
                            l_NewJoiners.Add(l_MemberId);
                    }

                    // Keep local in-memory state authoritative and avoid letting delayed Steam LobbyMemberData
                    // callbacks revert fresh P2P ReadyState/SongFinished updates during the grace window.
                    bool l_Ready;
                    bool l_HasSong;
                    bool l_InGame;
                    int l_SelDiff;
                    bool l_MissingReqs;

                    if (l_IsLocalMember)
                    {
                        l_Ready = LocalReady;
                        l_HasSong = LocalHasSong;
                        l_InGame = LocalInGame;
                        l_SelDiff = LocalDifficulty;
                        l_MissingReqs = LocalHasMissingRequirements;
                    }
                    else if (ShouldTrustRecentP2PState(l_IsNew, false, l_Now, l_State.LastP2PReadyStateTime))
                    {
                        l_Ready = l_State.IsReady;
                        l_HasSong = l_State.HasSong;
                        l_InGame = l_State.InGame;
                        l_SelDiff = l_State.SelectedDifficulty;
                        l_MissingReqs = l_State.HasMissingRequirements;
                    }
                    else
                    {
                        l_Ready = !string.IsNullOrEmpty(l_ReadyStr) ? l_ReadyStr == "1" : l_State.IsReady;
                        l_HasSong = !string.IsNullOrEmpty(l_HasStr) ? l_HasStr == "1" : l_State.HasSong;
                        l_InGame = !string.IsNullOrEmpty(l_InGameStr) ? l_InGameStr == "1" : l_State.InGame;
                        l_SelDiff = (!string.IsNullOrEmpty(l_MyDiffStr) && int.TryParse(l_MyDiffStr, out var l_ParsedDiff))
                            ? l_ParsedDiff
                            : l_State.SelectedDifficulty;
                        l_MissingReqs = !string.IsNullOrEmpty(l_MissingReqsStr) ? l_MissingReqsStr == "1" : l_State.HasMissingRequirements;
                    }

                    if (!string.IsNullOrEmpty(l_ModVerStr) && l_State.ModVersion != l_ModVerStr)
                    {
                        l_State.ModVersion = l_ModVerStr;
                        l_Changed = true;
                    }

                    if (!string.IsNullOrEmpty(l_ProtoStr) && int.TryParse(l_ProtoStr, out int l_ParsedProto) && l_ParsedProto > 0 && l_State.ProtocolVersion != l_ParsedProto)
                    {
                        l_State.ProtocolVersion = l_ParsedProto;
                        l_Changed = true;
                    }

                    var l_Name = SteamFriends.GetFriendPersonaName(l_MemberId);
                    bool l_IsHost = l_MemberId == l_Owner;
                    if (l_State.Name != l_Name
                        || l_State.IsHost != l_IsHost
                        || l_State.IsReady != l_Ready
                        || l_State.HasSong != l_HasSong
                        || l_State.InGame != l_InGame
                        || l_State.SelectedDifficulty != l_SelDiff
                        || l_State.HasMissingRequirements != l_MissingReqs)
                    {
                        l_Changed = true;
                    }

                    l_State.Name = l_Name;
                    l_State.IsHost = l_IsHost;
                    l_State.IsReady = l_Ready;
                    l_State.HasSong = l_HasSong;
                    l_State.InGame = l_InGame;
                    l_State.SelectedDifficulty = l_SelDiff;
                    l_State.HasMissingRequirements = l_MissingReqs;

                    if (l_MemberId.m_SteamID != l_LocalId && !l_State.VersionMismatchNotified && l_State.ProtocolVersion >= 0 && l_State.ProtocolVersion != LocalProtocolVersion)
                    {
                        if (l_MismatchToNotify == null)
                            l_MismatchToNotify = new List<LobbyMemberState>();
                        l_MismatchToNotify.Add(l_State);
                    }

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

                foreach (var l_OldKv in l_Old)
                {
                    if (!m_Members.ContainsKey(l_OldKv.Key) && l_OldKv.Key != l_LocalId)
                        l_Departed.Add(l_OldKv.Value.SteamId);
                }

                if (l_PromotedToHost && m_Members.TryGetValue(l_LocalId, out var l_LocalState))
                    l_LocalState.IsReady = true;
            }

            foreach (var l_DepartedId in l_Departed)
                SteamNetworking.CloseP2PSessionWithUser(l_DepartedId);

            if (l_Departed.Count > 0)
            {
                if (IsHost && m_PendingBarrierMatchId != 0)
                    CheckBarrierAndSendGo(m_PendingBarrierMatchId);
                if (IsHost && m_PendingAudioBarrierMatchId != 0)
                    CheckAudioBarrierAndSendGo(m_PendingAudioBarrierMatchId);
                if (CurrentMatchId != 0)
                    TryAwardSessionStatsForCompletedMatch();
            }

            if (l_PromotedToHost)
            {
                bool l_WasCounting = IsCountingDown;
                IsCountingDown = false;
                CountdownSecondsLeft = 0;
                m_CountdownEndTime = 0f;
                m_LastPublishedCountdown = 0;

                if (m_PendingBarrierMatchId != 0)
                {
                    long l_StuckBarrier = m_PendingBarrierMatchId;
                    m_PendingBarrierMatchId = 0;
                    m_PendingBarrierDeadline = 0f;
                    m_ReleasedBarrierMatchId = l_StuckBarrier;
                    Transport?.SendToAll(EPacketType.LaunchGo, new LaunchGoPacket { MatchId = l_StuckBarrier }, true);
                    OnLaunchGoReceived?.Invoke(l_StuckBarrier);
                }

                if (m_PendingAudioBarrierMatchId != 0)
                {
                    long l_StuckAudio = m_PendingAudioBarrierMatchId;
                    m_PendingAudioBarrierMatchId = 0;
                    m_PendingAudioBarrierDeadline = 0f;
                    m_ReleasedAudioBarrierMatchId = l_StuckAudio;
                    Transport?.SendToAll(EPacketType.AudioStartGo, new AudioStartGoPacket { MatchId = l_StuckAudio, DelayMs = 0 }, true);
                    OnAudioStartGoReceived?.Invoke(l_StuckAudio, 0);
                }

                LocalReady = true;
                AllowClientSongSelect = SMConfig.Instance == null || SMConfig.Instance.AllowClientSongSelect;
                StatusMessage = "Host left - you are now the host";

                try
                {
                    SteamMatchmaking.SetLobbyData(LobbyId, KeyCountdown, string.Empty);
                    SteamMatchmaking.SetLobbyMemberData(LobbyId, KeyReady, "1");
                    SteamMatchmaking.SetLobbyData(LobbyId, KeyFreeDifficulty, FreeDifficulty ? "1" : "0");
                    SteamMatchmaking.SetLobbyData(LobbyId, KeyFreeModifiers, FreeModifiers ? "1" : "0");
                    SteamMatchmaking.SetLobbyData(LobbyId, KeyAllowClientSongSelect, AllowClientSongSelect ? "1" : "0");

                    if (!string.IsNullOrEmpty(SelectedSong.LevelId))
                    {
                        SteamMatchmaking.SetLobbyData(LobbyId, KeyLevelId, SelectedSong.LevelId);
                        SteamMatchmaking.SetLobbyData(LobbyId, KeySongName, SelectedSong.SongName);
                        SteamMatchmaking.SetLobbyData(LobbyId, KeyCharacteristic, SelectedSong.CharacteristicSerializedName);
                        SteamMatchmaking.SetLobbyData(LobbyId, KeyDifficulty, SelectedSong.Difficulty.ToString());
                        SteamMatchmaking.SetLobbyData(LobbyId, KeyRequirements, CurrentSongRequirements.Count > 0
                            ? JsonConvert.SerializeObject(CurrentSongRequirements)
                            : string.Empty);
                    }

                    if (Modifiers != null)
                        SteamMatchmaking.SetLobbyData(LobbyId, KeyModifiers, JsonConvert.SerializeObject(Modifiers));
                }
                catch { }

                // Always broadcast Countdown(Active=false) on owner migration so clients clear any stale countdown UI
                if (l_WasCounting || l_OwnerChanged)
                {
                    Transport?.SendToAll(EPacketType.Countdown, new CountdownPacket
                    {
                        Active = false,
                        SecondsLeft = 0,
                        Reason = "Host migrated"
                    }, true);
                }

                Transport?.SendToAll(EPacketType.ReadyState, BuildLocalReadyPacket(), true);
                l_Changed = true;
            }
            else if (l_OwnerChanged && !l_CurrentIsHost)
            {
                if (IsCountingDown || (StatusMessage != null && StatusMessage.StartsWith("Host starting in", StringComparison.Ordinal)))
                {
                    IsCountingDown = false;
                    CountdownSecondsLeft = 0;
                    StatusMessage = "Host migrated - countdown cancelled";
                    l_Changed = true;
                }
            }

            if (l_NewJoiners.Count > 0)
            {
                var l_ReadyPkt = BuildLocalReadyPacket();
                List<SessionPlayerStats> l_Standings = IsHost ? GetSessionStandingsSnapshot() : null;
                foreach (var l_NewId in l_NewJoiners)
                {
                    Transport?.SendTo(l_NewId, EPacketType.ReadyState, l_ReadyPkt, true);
                    if (IsHost && l_Standings != null && l_Standings.Count > 0)
                    {
                        Transport?.SendTo(l_NewId, EPacketType.SessionStandings, new SessionStandingsPacket
                        {
                            LastAwardedMatchId = m_LastAwardedSessionMatchId,
                            Standings = l_Standings
                        }, true);
                    }
                }
            }

            if (l_MismatchToNotify != null)
            {
                for (int l_I = 0; l_I < l_MismatchToNotify.Count; ++l_I)
                    TryNotifyVersionMismatch(l_MismatchToNotify[l_I]);
            }

            if (m_HasInitialMemberSync)
            {
                if (l_NewJoiners.Count > 0)
                    PlaySoundCue(ESoundCue.PlayerJoined);
                else if (l_Departed.Count > 0)
                    PlaySoundCue(ESoundCue.PlayerLeft);
            }

            if (l_Changed)
            {
                PublishHostDiscoveryMetadata();
                UpdateRichPresence();
                OnStateChanged?.Invoke();
            }
        }
    }
}
