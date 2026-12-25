using CP_SDK_WebSocketSharp.Server;
using IPA.Utilities;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace BeatSaberPlus_SongOverlay.Network
{
    /// <summary>
    /// Socket server
    /// </summary>
    class OverlayServer
    {
        private const int DEFAULT_SERVER_PORT = 2947;
        private const int PROTOCOL_VERSION = 1;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        private static readonly object m_ServerLock = new object();
        private static HttpServer m_HttpServer;
        private static int m_ServerGeneration = 0;
        private static volatile bool m_ThreadRunning = true;
        private static volatile bool m_HavingClients = false;
        private static readonly List<OverlaySession> m_Clients = new List<OverlaySession>();
        private static readonly object m_EventLock = new object();
        private static Coroutine m_WaitCoroutine = null;
        private static BeatmapObjectManager m_BeatmapObjectManager = null;
        private static Action m_PauseHandler = null;
        private static Action m_ResumeHandler = null;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        private static string m_Handshake = "{}";
        private static Models.Event m_GameStateEvent    = new Models.Event() { gameStateChanged = "None" };
        private static Models.Event m_MapInfoEvent      = new Models.Event() { mapInfoChanged = new Models.MapInfo() };
        private static Models.Event m_PauseEvent        = new Models.Event() { pauseTime = 0 };
        private static Models.Event m_ResumeEvent       = new Models.Event() { resumeTime = 0 };
        private static Models.Event m_ScoreEvent        = new Models.Event() { scoreEvent = new Models.Score() };

        /// Thread-safe serialized JSON snapshots & pending broadcast payloads (always serialized on main thread)
        private static string m_LastMapInfoPayload;
        private static string m_LastGameStatePayload;
        private static string m_LastPausePayload;
        private static string m_LastResumePayload;
        private static string m_LastScorePayload;
        private static bool   m_SnapshotIsPaused;

        private static string m_PendingMapInfoPayload;
        private static string m_PendingGameStatePayload;
        private static string m_PendingResumePayload;
        private static string m_PendingPausePayload;
        private static string m_PendingScorePayload;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Is the gameplay paused
        /// </summary>
        private static bool m_IsPaused;
        /// <summary>
        /// Audio time sync controller
        /// </summary>
        private static AudioTimeSyncController m_AudioTimeSyncController;
        /// <summary>
        /// Score controller instance
        /// </summary>
        private static ScoreController m_ScoreController;
        /// <summary>
        /// Combo controller instance
        /// </summary>
        private static ComboController m_ComboController;
        /// <summary>
        /// Game energy counter instance
        /// </summary>
        private static GameEnergyCounter m_GameEnergyCounter;
        /// <summary>
        /// Pause controller
        /// </summary>
        private static PauseController m_PauseController;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Initialize external overlay server
        /// </summary>
        internal static void Start()
        {
            /// Bind events
            CP_SDK_BS.Game.Logic.OnSceneChange += Logic_OnSceneChange;
            Application.quitting += Stop;

            /// Prepare events and initial thread-safe snapshots on main thread
            m_GameStateEvent.FeedEvent();
            m_MapInfoEvent.FeedEvent();
            m_PauseEvent.FeedEvent();
            m_ResumeEvent.FeedEvent();
            m_ScoreEvent.FeedEvent();

            lock (m_EventLock)
            {
                m_LastGameStatePayload  = JsonConvert.SerializeObject(m_GameStateEvent);
                m_LastMapInfoPayload    = JsonConvert.SerializeObject(m_MapInfoEvent);
                m_LastPausePayload      = JsonConvert.SerializeObject(m_PauseEvent);
                m_LastResumePayload     = JsonConvert.SerializeObject(m_ResumeEvent);
                m_LastScorePayload      = JsonConvert.SerializeObject(m_ScoreEvent);
                m_SnapshotIsPaused      = false;

                m_PendingMapInfoPayload     = null;
                m_PendingGameStatePayload   = null;
                m_PendingResumePayload      = null;
                m_PendingPausePayload       = null;
                m_PendingScorePayload       = null;
            }

            m_ThreadRunning = true;
            int l_Gen = Interlocked.Increment(ref m_ServerGeneration);

            var l_GameVersion = Application.version;

            /// Start web socket server
            new Thread(() =>
            {
                try
                {
                    var l_WaitCount = 0;
                    while (m_ThreadRunning && l_Gen == Volatile.Read(ref m_ServerGeneration)
                        && string.IsNullOrEmpty(CP_SDK_BS.Game.UserPlatform.GetUserID()) && l_WaitCount < 20)
                    {
                        Thread.Sleep(1000);
                        l_WaitCount++;
                    }

                    if (!m_ThreadRunning || l_Gen != Volatile.Read(ref m_ServerGeneration))
                        return;

                    var l_Handshake = new JObject()
                    {
                        ["_type"]               = "handshake",
                        ["protocolVersion"]     = PROTOCOL_VERSION,
                        ["gameVersion"]         = l_GameVersion,
                        ["playerName"]          = CP_SDK_BS.Game.UserPlatform.GetUserName(),
                        ["playerPlatformId"]    = CP_SDK_BS.Game.UserPlatform.GetUserID(),
                    };

                    string l_HandshakeJson;
#if DEBUG
                    l_HandshakeJson = JsonConvert.SerializeObject(l_Handshake, Formatting.Indented);
#else
                    l_HandshakeJson = JsonConvert.SerializeObject(l_Handshake);
#endif
                    lock (m_EventLock)
                        m_Handshake = l_HandshakeJson;

                    InitServer(l_Gen);

                    while (m_ThreadRunning && l_Gen == Volatile.Read(ref m_ServerGeneration))
                    {
                        try
                        {
                            string l_MapInfo    = null;
                            string l_GameState  = null;
                            string l_Resume     = null;
                            string l_Pause      = null;
                            string l_Score      = null;

                            lock (m_EventLock)
                            {
                                l_MapInfo   = m_PendingMapInfoPayload;      m_PendingMapInfoPayload     = null;
                                l_GameState = m_PendingGameStatePayload;    m_PendingGameStatePayload   = null;
                                l_Resume    = m_PendingResumePayload;       m_PendingResumePayload      = null;
                                l_Pause     = m_PendingPausePayload;        m_PendingPausePayload       = null;
                                l_Score     = m_PendingScorePayload;        m_PendingScorePayload       = null;
                            }

                            if (m_HavingClients
                                && (l_MapInfo != null || l_GameState != null || l_Resume != null || l_Pause != null || l_Score != null))
                            {
                                lock (m_Clients)
                                {
                                    if (l_MapInfo != null)
                                    {
                                        for (int l_I = 0; l_I < m_Clients.Count; ++l_I)
                                            m_Clients[l_I].SendData(l_MapInfo);
                                    }

                                    if (l_GameState != null)
                                    {
                                        for (int l_I = 0; l_I < m_Clients.Count; ++l_I)
                                            m_Clients[l_I].SendData(l_GameState);
                                    }

                                    if (l_Resume != null)
                                    {
                                        for (int l_I = 0; l_I < m_Clients.Count; ++l_I)
                                            m_Clients[l_I].SendData(l_Resume);
                                    }

                                    if (l_Pause != null)
                                    {
                                        for (int l_I = 0; l_I < m_Clients.Count; ++l_I)
                                            m_Clients[l_I].SendData(l_Pause);
                                    }

                                    if (l_Score != null)
                                    {
                                        for (int l_I = 0; l_I < m_Clients.Count; ++l_I)
                                            m_Clients[l_I].SendData(l_Score);
                                    }
                                }
                            }
                        }
                        catch (Exception l_LoopEx)
                        {
                            Logger.Instance.Error($"[SongOverlay] Broadcast loop error: {l_LoopEx.Message}");
                        }

                        Thread.Sleep(TimeSpan.FromMilliseconds(33));
                    }
                }
                catch (Exception l_ThreadEx)
                {
                    Logger.Instance.Error($"[SongOverlay] Server thread error: {l_ThreadEx.Message}");
                }
                finally
                {
                    if (l_Gen == Volatile.Read(ref m_ServerGeneration))
                        StopServer();
                }
            }).Start();
        }
        /// <summary>
        /// On application quitting
        /// </summary>
        internal static void Stop()
        {
            /// Unbind events
            Application.quitting -= Stop;
            CP_SDK_BS.Game.Logic.OnSceneChange -= Logic_OnSceneChange;

            if (m_WaitCoroutine != null)
            {
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_WaitCoroutine);
                m_WaitCoroutine = null;
            }

            UnsubscribeGameplayEvents();

            m_ThreadRunning = false;
            Interlocked.Increment(ref m_ServerGeneration);
            StopServer();
        }

        private static void UnsubscribeGameplayEvents()
        {
            try
            {
                if (m_ComboController != null)
                    m_ComboController.comboDidChangeEvent -= ComboController_comboDidChangeEvent;
            }
            catch { }
            try
            {
                if (m_ScoreController != null)
                    m_ScoreController.scoreDidChangeEvent -= ScoreController_scoreDidChangeEvent;
            }
            catch { }
            try
            {
                if (m_GameEnergyCounter != null)
                    m_GameEnergyCounter.gameEnergyDidChangeEvent -= GameEnergyCounter_gameEnergyDidChangeEvent;
            }
            catch { }
            try
            {
                if (m_BeatmapObjectManager != null)
                {
                    m_BeatmapObjectManager.noteWasCutEvent -= ScoreController_noteWasCutEvent;
                    m_BeatmapObjectManager.noteWasMissedEvent -= ScoreController_noteWasMissedEvent;
                }
            }
            catch { }
            try
            {
                if (m_PauseController != null)
                {
                    if (m_PauseHandler != null)  m_PauseController.didPauseEvent -= m_PauseHandler;
                    if (m_ResumeHandler != null) m_PauseController.didResumeEvent -= m_ResumeHandler;
                }
            }
            catch { }

            m_PauseHandler         = null;
            m_ResumeHandler        = null;
            m_BeatmapObjectManager = null;
            m_ScoreController      = null;
            m_ComboController      = null;
            m_GameEnergyCounter    = null;
            m_AudioTimeSyncController = null;
            m_PauseController      = null;
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Serialize and enqueue map info event on main thread
        /// </summary>
        private static void QueueMapInfoEvent()
        {
            var l_Json = JsonConvert.SerializeObject(m_MapInfoEvent);
            lock (m_EventLock)
            {
                m_LastMapInfoPayload    = l_Json;
                m_PendingMapInfoPayload = l_Json;
            }
        }
        /// <summary>
        /// Serialize and enqueue game state event on main thread
        /// </summary>
        private static void QueueGameStateEvent()
        {
            var l_Json = JsonConvert.SerializeObject(m_GameStateEvent);
            lock (m_EventLock)
            {
                m_LastGameStatePayload    = l_Json;
                m_PendingGameStatePayload = l_Json;
            }
        }
        /// <summary>
        /// Serialize and enqueue score event on main thread
        /// </summary>
        private static void QueueScoreEvent()
        {
            var l_Json = JsonConvert.SerializeObject(m_ScoreEvent);
            lock (m_EventLock)
            {
                m_LastScorePayload    = l_Json;
                m_PendingScorePayload = l_Json;
            }
        }
        /// <summary>
        /// Serialize and enqueue pause event on main thread
        /// </summary>
        private static void QueuePauseEvent()
        {
            var l_Json = JsonConvert.SerializeObject(m_PauseEvent);
            lock (m_EventLock)
            {
                m_SnapshotIsPaused    = true;
                m_LastPausePayload    = l_Json;
                m_PendingPausePayload = l_Json;
            }
        }
        /// <summary>
        /// Serialize and enqueue resume event on main thread
        /// </summary>
        private static void QueueResumeEvent()
        {
            var l_Json = JsonConvert.SerializeObject(m_ResumeEvent);
            lock (m_EventLock)
            {
                m_SnapshotIsPaused     = false;
                m_LastResumePayload    = l_Json;
                m_PendingResumePayload = l_Json;
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// On client connected
        /// </summary>
        /// <param name="p_Client">Client session</param>
        internal static void OnClientConnected(OverlaySession p_Client)
        {
            lock (m_Clients)
            {
                if (!m_Clients.Contains(p_Client))
                    m_Clients.Add(p_Client);

                m_HavingClients = true;
            }

            try
            {
                string l_Handshake;
                string l_MapInfo;
                string l_Score;
                string l_GameState;
                string l_Pause;
                string l_Resume;
                bool   l_IsPaused;

                lock (m_EventLock)
                {
                    l_Handshake = m_Handshake;
                    l_MapInfo   = m_LastMapInfoPayload;
                    l_Score     = m_LastScorePayload;
                    l_GameState = m_LastGameStatePayload;
                    l_Pause     = m_LastPausePayload;
                    l_Resume    = m_LastResumePayload;
                    l_IsPaused  = m_SnapshotIsPaused;
                }

                p_Client.SendData(l_Handshake);

                if (CP_SDK_BS.Game.Logic.ActiveScene == CP_SDK_BS.Game.Logic.ESceneType.Playing)
                {
                    if (l_MapInfo != null)      p_Client.SendData(l_MapInfo);
                    if (l_Score != null)        p_Client.SendData(l_Score);
                    if (l_GameState != null)    p_Client.SendData(l_GameState);

                    if (l_IsPaused && l_Pause != null)
                        p_Client.SendData(l_Pause);
                    else if (!l_IsPaused && l_Resume != null)
                        p_Client.SendData(l_Resume);
                }
                else if (l_GameState != null)
                    p_Client.SendData(l_GameState);
            }
            catch (System.Exception p_Exception)
            {
                Logger.Instance.Error(p_Exception);
            }
        }
        /// <summary>
        /// On client disconnected
        /// </summary>
        /// <param name="p_Client">Client session</param>
        internal static void OnClientDisconnected(OverlaySession p_Client)
        {
            lock (m_Clients)
            {
                m_Clients.Remove(p_Client);
                m_HavingClients = m_Clients.Count > 0;
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// On Game State changed
        /// </summary>
        /// <param name="p_Scene">New scene</param>
        private static void Logic_OnSceneChange(CP_SDK_BS.Game.Logic.ESceneType p_Scene)
        {
            if (p_Scene == CP_SDK_BS.Game.Logic.ESceneType.Playing)
            {
                m_IsPaused = false;

                var l_Map = CP_SDK_BS.Game.Logic.LevelData;
                if (l_Map == null)
                    return;

                var l_WorkingMapInfo = m_MapInfoEvent.mapInfoChanged;
                var l_CoverTask      = null as Task<Sprite>;

                if (l_WorkingMapInfo.level_id != l_Map.Data.beatmapLevel.levelID)
                {
                    try { l_CoverTask = l_Map.Data.beatmapLevel.previewMediaData.GetCoverSpriteAsync(); } catch { }

                    l_WorkingMapInfo.level_id   = l_Map.Data.beatmapLevel.levelID;
                    l_WorkingMapInfo.name       = l_Map.Data.beatmapLevel.songName;
                    l_WorkingMapInfo.sub_name   = l_Map.Data.beatmapLevel.songSubName;
                    l_WorkingMapInfo.artist     = l_Map.Data.beatmapLevel.songAuthorName;
                    l_WorkingMapInfo.mapper     = l_Map.Data.beatmapLevel.allMappers?.FirstOrDefault() ?? "";
                    l_WorkingMapInfo.duration   = (uint)(l_Map.Data.beatmapLevel.songDuration * 1000f);
                    l_WorkingMapInfo.BPM        = l_Map.Data.beatmapLevel.beatsPerMinute;
                    l_WorkingMapInfo.PP         = 0f;
                    l_WorkingMapInfo.BSRKey     = "";
                }

                l_WorkingMapInfo.characteristic = l_Map.Data.beatmapKey.characteristic.SerializedName();
                l_WorkingMapInfo.difficulty     = l_Map.Data.beatmapKey.difficulty.ToString();

                if (m_WaitCoroutine != null)
                {
                    CP_SDK.Unity.MTCoroutineStarter.Stop(m_WaitCoroutine);
                    m_WaitCoroutine = null;
                }
                UnsubscribeGameplayEvents();

                m_WaitCoroutine = CP_SDK.Unity.MTCoroutineStarter.Start(Coroutine_WaitForGameplayReady(l_Map.Type, l_CoverTask));
            }
            else if (p_Scene == CP_SDK_BS.Game.Logic.ESceneType.Menu)
            {
                if (m_WaitCoroutine != null)
                {
                    CP_SDK.Unity.MTCoroutineStarter.Stop(m_WaitCoroutine);
                    m_WaitCoroutine = null;
                }

                m_IsPaused = false;
                UnsubscribeGameplayEvents();

                m_GameStateEvent.gameStateChanged = p_Scene.ToString();
                QueueGameStateEvent();
            }
        }
        /// <summary>
        /// On gameplay start coroutine
        /// </summary>
        /// <returns></returns>
        private static IEnumerator Coroutine_WaitForGameplayReady(CP_SDK_BS.Game.LevelType p_Type, Task<Sprite> p_CoverTask)
        {
            if (p_CoverTask != null)
            {
                yield return new WaitUntil(() => CP_SDK_BS.Game.Logic.ActiveScene != CP_SDK_BS.Game.Logic.ESceneType.Playing
                    || p_CoverTask.IsCompleted || p_CoverTask.Exception != null);

                if (CP_SDK_BS.Game.Logic.ActiveScene != CP_SDK_BS.Game.Logic.ESceneType.Playing)
                {
                    m_WaitCoroutine = null;
                    yield break;
                }

                var l_BackupRenderTexture = RenderTexture.active;
                RenderTexture l_NewRenderTexture = null;
                Texture2D l_NewCover = null;
                try
                {
                    var l_Texture       = p_CoverTask.Result.texture;
                    var l_RW            = l_Texture.isDataSRGB ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Default;
                    l_NewRenderTexture  = RenderTexture.GetTemporary(l_Texture.width, l_Texture.height, 0, RenderTextureFormat.Default, l_RW);

                    Graphics.Blit(l_Texture, l_NewRenderTexture);
                    RenderTexture.active = l_NewRenderTexture;

                    var l_Rect  = p_CoverTask.Result.rect;
                    var l_UV    = p_CoverTask.Result.uv[0];

                    l_NewCover = new Texture2D((int)l_Rect.width, (int)l_Rect.height);

                    l_NewCover.ReadPixels(new Rect(
                        l_UV.x * l_Texture.width,
                        l_Texture.height - l_UV.y * l_Texture.height,
                        l_Rect.width,
                        l_Rect.height
                    ), 0, 0);
                    l_NewCover.Apply();

                    m_MapInfoEvent.mapInfoChanged.coverRaw = System.Convert.ToBase64String(ImageConversion.EncodeToPNG(l_NewCover));
                }
                catch
                {
                    m_MapInfoEvent.mapInfoChanged.coverRaw = "";
                }
                finally
                {
                    RenderTexture.active = l_BackupRenderTexture;
                    if (l_NewRenderTexture != null)
                        RenderTexture.ReleaseTemporary(l_NewRenderTexture);
                    if (l_NewCover != null)
                        UnityEngine.Object.Destroy(l_NewCover);
                }
            }

            yield return new WaitUntil(() => CP_SDK_BS.Game.Logic.ActiveScene != CP_SDK_BS.Game.Logic.ESceneType.Playing
                || Resources.FindObjectsOfTypeAll<AudioTimeSyncController>().LastOrDefault());
            if (CP_SDK_BS.Game.Logic.ActiveScene != CP_SDK_BS.Game.Logic.ESceneType.Playing) { m_WaitCoroutine = null; yield break; }

            yield return new WaitUntil(() => CP_SDK_BS.Game.Logic.ActiveScene != CP_SDK_BS.Game.Logic.ESceneType.Playing
                || Resources.FindObjectsOfTypeAll<ScoreController>().LastOrDefault());
            if (CP_SDK_BS.Game.Logic.ActiveScene != CP_SDK_BS.Game.Logic.ESceneType.Playing) { m_WaitCoroutine = null; yield break; }

            yield return new WaitUntil(() => CP_SDK_BS.Game.Logic.ActiveScene != CP_SDK_BS.Game.Logic.ESceneType.Playing
                || Resources.FindObjectsOfTypeAll<ComboController>().LastOrDefault());
            if (CP_SDK_BS.Game.Logic.ActiveScene != CP_SDK_BS.Game.Logic.ESceneType.Playing) { m_WaitCoroutine = null; yield break; }

            yield return new WaitUntil(() => CP_SDK_BS.Game.Logic.ActiveScene != CP_SDK_BS.Game.Logic.ESceneType.Playing
                || Resources.FindObjectsOfTypeAll<GameEnergyCounter>().LastOrDefault());
            if (CP_SDK_BS.Game.Logic.ActiveScene != CP_SDK_BS.Game.Logic.ESceneType.Playing) { m_WaitCoroutine = null; yield break; }

            if (p_Type != CP_SDK_BS.Game.LevelType.Multiplayer)
            {
                yield return new WaitUntil(() => CP_SDK_BS.Game.Logic.ActiveScene != CP_SDK_BS.Game.Logic.ESceneType.Playing
                    || Resources.FindObjectsOfTypeAll<PauseController>().LastOrDefault());
                if (CP_SDK_BS.Game.Logic.ActiveScene != CP_SDK_BS.Game.Logic.ESceneType.Playing) { m_WaitCoroutine = null; yield break; }
            }

            m_AudioTimeSyncController   = Resources.FindObjectsOfTypeAll<AudioTimeSyncController>().LastOrDefault();
            m_ScoreController           = Resources.FindObjectsOfTypeAll<ScoreController>().LastOrDefault();
            m_ComboController           = Resources.FindObjectsOfTypeAll<ComboController>().LastOrDefault();
            m_GameEnergyCounter         = Resources.FindObjectsOfTypeAll<GameEnergyCounter>().LastOrDefault();

            m_MapInfoEvent.mapInfoChanged.time              = m_AudioTimeSyncController.songTime;
            m_MapInfoEvent.mapInfoChanged.timeMultiplier    = m_AudioTimeSyncController.timeScale;
            QueueMapInfoEvent();

            m_GameStateEvent.gameStateChanged = CP_SDK_BS.Game.Logic.ActiveScene.ToString();
            QueueGameStateEvent();

            m_ScoreEvent.scoreEvent.time            = m_AudioTimeSyncController.songTime;
            m_ScoreEvent.scoreEvent.score           = 0;
            m_ScoreEvent.scoreEvent.accuracy        = 1f;
            m_ScoreEvent.scoreEvent.combo           = 0;
            m_ScoreEvent.scoreEvent.missCount       = 0;
            m_ScoreEvent.scoreEvent.currentHealth   = m_GameEnergyCounter.energy;
            QueueScoreEvent();

            if (p_Type != CP_SDK_BS.Game.LevelType.Multiplayer)
                m_PauseController = Resources.FindObjectsOfTypeAll<PauseController>().LastOrDefault();

            m_ComboController.comboDidChangeEvent           += ComboController_comboDidChangeEvent;
            m_ScoreController.scoreDidChangeEvent           += ScoreController_scoreDidChangeEvent;
            m_GameEnergyCounter.gameEnergyDidChangeEvent    += GameEnergyCounter_gameEnergyDidChangeEvent;

            m_BeatmapObjectManager = m_ScoreController._beatmapObjectManager;
            if (m_BeatmapObjectManager != null)
            {
                m_BeatmapObjectManager.noteWasCutEvent += ScoreController_noteWasCutEvent;
                m_BeatmapObjectManager.noteWasMissedEvent += ScoreController_noteWasMissedEvent;
            }

            if (m_PauseController)
            {
                m_PauseHandler = () =>
                {
                    m_IsPaused = true;

                    m_PauseEvent.pauseTime = m_AudioTimeSyncController != null ? m_AudioTimeSyncController.songTime : 0f;
                    QueuePauseEvent();
                };
                m_ResumeHandler = () =>
                {
                    m_IsPaused = false;

                    m_ResumeEvent.resumeTime = m_AudioTimeSyncController != null ? m_AudioTimeSyncController.songTime : 0f;
                    QueueResumeEvent();
                };
                m_PauseController.didPauseEvent += m_PauseHandler;
                m_PauseController.didResumeEvent += m_ResumeHandler;

                m_IsPaused = m_PauseController._paused == PauseController.PauseState.Paused;
            }
            else
                m_IsPaused = false;

            if (m_IsPaused)
            {
                m_PauseEvent.pauseTime = m_AudioTimeSyncController != null ? m_AudioTimeSyncController.songTime : 0f;
                QueuePauseEvent();
            }
            else
            {
                m_ResumeEvent.resumeTime = m_AudioTimeSyncController != null ? m_AudioTimeSyncController.songTime : 0f;
                QueueResumeEvent();
            }

            m_WaitCoroutine = null;
        }
        /// <summary>
        /// Note was cut
        /// </summary>
        /// <param name="p_NoteController">Note controller</param>
        /// <param name="p_NoteCutInfo">Note Cut info</param>
        private static void ScoreController_noteWasCutEvent(NoteController p_NoteController, in NoteCutInfo p_NoteCutInfo)
        {
            if (   p_NoteCutInfo.noteData.scoringType   == NoteData.ScoringType.Ignore
                || p_NoteCutInfo.failReason             == NoteCutInfo.FailReason.None
                || p_NoteCutInfo.noteData.colorType     == ColorType.None)
                return;

            m_ScoreEvent.scoreEvent.missCount++;
            QueueScoreEvent();
        }
        /// <summary>
        /// Note was missed
        /// </summary>
        /// <param name="p_Note">Missed note data</param>
        private static void ScoreController_noteWasMissedEvent(NoteController p_Note)
        {
            if (   p_Note.noteData.scoringType  == NoteData.ScoringType.Ignore
                || p_Note.noteData.colorType    == ColorType.None)
                return;

            m_ScoreEvent.scoreEvent.missCount++;
            QueueScoreEvent();
        }
        /// <summary>
        /// Combo did change
        /// </summary>
        /// <param name="p_Combo">New combo</param>
        private static void ComboController_comboDidChangeEvent(int p_Combo)
        {
            m_ScoreEvent.scoreEvent.time            = m_AudioTimeSyncController != null ? m_AudioTimeSyncController.songTime : 0f;
            m_ScoreEvent.scoreEvent.combo           = (uint)Mathf.Max(0, p_Combo);
            QueueScoreEvent();
        }
        /// <summary>
        /// On score change
        /// </summary>
        /// <param name="p_RawScore">Raw score</param>
        /// <param name="p_Score">Modified score</param>
        private static void ScoreController_scoreDidChangeEvent(int p_RawScore, int p_Score)
        {
            var l_MaxPossible = m_ScoreController != null ? m_ScoreController.immediateMaxPossibleMultipliedScore : 0;

            m_ScoreEvent.scoreEvent.time            = m_AudioTimeSyncController != null ? m_AudioTimeSyncController.songTime : 0f;
            m_ScoreEvent.scoreEvent.score           = (uint)Mathf.Max(0, p_RawScore);
            m_ScoreEvent.scoreEvent.accuracy        = l_MaxPossible > 0 ? ((float)p_Score / (float)l_MaxPossible) : 1f;
            QueueScoreEvent();
        }
        /// <summary>
        /// On game energy change
        /// </summary>
        /// <param name="p_Health">New health</param>
        private static void GameEnergyCounter_gameEnergyDidChangeEvent(float p_Health)
        {
            m_ScoreEvent.scoreEvent.time            = m_AudioTimeSyncController != null ? m_AudioTimeSyncController.songTime : 0f;
            m_ScoreEvent.scoreEvent.currentHealth   = p_Health;
            QueueScoreEvent();
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Start the Http server
        /// </summary>
        private static void InitServer(int p_Generation)
        {
            lock (m_ServerLock)
            {
                if (!m_ThreadRunning || p_Generation != Volatile.Read(ref m_ServerGeneration))
                    return;

                try
                {
                    var l_Port = (SOConfig.Instance.ServerPort >= 1024 && SOConfig.Instance.ServerPort <= 65535)
                        ? SOConfig.Instance.ServerPort
                        : DEFAULT_SERVER_PORT;

#if DEBUG
                    Logger.Instance.Debug($"Starting SongOverlay server on port {l_Port}");
#endif

                    m_HttpServer = new HttpServer(l_Port);
                    m_HttpServer.AddWebSocketService<OverlaySession>("/socket");

                    m_HttpServer.Start();
                }
                catch (Exception l_Exception)
                {
                    Logger.Instance.Error($"[SongOverlay] Failed to start overlay server (port may be in use): {l_Exception.Message}");
                    Logger.Instance.Error(l_Exception);
                    try { m_HttpServer?.Stop(); } catch { }
                    m_HttpServer = null;
                }
            }
        }
        /// <summary>
        /// Stop the Http server
        /// </summary>
        private static void StopServer()
        {
            lock (m_ServerLock)
            {
#if DEBUG
                Logger.Instance.Debug("Stopping SongOverlay server");
#endif

                try
                {
                    m_HttpServer?.Stop();
                }
                catch (Exception l_Exception)
                {
                    Logger.Instance.Error("[SongOverlay] Error while stopping overlay server:");
                    Logger.Instance.Error(l_Exception);
                }
                finally
                {
                    m_HttpServer = null;
                }
            }
        }
    }
}
