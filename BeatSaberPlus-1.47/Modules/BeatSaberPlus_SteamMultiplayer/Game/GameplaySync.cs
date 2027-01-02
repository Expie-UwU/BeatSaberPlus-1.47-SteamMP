using ChatPlexMod_SteamMultiplayer.Network;
using Steamworks;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.Game
{
    internal enum ESpectatorViewPreset
    {
        BehindRight = 0,
        OverShoulder = 1,
        FrontFacing = 2,
        SideCinematic = 3
    }

    /// <summary>
    /// Synchronizes song launches, audio start barrier, live song-time drift, late-join spectate,
    /// spectator camera presets, friend saber colors, live scores, and gameplay completion for Steam Multiplayer.
    /// </summary>
    internal class GameplaySync
    {
        private const int PresetCount = 4;

        private readonly SteamLobbyManager m_LobbyManager;
        private ScoreController m_ScoreController;
        private RelativeScoreAndImmediateRankCounter m_RelativeScoreCounter;
        private ComboController m_ComboController;
        private GameEnergyCounter m_GameEnergyCounter;
        private BeatmapObjectManager m_BeatmapObjectManager;
        private PauseController m_PauseController;
        private StandardLevelGameplayManager m_GameplayManager;
        private AudioTimeSyncController m_AudioTimeSyncController;
        private GameSongController m_GameSongController;
        private BeatmapCallbacksController m_BeatmapCallbacksController;

        private int m_CurrentScore;
        private int m_CurrentCombo;
        private int m_CurrentMaxCombo;
        private float m_CurrentAccuracy = 100f;
        private int m_CurrentMisses;
        private bool m_CurrentFullCombo = true;
        private bool m_CurrentFailed;
        private bool m_DidSpectateThisLevel;
        private bool m_IsLateJoinSpectator;
        private ulong m_PendingLateJoinTargetId;
        private bool m_ScoreDirty;
        private float m_LastSentTime;
        private Coroutine m_HookCoroutine;
        private Coroutine m_ScoreFlushCoroutine;
        private Coroutine m_BarrierCoroutine;
        private Coroutine m_AudioBarrierCoroutine;
        private Coroutine m_AudioDelayCoroutine;
        private Coroutine m_SpectatorCoroutine;
        private Coroutine m_SpectatorPauseDriftCoroutine;
        private long m_PendingMatchId;
        private long m_ReceivedLaunchGoMatchId;
        private Action m_PendingLaunchAction;
        private bool m_WasInCoopMatch;

        // Post-load audio start barrier state
        private bool m_SkipAudioBarrierForNextSong;
        private bool m_AudioBarrierAlreadyReleasedForLevel;
        private long m_ReceivedAudioGoMatchId;
        private GameSongController m_HeldGameSongController;
        private float m_HeldSongTimeOffset;
        private long m_AudioBarrierMatchId;

        // Song-time sync & drift correction state
        private float m_LastSongTimeBroadcast;
        private float m_LastSpectatorSeekTime;
        private bool m_IsSpectatorBriefPausing;

        // Spectator camera & target state
        private StandardLevelGameplayManager m_SpectatingGameplayManager;
        private ulong m_SpectateTargetSteamId;
        private string m_SpectateTargetName;
        private int m_SpectateTargetIndex = 1;
        private int m_LastSpectateTargetCount;
        private float m_SpectateNoAliveSince = -1f;
        private VRCenterAdjust m_SavedCenterAdjust;
        private Vector3 m_SavedCenterPos;
        private Quaternion m_SavedCenterRot;
        private bool m_HasSavedCenter;
        private Vector3 m_SpecTargetPos = new Vector3(0.85f, 0.45f, -2.35f);
        private Quaternion m_SpecTargetRot = Quaternion.identity;
        private Vector3 m_SpecCurrentPos = new Vector3(0.85f, 0.45f, -2.35f);
        private Quaternion m_SpecCurrentRot = Quaternion.identity;
        private Vector3 m_SpecPosVelocity;
        private bool m_SpecHasInitializedPose;
        private bool m_SpecSnapNextUpdate;

        // Spectated sabers & friend saber color override state
        private Saber m_SavedLeftSaber;
        private Transform m_SavedLeftSaberParent;
        private Saber m_SavedRightSaber;
        private Transform m_SavedRightSaberParent;
        private bool m_AppliedCustomSaberColors;
        private string m_AppliedSaberSkinSignature;

        private static Func<KeyCode, bool> s_GetKeyDown;
        private static bool s_CheckedInputType;

        // Cached reflection members for saber color tinting (HMRendering / SaberTrail are not direct csproj refs)
        private static bool s_SaberColorReflectionInit;
        private static FieldInfo s_FakeGlowSpriteField;
        private static FieldInfo s_SpriteColorField;
        private static MethodInfo s_SpriteRefreshMethod;
        private static FieldInfo s_ModelLightField;
        private static PropertyInfo s_LightColorProp;
        private static FieldInfo s_ModelTrailField;
        private static FieldInfo s_TrailColorField;
        private static FieldInfo s_TrailColorOverwriteField;
        private static FieldInfo s_TrailForcedColorField;
        private static MethodInfo s_TrailResetMethod;

        internal static bool IsLaunchingFromSync { get; private set; }
        internal static bool BypassNextFailIntercept { get; private set; }
        internal static bool BypassAudioStartBarrier { get; private set; }
        internal static GameplaySync ActiveSpectator { get; private set; }

        internal bool IsSpectating { get; private set; }
        internal bool PendingLateJoinSpectate { get; private set; }
        internal bool IsLateJoinSpectator => m_IsLateJoinSpectator;
        internal ulong SpectateTargetSteamId => m_SpectateTargetSteamId;
        internal float CurrentSyncDriftSeconds { get; private set; }
        internal ESpectatorViewPreset CurrentSpectatorPreset { get; private set; }
        internal Vector3 CurrentSpectatorOriginPos => m_SpecCurrentPos;
        internal Quaternion CurrentSpectatorOriginRot => m_SpecCurrentRot;

        internal bool IsSpectatingPlaying
            => IsSpectating && (m_SpectatingGameplayManager == null || m_SpectatingGameplayManager._gameState == StandardLevelGameplayManager.GameState.Playing);

        internal event Action<string> OnLaunchError;
        internal event Action<bool, ESpectatorViewPreset> OnSpectatorStateChanged;

        public GameplaySync(SteamLobbyManager p_LobbyManager)
        {
            m_LobbyManager = p_LobbyManager;
            CurrentSpectatorPreset = ClampPreset(SMConfig.Instance != null ? SMConfig.Instance.SpectatorPreset : 0);
        }

        private static ESpectatorViewPreset ClampPreset(int p_Value)
        {
            int l_Idx = p_Value % PresetCount;
            if (l_Idx < 0)
                l_Idx += PresetCount;
            return (ESpectatorViewPreset)l_Idx;
        }

        internal static string GetSpectatorPresetName(ESpectatorViewPreset p_Preset)
        {
            switch (p_Preset)
            {
                case ESpectatorViewPreset.OverShoulder: return "Over Shoulder";
                case ESpectatorViewPreset.FrontFacing: return "Front Facing";
                case ESpectatorViewPreset.SideCinematic: return "Side Cinematic";
                default: return "Behind Right";
            }
        }

        private static void GetPresetTransform(ESpectatorViewPreset p_Preset, out Vector3 p_Pos, out Quaternion p_Rot)
        {
            switch (p_Preset)
            {
                case ESpectatorViewPreset.OverShoulder:
                    p_Pos = new Vector3(0.48f, 0.20f, -1.25f);
                    p_Rot = Quaternion.Euler(0f, -6f, 0f);
                    break;
                case ESpectatorViewPreset.FrontFacing:
                    p_Pos = new Vector3(0.0f, 0.35f, 3.20f);
                    p_Rot = Quaternion.Euler(0f, 180f, 0f);
                    break;
                case ESpectatorViewPreset.SideCinematic:
                    p_Pos = new Vector3(2.65f, 0.55f, 0.35f);
                    p_Rot = Quaternion.Euler(0f, -82f, 0f);
                    break;
                default:
                    p_Pos = new Vector3(0.85f, 0.45f, -2.35f);
                    p_Rot = Quaternion.identity;
                    break;
            }
        }

        public bool ConsumeReturnedFromCoopMatch()
        {
            if (!m_WasInCoopMatch)
                return false;
            m_WasInCoopMatch = false;
            return true;
        }

        public void Initialize()
        {
            CurrentSpectatorPreset = ClampPreset(SMConfig.Instance != null ? SMConfig.Instance.SpectatorPreset : 0);
            m_LobbyManager.OnStartSongReceived += HandleStartSong;
            m_LobbyManager.OnLaunchGoReceived += HandleLaunchGo;
            m_LobbyManager.OnAudioStartGoReceived += HandleAudioStartGo;
            m_LobbyManager.OnSpectateSyncResponseReceived += HandleSpectateSyncResponse;
            m_LobbyManager.OnBuildSpectateSyncResponse = BuildSpectateSyncResponse;
            m_LobbyManager.OnStateChanged += HandleLobbyStateChanged;
            Core.GameLifecycle.OnLevelStarted += OnLevelStarted;
            Core.GameLifecycle.OnLevelEnded += OnLevelEnded;
        }

        public void Shutdown()
        {
            m_LobbyManager.OnStartSongReceived -= HandleStartSong;
            m_LobbyManager.OnLaunchGoReceived -= HandleLaunchGo;
            m_LobbyManager.OnAudioStartGoReceived -= HandleAudioStartGo;
            m_LobbyManager.OnSpectateSyncResponseReceived -= HandleSpectateSyncResponse;
            if (m_LobbyManager.OnBuildSpectateSyncResponse == BuildSpectateSyncResponse)
                m_LobbyManager.OnBuildSpectateSyncResponse = null;
            m_LobbyManager.OnStateChanged -= HandleLobbyStateChanged;
            Core.GameLifecycle.OnLevelStarted -= OnLevelStarted;
            Core.GameLifecycle.OnLevelEnded -= OnLevelEnded;

            ClearPendingLaunch();
            ClearAudioBarrierState();
            PendingLateJoinSpectate = false;
            m_IsLateJoinSpectator = false;
            m_PendingLateJoinTargetId = 0;

            if (m_SpectatorCoroutine != null)
            {
                Core.MainThreadDispatcher.StopCoroutineSafe(m_SpectatorCoroutine);
                m_SpectatorCoroutine = null;
            }
            UnhookGameplay();
        }

        private void HandleLobbyStateChanged()
        {
            if (m_LobbyManager == null)
                return;

            if (!m_LobbyManager.IsInLobby)
            {
                ClearPendingLaunch();
                PendingLateJoinSpectate = false;
                m_PendingLateJoinTargetId = 0;
                if (m_HeldGameSongController != null)
                    ReleaseHeldAudioStart();
                return;
            }

            if (IsSpectating && m_SpectateTargetSteamId != 0
                && m_LobbyManager.TryGetMember(m_SpectateTargetSteamId, out var l_Target)
                && l_Target?.AvatarSkin != null
                && !string.Equals(m_AppliedSaberSkinSignature, l_Target.AvatarSkinSignature, StringComparison.Ordinal))
            {
                Core.MainThreadDispatcher.Enqueue(() =>
                {
                    if (IsSpectating && m_SpectateTargetSteamId == l_Target.SteamId.m_SteamID)
                        ApplySpectatedSaberColors(l_Target);
                });
            }
        }

        private void ClearPendingLaunch()
        {
            m_PendingLaunchAction = null;
            m_PendingMatchId = 0;
            m_ReceivedLaunchGoMatchId = 0;
            if (m_BarrierCoroutine != null)
            {
                Core.MainThreadDispatcher.StopCoroutineSafe(m_BarrierCoroutine);
                m_BarrierCoroutine = null;
            }
        }

        internal bool IsHoldingAudioBarrier => m_HeldGameSongController != null;

        private void ClearAudioBarrierState()
        {
            if (m_AudioBarrierCoroutine != null)
            {
                Core.MainThreadDispatcher.StopCoroutineSafe(m_AudioBarrierCoroutine);
                m_AudioBarrierCoroutine = null;
            }
            if (m_AudioDelayCoroutine != null)
            {
                Core.MainThreadDispatcher.StopCoroutineSafe(m_AudioDelayCoroutine);
                m_AudioDelayCoroutine = null;
            }
            m_HeldGameSongController = null;
            m_HeldSongTimeOffset = 0f;
            m_AudioBarrierMatchId = 0;
            m_AudioBarrierAlreadyReleasedForLevel = false;
            m_ReceivedAudioGoMatchId = 0;
        }

        internal bool TryHoldAudioStartBarrier(GameSongController p_Controller, float p_SongTimeOffset)
        {
            if (BypassAudioStartBarrier
                || p_Controller == null
                || m_LobbyManager == null
                || !m_LobbyManager.IsInLobby
                || m_SkipAudioBarrierForNextSong
                || m_LobbyManager.SkipAudioBarrierForCurrentMatch
                || m_IsLateJoinSpectator
                || PendingLateJoinSpectate
                || m_AudioBarrierAlreadyReleasedForLevel)
            {
                return false;
            }

            long l_MatchId = m_LobbyManager.CurrentMatchId;
            if (l_MatchId != 0 && m_ReceivedAudioGoMatchId == l_MatchId)
            {
                m_AudioBarrierAlreadyReleasedForLevel = true;
                return false;
            }

            if (m_LobbyManager.GetMembersSnapshot().Count <= 1)
                return false;

            m_HeldGameSongController = p_Controller;
            m_HeldSongTimeOffset = p_SongTimeOffset;
            m_AudioBarrierMatchId = l_MatchId;

            if (m_AudioBarrierCoroutine != null)
                Core.MainThreadDispatcher.StopCoroutineSafe(m_AudioBarrierCoroutine);
            m_AudioBarrierCoroutine = Core.MainThreadDispatcher.StartCoroutineSafe(Coroutine_AudioBarrierFallback(m_AudioBarrierMatchId));

            m_LobbyManager.NotifySceneReady(m_AudioBarrierMatchId);
            return true;
        }

        private IEnumerator Coroutine_AudioBarrierFallback(long p_MatchId)
        {
            yield return new WaitForSecondsRealtime(3.5f);
            while (m_HeldGameSongController != null
                && m_AudioBarrierMatchId == p_MatchId
                && m_GameplayManager != null
                && m_GameplayManager._gameState == StandardLevelGameplayManager.GameState.Paused)
            {
                yield return null;
            }
            if (m_HeldGameSongController != null && m_AudioBarrierMatchId == p_MatchId)
                ReleaseHeldAudioStart();
        }

        private void HandleAudioStartGo(long p_MatchId, int p_DelayMs)
        {
            Core.MainThreadDispatcher.Enqueue(() =>
            {
                if (p_MatchId != 0)
                    m_ReceivedAudioGoMatchId = p_MatchId;

                if (m_HeldGameSongController == null)
                    return;
                if (p_MatchId != 0 && m_AudioBarrierMatchId != 0 && p_MatchId != m_AudioBarrierMatchId)
                    return;

                int l_LocalHalfRtt = m_LobbyManager != null ? m_LobbyManager.GetHostHalfRttMs() : 0;
                int l_WaitMs = Math.Max(0, Math.Min(350, p_DelayMs - l_LocalHalfRtt));

                if (m_AudioDelayCoroutine != null)
                {
                    Core.MainThreadDispatcher.StopCoroutineSafe(m_AudioDelayCoroutine);
                    m_AudioDelayCoroutine = null;
                }

                bool l_IsPaused = m_GameplayManager != null
                    && m_GameplayManager._gameState == StandardLevelGameplayManager.GameState.Paused;

                if (l_WaitMs >= 10 || l_IsPaused)
                    m_AudioDelayCoroutine = Core.MainThreadDispatcher.StartCoroutineSafe(Coroutine_ReleaseAudioAfterDelay(l_WaitMs));
                else
                    ReleaseHeldAudioStart();
            });
        }

        private IEnumerator Coroutine_ReleaseAudioAfterDelay(int p_DelayMs)
        {
            if (p_DelayMs > 0)
                yield return new WaitForSecondsRealtime(p_DelayMs * 0.001f);
            while (m_HeldGameSongController != null
                && m_GameplayManager != null
                && m_GameplayManager._gameState == StandardLevelGameplayManager.GameState.Paused)
            {
                yield return null;
            }
            m_AudioDelayCoroutine = null;
            ReleaseHeldAudioStart();
        }

        private void ReleaseHeldAudioStart()
        {
            if (m_AudioBarrierCoroutine != null)
            {
                Core.MainThreadDispatcher.StopCoroutineSafe(m_AudioBarrierCoroutine);
                m_AudioBarrierCoroutine = null;
            }
            if (m_AudioDelayCoroutine != null)
            {
                Core.MainThreadDispatcher.StopCoroutineSafe(m_AudioDelayCoroutine);
                m_AudioDelayCoroutine = null;
            }

            var l_Ctrl = m_HeldGameSongController;
            float l_Offset = m_HeldSongTimeOffset;
            m_HeldGameSongController = null;
            m_HeldSongTimeOffset = 0f;
            m_AudioBarrierMatchId = 0;
            m_AudioBarrierAlreadyReleasedForLevel = true;

            if (l_Ctrl != null && l_Ctrl)
            {
                BypassAudioStartBarrier = true;
                try
                {
                    l_Ctrl.StartSong(l_Offset);
                }
                catch (Exception l_Ex)
                {
                    Logger.Instance?.Warning($"[GameplaySync.ReleaseHeldAudioStart] {l_Ex.Message}");
                }
                finally
                {
                    BypassAudioStartBarrier = false;
                }
            }
        }

        private SpectateSyncResponsePacket BuildSpectateSyncResponse(SpectateSyncRequestPacket p_Req)
        {
            if (m_LobbyManager == null || !m_LobbyManager.IsInLobby || !m_LobbyManager.LocalInGame)
                return new SpectateSyncResponsePacket { Accepted = false, RejectReason = "No active match" };

            if (m_AudioTimeSyncController == null || !m_AudioTimeSyncController || !m_AudioTimeSyncController.isAudioLoaded)
                return new SpectateSyncResponsePacket { Accepted = false, RejectReason = "Match is still loading" };

            float l_SongTime = m_AudioTimeSyncController.songTime;
            float l_SongLength = m_AudioTimeSyncController.songLength;
            if (l_SongLength <= 0f || l_SongLength - l_SongTime < 6.0f)
                return new SpectateSyncResponsePacket { Accepted = false, RejectReason = "Match almost finished" };

            ulong l_TargetId = 0;
            if (p_Req != null && p_Req.PreferredTargetSteamId != 0
                && m_LobbyManager.TryGetMember(p_Req.PreferredTargetSteamId, out var l_Pref)
                && l_Pref.InGame && !l_Pref.Failed)
            {
                l_TargetId = p_Req.PreferredTargetSteamId;
            }
            else if (!IsSpectating && !m_CurrentFailed && SteamAPI.IsSteamRunning())
            {
                l_TargetId = SteamUser.GetSteamID().m_SteamID;
            }
            else if (IsSpectating && m_SpectateTargetSteamId != 0)
            {
                l_TargetId = m_SpectateTargetSteamId;
            }
            else
            {
                l_TargetId = m_LobbyManager.GetBestSpectateTarget()?.SteamId.m_SteamID ?? 0;
            }

            if (l_TargetId == 0)
                return new SpectateSyncResponsePacket { Accepted = false, RejectReason = "No alive player to spectate" };

            int l_TargetDifficulty = m_LobbyManager.SelectedSong?.Difficulty ?? (int)BeatmapDifficulty.Normal;
            if (m_LobbyManager.FreeDifficulty)
            {
                if (SteamAPI.IsSteamRunning() && l_TargetId == SteamUser.GetSteamID().m_SteamID)
                    l_TargetDifficulty = (int)m_LobbyManager.GetEffectiveLocalDifficulty();
                else if (m_LobbyManager.TryGetMember(l_TargetId, out var l_TargetMember) && l_TargetMember != null && l_TargetMember.SelectedDifficulty >= 0)
                    l_TargetDifficulty = l_TargetMember.SelectedDifficulty;
            }

            return new SpectateSyncResponsePacket
            {
                Accepted = true,
                LevelId = m_LobbyManager.SelectedSong?.LevelId ?? string.Empty,
                SongName = !string.IsNullOrEmpty(m_LobbyManager.ActiveMatchSongName)
                    ? m_LobbyManager.ActiveMatchSongName
                    : (m_LobbyManager.SelectedSong?.SongName ?? "Unknown"),
                CharacteristicSerializedName = m_LobbyManager.SelectedSong?.CharacteristicSerializedName ?? "Standard",
                Difficulty = l_TargetDifficulty,
                FreeDifficulty = m_LobbyManager.FreeDifficulty,
                FreeModifiers = m_LobbyManager.FreeModifiers,
                Modifiers = m_LobbyManager.Modifiers?.Clone(),
                CurrentSongTime = l_SongTime,
                SongLength = l_SongLength,
                SongSpeedMul = m_AudioTimeSyncController.timeScale > 0.05f ? m_AudioTimeSyncController.timeScale : 1.0f,
                TargetSteamId = l_TargetId,
                MatchId = m_LobbyManager.CurrentMatchId
            };
        }

        private void HandleSpectateSyncResponse(SpectateSyncResponsePacket p_Resp)
        {
            Core.MainThreadDispatcher.Enqueue(() =>
            {
                try
                {
                    if (p_Resp == null || !p_Resp.Accepted || m_LobbyManager == null || !m_LobbyManager.IsInLobby || m_LobbyManager.LocalInGame)
                        return;

                    if (p_Resp.SongLength - p_Resp.CurrentSongTime < 6.0f)
                    {
                        OnLaunchError?.Invoke("Match almost finished");
                        return;
                    }

                    if (!Core.LevelHelper.TryGetBeatmapLevel(p_Resp.LevelId, out var l_Level))
                    {
                        OnLaunchError?.Invoke($"Missing song: {p_Resp.SongName}");
                        return;
                    }

                    if (!Core.LevelHelper.TryGetCharacteristic(p_Resp.CharacteristicSerializedName, out var l_CharSO))
                    {
                        OnLaunchError?.Invoke($"Unknown characteristic: {p_Resp.CharacteristicSerializedName}");
                        return;
                    }

                    // Always load the spectated target's difficulty so stage cubes match their saber swings
                    var l_Difficulty = (BeatmapDifficulty)p_Resp.Difficulty;
                    if (p_Resp.FreeDifficulty
                        && p_Resp.TargetSteamId != 0
                        && m_LobbyManager.TryGetMember(p_Resp.TargetSteamId, out var l_TargetState)
                        && l_TargetState != null
                        && l_TargetState.SelectedDifficulty >= 0)
                    {
                        l_Difficulty = (BeatmapDifficulty)l_TargetState.SelectedDifficulty;
                    }

                    if (!Core.LevelHelper.HasDifficulty(l_Level, l_CharSO, l_Difficulty))
                    {
                        var l_PacketDiff = (BeatmapDifficulty)p_Resp.Difficulty;
                        if (Core.LevelHelper.HasDifficulty(l_Level, l_CharSO, l_PacketDiff))
                            l_Difficulty = l_PacketDiff;
                        else
                        {
                            OnLaunchError?.Invoke($"Difficulty {l_Difficulty} not found on {l_Level.songName}");
                            return;
                        }
                    }

                    float l_HalfRtt = m_LobbyManager.GetPeerHalfRttMs(new CSteamID(p_Resp.TargetSteamId)) * 0.001f;
                    float l_SpeedMul = p_Resp.SongSpeedMul > 0.1f
                        ? p_Resp.SongSpeedMul
                        : (p_Resp.Modifiers?.GetSongSpeedMultiplier() ?? 1.0f);
                    float l_StartTime = Mathf.Clamp(
                        p_Resp.CurrentSongTime + (l_HalfRtt + 0.5f) * l_SpeedMul,
                        0f,
                        Math.Max(0f, p_Resp.SongLength - 4.0f)
                    );

                    _ = Core.LevelHelper.LoadBeatmapLevelDataAsync(p_Resp.LevelId, (l_LoadedLevel, l_LevelData) =>
                    {
                        Core.MainThreadDispatcher.Enqueue(() =>
                        {
                            if (m_LobbyManager == null || !m_LobbyManager.IsInLobby)
                                return;

                            if (l_LevelData == null)
                            {
                                OnLaunchError?.Invoke($"Failed to load map data (missing DLC or corrupt map): {p_Resp.SongName}");
                                return;
                            }

                            PendingLateJoinSpectate = true;
                            m_PendingLateJoinTargetId = p_Resp.TargetSteamId;
                            m_SkipAudioBarrierForNextSong = true;

                            var l_Practice = new PracticeSettings(l_StartTime, l_SpeedMul);
                            ExecuteStartBeatmapLevel(
                                l_LoadedLevel ?? l_Level,
                                l_CharSO,
                                l_Difficulty,
                                l_LevelData,
                                p_Resp.Modifiers?.ToGameplayModifiers(),
                                l_Practice,
                                p_SaveLocalProgress: false
                            );
                        });
                    });
                }
                catch (Exception l_Ex)
                {
                    PendingLateJoinSpectate = false;
                    m_PendingLateJoinTargetId = 0;
                    Logger.Instance?.Error("[GameplaySync.HandleSpectateSyncResponse] Error:");
                    Logger.Instance?.Error(l_Ex);
                    OnLaunchError?.Invoke(l_Ex.Message);
                }
            });
        }

        private void HandleStartSong(StartSongPacket p_Packet)
        {
            Core.MainThreadDispatcher.Enqueue(() =>
            {
                try
                {
                    if (m_LobbyManager == null || !m_LobbyManager.IsInLobby)
                        return;

                    PendingLateJoinSpectate = false;
                    m_PendingLateJoinTargetId = 0;
                    m_SkipAudioBarrierForNextSong = p_Packet.SkipBarrier;

                    long l_StartMatchId = p_Packet.StartTimestampUtcMs;
                    if (l_StartMatchId != 0 && m_ReceivedLaunchGoMatchId != l_StartMatchId)
                        m_ReceivedLaunchGoMatchId = 0;

                    if (!Core.LevelHelper.TryGetBeatmapLevel(p_Packet.LevelId, out var l_Level))
                    {
                        var l_Msg = $"Missing song: {p_Packet.SongName} ({p_Packet.LevelId})";
                        Logger.Instance?.Warning($"[GameplaySync] {l_Msg}");
                        OnLaunchError?.Invoke(l_Msg);
                        return;
                    }

                    if (!Core.LevelHelper.TryGetCharacteristic(p_Packet.CharacteristicSerializedName, out var l_CharSO))
                    {
                        var l_Msg = $"Unknown characteristic: {p_Packet.CharacteristicSerializedName}";
                        OnLaunchError?.Invoke(l_Msg);
                        return;
                    }

                    var l_Difficulty = p_Packet.FreeDifficulty
                        ? m_LobbyManager.GetEffectiveLocalDifficulty(l_Level, l_CharSO, (BeatmapDifficulty)p_Packet.Difficulty)
                        : (BeatmapDifficulty)p_Packet.Difficulty;

                    if (!Core.LevelHelper.HasDifficulty(l_Level, l_CharSO, l_Difficulty))
                    {
                        var l_Msg = $"Difficulty {l_Difficulty} not found on {l_Level.songName}";
                        OnLaunchError?.Invoke(l_Msg);
                        return;
                    }

                    _ = Core.LevelHelper.LoadBeatmapLevelDataAsync(p_Packet.LevelId, (l_LoadedLevel, l_LevelData) =>
                    {
                        Core.MainThreadDispatcher.Enqueue(() =>
                        {
                            if (m_LobbyManager == null || !m_LobbyManager.IsInLobby)
                                return;

                            long l_MatchId = p_Packet.StartTimestampUtcMs;
                            if (l_MatchId != 0 && m_LobbyManager.CurrentMatchId != 0 && m_LobbyManager.CurrentMatchId != l_MatchId)
                                return;

                            if (l_LevelData == null)
                            {
                                var l_Msg = $"Cannot start map (unowned DLC or failed load): {p_Packet.SongName}";
                                Logger.Instance?.Warning($"[GameplaySync] {l_Msg}");
                                OnLaunchError?.Invoke(l_Msg);
                                return;
                            }

                            var l_EffectiveMods = p_Packet.FreeModifiers
                                ? m_LobbyManager.GetEffectiveLocalModifiers(p_Packet.Modifiers)
                                : p_Packet.Modifiers;

                            if (p_Packet.SkipBarrier)
                            {
                                ExecuteStartBeatmapLevel(
                                    l_LoadedLevel ?? l_Level,
                                    l_CharSO,
                                    l_Difficulty,
                                    l_LevelData,
                                    l_EffectiveMods?.ToGameplayModifiers()
                                );
                                return;
                            }

                            if (l_MatchId != 0 && m_ReceivedLaunchGoMatchId == l_MatchId)
                            {
                                m_LobbyManager.NotifyMapLoaded(l_MatchId);
                                ExecuteStartBeatmapLevel(
                                    l_LoadedLevel ?? l_Level,
                                    l_CharSO,
                                    l_Difficulty,
                                    l_LevelData,
                                    l_EffectiveMods?.ToGameplayModifiers()
                                );
                                return;
                            }

                            m_PendingMatchId = l_MatchId;
                            m_PendingLaunchAction = () => ExecuteStartBeatmapLevel(
                                l_LoadedLevel ?? l_Level,
                                l_CharSO,
                                l_Difficulty,
                                l_LevelData,
                                l_EffectiveMods?.ToGameplayModifiers()
                            );

                            if (m_BarrierCoroutine != null)
                                Core.MainThreadDispatcher.StopCoroutineSafe(m_BarrierCoroutine);
                            m_BarrierCoroutine = Core.MainThreadDispatcher.StartCoroutineSafe(Coroutine_LaunchBarrierFallback(l_MatchId));

                            m_LobbyManager.NotifyMapLoaded(l_MatchId);
                        });
                    });
                }
                catch (Exception l_Ex)
                {
                    Logger.Instance?.Error("[GameplaySync.HandleStartSong] Error:");
                    Logger.Instance?.Error(l_Ex);
                    OnLaunchError?.Invoke(l_Ex.Message);
                }
            });
        }

        private void HandleLaunchGo(long p_MatchId)
        {
            Core.MainThreadDispatcher.Enqueue(() =>
            {
                if (p_MatchId != 0)
                    m_ReceivedLaunchGoMatchId = p_MatchId;
                TryExecutePendingLaunch(p_MatchId);
            });
        }

        private IEnumerator Coroutine_LaunchBarrierFallback(long p_MatchId)
        {
            yield return new WaitForSecondsRealtime(3.5f);
            TryExecutePendingLaunch(p_MatchId);
        }

        private void TryExecutePendingLaunch(long p_MatchId)
        {
            if (m_LobbyManager == null || !m_LobbyManager.IsInLobby)
            {
                ClearPendingLaunch();
                return;
            }

            if (m_PendingLaunchAction == null || m_PendingMatchId != p_MatchId)
                return;

            var l_Action = m_PendingLaunchAction;
            m_PendingLaunchAction = null;
            m_PendingMatchId = 0;

            if (m_BarrierCoroutine != null)
            {
                Core.MainThreadDispatcher.StopCoroutineSafe(m_BarrierCoroutine);
                m_BarrierCoroutine = null;
            }

            l_Action.Invoke();
        }

        private void ExecuteStartBeatmapLevel(
            BeatmapLevel p_Level,
            BeatmapCharacteristicSO p_CharSO,
            BeatmapDifficulty p_Difficulty,
            IBeatmapLevelData p_LevelData,
            GameplayModifiers p_Modifiers,
            PracticeSettings p_PracticeSettings = null,
            bool p_SaveLocalProgress = true)
        {
            try
            {
                IsLaunchingFromSync = true;
                SteamMultiplayer.IsSelectingSongInSolo = false;
                Patches.SoloPickerHelper.StopSongPreview();
                Patches.SoloPickerHelper.RestoreDetailViewActionButton();

                SteamMultiplayer.Instance?.DismissLobby(true);

                var l_GameMFC = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
                if (l_GameMFC != null
                    && l_GameMFC._soloFreePlayFlowCoordinator != null
                    && l_GameMFC._childFlowCoordinator == l_GameMFC._soloFreePlayFlowCoordinator)
                {
                    l_GameMFC.DismissFlowCoordinator(
                        l_GameMFC._soloFreePlayFlowCoordinator,
                        HMUI.ViewController.AnimationDirection.Horizontal,
                        null,
                        true
                    );
                }

                var l_PlayerData = Resources.FindObjectsOfTypeAll<PlayerDataModel>().FirstOrDefault()?.playerData;
                var l_ColorScheme = (l_PlayerData != null && l_PlayerData.colorSchemesSettings != null && l_PlayerData.colorSchemesSettings.overrideDefaultColors)
                    ? l_PlayerData.colorSchemesSettings.GetSelectedColorScheme()
                    : null;
                ColorOverrideType? l_ColorOverrideType = l_PlayerData?.colorSchemesSettings?.colorOverrideType;

                if (!TryFindBeatSaberKey(p_Level, p_CharSO, p_Difficulty, out var l_BeatmapKey))
                {
                    var l_Msg = $"Missing beatmap key for '{p_Level.levelID}' ({p_CharSO?.serializedName}/{p_Difficulty})";
                    Logger.Instance?.Error($"[GameplaySync.ExecuteStartBeatmapLevel] {l_Msg}");
                    OnLaunchError?.Invoke(l_Msg);
                    return;
                }

                StartStandardBeatmapLevel(
                    p_Level: p_Level,
                    p_BeatmapKey: l_BeatmapKey,
                    p_BeatmapLevelData: p_LevelData,
                    p_OverrideEnvironmentSettings: l_PlayerData?.overrideEnvironmentSettings,
                    p_ColorScheme: l_ColorScheme,
                    p_ColorOverrideType: l_ColorOverrideType,
                    p_GameplayModifiers: p_Modifiers,
                    p_PlayerSettings: l_PlayerData?.playerSpecificSettings,
                    p_SongFinishedCallback: p_SaveLocalProgress
                        ? (Action<StandardLevelScenesTransitionSetupData, LevelCompletionResults>)((p_Transition, p_Results) => SaveLocalBeatSaberProgress(l_BeatmapKey, p_Results))
                        : null,
                    p_PracticeSettings: p_PracticeSettings
                );
            }
            catch (Exception l_Ex)
            {
                PendingLateJoinSpectate = false;
                m_PendingLateJoinTargetId = 0;
                Logger.Instance?.Error("[GameplaySync.ExecuteStartBeatmapLevel] Error:");
                Logger.Instance?.Error(l_Ex);
                OnLaunchError?.Invoke(l_Ex.Message);
            }
            finally
            {
                IsLaunchingFromSync = false;
            }
        }

        private static bool TryFindBeatSaberKey(
            BeatmapLevel p_Level,
            BeatmapCharacteristicSO p_CharSO,
            BeatmapDifficulty p_Difficulty,
            out BeatmapKey p_BeatmapKey)
        {
            p_BeatmapKey = default;
            if (p_Level == null || p_CharSO == null)
                return false;

            foreach (var l_Key in p_Level.GetBeatmapKeys())
            {
                if (l_Key.gameplayType != GameplayType.BeatSaber)
                    continue;
                if (l_Key.characteristic.SerializedName() != p_CharSO.serializedName)
                    continue;
                if (l_Key.difficulty != p_Difficulty)
                    continue;

                p_BeatmapKey = l_Key;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Launches a BeatmapLevel directly through Beat Saber's MenuTransitionsHelper so PracticeSettings
        /// (late-join spectate) works without depending on custom ChatPlexSDK_BS overloads.
        /// </summary>
        private static void StartStandardBeatmapLevel(
            BeatmapLevel p_Level,
            BeatmapKey p_BeatmapKey,
            IBeatmapLevelData p_BeatmapLevelData,
            OverrideEnvironmentSettings p_OverrideEnvironmentSettings,
            ColorScheme p_ColorScheme,
            ColorOverrideType? p_ColorOverrideType,
            GameplayModifiers p_GameplayModifiers,
            PlayerSpecificSettings p_PlayerSettings,
            Action<StandardLevelScenesTransitionSetupData, LevelCompletionResults> p_SongFinishedCallback,
            PracticeSettings p_PracticeSettings,
            string p_MenuButtonText = "Menu")
        {
            var l_Solo = Resources.FindObjectsOfTypeAll<SoloFreePlayFlowCoordinator>()
                .FirstOrDefault(x => x._menuTransitionsHelper != null && x._environmentsListModel != null);

            MenuTransitionsHelper l_Transitions = l_Solo?._menuTransitionsHelper;
            EnvironmentsListModel l_Environments = l_Solo?._environmentsListModel;

            if (l_Transitions == null || l_Environments == null)
            {
                var l_Main = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>()
                    .FirstOrDefault(x => x._menuTransitionsHelper != null);
                var l_Simple = Resources.FindObjectsOfTypeAll<SimpleLevelStarter>()
                    .FirstOrDefault(x => x._environmentsListModel != null);

                l_Transitions = l_Transitions ?? l_Main?._menuTransitionsHelper ?? l_Simple?._menuTransitionsHelper;
                l_Environments = l_Environments ?? l_Simple?._environmentsListModel;
            }

            if (l_Transitions == null || l_Environments == null)
                throw new InvalidOperationException("Invalid MenuTransitionsHelper or EnvironmentsListModel");

            Core.GameLifecycle.WarmUpBeatLeaderSubmission();

            var l_AdditionalInfo = new GameplayAdditionalInformation(
                backButtonText: p_MenuButtonText
            );

            l_Transitions.StartStandardLevel(
                gameMode: GameMode.Solo,
                beatmapKey: in p_BeatmapKey,
                beatmapLevel: p_Level,
                overrideEnvironmentSettings: p_OverrideEnvironmentSettings,
                playerOverrideColorScheme: p_ColorScheme,
                playerOverrideLightshowColors: p_ColorScheme != null && p_ColorOverrideType == ColorOverrideType.All,
                gameplayModifiers: p_GameplayModifiers ?? new GameplayModifiers(),
                playerSpecificSettings: p_PlayerSettings ?? new PlayerSpecificSettings(),
                practiceSettings: p_PracticeSettings,
                environmentsListModel: l_Environments,
                gameplayAdditionalInformation: l_AdditionalInfo,
                beforeSceneSwitchToGameplayCallback: null,
                afterSceneSwitchToGameplayCallback: null,
                levelFinishedCallback: p_SongFinishedCallback,
                levelRestartedCallback: null,
                // 1.47 accepts either the injected model or explicit data, never both.
                beatmapLevelData: l_Transitions._beatmapLevelsModel == null ? p_BeatmapLevelData : null
            );
        }

        private static void SaveLocalBeatSaberProgress(BeatmapKey p_BeatmapKey, LevelCompletionResults p_Results)
        {
            try
            {
                if (p_Results == null || !p_BeatmapKey.IsValid())
                    return;

                bool l_Cleared = p_Results.levelEndStateType == LevelCompletionResults.LevelEndStateType.Cleared;
                bool l_Failed = p_Results.levelEndStateType == LevelCompletionResults.LevelEndStateType.Failed;
                if (!l_Cleared && !l_Failed)
                    return;

                var l_PlayerDataModel = Resources.FindObjectsOfTypeAll<PlayerDataModel>().FirstOrDefault();
                var l_PlayerData = l_PlayerDataModel?.playerData;
                if (l_PlayerData == null)
                    return;

                var l_Stats = l_PlayerData.GetOrCreatePlayerLevelStatsData(in p_BeatmapKey);
                l_PlayerData.IncreaseNumberOfGameplays(l_Stats);
                l_PlayerData.playerAllOverallStatsData?.soloFreePlayOverallStatsData?.UpdateWithLevelCompletionResults(p_Results);

                if (l_Cleared && !p_Results.invalidated && !p_Results.gameplayModifiers.zenMode)
                    l_Stats.UpdateScoreData(p_Results.score.modified, p_Results.maxCombo, p_Results.fullCombo, p_Results.rank);

                l_PlayerDataModel.FireAsyncSaveAndForget();
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[GameplaySync.SaveLocalBeatSaberProgress] {l_Ex.Message}");
            }
        }

        private void OnLevelStarted(Core.LevelStartInfo p_LevelData)
        {
            if (!m_LobbyManager.IsInLobby)
                return;

            m_WasInCoopMatch = true;
            m_CurrentScore = 0;
            m_CurrentCombo = 0;
            m_CurrentMaxCombo = 0;
            m_CurrentAccuracy = 100f;
            m_CurrentMisses = 0;
            m_CurrentFullCombo = true;
            m_CurrentFailed = false;
            m_DidSpectateThisLevel = false;
            CurrentSyncDriftSeconds = 0f;
            m_LastSongTimeBroadcast = 0f;
            m_LastSpectatorSeekTime = 0f;
            m_AudioBarrierAlreadyReleasedForLevel = false;
            Patches.NonBlockingPauseState.Reset();

            bool l_LateJoin = PendingLateJoinSpectate;
            PendingLateJoinSpectate = false;
            m_IsLateJoinSpectator = l_LateJoin;

            ResetSpectatorState();
            if (l_LateJoin)
            {
                m_SpectateTargetSteamId = m_PendingLateJoinTargetId;
                m_PendingLateJoinTargetId = 0;
            }

            m_ScoreDirty = false;
            m_LastSentTime = 0f;

            // Late-join spectators should not mark themselves InGame so they don't appear as active/failed players on HUDs or block Session Standings
            if (!l_LateJoin)
                m_LobbyManager.SetInGame(true);

            if (m_HookCoroutine != null)
                Core.MainThreadDispatcher.StopCoroutineSafe(m_HookCoroutine);
            if (m_ScoreFlushCoroutine != null)
                Core.MainThreadDispatcher.StopCoroutineSafe(m_ScoreFlushCoroutine);

            m_HookCoroutine = Core.MainThreadDispatcher.StartCoroutineSafe(Coroutine_HookGameplayControllers());
            m_ScoreFlushCoroutine = Core.MainThreadDispatcher.StartCoroutineSafe(Coroutine_ScoreFlushLoop());
        }

        private void OnLevelEnded(Core.LevelEndInfo p_Completion)
        {
            bool l_WasLateJoin = m_IsLateJoinSpectator;
            bool l_WasSpectating = m_DidSpectateThisLevel;
            m_IsLateJoinSpectator = false;
            m_DidSpectateThisLevel = false;
            m_SkipAudioBarrierForNextSong = false;
            m_LobbyManager?.ClearSkipAudioBarrierForCurrentMatch();

            UnhookGameplay();

            if (!m_LobbyManager.IsInLobby)
                return;

            // Late-join spectators never submit results and only clear InGame if it was somehow set
            if (l_WasLateJoin)
            {
                if (m_LobbyManager.LocalInGame)
                    m_LobbyManager.SetInGame(false);
                return;
            }

            // Record and broadcast final match results BEFORE SetInGame(false) so the last finisher's
            // score is always present when Session Standings evaluates match completion.
            if (l_WasSpectating)
            {
                m_LobbyManager.NotifySongFinished(
                    m_CurrentScore,
                    m_CurrentMaxCombo,
                    m_CurrentAccuracy,
                    m_CurrentMisses,
                    m_CurrentFullCombo,
                    false
                );
                m_LobbyManager.SetInGame(false);
                return;
            }

            if (p_Completion?.Results == null)
            {
                m_LobbyManager.SetInGame(false);
                return;
            }

            var l_Res = p_Completion.Results;
            var l_Misses = l_Res.missedCutsCount + l_Res.badCutsCount;
            var l_FullCombo = l_Res.fullCombo;
            var l_Cleared = l_Res.levelEndStateType == LevelCompletionResults.LevelEndStateType.Cleared;
            var l_Quit = l_Res.levelEndStateType == LevelCompletionResults.LevelEndStateType.Incomplete;
            var l_Stats = ComputeLevelEndStats(
                l_Res.score.modified,
                l_Res.score.multiplied,
                p_Completion.MaxMultipliedScore,
                l_Misses,
                l_Cleared,
                m_CurrentAccuracy
            );

            m_LobbyManager.NotifySongFinished(l_Stats.Score, l_Res.maxCombo, l_Stats.Accuracy, l_Misses, l_FullCombo, l_Cleared, l_Quit);
            m_LobbyManager.SetInGame(false);
        }

        internal static (int Score, float Accuracy) ComputeLevelEndStats(
            int p_ModifiedScore,
            int p_MultipliedScore,
            int p_MaxMultipliedScore,
            int p_Misses,
            bool p_Cleared,
            float p_CurrentAccuracy)
        {
            int l_Score = Math.Max(0, p_ModifiedScore);
            float l_Acc;
            if (p_MultipliedScore <= 0 && p_Misses <= 0)
            {
                l_Acc = 0f;
            }
            else if (p_Cleared && p_MaxMultipliedScore > 0)
            {
                l_Acc = (float)Math.Round(100.0f * Core.LevelHelper.ComputeAccuracy(p_MaxMultipliedScore, p_MultipliedScore), 2);
            }
            else
            {
                l_Acc = (float)Math.Round(Mathf.Clamp(p_CurrentAccuracy, 0f, 100f), 2);
            }

            return (l_Score, l_Acc);
        }

        private void OnGameplayManagerLevelDidStart()
        {
            if (m_IsLateJoinSpectator && !IsSpectating && m_GameplayManager != null)
            {
                m_LastSpectatorSeekTime = 0f;
                if (!TryEnterSpectatorMode(m_GameplayManager))
                    ExitSpectatorEarly();
            }
        }

        private IEnumerator Coroutine_HookGameplayControllers()
        {
            for (int l_Try = 0; l_Try < 30; ++l_Try)
            {
                m_ScoreController = Resources.FindObjectsOfTypeAll<ScoreController>().FirstOrDefault();
                m_RelativeScoreCounter = Resources.FindObjectsOfTypeAll<RelativeScoreAndImmediateRankCounter>().FirstOrDefault();
                m_ComboController = Resources.FindObjectsOfTypeAll<ComboController>().FirstOrDefault();
                m_GameEnergyCounter = Resources.FindObjectsOfTypeAll<GameEnergyCounter>().FirstOrDefault();
                m_PauseController = Resources.FindObjectsOfTypeAll<PauseController>().FirstOrDefault();
                m_GameplayManager = Resources.FindObjectsOfTypeAll<StandardLevelGameplayManager>().FirstOrDefault();

                if (m_ScoreController != null && m_RelativeScoreCounter != null && m_ComboController != null && m_GameplayManager != null)
                    break;

                yield return new WaitForSeconds(0.1f);
            }

            if (m_PauseController == null)
                m_PauseController = Resources.FindObjectsOfTypeAll<PauseController>().FirstOrDefault();
            if (m_GameplayManager == null)
                m_GameplayManager = Resources.FindObjectsOfTypeAll<StandardLevelGameplayManager>().FirstOrDefault();

            if (m_GameplayManager != null)
            {
                m_AudioTimeSyncController = m_GameplayManager._audioTimeSyncController
                    ?? Resources.FindObjectsOfTypeAll<AudioTimeSyncController>().FirstOrDefault();
                m_GameSongController = m_GameplayManager._gameSongController
                    ?? Resources.FindObjectsOfTypeAll<GameSongController>().FirstOrDefault();
                m_BeatmapCallbacksController = m_GameplayManager._beatmapCallbacksController;
                m_GameplayManager.levelDidStartEvent += OnGameplayManagerLevelDidStart;
            }
            else
            {
                m_AudioTimeSyncController = Resources.FindObjectsOfTypeAll<AudioTimeSyncController>().FirstOrDefault();
                m_GameSongController = Resources.FindObjectsOfTypeAll<GameSongController>().FirstOrDefault();
            }

            if (m_ScoreController != null)
                m_ScoreController.scoreDidChangeEvent += OnScoreDidChange;

            if (m_ComboController != null)
                m_ComboController.comboDidChangeEvent += OnComboDidChange;

            if (m_RelativeScoreCounter != null)
                m_RelativeScoreCounter.relativeScoreOrImmediateRankDidChangeEvent += OnRelativeScoreChanged;

            if (m_GameEnergyCounter != null)
                m_GameEnergyCounter.gameEnergyDidReach0Event += OnGameEnergyReached0;

            if (m_PauseController != null)
            {
                m_PauseController.didPauseEvent += OnDidPause;
                m_PauseController.didResumeEvent += OnDidResume;
            }

            if (m_ScoreController != null && m_ScoreController._beatmapObjectManager != null)
            {
                m_BeatmapObjectManager = m_ScoreController._beatmapObjectManager;
                m_BeatmapObjectManager.noteWasCutEvent += OnNoteWasCut;
                m_BeatmapObjectManager.noteWasMissedEvent += OnNoteWasMissed;
            }

            // If late-join spectating and gameplay already started before we finished hooking, enter spectator immediately
            if (m_IsLateJoinSpectator && !IsSpectating && m_GameplayManager != null
                && m_GameplayManager._gameState == StandardLevelGameplayManager.GameState.Playing)
            {
                m_LastSpectatorSeekTime = 0f;
                if (!TryEnterSpectatorMode(m_GameplayManager))
                    ExitSpectatorEarly();
            }
        }

        private IEnumerator Coroutine_ScoreFlushLoop()
        {
            var l_Wait = new WaitForSecondsRealtime(0.15f);
            while (true)
            {
                yield return l_Wait;

                if (m_ScoreDirty && !IsSpectating && !m_IsLateJoinSpectator)
                {
                    m_ScoreDirty = false;
                    m_LastSentTime = Time.realtimeSinceStartup;
                    m_LobbyManager.UpdateLocalScore(m_CurrentScore, m_CurrentCombo, m_CurrentAccuracy, m_CurrentMisses, m_CurrentFullCombo, m_CurrentFailed);
                }

                TickSongTimeSyncAndDrift();
            }
        }

        private void TickSongTimeSyncAndDrift()
        {
            if (m_LobbyManager == null || !m_LobbyManager.IsInLobby || m_AudioTimeSyncController == null || !m_AudioTimeSyncController)
            {
                CurrentSyncDriftSeconds = 0f;
                return;
            }

            if (m_AudioTimeSyncController.state != IAudioTimeSource.State.Playing)
                return;

            float l_Now = Time.realtimeSinceStartup;

            // Broadcast 2 Hz song-time telemetry while actively playing for tight spectator alignment
            if (!IsSpectating && !m_IsLateJoinSpectator && !m_CurrentFailed && l_Now - m_LastSongTimeBroadcast >= 0.5f)
            {
                m_LastSongTimeBroadcast = l_Now;
                m_LobbyManager.SendSongTimeSync(m_AudioTimeSyncController.songTime, m_AudioTimeSyncController.timeScale);
            }

            // Choose reference peer for drift calculation
            LobbyMemberState l_RefPeer = null;
            if (IsSpectating && m_SpectateTargetSteamId != 0)
            {
                m_LobbyManager.TryGetMember(m_SpectateTargetSteamId, out l_RefPeer);
            }
            else if (!m_LobbyManager.IsHost && SteamAPI.IsSteamRunning())
            {
                var l_HostId = SteamMatchmaking.GetLobbyOwner(m_LobbyManager.LobbyId);
                if (l_HostId.IsValid() && m_LobbyManager.TryGetMember(l_HostId.m_SteamID, out var l_Host)
                    && l_Host.InGame && !l_Host.Failed && !l_Host.IsPaused && l_Host.LastSongTimeLocalRxTime > 0f)
                {
                    l_RefPeer = l_Host;
                }
            }

            if (l_RefPeer == null || l_RefPeer.LastSongTimeLocalRxTime <= 0f || l_RefPeer.IsPaused || l_RefPeer.Failed)
            {
                CurrentSyncDriftSeconds = 0f;
                return;
            }

            float l_SampleAge = l_Now - l_RefPeer.LastSongTimeLocalRxTime;
            if (l_SampleAge > 4.0f)
            {
                CurrentSyncDriftSeconds = 0f;
                return;
            }

            float l_HalfRttSec = l_RefPeer.PingMs > 0 ? l_RefPeer.PingMs * 0.0005f : 0.025f;
            float l_Scale = l_RefPeer.SongTimeScale > 0.05f ? l_RefPeer.SongTimeScale : 1.0f;
            // While spectating, align cubes directly to the rendered pose's song time:
            // Both SongTimeSync and AvatarPose travel over P2P (+HalfRTT), and AvatarSyncManager holds
            // spectated poses for SpectatorPoseDelaySeconds, so HalfRTT cancels out exactly!
            float l_ExpectedTime = IsSpectatingPlaying
                ? l_RefPeer.LastSongTime + (l_SampleAge - AvatarSyncManager.SpectatorPoseDelaySeconds) * l_Scale
                : l_RefPeer.LastSongTime + (l_SampleAge + l_HalfRttSec) * l_Scale;
            float l_LocalTime = m_AudioTimeSyncController.songTime;
            float l_Drift = l_LocalTime - l_ExpectedTime;
            CurrentSyncDriftSeconds = l_Drift;

            // Only apply drift correction while spectating (never seek an actively playing player!)
            if (!IsSpectatingPlaying || m_IsSpectatorBriefPausing)
                return;

            if (l_Now - m_LastSpectatorSeekTime < 1.25f)
                return;

            if (l_Drift < -0.18f)
            {
                // Spectator is behind -> safe forward-seek (DissolveAllObjects + SeekTo + ManualUpdate).
                // Beat Saber's AudioTimeSyncController.SeekTo(startTimeOffset) computes:
                //   _songTime = _startSongTime + startTimeOffset * timeScale
                float l_SongLength = m_AudioTimeSyncController.songLength;
                float l_StartSongTime = m_AudioTimeSyncController.startSongTime;
                if (l_SongLength > 0f && l_ExpectedTime >= l_StartSongTime && l_ExpectedTime < l_SongLength - 1.5f)
                {
                    m_LastSpectatorSeekTime = l_Now;
                    try
                    {
                        float l_TimeScale = m_AudioTimeSyncController.timeScale > 0.05f ? m_AudioTimeSyncController.timeScale : 1.0f;
                        float l_SeekOffset = (l_ExpectedTime - l_StartSongTime) / l_TimeScale;
                        m_BeatmapObjectManager?.DissolveAllObjects();
                        if (m_GameSongController != null && m_GameSongController)
                            m_GameSongController.SeekTo(l_SeekOffset);
                        else
                            m_AudioTimeSyncController.SeekTo(l_SeekOffset);
                        m_BeatmapCallbacksController?.ManualUpdate(l_ExpectedTime);
                        CurrentSyncDriftSeconds = 0f;
                    }
                    catch (Exception l_Ex)
                    {
                        Logger.Instance?.Warning($"[GameplaySync] Spectator forward-seek warning: {l_Ex.Message}");
                    }
                }
            }
            else if (l_Drift > 0.065f)
            {
                // Spectator is ahead of rendered sabers -> brief micro-pause to lock cubes 1:1 with swings
                m_LastSpectatorSeekTime = l_Now;
                float l_PauseDur = Mathf.Clamp(l_Drift / l_Scale, 0.05f, 3.0f);
                if (m_SpectatorPauseDriftCoroutine != null)
                    Core.MainThreadDispatcher.StopCoroutineSafe(m_SpectatorPauseDriftCoroutine);
                m_SpectatorPauseDriftCoroutine = Core.MainThreadDispatcher.StartCoroutineSafe(Coroutine_BriefSpectatorPause(l_PauseDur));
            }
        }

        private IEnumerator Coroutine_BriefSpectatorPause(float p_Seconds)
        {
            m_IsSpectatorBriefPausing = true;
            bool l_Paused = false;
            try
            {
                if (m_AudioTimeSyncController != null && m_AudioTimeSyncController && m_AudioTimeSyncController.state == IAudioTimeSource.State.Playing)
                {
                    m_AudioTimeSyncController.Pause();
                    l_Paused = true;
                }

                float l_End = Time.realtimeSinceStartup + p_Seconds;
                while (IsSpectatingPlaying && Time.realtimeSinceStartup < l_End)
                    yield return null;
            }
            finally
            {
                if (l_Paused && m_AudioTimeSyncController != null && m_AudioTimeSyncController && IsSpectatingPlaying)
                {
                    try { m_AudioTimeSyncController.Resume(); } catch { }
                }
                m_IsSpectatorBriefPausing = false;
                m_SpectatorPauseDriftCoroutine = null;
            }
        }

        private void UnhookGameplay()
        {
            ClearAudioBarrierState();
            ResetSpectatorState();

            if (m_HookCoroutine != null)
            {
                Core.MainThreadDispatcher.StopCoroutineSafe(m_HookCoroutine);
                m_HookCoroutine = null;
            }

            if (m_ScoreFlushCoroutine != null)
            {
                Core.MainThreadDispatcher.StopCoroutineSafe(m_ScoreFlushCoroutine);
                m_ScoreFlushCoroutine = null;
            }

            if (m_GameplayManager != null)
            {
                m_GameplayManager.levelDidStartEvent -= OnGameplayManagerLevelDidStart;
                m_GameplayManager = null;
            }

            m_AudioTimeSyncController = null;
            m_GameSongController = null;
            m_BeatmapCallbacksController = null;
            CurrentSyncDriftSeconds = 0f;

            if (m_BeatmapObjectManager != null)
            {
                m_BeatmapObjectManager.noteWasCutEvent -= OnNoteWasCut;
                m_BeatmapObjectManager.noteWasMissedEvent -= OnNoteWasMissed;
                m_BeatmapObjectManager = null;
            }

            if (m_ScoreController != null)
            {
                m_ScoreController.scoreDidChangeEvent -= OnScoreDidChange;
                m_ScoreController = null;
            }

            if (m_ComboController != null)
            {
                m_ComboController.comboDidChangeEvent -= OnComboDidChange;
                m_ComboController = null;
            }

            if (m_RelativeScoreCounter != null)
            {
                m_RelativeScoreCounter.relativeScoreOrImmediateRankDidChangeEvent -= OnRelativeScoreChanged;
                m_RelativeScoreCounter = null;
            }

            if (m_GameEnergyCounter != null)
            {
                m_GameEnergyCounter.gameEnergyDidReach0Event -= OnGameEnergyReached0;
                m_GameEnergyCounter = null;
            }

            if (m_PauseController != null)
            {
                m_PauseController.didPauseEvent -= OnDidPause;
                m_PauseController.didResumeEvent -= OnDidResume;
                m_PauseController = null;
            }
            Patches.NonBlockingPauseState.Reset();
        }

        private void OnDidPause()
        {
            // Never broadcast PlayerPause(true) for a spectating player
            if (IsSpectating)
                return;

            if (m_LobbyManager != null && m_LobbyManager.IsInLobby)
                m_LobbyManager.SetLocalPaused(true);
        }

        private void OnDidResume()
        {
            if (IsSpectating)
            {
                // Allow immediate forward-seek catch-up after unpausing in spectator mode
                m_LastSpectatorSeekTime = 0f;
                return;
            }

            if (m_LobbyManager != null && m_LobbyManager.IsInLobby)
                m_LobbyManager.SetLocalPaused(false);
        }

        private void OnGameEnergyReached0()
        {
            if (IsSpectating || m_IsLateJoinSpectator)
                return;

            if (m_GameplayManager != null && m_GameplayManager._initData != null && m_GameplayManager._initData.continueGameplayWith0Energy)
                return;

            if (m_GameEnergyCounter != null && m_GameEnergyCounter.noFail)
                return;

            var l_Mods = m_LobbyManager.GetEffectiveLocalModifiers();
            if (l_Mods != null && l_Mods.NoFail && !l_Mods.InstaFail && !l_Mods.BatteryLives)
                return;

            m_CurrentFailed = true;
            m_ScoreDirty = false;
            m_LastSentTime = Time.realtimeSinceStartup;
            m_LobbyManager.UpdateLocalScore(m_CurrentScore, m_CurrentCombo, m_CurrentAccuracy, m_CurrentMisses, m_CurrentFullCombo, true);
        }

        private static void EnsureSaberColorReflection()
        {
            if (s_SaberColorReflectionInit)
                return;
            s_SaberColorReflectionInit = true;

            const BindingFlags l_Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            try
            {
                s_FakeGlowSpriteField = typeof(SetSaberFakeGlowColor).GetField("_parametric3SliceSprite", l_Flags);
                if (s_FakeGlowSpriteField != null)
                {
                    s_SpriteColorField = s_FakeGlowSpriteField.FieldType.GetField("color", l_Flags);
                    s_SpriteRefreshMethod = s_FakeGlowSpriteField.FieldType.GetMethod("Refresh", l_Flags);
                }

                s_ModelLightField = typeof(SaberModelController).GetField("_saberLight", l_Flags);
                if (s_ModelLightField != null)
                    s_LightColorProp = s_ModelLightField.FieldType.GetProperty("color", l_Flags);

                s_ModelTrailField = typeof(SaberModelController).GetField("_saberTrail", l_Flags);
                if (s_ModelTrailField != null)
                {
                    var l_TrailType = s_ModelTrailField.FieldType;
                    s_TrailColorField = l_TrailType.GetField("_color", l_Flags);
                    s_TrailColorOverwriteField = l_TrailType.GetField("_colorOverwrite", l_Flags);
                    s_TrailForcedColorField = l_TrailType.GetField("_forcedColor", l_Flags);
                    s_TrailResetMethod = l_TrailType.GetMethod("ResetTrailData", l_Flags);
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[GameplaySync.EnsureSaberColorReflection] {l_Ex.Message}");
            }
        }

        private static void TintSaberVisuals(Saber p_Saber, Color p_Color)
        {
            if (p_Saber == null || !p_Saber)
                return;

            EnsureSaberColorReflection();

            try
            {
                var l_Model = p_Saber.GetComponentInChildren<SaberModelController>(true);
                if (l_Model == null)
                    return;

                if (l_Model._setSaberGlowColors != null)
                {
                    for (int l_I = 0; l_I < l_Model._setSaberGlowColors.Length; ++l_I)
                    {
                        var l_Glow = l_Model._setSaberGlowColors[l_I];
                        if (l_Glow == null || l_Glow._meshRenderer == null || l_Glow._propertyTintColorPairs == null)
                            continue;

                        if (l_Glow._materialPropertyBlock == null)
                            l_Glow._materialPropertyBlock = new MaterialPropertyBlock();

                        for (int l_J = 0; l_J < l_Glow._propertyTintColorPairs.Length; ++l_J)
                        {
                            var l_Pair = l_Glow._propertyTintColorPairs[l_J];
                            if (l_Pair != null && !string.IsNullOrEmpty(l_Pair.property))
                                l_Glow._materialPropertyBlock.SetColor(l_Pair.property, p_Color * l_Pair.tintColor);
                        }

                        l_Glow._meshRenderer.SetPropertyBlock(l_Glow._materialPropertyBlock);
                    }
                }

                if (l_Model._setSaberFakeGlowColors != null && s_FakeGlowSpriteField != null && s_SpriteColorField != null)
                {
                    for (int l_I = 0; l_I < l_Model._setSaberFakeGlowColors.Length; ++l_I)
                    {
                        var l_Fake = l_Model._setSaberFakeGlowColors[l_I];
                        if (l_Fake == null)
                            continue;

                        var l_Sprite = s_FakeGlowSpriteField.GetValue(l_Fake);
                        if (l_Sprite != null)
                        {
                            s_SpriteColorField.SetValue(l_Sprite, p_Color * l_Fake._tintColor);
                            s_SpriteRefreshMethod?.Invoke(l_Sprite, null);
                        }
                    }
                }

                if (s_ModelLightField != null && s_LightColorProp != null)
                {
                    var l_Light = s_ModelLightField.GetValue(l_Model);
                    if (l_Light != null)
                        s_LightColorProp.SetValue(l_Light, p_Color);
                }

                if (s_ModelTrailField != null && s_TrailColorField != null)
                {
                    var l_Trail = s_ModelTrailField.GetValue(l_Model);
                    if (l_Trail != null)
                    {
                        s_TrailColorField.SetValue(l_Trail, p_Color);
                        if (s_TrailColorOverwriteField != null && s_TrailForcedColorField != null
                            && s_TrailColorOverwriteField.GetValue(l_Trail) is bool l_Overwrite && l_Overwrite)
                        {
                            s_TrailForcedColorField.SetValue(l_Trail, p_Color);
                        }
                        s_TrailResetMethod?.Invoke(l_Trail, null);
                    }
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[GameplaySync.TintSaberVisuals] {l_Ex.Message}");
            }
        }

        private static void RestoreSingleSaberVisuals(Saber p_Saber)
        {
            if (p_Saber == null || !p_Saber)
                return;

            EnsureSaberColorReflection();

            try
            {
                var l_Model = p_Saber.GetComponentInChildren<SaberModelController>(true);
                if (l_Model == null)
                    return;

                l_Model.InitColor(p_Saber.saberType);
                if (s_ModelTrailField != null && s_TrailResetMethod != null)
                {
                    var l_Trail = s_ModelTrailField.GetValue(l_Model);
                    if (l_Trail != null)
                        s_TrailResetMethod.Invoke(l_Trail, null);
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[GameplaySync.RestoreSingleSaberVisuals] {l_Ex.Message}");
            }
        }

        private void ApplySpectatedSaberColors(LobbyMemberState p_Target)
        {
            var l_Skin = p_Target?.AvatarSkin;
            bool l_HasLeft = l_Skin?.leftSaberColor != null && l_Skin.leftSaberColor.Length >= 4;
            bool l_HasRight = l_Skin?.rightSaberColor != null && l_Skin.rightSaberColor.Length >= 4;

            if (!l_HasLeft && !l_HasRight)
            {
                m_AppliedSaberSkinSignature = p_Target?.AvatarSkinSignature;
                if (m_AppliedCustomSaberColors)
                    RestoreLocalSaberColors();
                return;
            }

            if (l_HasLeft && m_SavedLeftSaber != null && m_SavedLeftSaber)
                TintSaberVisuals(m_SavedLeftSaber, AvatarSkinPacket.ToColor(l_Skin.leftSaberColor, Color.red));
            else if (m_AppliedCustomSaberColors)
                RestoreSingleSaberVisuals(m_SavedLeftSaber);

            if (l_HasRight && m_SavedRightSaber != null && m_SavedRightSaber)
                TintSaberVisuals(m_SavedRightSaber, AvatarSkinPacket.ToColor(l_Skin.rightSaberColor, Color.blue));
            else if (m_AppliedCustomSaberColors)
                RestoreSingleSaberVisuals(m_SavedRightSaber);

            m_AppliedCustomSaberColors = true;
            m_AppliedSaberSkinSignature = p_Target?.AvatarSkinSignature;
        }

        private void RestoreLocalSaberColors()
        {
            m_AppliedSaberSkinSignature = null;
            if (!m_AppliedCustomSaberColors)
                return;

            m_AppliedCustomSaberColors = false;
            RestoreSingleSaberVisuals(m_SavedLeftSaber);
            RestoreSingleSaberVisuals(m_SavedRightSaber);
        }

        private void ResetSpectatorState()
        {
            bool l_WasSpectating = IsSpectating;

            if (m_SpectatorCoroutine != null)
            {
                Core.MainThreadDispatcher.StopCoroutineSafe(m_SpectatorCoroutine);
                m_SpectatorCoroutine = null;
            }
            if (m_SpectatorPauseDriftCoroutine != null)
            {
                Core.MainThreadDispatcher.StopCoroutineSafe(m_SpectatorPauseDriftCoroutine);
                m_SpectatorPauseDriftCoroutine = null;
                m_IsSpectatorBriefPausing = false;
            }

            RestoreLocalSaberColors();

            IsSpectating = false;
            ActiveSpectator = null;
            m_SpectatingGameplayManager = null;
            m_SpectateTargetSteamId = 0;
            m_SpectateTargetName = null;
            m_SpectateTargetIndex = 1;
            m_LastSpectateTargetCount = 0;
            m_SpectateNoAliveSince = -1f;
            m_SpecHasInitializedPose = false;
            m_SpecPosVelocity = Vector3.zero;
            m_SpecCurrentPos = Vector3.zero;
            m_SpecCurrentRot = Quaternion.identity;

            if (m_HasSavedCenter)
            {
                if (m_SavedCenterAdjust != null && m_SavedCenterAdjust)
                {
                    m_SavedCenterAdjust.transform.position = m_SavedCenterPos;
                    m_SavedCenterAdjust.transform.rotation = m_SavedCenterRot;
                    m_SavedCenterAdjust.enabled = true;
                }
                m_SavedCenterAdjust = null;
                m_HasSavedCenter = false;
            }

            if (m_SavedLeftSaber != null && m_SavedLeftSaber && m_SavedLeftSaberParent != null && m_SavedLeftSaberParent)
                m_SavedLeftSaber.transform.SetParent(m_SavedLeftSaberParent, true);
            m_SavedLeftSaber = null;
            m_SavedLeftSaberParent = null;

            if (m_SavedRightSaber != null && m_SavedRightSaber && m_SavedRightSaberParent != null && m_SavedRightSaberParent)
                m_SavedRightSaber.transform.SetParent(m_SavedRightSaberParent, true);
            m_SavedRightSaber = null;
            m_SavedRightSaberParent = null;

            if (SteamMultiplayer.Instance?.AvatarSync != null)
            {
                SteamMultiplayer.Instance.AvatarSync.SuppressLocalPoseSend = false;
                SteamMultiplayer.Instance.AvatarSync.SetSpectatedPlayer(0);
            }

            SteamMultiplayer.Instance?.SetSpectatingState(false, null, 0, 0, Vector3.zero, Quaternion.identity);

            if (l_WasSpectating)
            {
                OnSpectatorStateChanged?.Invoke(false, CurrentSpectatorPreset);
                SteamMultiplayer.NotifyCamera2StateChanged();
            }
        }

        internal bool TryGetSpectateWorldHands(out Vector3 p_LeftPos, out Quaternion p_LeftRot, out Vector3 p_RightPos, out Quaternion p_RightRot)
        {
            if (IsSpectating && m_SpectateTargetSteamId != 0 && SteamMultiplayer.Instance?.AvatarSync != null)
                return SteamMultiplayer.Instance.AvatarSync.TryGetSmoothedWorldHands(m_SpectateTargetSteamId, out p_LeftPos, out p_LeftRot, out p_RightPos, out p_RightRot);

            p_LeftPos = Vector3.zero;
            p_LeftRot = Quaternion.identity;
            p_RightPos = Vector3.zero;
            p_RightRot = Quaternion.identity;
            return false;
        }

        public void SetSpectatorPreset(ESpectatorViewPreset p_Preset)
        {
            CurrentSpectatorPreset = ClampPreset((int)p_Preset);
            if (SMConfig.Instance != null)
            {
                SMConfig.Instance.SpectatorPreset = (int)CurrentSpectatorPreset;
                SMConfig.Instance.Save();
            }

            GetPresetTransform(CurrentSpectatorPreset, out m_SpecTargetPos, out m_SpecTargetRot);
            if (!IsSpectating)
                return;

            if (SMConfig.Instance != null && SMConfig.Instance.ComfortSnapSpectator)
                m_SpecSnapNextUpdate = true;

            if (m_SpecSnapNextUpdate)
            {
                m_SpecCurrentPos = m_SpecTargetPos;
                m_SpecCurrentRot = m_SpecTargetRot;
                m_SpecPosVelocity = Vector3.zero;
                if (m_SavedCenterAdjust != null && m_SavedCenterAdjust)
                {
                    m_SavedCenterAdjust.transform.position = m_SpecCurrentPos;
                    m_SavedCenterAdjust.transform.rotation = m_SpecCurrentRot;
                }
            }

            SteamMultiplayer.Instance?.SetSpectatingState(
                true,
                m_SpectateTargetName ?? "Player",
                Math.Max(1, m_SpectateTargetIndex),
                Math.Max(1, m_LastSpectateTargetCount),
                m_SpecTargetPos,
                m_SpecTargetRot
            );

            OnSpectatorStateChanged?.Invoke(true, CurrentSpectatorPreset);
            SteamMultiplayer.NotifyCamera2StateChanged();
        }

        public void CycleSpectatorPreset(int p_Delta)
            => SetSpectatorPreset(ClampPreset((int)CurrentSpectatorPreset + p_Delta));

        internal bool TryEnterSpectatorMode(StandardLevelGameplayManager p_GameplayManager)
        {
            if (IsSpectating || p_GameplayManager == null || !m_LobbyManager.IsInLobby)
                return false;

            var l_Targets = m_LobbyManager.GetSpectateTargetsSnapshot();
            if (l_Targets.Count == 0)
                return false;

            var l_Target = l_Targets.FirstOrDefault(m => m.SteamId.m_SteamID == m_SpectateTargetSteamId) ?? l_Targets[0];

            // If the player failed while the non-blocking pause overlay was open, close it cleanly before entering spectator mode
            Patches.NonBlockingPauseState.ForceCloseIfOpen(p_ReturningToMenu: false);

            CurrentSpectatorPreset = ClampPreset(SMConfig.Instance != null ? SMConfig.Instance.SpectatorPreset : 0);
            IsSpectating = true;
            ActiveSpectator = this;
            m_SpectatingGameplayManager = p_GameplayManager;
            m_DidSpectateThisLevel = true;
            m_SpectateTargetSteamId = l_Target.SteamId.m_SteamID;
            m_SpectateNoAliveSince = -1f;
            m_LastSpectatorSeekTime = 0f;
            m_SpecHasInitializedPose = false;
            m_SpecPosVelocity = Vector3.zero;
            m_ScoreDirty = false;
            m_LastSentTime = Time.realtimeSinceStartup;
            if (!m_IsLateJoinSpectator)
            {
                m_CurrentFailed = true;
                m_LobbyManager.UpdateLocalScore(m_CurrentScore, m_CurrentCombo, m_CurrentAccuracy, m_CurrentMisses, m_CurrentFullCombo, true);
            }

            if (SteamMultiplayer.Instance?.AvatarSync != null)
                SteamMultiplayer.Instance.AvatarSync.SuppressLocalPoseSend = true;

            try
            {
                // Freeze our own ScoreController & energy so real cubes/sabers slicing on stage
                // for the spectated friend never alter our failed score or re-trigger fail.
                m_ScoreController?.SetEnabled(false);

                if (m_GameEnergyCounter != null)
                    m_GameEnergyCounter.enabled = false;

                var l_SaberMgr = Resources.FindObjectsOfTypeAll<SaberManager>()
                    .FirstOrDefault(s => s != null && s.gameObject.activeInHierarchy)
                    ?? Resources.FindObjectsOfTypeAll<SaberManager>().FirstOrDefault();
                if (l_SaberMgr != null)
                {
                    bool l_OneSaber = l_SaberMgr._initData != null && l_SaberMgr._initData.oneSaberMode;
                    SaberType l_OneSaberType = l_OneSaber ? l_SaberMgr._initData.oneSaberType : SaberType.SaberA;

                    l_SaberMgr.enabled = true;
                    l_SaberMgr.disableSabers = false;
                    l_SaberMgr.RefreshSabers();
                    if (l_SaberMgr._leftSaber != null && (!l_OneSaber || l_SaberMgr._leftSaber.saberType == l_OneSaberType))
                    {
                        m_SavedLeftSaber = l_SaberMgr._leftSaber;
                        m_SavedLeftSaberParent = l_SaberMgr._leftSaber.transform.parent;
                        l_SaberMgr._leftSaber.transform.SetParent(l_SaberMgr.transform, true);
                        l_SaberMgr._leftSaber.gameObject.SetActive(true);
                    }
                    if (l_SaberMgr._rightSaber != null && (!l_OneSaber || l_SaberMgr._rightSaber.saberType == l_OneSaberType))
                    {
                        m_SavedRightSaber = l_SaberMgr._rightSaber;
                        m_SavedRightSaberParent = l_SaberMgr._rightSaber.transform.parent;
                        l_SaberMgr._rightSaber.transform.SetParent(l_SaberMgr.transform, true);
                        l_SaberMgr._rightSaber.gameObject.SetActive(true);
                    }
                }

                var l_ObstacleInt = Resources.FindObjectsOfTypeAll<PlayerHeadAndObstacleInteraction>()
                    .FirstOrDefault(o => o != null && o.gameObject.activeInHierarchy)
                    ?? Resources.FindObjectsOfTypeAll<PlayerHeadAndObstacleInteraction>().FirstOrDefault();
                if (l_ObstacleInt != null)
                {
                    l_ObstacleInt._intersectingObstacles?.Clear();
                    l_ObstacleInt._prevFrameNumberOfIntersectingObstaclesCount = 0;
                    l_ObstacleInt.enabled = false;
                }

                var l_EnergyUi = Resources.FindObjectsOfTypeAll<GameEnergyUIPanel>()
                    .FirstOrDefault(e => e != null && e.gameObject.activeInHierarchy)
                    ?? Resources.FindObjectsOfTypeAll<GameEnergyUIPanel>().FirstOrDefault();
                if (l_EnergyUi != null)
                    l_EnergyUi.gameObject.SetActive(false);
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[GameplaySync.TryEnterSpectatorMode] Setup warning: {l_Ex.Message}");
            }

            ApplySpectatorTarget(l_Target, l_Targets);

            if (m_SpectatorCoroutine != null)
                Core.MainThreadDispatcher.StopCoroutineSafe(m_SpectatorCoroutine);
            m_SpectatorCoroutine = Core.MainThreadDispatcher.StartCoroutineSafe(Coroutine_SpectatorLoop());

            OnSpectatorStateChanged?.Invoke(true, CurrentSpectatorPreset);
            SteamMultiplayer.NotifyCamera2StateChanged();
            return true;
        }

        private void ApplySpectatorTarget(LobbyMemberState p_Target, List<LobbyMemberState> p_Targets)
        {
            if (p_Target == null)
                return;

            SteamMultiplayer.Instance?.AvatarSync?.SetSpectatedPlayer(p_Target.SteamId.m_SteamID);
            ApplySpectatedSaberColors(p_Target);

            GetPresetTransform(CurrentSpectatorPreset, out m_SpecTargetPos, out m_SpecTargetRot);

            var l_CenterAdjust = m_SavedCenterAdjust != null && m_SavedCenterAdjust
                ? m_SavedCenterAdjust
                : Resources.FindObjectsOfTypeAll<VRCenterAdjust>().FirstOrDefault(c => c != null && c.gameObject.activeInHierarchy);

            if (l_CenterAdjust != null)
            {
                if (!m_HasSavedCenter)
                {
                    m_SavedCenterAdjust = l_CenterAdjust;
                    m_SavedCenterPos = l_CenterAdjust.transform.position;
                    m_SavedCenterRot = l_CenterAdjust.transform.rotation;
                    m_HasSavedCenter = true;
                }
                l_CenterAdjust.enabled = false;

                if (!m_SpecHasInitializedPose || (SMConfig.Instance != null && SMConfig.Instance.ComfortSnapSpectator))
                {
                    m_SpecCurrentPos = m_SpecTargetPos;
                    m_SpecCurrentRot = m_SpecTargetRot;
                    m_SpecPosVelocity = Vector3.zero;
                    m_SpecHasInitializedPose = true;
                    l_CenterAdjust.transform.position = m_SpecCurrentPos;
                    l_CenterAdjust.transform.rotation = m_SpecCurrentRot;
                }
            }
            else if (!m_SpecHasInitializedPose)
            {
                m_SpecCurrentPos = m_SpecTargetPos;
                m_SpecCurrentRot = m_SpecTargetRot;
                m_SpecHasInitializedPose = true;
            }

            m_SpectateTargetName = p_Target.Name;
            m_LastSpectateTargetCount = p_Targets.Count;
            m_SpectateTargetIndex = Math.Max(0, p_Targets.FindIndex(t => t.SteamId.m_SteamID == p_Target.SteamId.m_SteamID)) + 1;
            SteamMultiplayer.Instance?.SetSpectatingState(
                true,
                p_Target.Name,
                m_SpectateTargetIndex,
                Math.Max(1, p_Targets.Count),
                m_SpecTargetPos,
                m_SpecTargetRot
            );
        }

        private void CycleSpectateTarget(int p_Delta)
        {
            var l_Targets = m_LobbyManager.GetSpectateTargetsSnapshot();
            if (l_Targets.Count <= 1)
                return;

            int l_Cur = l_Targets.FindIndex(t => t.SteamId.m_SteamID == m_SpectateTargetSteamId);
            if (l_Cur < 0)
                l_Cur = 0;

            int l_NextIdx = (l_Cur + p_Delta + l_Targets.Count) % l_Targets.Count;
            var l_Next = l_Targets[l_NextIdx];
            m_SpectateTargetSteamId = l_Next.SteamId.m_SteamID;
            m_LastSpectatorSeekTime = 0f;
            ApplySpectatorTarget(l_Next, l_Targets);
        }

        private static bool ExitSpectatorEarly()
        {
            var l_PauseCtrl = Resources.FindObjectsOfTypeAll<PauseController>()
                .FirstOrDefault(c => c != null && c.gameObject.activeInHierarchy);
            if (l_PauseCtrl != null)
            {
                l_PauseCtrl.HandlePauseMenuManagerDidPressMenuButton();
                return true;
            }

            var l_PauseMenu = Resources.FindObjectsOfTypeAll<PauseMenuManager>().FirstOrDefault();
            if (l_PauseMenu != null)
            {
                l_PauseMenu.MenuButtonPressed();
                return true;
            }

            return false;
        }

        internal void CompleteSpectatingAsFail(StandardLevelGameplayManager p_GameplayManager)
        {
            if (!IsSpectating)
                return;

            bool l_WasLateJoin = m_IsLateJoinSpectator;
            ResetSpectatorState();

            if (l_WasLateJoin)
            {
                ExitSpectatorEarly();
                return;
            }

            if (p_GameplayManager == null)
                return;

            BypassNextFailIntercept = true;
            try
            {
                p_GameplayManager.HandleGameEnergyDidReach0();
            }
            finally
            {
                BypassNextFailIntercept = false;
            }
        }

        private IEnumerator Coroutine_SpectatorLoop()
        {
            VRController l_LeftCtrl = null;
            VRController l_RightCtrl = null;
            bool l_PrevRightTrigger = false;
            float l_LeftTriggerHoldTime = 0f;
            float l_NextTargetCheck = 0f;
            float l_LastPresetSwitchTime = -10f;
            bool l_StickLatched = false;

            while (IsSpectating)
            {
                yield return null;
                if (!IsSpectating)
                    yield break;

                // Smoothly step spectator camera origin (or instant snap if ComfortSnapSpectator is enabled)
                if (m_SavedCenterAdjust != null && m_SavedCenterAdjust)
                {
                    if (m_SpecSnapNextUpdate || (SMConfig.Instance != null && SMConfig.Instance.ComfortSnapSpectator))
                    {
                        m_SpecSnapNextUpdate = false;
                        m_SpecCurrentPos = m_SpecTargetPos;
                        m_SpecCurrentRot = m_SpecTargetRot;
                        m_SpecPosVelocity = Vector3.zero;
                    }
                    else
                    {
                        float l_Dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.0001f, 0.1f);
                        m_SpecCurrentPos = Vector3.SmoothDamp(m_SpecCurrentPos, m_SpecTargetPos, ref m_SpecPosVelocity, 0.22f, Mathf.Infinity, l_Dt);
                        m_SpecCurrentRot = Quaternion.Slerp(m_SpecCurrentRot, m_SpecTargetRot, 1f - Mathf.Exp(-10f * l_Dt));
                    }

                    m_SavedCenterAdjust.transform.position = m_SpecCurrentPos;
                    m_SavedCenterAdjust.transform.rotation = m_SpecCurrentRot;
                }

                // Ignore spectator triggers/keys and auto-fail while the Pause menu (native or non-blocking) is open
                if (Patches.NonBlockingPauseState.IsOpen
                    || (m_SpectatingGameplayManager != null && m_SpectatingGameplayManager._gameState != StandardLevelGameplayManager.GameState.Playing))
                {
                    l_PrevRightTrigger = false;
                    l_LeftTriggerHoldTime = 0f;
                    continue;
                }

                if (l_LeftCtrl == null || !l_LeftCtrl || l_RightCtrl == null || !l_RightCtrl)
                {
                    var l_Ctrls = Resources.FindObjectsOfTypeAll<VRController>();
                    l_LeftCtrl = l_Ctrls.FirstOrDefault(c => c != null && c.isActiveAndEnabled && c.node == UnityEngine.XR.XRNode.LeftHand);
                    l_RightCtrl = l_Ctrls.FirstOrDefault(c => c != null && c.isActiveAndEnabled && c.node == UnityEngine.XR.XRNode.RightHand);
                }

                // Switch player: Right VR Trigger or Tab / RightArrow / LeftArrow
                bool l_RightTrigger = l_RightCtrl != null && l_RightCtrl.triggerValue > 0.75f;
                bool l_RightPressed = l_RightTrigger && !l_PrevRightTrigger;
                l_PrevRightTrigger = l_RightTrigger;

                // Switch camera angle preset: VR Thumbstick X (deadzone + cooldown) or C / V keys
                float l_StickX = 0f;
                if (l_RightCtrl != null && Mathf.Abs(l_RightCtrl.thumbstick.x) > Mathf.Abs(l_StickX))
                    l_StickX = l_RightCtrl.thumbstick.x;
                if (l_LeftCtrl != null && Mathf.Abs(l_LeftCtrl.thumbstick.x) > Mathf.Abs(l_StickX))
                    l_StickX = l_LeftCtrl.thumbstick.x;

                if (Mathf.Abs(l_StickX) < 0.35f)
                    l_StickLatched = false;

                int l_PresetDelta = 0;
                float l_Now = Time.realtimeSinceStartup;
                if (!l_StickLatched && Mathf.Abs(l_StickX) > 0.72f && l_Now - l_LastPresetSwitchTime >= 0.38f)
                {
                    l_StickLatched = true;
                    l_LastPresetSwitchTime = l_Now;
                    l_PresetDelta = l_StickX > 0f ? 1 : -1;
                }

                bool l_KeyNext = false;
                bool l_KeyPrev = false;
                bool l_KeyExit = false;
                try
                {
                    if (s_GetKeyDown == null && !s_CheckedInputType)
                    {
                        s_CheckedInputType = true;
                        var l_InputType = Type.GetType("UnityEngine.Input, UnityEngine.InputLegacyModule");
                        var l_Method = l_InputType?.GetMethod("GetKeyDown", new[] { typeof(KeyCode) });
                        if (l_Method != null)
                            s_GetKeyDown = (Func<KeyCode, bool>)Delegate.CreateDelegate(typeof(Func<KeyCode, bool>), l_Method);
                    }
                    if (s_GetKeyDown != null)
                    {
                        l_KeyNext = s_GetKeyDown(KeyCode.Tab) || s_GetKeyDown(KeyCode.RightArrow);
                        l_KeyPrev = s_GetKeyDown(KeyCode.LeftArrow);
                        l_KeyExit = s_GetKeyDown(KeyCode.Backspace);
                        if (l_PresetDelta == 0)
                        {
                            if (s_GetKeyDown(KeyCode.C))
                                l_PresetDelta = 1;
                            else if (s_GetKeyDown(KeyCode.V))
                                l_PresetDelta = -1;
                        }
                    }
                }
                catch { }

                if (l_PresetDelta != 0)
                    CycleSpectatorPreset(l_PresetDelta);

                if (l_RightPressed || l_KeyNext)
                    CycleSpectateTarget(1);
                else if (l_KeyPrev)
                    CycleSpectateTarget(-1);

                // Early exit: Hold Left Trigger >= 0.8s, Backspace, or native Pause -> Menu
                if (l_KeyExit && ExitSpectatorEarly())
                    yield break;

                if (l_LeftCtrl != null && l_LeftCtrl.triggerValue > 0.75f)
                {
                    l_LeftTriggerHoldTime += Time.unscaledDeltaTime;
                    if (l_LeftTriggerHoldTime >= 0.8f)
                    {
                        l_LeftTriggerHoldTime = 0f;
                        if (ExitSpectatorEarly())
                            yield break;
                    }
                }
                else
                {
                    l_LeftTriggerHoldTime = 0f;
                }

                if (Time.realtimeSinceStartup >= l_NextTargetCheck)
                {
                    l_NextTargetCheck = Time.realtimeSinceStartup + 0.25f;
                    var l_Targets = m_LobbyManager.GetSpectateTargetsSnapshot();
                    if (l_Targets.Count == 0)
                    {
                        if (m_SpectateNoAliveSince < 0f)
                            m_SpectateNoAliveSince = Time.realtimeSinceStartup;
                        else if (Time.realtimeSinceStartup - m_SpectateNoAliveSince >= 0.75f)
                        {
                            CompleteSpectatingAsFail(m_SpectatingGameplayManager);
                            yield break;
                        }
                    }
                    else
                    {
                        m_SpectateNoAliveSince = -1f;
                        var l_Current = l_Targets.FirstOrDefault(t => t.SteamId.m_SteamID == m_SpectateTargetSteamId);
                        if (l_Current == null)
                        {
                            var l_Next = l_Targets.OrderByDescending(t => t.LiveScore).First();
                            m_SpectateTargetSteamId = l_Next.SteamId.m_SteamID;
                            m_LastSpectatorSeekTime = 0f;
                            ApplySpectatorTarget(l_Next, l_Targets);
                        }
                        else if (l_Targets.Count != m_LastSpectateTargetCount)
                        {
                            ApplySpectatorTarget(l_Current, l_Targets);
                        }
                    }
                }
            }
        }

        private void OnNoteWasCut(NoteController p_NoteController, in NoteCutInfo p_NoteCutInfo)
        {
            if (IsSpectating)
                return;

            if (p_NoteCutInfo.noteData.scoringType == NoteData.ScoringType.Ignore
                || p_NoteCutInfo.failReason == NoteCutInfo.FailReason.None
                || p_NoteCutInfo.noteData.colorType == ColorType.None)
                return;

            m_CurrentMisses++;
            m_CurrentFullCombo = false;
            TryBroadcastScore();
        }

        private void OnNoteWasMissed(NoteController p_Note)
        {
            if (IsSpectating)
                return;

            if (p_Note.noteData.scoringType == NoteData.ScoringType.Ignore
                || p_Note.noteData.colorType == ColorType.None)
                return;

            m_CurrentMisses++;
            m_CurrentFullCombo = false;
            TryBroadcastScore();
        }

        private void OnScoreDidChange(int p_MultipliedScore, int p_ModifiedScore)
        {
            if (IsSpectating)
                return;

            m_CurrentScore = p_ModifiedScore;
            TryBroadcastScore();
        }

        private void OnComboDidChange(int p_Combo)
        {
            if (IsSpectating)
                return;

            if (p_Combo < m_CurrentCombo)
                m_CurrentFullCombo = false;

            m_CurrentCombo = p_Combo;
            if (p_Combo > m_CurrentMaxCombo)
                m_CurrentMaxCombo = p_Combo;
            TryBroadcastScore();
        }

        private void OnRelativeScoreChanged()
        {
            if (IsSpectating)
                return;

            if (m_RelativeScoreCounter != null)
                m_CurrentAccuracy = (float)Math.Round(m_RelativeScoreCounter.relativeScore * 100f, 2);
            TryBroadcastScore();
        }

        private void TryBroadcastScore()
        {
            if (IsSpectating || m_IsLateJoinSpectator)
                return;

            if (Time.realtimeSinceStartup - m_LastSentTime < 0.15f)
            {
                m_ScoreDirty = true;
                return;
            }

            m_ScoreDirty = false;
            m_LastSentTime = Time.realtimeSinceStartup;
            m_LobbyManager.UpdateLocalScore(m_CurrentScore, m_CurrentCombo, m_CurrentAccuracy, m_CurrentMisses, m_CurrentFullCombo, m_CurrentFailed);
        }
    }
}
