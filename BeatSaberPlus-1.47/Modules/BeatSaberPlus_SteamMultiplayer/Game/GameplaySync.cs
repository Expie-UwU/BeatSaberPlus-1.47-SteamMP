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

        private int m_CurrentScore;
        private int m_CurrentCombo;
        private float m_CurrentAccuracy = 100f;
        private int m_CurrentMisses;
        private bool m_CurrentFullCombo = true;
        private bool m_CurrentFailed;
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
        private float m_SpectateNoAliveSince = -1f;

        internal static bool IsLaunchingFromSync { get; private set; }
        internal static bool BypassNextFailIntercept { get; private set; }
        internal bool IsSpectating { get; private set; }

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
            m_CurrentAccuracy = 100f;
            m_CurrentMisses = 0;
            m_CurrentFullCombo = true;
            m_CurrentFailed = false;
            IsSpectating = false;
            m_SpectatingGameplayManager = null;
            m_SpectateTargetSteamId = 0;
            m_SpectateNoAliveSince = -1f;
            if (SteamMultiplayer.Instance?.AvatarSync != null)
                SteamMultiplayer.Instance.AvatarSync.SuppressLocalPoseSend = false;
            SteamMultiplayer.Instance?.SetSpectatingState(false, null, Vector3.zero, Quaternion.identity);
            m_ScoreDirty = false;
            m_LastSentTime = 0f;

            m_LobbyManager.SetInGame(true);

            if (m_SpectatorCoroutine != null)
            {
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_SpectatorCoroutine);
                m_SpectatorCoroutine = null;
            }

            IsSpectating = false;
            m_SpectatingGameplayManager = null;
            m_SpectateTargetSteamId = 0;
            m_SpectateNoAliveSince = -1f;
            if (SteamMultiplayer.Instance?.AvatarSync != null)
                SteamMultiplayer.Instance.AvatarSync.SuppressLocalPoseSend = false;
            SteamMultiplayer.Instance?.SetSpectatingState(false, null, Vector3.zero, Quaternion.identity);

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

            if (p_Completion?.Results == null)
                return;

            var l_Res = p_Completion.Results;
            var l_Score = l_Res.score.modified > 0 ? l_Res.score.modified : l_Res.score.multiplied;
            var l_MaxScore = Math.Max(1, p_Completion.MaxMultipliedScore);
            var l_Acc = (float)Math.Round(100.0f * CP_SDK_BS.Game.Levels.GetAccuracy(l_MaxScore, l_Res.score.multiplied), 2);
            var l_Misses = l_Res.missedCutsCount + l_Res.badCutsCount;
            var l_FullCombo = l_Res.fullCombo;
            var l_Cleared = l_Res.levelEndStateType == LevelCompletionResults.LevelEndStateType.Cleared;

            m_LobbyManager.NotifySongFinished(l_Score, l_Res.maxCombo, l_Acc, l_Misses, l_FullCombo, l_Cleared);
        }

        private IEnumerator Coroutine_HookGameplayControllers()
        {
            for (int l_Try = 0; l_Try < 30; ++l_Try)
            {
                m_ScoreController = Resources.FindObjectsOfTypeAll<ScoreController>().FirstOrDefault();
                m_RelativeScoreCounter = Resources.FindObjectsOfTypeAll<RelativeScoreAndImmediateRankCounter>().FirstOrDefault();
                m_ComboController = Resources.FindObjectsOfTypeAll<ComboController>().FirstOrDefault();
                m_GameEnergyCounter = Resources.FindObjectsOfTypeAll<GameEnergyCounter>().FirstOrDefault();

                if (m_ScoreController != null && m_RelativeScoreCounter != null && m_ComboController != null)
                    break;

                yield return new WaitForSeconds(0.1f);
            }

            if (m_ScoreController != null)
                m_ScoreController.scoreDidChangeEvent += OnScoreDidChange;

            if (m_ComboController != null)
                m_ComboController.comboDidChangeEvent += OnComboDidChange;

            if (m_RelativeScoreCounter != null)
                m_RelativeScoreCounter.relativeScoreOrImmediateRankDidChangeEvent += OnRelativeScoreChanged;

            if (m_GameEnergyCounter != null)
                m_GameEnergyCounter.gameEnergyDidReach0Event += OnGameEnergyReached0;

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
            if (m_SpectatorCoroutine != null)
            {
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_SpectatorCoroutine);
                m_SpectatorCoroutine = null;
            }

            IsSpectating = false;
            m_SpectatingGameplayManager = null;
            m_SpectateTargetSteamId = 0;
            m_SpectateNoAliveSince = -1f;
            if (SteamMultiplayer.Instance?.AvatarSync != null)
                SteamMultiplayer.Instance.AvatarSync.SuppressLocalPoseSend = false;
            SteamMultiplayer.Instance?.SetSpectatingState(false, null, Vector3.zero, Quaternion.identity);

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

        internal bool TryEnterSpectatorMode(StandardLevelGameplayManager p_GameplayManager)
        {
            if (IsSpectating || p_GameplayManager == null || !m_LobbyManager.IsInLobby)
                return false;

            var l_Target = m_LobbyManager.GetBestSpectateTarget(m_SpectateTargetSteamId);
            if (l_Target == null)
                return false;

            IsSpectating = true;
            m_SpectatingGameplayManager = p_GameplayManager;
            m_CurrentFailed = true;
            m_SpectateTargetSteamId = l_Target.SteamId.m_SteamID;
            m_SpectateNoAliveSince = -1f;
            m_ScoreDirty = false;
            m_LastSentTime = Time.realtimeSinceStartup;
            m_LobbyManager.UpdateLocalScore(m_CurrentScore, m_CurrentCombo, m_CurrentAccuracy, m_CurrentMisses, m_CurrentFullCombo, true);

            if (SteamMultiplayer.Instance?.AvatarSync != null)
                SteamMultiplayer.Instance.AvatarSync.SuppressLocalPoseSend = true;

            try
            {
                Resources.FindObjectsOfTypeAll<BeatmapObjectSpawnController>().FirstOrDefault()?.StopSpawning();

                var l_Bom = m_BeatmapObjectManager ?? m_ScoreController?._beatmapObjectManager ?? Resources.FindObjectsOfTypeAll<ScoreController>().FirstOrDefault()?._beatmapObjectManager;
                if (l_Bom != null && l_Bom._allBeatmapObjects != null)
                {
                    foreach (var l_Obj in l_Bom._allBeatmapObjects.ToList())
                    {
                        try
                        {
                            if (l_Obj is NoteController l_Note)
                                l_Bom.Despawn(l_Note);
                            else if (l_Obj is ObstacleController l_Obs)
                                l_Bom.Despawn(l_Obs);
                            else if (l_Obj is SliderController l_Slider)
                                l_Bom.Despawn(l_Slider);
                        }
                        catch { }
                    }
                }

                var l_SaberMgr = Resources.FindObjectsOfTypeAll<SaberManager>().FirstOrDefault();
                if (l_SaberMgr != null)
                {
                    l_SaberMgr.enabled = false;
                    if (l_SaberMgr._leftSaber != null) l_SaberMgr._leftSaber.gameObject.SetActive(false);
                    if (l_SaberMgr._rightSaber != null) l_SaberMgr._rightSaber.gameObject.SetActive(false);
                }

                var l_ObstacleInt = Resources.FindObjectsOfTypeAll<PlayerHeadAndObstacleInteraction>().FirstOrDefault();
                if (l_ObstacleInt != null)
                    l_ObstacleInt.enabled = false;

                var l_CutSfx = Resources.FindObjectsOfTypeAll<NoteCutSoundEffectManager>().FirstOrDefault();
                if (l_CutSfx != null)
                    l_CutSfx.enabled = false;

                var l_EnergyUi = Resources.FindObjectsOfTypeAll<GameEnergyUIPanel>().FirstOrDefault();
                if (l_EnergyUi != null)
                    l_EnergyUi.gameObject.SetActive(false);
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[GameplaySync.TryEnterSpectatorMode] Cleanup warning: {l_Ex.Message}");
            }

            ApplySpectatorCamera(l_Target);

            if (m_SpectatorCoroutine != null)
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_SpectatorCoroutine);
            m_SpectatorCoroutine = CP_SDK.Unity.MTCoroutineStarter.Start(Coroutine_SpectatorLoop());
            return true;
        }

        private void ApplySpectatorCamera(LobbyMemberState p_Target)
        {
            if (p_Target == null)
                return;

            Vector3 l_SpecOrigin = Vector3.zero;
            Quaternion l_SpecRot = Quaternion.identity;

            var l_TargetRoot = SteamMultiplayer.Instance?.AvatarSync?.GetAvatarRootTransform(p_Target.SteamId.m_SteamID);
            if (l_TargetRoot != null)
            {
                Vector3 l_FlatFwd = new Vector3(l_TargetRoot.forward.x, 0f, l_TargetRoot.forward.z);
                if (l_FlatFwd.sqrMagnitude < 0.001f)
                    l_FlatFwd = Vector3.forward;
                l_FlatFwd.Normalize();

                Vector3 l_FlatRight = Vector3.Cross(Vector3.up, l_FlatFwd).normalized;
                l_SpecOrigin = l_TargetRoot.position - l_FlatFwd * 2.5f + l_FlatRight * 0.85f + Vector3.up * 0.35f;
                l_SpecRot = Quaternion.LookRotation(l_FlatFwd, Vector3.up);

                var l_CenterAdjust = Resources.FindObjectsOfTypeAll<VRCenterAdjust>().FirstOrDefault();
                if (l_CenterAdjust != null)
                {
                    l_CenterAdjust.enabled = false;
                    l_CenterAdjust.transform.position = l_SpecOrigin;
                    l_CenterAdjust.transform.rotation = l_SpecRot;
                }
            }

            SteamMultiplayer.Instance?.SetSpectatingState(true, p_Target.Name, l_SpecOrigin, l_SpecRot);
        }

        internal void CompleteSpectatingAsFail(StandardLevelGameplayManager p_GameplayManager)
        {
            if (!IsSpectating)
                return;

            IsSpectating = false;
            m_SpectatingGameplayManager = null;
            m_SpectateNoAliveSince = -1f;

            if (m_SpectatorCoroutine != null)
            {
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_SpectatorCoroutine);
                m_SpectatorCoroutine = null;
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
            var l_Wait = new WaitForSecondsRealtime(0.2f);
            while (IsSpectating)
            {
                yield return l_Wait;
                if (!IsSpectating)
                    yield break;

                var l_Best = m_LobbyManager.GetBestSpectateTarget(m_SpectateTargetSteamId);
                if (l_Best == null)
                {
                    if (m_SpectateNoAliveSince < 0f)
                        m_SpectateNoAliveSince = Time.realtimeSinceStartup;
                    else if (Time.realtimeSinceStartup - m_SpectateNoAliveSince >= 0.75f)
                    {
                        CompleteSpectatingAsFail(m_SpectatingGameplayManager);
                        yield break;
                    }
                    continue;
                }

                m_SpectateNoAliveSince = -1f;
                if (l_Best.SteamId.m_SteamID != m_SpectateTargetSteamId)
                {
                    m_SpectateTargetSteamId = l_Best.SteamId.m_SteamID;
                    ApplySpectatorCamera(l_Best);
                }
            }
        }

        private void OnNoteWasCut(NoteController p_NoteController, in NoteCutInfo p_NoteCutInfo)
        {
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
            if (p_Note.noteData.scoringType == NoteData.ScoringType.Ignore
                || p_Note.noteData.colorType == ColorType.None)
                return;

            m_CurrentMisses++;
            m_CurrentFullCombo = false;
            TryBroadcastScore();
        }

        private void OnScoreDidChange(int p_MultipliedScore, int p_ModifiedScore)
        {
            m_CurrentScore = p_ModifiedScore;
            TryBroadcastScore();
        }

        private void OnComboDidChange(int p_Combo)
        {
            if (p_Combo < m_CurrentCombo)
                m_CurrentFullCombo = false;

            m_CurrentCombo = p_Combo;
            TryBroadcastScore();
        }

        private void OnRelativeScoreChanged()
        {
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
