using ChatPlexMod_SteamMultiplayer.Network;
using System;
using System.Collections;
using System.Linq;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.Game
{
    /// <summary>
    /// Synchronizes song launches, live scores, and gameplay completion for Steam Multiplayer.
    /// </summary>
    internal class GameplaySync
    {
        private readonly SteamLobbyManager m_LobbyManager;
        private ScoreController m_ScoreController;
        private RelativeScoreAndImmediateRankCounter m_RelativeScoreCounter;
        private ComboController m_ComboController;
        private GameEnergyCounter m_GameEnergyCounter;
        private BeatmapObjectManager m_BeatmapObjectManager;
        private PauseController m_PauseController;

        private int m_CurrentScore;
        private int m_CurrentCombo;
        private int m_CurrentMaxCombo;
        private float m_CurrentAccuracy = 100f;
        private int m_CurrentMisses;
        private bool m_CurrentFullCombo = true;
        private bool m_CurrentFailed;
        private bool m_DidSpectateThisLevel;
        private bool m_ScoreDirty;
        private float m_LastSentTime;
        private Coroutine m_HookCoroutine;
        private Coroutine m_ScoreFlushCoroutine;
        private Coroutine m_BarrierCoroutine;
        private Coroutine m_SpectatorCoroutine;
        private long m_PendingMatchId;
        private Action m_PendingLaunchAction;
        private bool m_WasInCoopMatch;

        private StandardLevelGameplayManager m_SpectatingGameplayManager;
        private ulong m_SpectateTargetSteamId;
        private int m_LastSpectateTargetCount;
        private float m_SpectateNoAliveSince = -1f;
        private VRCenterAdjust m_SavedCenterAdjust;
        private Vector3 m_SavedCenterPos;
        private Quaternion m_SavedCenterRot;
        private bool m_HasSavedCenter;
        private Saber m_SavedLeftSaber;
        private Transform m_SavedLeftSaberParent;
        private Saber m_SavedRightSaber;
        private Transform m_SavedRightSaberParent;
        private static Func<KeyCode, bool> s_GetKeyDown;
        private static bool s_CheckedInputType;

        internal static bool IsLaunchingFromSync { get; private set; }
        internal static bool BypassNextFailIntercept { get; private set; }
        internal static GameplaySync ActiveSpectator { get; private set; }
        internal bool IsSpectating { get; private set; }
        internal ulong SpectateTargetSteamId => m_SpectateTargetSteamId;
        internal bool IsSpectatingPlaying
            => IsSpectating && (m_SpectatingGameplayManager == null || m_SpectatingGameplayManager._gameState == StandardLevelGameplayManager.GameState.Playing);

        public bool ConsumeReturnedFromCoopMatch()
        {
            if (!m_WasInCoopMatch)
                return false;
            m_WasInCoopMatch = false;
            return true;
        }

        internal event Action<string> OnLaunchError;

        public GameplaySync(SteamLobbyManager p_LobbyManager)
        {
            m_LobbyManager = p_LobbyManager;
        }

        public void Initialize()
        {
            m_LobbyManager.OnStartSongReceived += HandleStartSong;
            m_LobbyManager.OnLaunchGoReceived += HandleLaunchGo;
            CP_SDK_BS.Game.Logic.OnLevelStarted += OnLevelStarted;
            CP_SDK_BS.Game.Logic.OnLevelEnded += OnLevelEnded;
        }

        public void Shutdown()
        {
            m_LobbyManager.OnStartSongReceived -= HandleStartSong;
            m_LobbyManager.OnLaunchGoReceived -= HandleLaunchGo;
            CP_SDK_BS.Game.Logic.OnLevelStarted -= OnLevelStarted;
            CP_SDK_BS.Game.Logic.OnLevelEnded -= OnLevelEnded;
            m_PendingLaunchAction = null;
            m_PendingMatchId = 0;
            if (m_BarrierCoroutine != null)
            {
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_BarrierCoroutine);
                m_BarrierCoroutine = null;
            }
            if (m_SpectatorCoroutine != null)
            {
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_SpectatorCoroutine);
                m_SpectatorCoroutine = null;
            }
            UnhookGameplay();
        }

        private void HandleStartSong(StartSongPacket p_Packet)
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                try
                {
                    if (!CP_SDK_BS.Game.Levels.TryGetBeatmapLevelForLevelID(p_Packet.LevelId, out var l_Level, true))
                    {
                        var l_Msg = $"Missing song: {p_Packet.SongName} ({p_Packet.LevelId})";
                        Logger.Instance?.Warning($"[GameplaySync] {l_Msg}");
                        OnLaunchError?.Invoke(l_Msg);
                        return;
                    }

                    if (!CP_SDK_BS.Game.Levels.TryGetBeatmapCharacteristicSOBySerializedName(p_Packet.CharacteristicSerializedName, out var l_CharSO))
                    {
                        var l_Msg = $"Unknown characteristic: {p_Packet.CharacteristicSerializedName}";
                        OnLaunchError?.Invoke(l_Msg);
                        return;
                    }

                    var l_Difficulty = (BeatmapDifficulty)p_Packet.Difficulty;
                    if (!CP_SDK_BS.Game.Levels.BeatmapLevel_HasDifficulty(l_Level, l_CharSO, l_Difficulty))
                    {
                        var l_Msg = $"Difficulty {l_Difficulty} not found on {l_Level.songName}";
                        OnLaunchError?.Invoke(l_Msg);
                        return;
                    }

                    _ = CP_SDK_BS.Game.Levels.LoadBeatmapLevelDataByLevelID(p_Packet.LevelId, (l_LoadedLevel, l_LevelData) =>
                    {
                        CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
                        {
                            if (p_Packet.SkipBarrier)
                            {
                                ExecuteStartBeatmapLevel(
                                    l_LoadedLevel ?? l_Level,
                                    l_CharSO,
                                    l_Difficulty,
                                    l_LevelData,
                                    p_Packet.Modifiers?.ToGameplayModifiers()
                                );
                                return;
                            }

                            long l_MatchId = p_Packet.StartTimestampUtcMs;
                            m_PendingMatchId = l_MatchId;
                            m_PendingLaunchAction = () => ExecuteStartBeatmapLevel(
                                l_LoadedLevel ?? l_Level,
                                l_CharSO,
                                l_Difficulty,
                                l_LevelData,
                                p_Packet.Modifiers?.ToGameplayModifiers()
                            );

                            if (m_BarrierCoroutine != null)
                                CP_SDK.Unity.MTCoroutineStarter.Stop(m_BarrierCoroutine);
                            m_BarrierCoroutine = CP_SDK.Unity.MTCoroutineStarter.Start(Coroutine_LaunchBarrierFallback(l_MatchId));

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
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() => TryExecutePendingLaunch(p_MatchId));
        }

        private IEnumerator Coroutine_LaunchBarrierFallback(long p_MatchId)
        {
            yield return new WaitForSecondsRealtime(3.5f);
            TryExecutePendingLaunch(p_MatchId);
        }

        private void TryExecutePendingLaunch(long p_MatchId)
        {
            if (m_PendingLaunchAction == null || m_PendingMatchId != p_MatchId)
                return;

            var l_Action = m_PendingLaunchAction;
            m_PendingLaunchAction = null;
            m_PendingMatchId = 0;

            if (m_BarrierCoroutine != null)
            {
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_BarrierCoroutine);
                m_BarrierCoroutine = null;
            }

            l_Action.Invoke();
        }

        private void ExecuteStartBeatmapLevel(BeatmapLevel p_Level, BeatmapCharacteristicSO p_CharSO, BeatmapDifficulty p_Difficulty, IBeatmapLevelData p_LevelData, GameplayModifiers p_Modifiers)
        {
            try
            {
                IsLaunchingFromSync = true;
                SteamMultiplayer.IsSelectingSongInSolo = false;
                Patches.SoloPickerHelper.StopSongPreview();
                Patches.SoloPickerHelper.RestoreDetailViewActionButton();

                CP_SDK.UI.FlowCoordinators.MainFlowCoordinator.Instance()?.Dismiss();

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

                var l_BeatmapKey = p_Level.GetBeatmapKeys().FirstOrDefault(x =>
                    x.characteristic.SerializedName() == p_CharSO.serializedName && x.difficulty == p_Difficulty);

                CP_SDK_BS.Game.Levels.StartBeatmapLevel(
                    level: p_Level,
                    characteristic: p_CharSO,
                    difficulty: p_Difficulty,
                    beatmapLevelData: p_LevelData,
                    overrideEnvironmentSettings: l_PlayerData?.overrideEnvironmentSettings,
                    colorScheme: l_ColorScheme,
                    gameplayModifiers: p_Modifiers,
                    playerSettings: l_PlayerData?.playerSpecificSettings,
                    songFinishedCallback: (p_Transition, p_Results) => SaveLocalBeatSaberProgress(l_BeatmapKey, p_Results)
                );
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error("[GameplaySync.ExecuteStartBeatmapLevel] Error:");
                Logger.Instance?.Error(l_Ex);
                OnLaunchError?.Invoke(l_Ex.Message);
            }
            finally
            {
                IsLaunchingFromSync = false;
            }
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

        private void OnLevelStarted(CP_SDK_BS.Game.LevelData p_LevelData)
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
            ResetSpectatorState();
            m_ScoreDirty = false;
            m_LastSentTime = 0f;

            m_LobbyManager.SetInGame(true);

            if (m_HookCoroutine != null)
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_HookCoroutine);
            if (m_ScoreFlushCoroutine != null)
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_ScoreFlushCoroutine);

            m_HookCoroutine = CP_SDK.Unity.MTCoroutineStarter.Start(Coroutine_HookGameplayControllers());
            m_ScoreFlushCoroutine = CP_SDK.Unity.MTCoroutineStarter.Start(Coroutine_ScoreFlushLoop());
        }

        private void OnLevelEnded(CP_SDK_BS.Game.LevelCompletionData p_Completion)
        {
            UnhookGameplay();

            if (!m_LobbyManager.IsInLobby)
                return;

            m_LobbyManager.SetInGame(false);

            if (m_DidSpectateThisLevel)
            {
                m_DidSpectateThisLevel = false;
                m_LobbyManager.NotifySongFinished(
                    m_CurrentScore,
                    m_CurrentMaxCombo,
                    m_CurrentAccuracy,
                    m_CurrentMisses,
                    m_CurrentFullCombo,
                    false
                );
                return;
            }

            if (p_Completion?.Results == null)
                return;

            var l_Res = p_Completion.Results;
            var l_Score = l_Res.score.modified > 0 ? l_Res.score.modified : l_Res.score.multiplied;
            var l_MaxScore = Math.Max(1, p_Completion.MaxMultipliedScore);
            var l_Acc = (float)Math.Round(100.0f * CP_SDK_BS.Game.Levels.GetAccuracy(l_MaxScore, l_Res.score.multiplied), 2);
            var l_Misses = l_Res.missedCutsCount + l_Res.badCutsCount;
            var l_FullCombo = l_Res.fullCombo;
            var l_Cleared = l_Res.levelEndStateType == LevelCompletionResults.LevelEndStateType.Cleared;
            var l_Quit = l_Res.levelEndStateType == LevelCompletionResults.LevelEndStateType.Incomplete;

            m_LobbyManager.NotifySongFinished(l_Score, l_Res.maxCombo, l_Acc, l_Misses, l_FullCombo, l_Cleared, l_Quit);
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

                if (m_ScoreController != null && m_RelativeScoreCounter != null && m_ComboController != null)
                    break;

                yield return new WaitForSeconds(0.1f);
            }

            if (m_PauseController == null)
                m_PauseController = Resources.FindObjectsOfTypeAll<PauseController>().FirstOrDefault();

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
        }

        private IEnumerator Coroutine_ScoreFlushLoop()
        {
            var l_Wait = new WaitForSecondsRealtime(0.15f);
            while (true)
            {
                yield return l_Wait;
                if (m_ScoreDirty)
                {
                    m_ScoreDirty = false;
                    m_LastSentTime = Time.realtimeSinceStartup;
                    m_LobbyManager.UpdateLocalScore(m_CurrentScore, m_CurrentCombo, m_CurrentAccuracy, m_CurrentMisses, m_CurrentFullCombo, m_CurrentFailed);
                }
            }
        }

        private void UnhookGameplay()
        {
            ResetSpectatorState();

            if (m_HookCoroutine != null)
            {
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_HookCoroutine);
                m_HookCoroutine = null;
            }

            if (m_ScoreFlushCoroutine != null)
            {
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_ScoreFlushCoroutine);
                m_ScoreFlushCoroutine = null;
            }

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
        }

        private void OnDidPause()
        {
            if (m_LobbyManager != null && m_LobbyManager.IsInLobby)
                m_LobbyManager.SetLocalPaused(true);
        }

        private void OnDidResume()
        {
            if (m_LobbyManager != null && m_LobbyManager.IsInLobby)
                m_LobbyManager.SetLocalPaused(false);
        }

        private void OnGameEnergyReached0()
        {
            var l_Mods = m_LobbyManager.Modifiers;
            if (l_Mods != null && l_Mods.NoFail && !l_Mods.InstaFail && !l_Mods.BatteryLives)
                return;

            m_CurrentFailed = true;
            m_ScoreDirty = false;
            m_LastSentTime = Time.realtimeSinceStartup;
            m_LobbyManager.UpdateLocalScore(m_CurrentScore, m_CurrentCombo, m_CurrentAccuracy, m_CurrentMisses, m_CurrentFullCombo, true);
        }

        private void ResetSpectatorState()
        {
            if (m_SpectatorCoroutine != null)
            {
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_SpectatorCoroutine);
                m_SpectatorCoroutine = null;
            }

            IsSpectating = false;
            ActiveSpectator = null;
            m_SpectatingGameplayManager = null;
            m_SpectateTargetSteamId = 0;
            m_LastSpectateTargetCount = 0;
            m_SpectateNoAliveSince = -1f;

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

        internal bool TryEnterSpectatorMode(StandardLevelGameplayManager p_GameplayManager)
        {
            if (IsSpectating || p_GameplayManager == null || !m_LobbyManager.IsInLobby)
                return false;

            var l_Targets = m_LobbyManager.GetSpectateTargetsSnapshot();
            if (l_Targets.Count == 0)
                return false;

            var l_Target = l_Targets.FirstOrDefault(m => m.SteamId.m_SteamID == m_SpectateTargetSteamId) ?? l_Targets[0];

            IsSpectating = true;
            ActiveSpectator = this;
            m_SpectatingGameplayManager = p_GameplayManager;
            m_CurrentFailed = true;
            m_DidSpectateThisLevel = true;
            m_SpectateTargetSteamId = l_Target.SteamId.m_SteamID;
            m_SpectateNoAliveSince = -1f;
            m_ScoreDirty = false;
            m_LastSentTime = Time.realtimeSinceStartup;
            m_LobbyManager.UpdateLocalScore(m_CurrentScore, m_CurrentCombo, m_CurrentAccuracy, m_CurrentMisses, m_CurrentFullCombo, true);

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
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_SpectatorCoroutine);
            m_SpectatorCoroutine = CP_SDK.Unity.MTCoroutineStarter.Start(Coroutine_SpectatorLoop());
            return true;
        }

        private void ApplySpectatorTarget(LobbyMemberState p_Target, System.Collections.Generic.List<LobbyMemberState> p_Targets)
        {
            if (p_Target == null)
                return;

            SteamMultiplayer.Instance?.AvatarSync?.SetSpectatedPlayer(p_Target.SteamId.m_SteamID);

            // Place VR spectator booth slightly behind & to the right of the track (0,0,0), yaw=0,
            // watching the friend slice real cubes flying down +Z in 100% sync with music & effects.
            Vector3 l_SpecOrigin = new Vector3(0.85f, 0.45f, -2.35f);
            Quaternion l_SpecRot = Quaternion.identity;

            var l_CenterAdjust = Resources.FindObjectsOfTypeAll<VRCenterAdjust>()
                .FirstOrDefault(c => c != null && c.gameObject.activeInHierarchy);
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
                l_CenterAdjust.transform.position = l_SpecOrigin;
                l_CenterAdjust.transform.rotation = l_SpecRot;
            }

            m_LastSpectateTargetCount = p_Targets.Count;
            int l_Idx = Math.Max(0, p_Targets.FindIndex(t => t.SteamId.m_SteamID == p_Target.SteamId.m_SteamID)) + 1;
            SteamMultiplayer.Instance?.SetSpectatingState(true, p_Target.Name, l_Idx, Math.Max(1, p_Targets.Count), l_SpecOrigin, l_SpecRot);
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

            ResetSpectatorState();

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

            while (IsSpectating)
            {
                yield return null;
                if (!IsSpectating)
                    yield break;

                // Ignore spectator triggers/keys and auto-fail while the native Pause menu is open
                if (m_SpectatingGameplayManager != null && m_SpectatingGameplayManager._gameState != StandardLevelGameplayManager.GameState.Playing)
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
                    }
                }
                catch { }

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
