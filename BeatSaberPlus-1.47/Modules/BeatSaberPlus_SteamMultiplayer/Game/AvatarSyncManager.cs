using BeatSaber.BeatAvatarSDK;
using ChatPlexMod_SteamMultiplayer.Network;
using Newtonsoft.Json;
using Steamworks;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace ChatPlexMod_SteamMultiplayer.Game
{
    /// <summary>
    /// Synchronizes and renders 3D avatars, BeatAvatar skins, glowing podiums, leader crowns,
    /// pooled score popups, upgraded sabers, and zero-alloc blade ribbon trails for remote Steam lobby players.
    /// </summary>
    internal class AvatarSyncManager
    {
        private const float GameplaySendInterval = 0.016f; // 60 Hz during gameplay for crisp 7+ NPS spectating
        private const float MenuSendInterval = 0.033f;     // 30 Hz in lobby menu
        private const float PoseSmoothRate = 28f;
        private const float PoseJitterBufferDelay = 0.075f;
        internal const float SpectatorPoseDelaySeconds = 0.050f;
        private const float PoseJitterSmoothRate = 40f;
        private const float ClockOffsetSlewRate = 0.05f;
        private const float ClockOffsetHardResyncThreshold = 0.35f;
        private const int PoseJitterBufferCapacity = 24;
        private const float PodiumPulseInterval = 0.05f;
        private const float MaxVelocityLeadSeconds = 0.025f;
        private const float VelocityLeadDecaySeconds = 0.060f;
        private const float MaxHandSpeedMps = 18f;
        private const float MaxHeadSpeedMps = 6f;
        private const float MaxHandLeadOffset = 0.35f;
        private const float MaxHeadLeadOffset = 0.12f;
        private const float MaxHandAngSpeedDeg = 1440f;
        private const float MaxHeadAngSpeedDeg = 720f;
        private const float TagRefreshInterval = 0.10f;
        private const float CloseUpHeadHideDistSq = 0.75f * 0.75f;
        private const float CloseUpHeadShowDistSq = 0.82f * 0.82f;

        private const int LayerUI = 5;
        private const int LayerAvatar = 10;
        private const int LayerSabers = 12;

        private const int PopupPoolSize = 12;
        private const int PendingPopupQueueSize = 16;

        // Podium status ring colors
        private static readonly Color s_PodiumHostColor        = new Color(1.000f, 0.843f, 0.000f, 1f); // #FFD700
        private static readonly Color s_PodiumReadyColor       = new Color(0.180f, 0.910f, 0.478f, 1f); // #2EE87A
        private static readonly Color s_PodiumDownloadingColor = new Color(0.220f, 0.741f, 0.973f, 1f); // #38BDF8
        private static readonly Color s_PodiumPlayingColor     = new Color(0.000f, 0.898f, 1.000f, 1f); // #00E5FF
        private static readonly Color s_PodiumFailedColor      = new Color(0.937f, 0.267f, 0.267f, 1f); // #EF4444
        private static readonly Color s_PodiumPausedColor      = new Color(0.961f, 0.620f, 0.043f, 1f); // #F59E0B
        private static readonly Color s_PodiumMissingColor     = new Color(0.984f, 0.573f, 0.235f, 1f); // #FB923C
        private static readonly Color s_PodiumWaitingColor     = new Color(0.580f, 0.660f, 0.780f, 1f);

        // BeatAvatar / fallback visual state lighting tints
        private static readonly Color s_LightActiveColor = Color.white;
        private static readonly Color s_LightPausedColor = new Color(0.85f, 0.68f, 0.35f, 1f);
        private static readonly Color s_LightFailedColor = new Color(0.45f, 0.22f, 0.24f, 1f);

        // Popup colors & pre-cached ASCII strings (zero GC on spawn)
        private static readonly Color s_PopupMissColor = new Color(1.000f, 0.267f, 0.333f, 1f); // #FF4455
        private static readonly Color s_PopupFailColor = new Color(0.937f, 0.267f, 0.267f, 1f); // #EF4444
        private static readonly Color s_PopupFcCyan    = new Color(0.000f, 0.898f, 1.000f, 1f); // #00E5FF
        private static readonly Color s_PopupFcGreen   = new Color(0.180f, 0.910f, 0.478f, 1f); // #2EE87A
        private static readonly Color s_PopupFcGold    = new Color(1.000f, 0.843f, 0.000f, 1f); // #FFD700

        private static readonly int[] s_FcMilestones = { 100, 250, 500, 1000, 1500, 2000 };
        private static readonly string[] s_FcMilestoneLabels = { "FC 100x", "FC 250x", "FC 500x", "FC 1000x", "FC 1500x", "FC 2000x" };
        private static readonly Color[] s_FcMilestoneColors =
        {
            s_PopupFcCyan,
            s_PopupFcGreen,
            s_PopupFcGold,
            s_PopupFcGold,
            s_PopupFcGold,
            s_PopupFcGold
        };

        private static readonly Color s_DefaultLeftSaberColor  = new Color(1.0f, 0.18f, 0.22f, 1f);
        private static readonly Color s_DefaultRightSaberColor = new Color(0.15f, 0.55f, 1.0f, 1f);

        private static readonly HashSet<string> s_StripCloneComponentNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "BeatAvatarPoseController",
            "AvatarPoseController",
            "MultiplayerAvatarPoseController",
            "AvatarTweenController",
            "MultiplayerLobbyAvatarController",
            "AvatarController",
            "BeatAvatar",
            "Animator"
        };

        private sealed class RemoteAvatar
        {
            public CSteamID SteamId;
            public GameObject Root;
            public GameObject VisualRoot;
            public GameObject PodiumRoot;
            public GameObject CrownRoot;
            public GameObject NameTagRoot;
            public Transform NameTagBackdrop;
            public Transform Head;
            public Transform Torso;
            public Transform LeftHand;
            public Transform RightHand;
            public HeadBodyOffsetSO HeadBodyOffset;
            public TextMeshPro NameTag;
            public BeatAvatarVisualController BeatVisual;

            public Renderer HeadRenderer;
            public Renderer VisorRenderer;
            public Renderer TorsoRenderer;
            public Renderer LeftPalmRenderer;
            public Renderer RightPalmRenderer;
            public Renderer[] HeadRenderers;

            public Color BaseHeadColor = new Color(0.85f, 0.88f, 0.95f, 1f);
            public Color BaseVisorColor = new Color(0.12f, 0.14f, 0.20f, 1f);
            public Color BaseTorsoColor = new Color(0.25f, 0.55f, 0.95f, 1f);
            public Color BaseHandColor = new Color(0.85f, 0.88f, 0.95f, 1f);

            public Material PodiumRingMat;
            public Color PodiumBaseColor = s_PodiumPlayingColor;
            public bool PodiumIsFailed;
            public float PodiumPulsePhase;
            public Color PodiumFlashColor;
            public float PodiumFlashUntil;
            public float PodiumFlashDuration;
            public float LastPodiumPulseTime;

            public Material LeftBladeMat;
            public Material RightBladeMat;
            public Material LeftCollarMat;
            public Material RightCollarMat;
            public Material LeftTrailMat;
            public Material RightTrailMat;
            public GameObject LeftSaberRoot;
            public GameObject RightSaberRoot;
            public GameObject LeftBladeGroup;
            public GameObject RightBladeGroup;
            public SaberModelController LeftSaberModel;
            public SaberModelController RightSaberModel;
            public bool BuiltWithRealSabers;
            public bool BuiltWithTrails;
            public RemoteSaberRibbonTrail LeftTrail;
            public RemoteSaberRibbonTrail RightTrail;

            public bool IsTrackingOnly;
            public bool VisualHidden;
            public bool IsHeadHiddenCloseUp;
            public bool IsSpectated;
            public float CurrentTagScale = 1f;

            // Pose interpolation & bounded velocity lead state
            public Vector3 TargetHeadPos = new Vector3(0f, 1.6f, 0f);
            public Quaternion TargetHeadRot = Quaternion.identity;
            public Vector3 TargetLeftPos = new Vector3(-0.25f, 1.0f, 0.35f);
            public Quaternion TargetLeftRot = Quaternion.identity;
            public Vector3 TargetRightPos = new Vector3(0.25f, 1.0f, 0.35f);
            public Quaternion TargetRightRot = Quaternion.identity;

            public Vector3 HeadVel;
            public Vector3 LeftVel;
            public Vector3 RightVel;
            public Vector3 HeadAngAxis = Vector3.up;
            public float HeadAngSpeedDeg;
            public Vector3 LeftAngAxis = Vector3.up;
            public float LeftAngSpeedDeg;
            public Vector3 RightAngAxis = Vector3.up;
            public float RightAngSpeedDeg;

            public struct PoseSample
            {
                public float SenderTime;
                public float LocalRxTime;
                public Vector3 HeadPos;
                public Quaternion HeadRot;
                public Vector3 LeftPos;
                public Quaternion LeftRot;
                public Vector3 RightPos;
                public Quaternion RightRot;
            }

            public float LastPoseRxTime;
            public bool HasPose;
            public bool NeedsSnapPose;
            public int LastPoseFrame = -1;

            // Timestamped circular jitter buffer (zero per-frame allocations)
            public readonly PoseSample[] PoseBuffer = new PoseSample[PoseJitterBufferCapacity];
            public int PoseBufferHead;
            public int PoseBufferCount;
            public bool HasClockOffset;
            public float ClockOffset;
            public float LastSenderTime;
            public bool UsesTimestampedBuffer;

            // Skin / light state cache
            public string AppliedSkinSignature;
            public Color AppliedLeftColor = Color.clear;
            public Color AppliedRightColor = Color.clear;
            public Color AppliedLightColor = Color.clear;

            // 10 Hz NameTag dirty-check cache
            public bool HasTagCache;
            public Core.GameScene LastTagScene;
            public string LastTagName;
            public int LastTagScore;
            public int LastTagAccTenths;
            public int LastTagCombo;
            public int LastTagMisses;
            public int LastTagStatusBits;
            public int LastTagDifficulty = -2;
            public string LastTagString;

            // Popup milestone & failure edge-detection state
            public bool HasPopupBaseline;
            public int LastFcMilestone;
            public bool LastPopupFailed;
        }

        private sealed class PopupSlot
        {
            public GameObject Obj;
            public TextMeshPro Tmp;
            public bool Active;
            public float Elapsed;
            public float Duration;
            public Vector3 StartPos;
            public float RiseDistance;
            public Color BaseColor;
            public float BaseScale;
        }

        private struct PendingPopup
        {
            public ulong SteamId;
            public string Text;
            public Color Color;
            public float Duration;
            public float RiseDistance;
            public float BaseScale;
            public bool FlashPodium;
            public Color FlashColor;
            public float FlashDuration;
        }

        private class AvatarPump : MonoBehaviour
        {
            internal Action OnUpdate;
            private void Update() => OnUpdate?.Invoke();
        }

        private readonly SteamLobbyManager m_LobbyManager;
        private readonly Dictionary<ulong, RemoteAvatar> m_Avatars = new Dictionary<ulong, RemoteAvatar>();
        private readonly HashSet<ulong> m_HiddenPlayers = new HashSet<ulong>();
        private readonly AvatarPosePacket m_SendPoseScratch = new AvatarPosePacket();

        private readonly PopupSlot[] m_PopupPool = new PopupSlot[PopupPoolSize];
        private readonly PendingPopup[] m_PendingPopups = new PendingPopup[PendingPopupQueueSize];
        private readonly object m_PopupQueueLock = new object();
        private int m_PendingPopupHead;
        private int m_PendingPopupCount;
        private int m_PopupStaggerCounter;
        private bool m_PopupPoolBuilt;
        private GameObject m_PopupPoolRoot;

        private GameObject m_PumpObject;
        private GameObject m_LoadedTemplateRoot;
        private BeatAvatarVisualController m_LoadedTemplateVisual;
        private bool m_TemplateLoadInFlight;

        private PlayerTransforms m_PlayerTransforms;
        private VRController m_MenuLeftHand;
        private VRController m_MenuRightHand;
        private VRCenterAdjust m_MenuCenterAdjust;
        private Camera m_CachedMainCamera;
        private float m_NextSceneRefLookupTime;

        private AvatarPartsModel m_CachedPartsModel;
        private BeatAvatarVisualController m_CachedTemplateVisual;

        // Cached reflection members for BeatAvatarSystem / AvatarDataModel (unreferenced assemblies)
        private static bool s_AvatarReflectionInit;
        private static FieldInfo s_MfcAvatarSystemCollectionField;
        private static PropertyInfo s_CollectionAvailableSystemsProp;
        private static FieldInfo s_CollectionAvailableSystemsField;
        private static FieldInfo s_BeatAvatarSystemDataModelField;
        private static FieldInfo s_BeatAvatarSystemContainerField;
        private static MethodInfo s_BeatAvatarSystemInstantiateMethod;
        private static Type s_AvatarDisplayContextType;
        private static Type s_BeatAvatarEditorFlowCoordinatorType;
        private static FieldInfo s_EditorAvatarDataModelField;

        // Shared shaders, materials & meshes (created once, disposed in Shutdown)
        private Shader m_UnlitShader;
        private Shader m_AdditiveShader;
        private Shader m_TrailShader;
        private Shader m_TransparentShader;
        private Material m_HandleMaterial;
        private Material m_WhiteCoreMaterial;
        private Material m_PodiumBaseMaterial;
        private Material m_CrownMaterial;
        private Material m_NameTagBackdropMaterial;
        private Material m_OutlinedFontMaterial;
        private TMP_FontAsset m_TekoFont;

        private Mesh m_SharedPodiumDiscMesh;
        private Mesh m_SharedPodiumRingMesh;
        private Mesh m_SharedCrownMesh;
        private Mesh m_SharedNameTagPillMesh;

        private ulong m_LastPublishedLobbyId;
        private string m_LastPublishedSkinSignature;
        private int m_LastPublishedMemberCount;
        private float m_LastSkinCheckTime = -100f;
        private string m_CachedPersistentDataPath;
        private bool m_IsPlaying;
        private bool m_MenuLobbyVisible;
        private bool m_SyncQueued;
        private volatile bool m_TagsDirty;
        private float m_LastSendTime;
        private float m_LastTagRefreshTime;
        private ulong m_SpectatedSteamId;
        private ulong m_LeaderSteamId;

        internal bool SuppressLocalPoseSend { get; set; }

        public Transform GetAvatarRootTransform(ulong p_SteamId)
            => m_Avatars.TryGetValue(p_SteamId, out var l_Avatar) && l_Avatar.Root != null
                ? l_Avatar.Root.transform
                : null;

        public void SetSpectatedPlayer(ulong p_SteamId)
        {
            if (m_SpectatedSteamId == p_SteamId)
                return;

            m_SpectatedSteamId = p_SteamId;
            UpdateIsPlayingFlag();
            SyncLobbyAvatars();
        }

        public bool TryGetSmoothedWorldHands(ulong p_SteamId, out Vector3 p_LeftPos, out Quaternion p_LeftRot, out Vector3 p_RightPos, out Quaternion p_RightRot)
        {
            if (m_Avatars.TryGetValue(p_SteamId, out var l_Avatar)
                && l_Avatar.HasPose
                && l_Avatar.LeftHand != null
                && l_Avatar.RightHand != null)
            {
                // Advance interpolation once per frame so SaberManager.Update never trails AvatarPump.Update by 1 frame.
                float l_Dt = Mathf.Clamp(Time.deltaTime, 0.0001f, 0.1f);
                StepAvatarPose(l_Avatar, l_Dt, Time.realtimeSinceStartup);

                p_LeftPos = l_Avatar.LeftHand.position;
                p_LeftRot = l_Avatar.LeftHand.rotation;
                p_RightPos = l_Avatar.RightHand.position;
                p_RightRot = l_Avatar.RightHand.rotation;
                return true;
            }

            p_LeftPos = Vector3.zero;
            p_LeftRot = Quaternion.identity;
            p_RightPos = Vector3.zero;
            p_RightRot = Quaternion.identity;
            return false;
        }

        public AvatarSyncManager(SteamLobbyManager p_LobbyManager)
        {
            m_LobbyManager = p_LobbyManager;
        }

        public void Initialize()
        {
            try
            {
                if (!string.IsNullOrEmpty(Application.persistentDataPath))
                    m_CachedPersistentDataPath = Application.persistentDataPath;
            }
            catch { }

            m_LobbyManager.OnAvatarPoseReceived += HandleAvatarPoseReceived;
            m_LobbyManager.OnStateChanged += OnLobbyStateChanged;
            m_LobbyManager.OnScoreChanged += RefreshAvatarTagsOnly;
            m_LobbyManager.OnRemotePlayerScoreUpdated += HandleRemotePlayerScoreUpdated;
            SaberModelProvider.OnTemplateReady += ScheduleSyncAvatars;

            if (SMConfig.Instance != null && SMConfig.Instance.UseRealSaberModels)
                SaberModelProvider.Init();

            m_PumpObject = new GameObject("BSPlus_SteamMultiplayer_AvatarPump");
            GameObject.DontDestroyOnLoad(m_PumpObject);
            var l_Pump = m_PumpObject.AddComponent<AvatarPump>();
            l_Pump.OnUpdate = OnUpdate;
        }

        public bool IsPlayerHidden(ulong p_SteamId)
            => m_HiddenPlayers.Contains(p_SteamId);

        public void ToggleHidePlayer(ulong p_SteamId)
        {
            if (p_SteamId == 0)
                return;

            if (!m_HiddenPlayers.Add(p_SteamId))
                m_HiddenPlayers.Remove(p_SteamId);

            ScheduleSyncAvatars();
        }

        public void RefreshFromConfig()
        {
            UpdateIsPlayingFlag();
            m_TagsDirty = true;

            if (SMConfig.Instance != null && !SMConfig.Instance.ShowAvatarPopups)
                DeactivateAllPopups();

            if (SMConfig.Instance != null && SMConfig.Instance.UseRealSaberModels && !SaberModelProvider.IsReady)
                SaberModelProvider.Init();

            ScheduleSyncAvatars();
        }

        public void ForceRepublishLocalSkin()
        {
            PublishLocalSkinIfNeeded(true);
        }

        public void Shutdown()
        {
            if (m_LobbyManager != null)
            {
                m_LobbyManager.OnAvatarPoseReceived -= HandleAvatarPoseReceived;
                m_LobbyManager.OnStateChanged -= OnLobbyStateChanged;
                m_LobbyManager.OnScoreChanged -= RefreshAvatarTagsOnly;
                m_LobbyManager.OnRemotePlayerScoreUpdated -= HandleRemotePlayerScoreUpdated;
            }
            SaberModelProvider.OnTemplateReady -= ScheduleSyncAvatars;
            SaberModelProvider.Shutdown();

            DeactivateAllPopups();
            ClearPendingPopups();
            ClearAvatars();
            m_HiddenPlayers.Clear();

            if (m_PopupPoolRoot != null)
            {
                GameObject.Destroy(m_PopupPoolRoot);
                m_PopupPoolRoot = null;
            }
            for (int l_I = 0; l_I < PopupPoolSize; ++l_I)
                m_PopupPool[l_I] = null;
            m_PopupPoolBuilt = false;

            if (m_LoadedTemplateRoot != null)
            {
                GameObject.Destroy(m_LoadedTemplateRoot);
                m_LoadedTemplateRoot = null;
            }
            m_LoadedTemplateVisual = null;
            m_CachedTemplateVisual = null;
            m_TemplateLoadInFlight = false;

            if (m_PumpObject != null)
            {
                GameObject.Destroy(m_PumpObject);
                m_PumpObject = null;
            }

            DestroySharedAsset(ref m_HandleMaterial);
            DestroySharedAsset(ref m_WhiteCoreMaterial);
            DestroySharedAsset(ref m_PodiumBaseMaterial);
            DestroySharedAsset(ref m_CrownMaterial);
            DestroySharedAsset(ref m_NameTagBackdropMaterial);
            DestroySharedAsset(ref m_OutlinedFontMaterial);

            DestroySharedAsset(ref m_SharedPodiumDiscMesh);
            DestroySharedAsset(ref m_SharedPodiumRingMesh);
            DestroySharedAsset(ref m_SharedCrownMesh);
            DestroySharedAsset(ref m_SharedNameTagPillMesh);

            m_UnlitShader = null;
            m_AdditiveShader = null;
            m_TrailShader = null;
            m_TransparentShader = null;
            m_TekoFont = null;
        }

        public void SetMenuLobbyVisible(bool p_Visible)
        {
            if (m_MenuLobbyVisible == p_Visible)
                return;

            m_MenuLobbyVisible = p_Visible;
            ScheduleSyncAvatars();
        }

        private void UpdateIsPlayingFlag()
        {
            var l_Scene = Core.GameLifecycle.ActiveScene;
            bool l_InSupportedScene = (l_Scene == Core.GameScene.Playing || l_Scene == Core.GameScene.Menu)
                && m_LobbyManager != null
                && m_LobbyManager.IsInLobby;

            // Keep update loop active in supported scenes while in lobby so local poses still reach friends
            // and spectator tracking stays alive even if ShowAvatars is disabled locally.
            m_IsPlaying = l_InSupportedScene;
        }

        private bool ShouldRenderAvatars()
        {
            if (SMConfig.Instance == null || !SMConfig.Instance.ShowAvatars || m_LobbyManager == null || !m_LobbyManager.IsInLobby)
                return false;

            var l_Scene = Core.GameLifecycle.ActiveScene;
            if (l_Scene == Core.GameScene.Playing)
                return true;

            if (l_Scene == Core.GameScene.Menu)
                return m_MenuLobbyVisible;

            return false;
        }

        public void OnSceneChanged(Core.GameScene p_Scene)
        {
            bool l_InSupportedScene = (p_Scene == Core.GameScene.Playing || p_Scene == Core.GameScene.Menu)
                && m_LobbyManager != null
                && m_LobbyManager.IsInLobby;

            m_PlayerTransforms = null;
            m_MenuLeftHand = null;
            m_MenuRightHand = null;
            m_MenuCenterAdjust = null;
            m_CachedMainCamera = null;
            m_NextSceneRefLookupTime = 0f;
            m_LastSendTime = 0f;
            m_LastTagRefreshTime = 0f;
            m_SpectatedSteamId = 0;
            m_LeaderSteamId = 0;
            m_TagsDirty = true;

            // Preserve our DontDestroyOnLoad fallback template if loaded; otherwise reset scene-local template cache
            if (m_LoadedTemplateRoot == null || m_LoadedTemplateVisual == null || !m_LoadedTemplateVisual)
                m_CachedTemplateVisual = null;
            else
                m_CachedTemplateVisual = m_LoadedTemplateVisual;

            UpdateIsPlayingFlag();

            // Always reset popups and rebuild avatar roots cleanly across Menu <-> GameCore scene loads
            DeactivateAllPopups();
            ClearPendingPopups();
            ClearAvatars();

            if (!l_InSupportedScene)
                return;

            if (SMConfig.Instance != null && SMConfig.Instance.UseRealSaberModels && !SaberModelProvider.IsReady)
            {
                if (p_Scene == Core.GameScene.Menu)
                    SaberModelProvider.Init();
                else if (p_Scene == Core.GameScene.Playing)
                    SaberModelProvider.TryCaptureFromLoadedObjects();
            }

            PublishLocalSkinIfNeeded(true);
            SyncLobbyAvatars();
        }

        private void ScheduleSyncAvatars()
        {
            if (m_SyncQueued)
                return;

            m_SyncQueued = true;
            Core.MainThreadDispatcher.Enqueue(() =>
            {
                m_SyncQueued = false;
                SyncLobbyAvatars();
            });
        }

        private void OnLobbyStateChanged()
        {
            PublishLocalSkinIfNeeded(false);
            UpdateIsPlayingFlag();
            m_TagsDirty = true;
            ScheduleSyncAvatars();
        }

        private void PublishLocalSkinIfNeeded(bool p_Force)
        {
            if (m_LobbyManager == null || !m_LobbyManager.IsInLobby)
            {
                m_LastPublishedLobbyId = 0;
                m_LastPublishedSkinSignature = null;
                m_LastPublishedMemberCount = 0;
                m_LastSkinCheckTime = -100f;
                return;
            }

            var l_LobbyId = m_LobbyManager.LobbyId.m_SteamID;
            int l_MemberCount = m_LobbyManager.GetMembersSnapshot().Count;
            bool l_LobbyChanged = m_LastPublishedLobbyId != l_LobbyId;
            bool l_MembersGrew = l_MemberCount > m_LastPublishedMemberCount;
            float l_Now = Time.realtimeSinceStartup;

            // Avoid re-reading avatar reflection and serializing JSON on high-frequency state updates (e.g. download progress ticks)
            if (!p_Force && !l_LobbyChanged && !l_MembersGrew
                && !string.IsNullOrEmpty(m_LastPublishedSkinSignature)
                && (l_Now - m_LastSkinCheckTime) < 5.0f)
            {
                m_LastPublishedMemberCount = l_MemberCount;
                return;
            }

            m_LastSkinCheckTime = l_Now;
            var l_Skin = TryReadLocalAvatarSkin();
            if (l_Skin == null)
                return;

            string l_Sig = $"{l_LobbyId}:{JsonConvert.SerializeObject(l_Skin)}";
            if (!p_Force && !l_MembersGrew && !l_LobbyChanged && m_LastPublishedSkinSignature == l_Sig)
            {
                m_LastPublishedMemberCount = l_MemberCount;
                return;
            }

            m_LastPublishedLobbyId = l_LobbyId;
            m_LastPublishedSkinSignature = l_Sig;
            m_LastPublishedMemberCount = l_MemberCount;
            m_LobbyManager.PublishLocalAvatarSkin(l_Skin);
        }

        private static bool IsRemoteAvatarObject(GameObject p_Obj)
            => p_Obj != null && p_Obj.transform.root != null
                && (p_Obj.transform.root.name.StartsWith("SteamAvatar_", StringComparison.Ordinal)
                    || p_Obj.transform.root.name == "BSPlus_SteamMultiplayer_AvatarTemplate");

        private static void EnsureAvatarReflection()
        {
            if (s_AvatarReflectionInit)
                return;
            s_AvatarReflectionInit = true;

            const BindingFlags l_Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            try
            {
                s_MfcAvatarSystemCollectionField = typeof(MainFlowCoordinator).GetField("_avatarSystemCollection", l_Flags);
                if (s_MfcAvatarSystemCollectionField != null)
                {
                    var l_CollType = s_MfcAvatarSystemCollectionField.FieldType;
                    s_CollectionAvailableSystemsProp = l_CollType.GetProperty("availableAvatarSystems", l_Flags);
                    s_CollectionAvailableSystemsField = l_CollType.GetField("_availableAvatarSystemList", l_Flags);
                }

                var l_Assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int l_I = 0; l_I < l_Assemblies.Length; ++l_I)
                {
                    var l_Asm = l_Assemblies[l_I];
                    if (s_AvatarDisplayContextType == null)
                        s_AvatarDisplayContextType = l_Asm.GetType("BeatSaber.AvatarCore.AvatarDisplayContext", false);

                    if (s_BeatAvatarEditorFlowCoordinatorType == null)
                    {
                        s_BeatAvatarEditorFlowCoordinatorType = l_Asm.GetType("BeatAvatarEditorFlowCoordinator", false)
                            ?? l_Asm.GetType("BeatSaber.BeatAvatarAdapter.BeatAvatarEditorFlowCoordinator", false);
                        if (s_BeatAvatarEditorFlowCoordinatorType != null)
                            s_EditorAvatarDataModelField = s_BeatAvatarEditorFlowCoordinatorType.GetField("_avatarDataModel", l_Flags);
                    }

                    if (s_BeatAvatarSystemDataModelField == null)
                    {
                        var l_SysType = l_Asm.GetType("BeatSaber.BeatAvatarAdapter.BeatAvatarSystem", false);
                        if (l_SysType != null)
                        {
                            s_BeatAvatarSystemDataModelField = l_SysType.GetField("_avatarDataModel", l_Flags);
                            s_BeatAvatarSystemContainerField = l_SysType.GetField("_container", l_Flags);
                            s_BeatAvatarSystemInstantiateMethod = l_SysType.GetMethod("InstantiateAvatar", l_Flags);
                        }
                    }
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[AvatarSyncManager.EnsureAvatarReflection] {l_Ex.Message}");
            }
        }

        private object TryFindBeatAvatarSystem()
        {
            EnsureAvatarReflection();
            if (s_MfcAvatarSystemCollectionField == null)
                return null;

            try
            {
                var l_Mfc = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
                if (l_Mfc == null)
                    return null;

                var l_Collection = s_MfcAvatarSystemCollectionField.GetValue(l_Mfc);
                if (l_Collection == null)
                    return null;

                var l_SystemsObj = s_CollectionAvailableSystemsProp?.GetValue(l_Collection)
                    ?? s_CollectionAvailableSystemsField?.GetValue(l_Collection);

                if (l_SystemsObj is IEnumerable l_Enum)
                {
                    foreach (var l_Sys in l_Enum)
                    {
                        if (l_Sys != null && l_Sys.GetType().Name == "BeatAvatarSystem")
                            return l_Sys;
                    }
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[AvatarSyncManager.TryFindBeatAvatarSystem] {l_Ex.Message}");
            }

            return null;
        }

        private BeatAvatarVisualController FindTemplateVisual()
        {
            if (m_LoadedTemplateVisual != null && m_LoadedTemplateVisual)
                return m_LoadedTemplateVisual;

            if (m_CachedTemplateVisual != null && m_CachedTemplateVisual && !IsRemoteAvatarObject(m_CachedTemplateVisual.gameObject))
                return m_CachedTemplateVisual;

            m_CachedTemplateVisual = Resources.FindObjectsOfTypeAll<BeatAvatarVisualController>()
                .FirstOrDefault(x => x != null && !IsRemoteAvatarObject(x.gameObject) && x.GetComponent<BeatAvatarPoseController>() != null);

            if (m_CachedTemplateVisual == null)
                TryBeginLoadFallbackTemplateAsync();

            return m_CachedTemplateVisual;
        }

        private void TryBeginLoadFallbackTemplateAsync()
        {
            if (m_TemplateLoadInFlight || m_LoadedTemplateRoot != null)
                return;

            var l_BeatSystem = TryFindBeatAvatarSystem();
            if (l_BeatSystem == null || s_BeatAvatarSystemInstantiateMethod == null || s_BeatAvatarSystemContainerField == null || s_AvatarDisplayContextType == null)
                return;

            try
            {
                var l_Container = s_BeatAvatarSystemContainerField.GetValue(l_BeatSystem);
                if (l_Container == null)
                    return;

                // AvatarDisplayContext.MultiplayerLobby = 2
                object l_Context = Enum.ToObject(s_AvatarDisplayContextType, 2);
                object l_TaskObj = s_BeatAvatarSystemInstantiateMethod.Invoke(l_BeatSystem, new[] { l_Context, 0, l_Container });
                if (!(l_TaskObj is Task l_Task))
                    return;

                m_TemplateLoadInFlight = true;
                l_Task.ContinueWith(p_CompletedTask =>
                {
                    Core.MainThreadDispatcher.Enqueue(() =>
                    {
                        m_TemplateLoadInFlight = false;
                        if (m_PumpObject == null || p_CompletedTask.IsFaulted || p_CompletedTask.IsCanceled)
                            return;

                        try
                        {
                            var l_ResultProp = p_CompletedTask.GetType().GetProperty("Result", BindingFlags.Instance | BindingFlags.Public);
                            var l_AvatarComp = l_ResultProp?.GetValue(p_CompletedTask) as Component;
                            if (l_AvatarComp == null || !l_AvatarComp)
                                return;

                            var l_Vis = l_AvatarComp.GetComponentInChildren<BeatAvatarVisualController>(true);
                            if (l_Vis == null)
                            {
                                GameObject.Destroy(l_AvatarComp.gameObject);
                                return;
                            }

                            var l_TemplateRoot = new GameObject("BSPlus_SteamMultiplayer_AvatarTemplate");
                            GameObject.DontDestroyOnLoad(l_TemplateRoot);
                            l_TemplateRoot.SetActive(false);

                            l_AvatarComp.transform.SetParent(l_TemplateRoot.transform, false);
                            l_AvatarComp.gameObject.SetActive(false);

                            m_LoadedTemplateRoot = l_TemplateRoot;
                            m_LoadedTemplateVisual = l_Vis;
                            m_CachedTemplateVisual = l_Vis;

                            // Upgrade any fallback avatars currently active to real BeatAvatars
                            UpgradeFallbackAvatarsToBeatAvatars();
                        }
                        catch (Exception l_Ex)
                        {
                            Logger.Instance?.Warning($"[AvatarSyncManager.FallbackTemplate] {l_Ex.Message}");
                        }
                    });
                });
            }
            catch (Exception l_Ex)
            {
                m_TemplateLoadInFlight = false;
                Logger.Instance?.Warning($"[AvatarSyncManager.TryBeginLoadFallbackTemplateAsync] {l_Ex.Message}");
            }
        }

        private void UpgradeFallbackAvatarsToBeatAvatars()
        {
            if (m_CachedTemplateVisual == null || m_Avatars.Count == 0)
                return;

            var l_ToRebuild = new List<RemoteAvatar>();
            foreach (var l_Kv in m_Avatars)
            {
                if (!l_Kv.Value.IsTrackingOnly && l_Kv.Value.BeatVisual == null)
                    l_ToRebuild.Add(l_Kv.Value);
            }

            if (l_ToRebuild.Count == 0)
                return;

            for (int l_I = 0; l_I < l_ToRebuild.Count; ++l_I)
                m_Avatars.Remove(l_ToRebuild[l_I].SteamId.m_SteamID);

            SyncLobbyAvatars();

            bool l_IsMenu = Core.GameLifecycle.ActiveScene == Core.GameScene.Menu;
            bool l_HideMenuSabers = l_IsMenu && SMConfig.Instance != null && !SMConfig.Instance.ShowSabersInMenu;

            for (int l_I = 0; l_I < l_ToRebuild.Count; ++l_I)
            {
                var l_Old = l_ToRebuild[l_I];
                if (m_Avatars.TryGetValue(l_Old.SteamId.m_SteamID, out var l_New))
                {
                    CopyPoseState(l_Old, l_New);
                    bool l_ShowSaberRoot = !l_New.VisualHidden && !l_New.IsSpectated;
                    bool l_ShowBladeAndTrail = l_ShowSaberRoot && !l_HideMenuSabers;
                    l_New.LeftTrail?.Clear();
                    l_New.RightTrail?.Clear();
                    ApplySaberVisibility(l_New, l_ShowSaberRoot, l_ShowBladeAndTrail);
                }
                DestroyAvatarResources(l_Old);
            }
        }

        private AvatarPartsModel EnsureAvatarPartsModel()
        {
            if (m_CachedPartsModel != null)
                return m_CachedPartsModel;

            try
            {
                var l_Existing = Resources.FindObjectsOfTypeAll<BeatAvatarVisualController>()
                    .FirstOrDefault(x => x != null && !IsRemoteAvatarObject(x.gameObject) && x._avatarPartsModel != null);
                if (l_Existing != null)
                {
                    m_CachedPartsModel = l_Existing._avatarPartsModel;
                    return m_CachedPartsModel;
                }

                if (m_LoadedTemplateRoot != null)
                {
                    var l_TemplateVis = m_LoadedTemplateRoot.GetComponentInChildren<BeatAvatarVisualController>(true);
                    if (l_TemplateVis != null && l_TemplateVis._avatarPartsModel != null)
                    {
                        m_CachedPartsModel = l_TemplateVis._avatarPartsModel;
                        return m_CachedPartsModel;
                    }
                }

                var l_PartsSO = Resources.FindObjectsOfTypeAll(typeof(AvatarPartsModelSO)).FirstOrDefault();
                var l_SkinSetSO = Resources.FindObjectsOfTypeAll(typeof(SkinColorSetSO)).FirstOrDefault();
                if (l_PartsSO != null && l_SkinSetSO != null)
                    m_CachedPartsModel = (AvatarPartsModel)Activator.CreateInstance(typeof(AvatarPartsModel), l_PartsSO, l_SkinSetSO);
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[AvatarSyncManager.EnsureAvatarPartsModel] {l_Ex.Message}");
            }

            return m_CachedPartsModel;
        }

        private AvatarData TryReadAvatarDataFromModel()
        {
            EnsureAvatarReflection();

            // Priority 1a: Active/loaded BeatAvatarEditorFlowCoordinator._avatarDataModel (freshest right after editing)
            try
            {
                if (s_BeatAvatarEditorFlowCoordinatorType != null && s_EditorAvatarDataModelField != null)
                {
                    var l_Editors = Resources.FindObjectsOfTypeAll(s_BeatAvatarEditorFlowCoordinatorType);
                    if (l_Editors != null)
                    {
                        for (int l_I = 0; l_I < l_Editors.Length; ++l_I)
                        {
                            if (l_Editors[l_I] == null)
                                continue;
                            var l_Model = s_EditorAvatarDataModelField.GetValue(l_Editors[l_I]) as AvatarDataModel;
                            if (l_Model != null && l_Model.avatarData != null)
                                return l_Model.avatarData;
                        }
                    }
                }
            }
            catch { }

            // Priority 1b: MainFlowCoordinator._avatarSystemCollection -> BeatAvatarSystem._avatarDataModel
            try
            {
                var l_BeatSystem = TryFindBeatAvatarSystem();
                if (l_BeatSystem != null && s_BeatAvatarSystemDataModelField != null)
                {
                    var l_Model = s_BeatAvatarSystemDataModelField.GetValue(l_BeatSystem) as AvatarDataModel;
                    if (l_Model != null && l_Model.avatarData != null)
                        return l_Model.avatarData;
                }
            }
            catch { }

            return null;
        }

        private AvatarSkinPacket TryReadLocalAvatarSkin()
        {
            AvatarSkinPacket l_Packet = null;
            try
            {
                // 1. Prioritize live in-memory AvatarDataModel before BeatAvatarVisualController or disk save fallback
                var l_ModelData = TryReadAvatarDataFromModel();
                if (l_ModelData != null)
                {
                    l_Packet = AvatarSkinPacket.FromAvatarData(l_ModelData);
                }
                else
                {
                    // 2. Fallback to non-remote BeatAvatarVisualController._avatarData
                    var l_Visual = Resources.FindObjectsOfTypeAll<BeatAvatarVisualController>()
                        .FirstOrDefault(x => x != null && !IsRemoteAvatarObject(x.gameObject) && x._avatarData != null);

                    if (l_Visual != null && l_Visual._avatarData != null)
                    {
                        l_Packet = AvatarSkinPacket.FromAvatarData(l_Visual._avatarData);
                    }
                    else
                    {
                        // 3. Fallback to persistent AvatarSaveData JSON file
                        string l_PersistentDir = m_CachedPersistentDataPath;
                        if (string.IsNullOrEmpty(l_PersistentDir) && Core.MainThreadDispatcher.IsMainThread)
                            l_PersistentDir = m_CachedPersistentDataPath = Application.persistentDataPath;
                        var l_SavePath = !string.IsNullOrEmpty(l_PersistentDir)
                            ? Path.Combine(l_PersistentDir, AvatarDataModel.kAvatarDataFileName)
                            : null;
                        if (!string.IsNullOrEmpty(l_SavePath) && File.Exists(l_SavePath))
                        {
                            var l_Json = File.ReadAllText(l_SavePath);
                            var l_Save = JsonConvert.DeserializeObject<AvatarSaveData>(l_Json);
                            if (l_Save != null)
                                l_Packet = AvatarSkinPacket.FromSaveData(l_Save);
                        }
                    }
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[AvatarSyncManager.TryReadLocalAvatarSkin] {l_Ex.Message}");
            }

            if (l_Packet == null)
                l_Packet = new AvatarSkinPacket();

            try
            {
                var l_PlayerData = Resources.FindObjectsOfTypeAll<PlayerDataModel>().FirstOrDefault()?.playerData;
                var l_ColorScheme = (l_PlayerData != null && l_PlayerData.colorSchemesSettings != null && l_PlayerData.colorSchemesSettings.overrideDefaultColors)
                    ? l_PlayerData.colorSchemesSettings.GetSelectedColorScheme()
                    : null;
                var l_Left = l_ColorScheme != null ? l_ColorScheme.saberAColor : s_DefaultLeftSaberColor;
                var l_Right = l_ColorScheme != null ? l_ColorScheme.saberBColor : s_DefaultRightSaberColor;
                l_Packet.leftSaberColor = AvatarSkinPacket.ToArr(l_Left);
                l_Packet.rightSaberColor = AvatarSkinPacket.ToArr(l_Right);
            }
            catch { }

            return l_Packet;
        }

        private static Shader FindShaderByPriority(params string[] p_Names)
        {
            for (int l_I = 0; l_I < p_Names.Length; ++l_I)
            {
                var l_Shader = Shader.Find(p_Names[l_I]);
                if (l_Shader != null)
                    return l_Shader;
            }

            var l_Loaded = Resources.FindObjectsOfTypeAll<Shader>();
            for (int l_I = 0; l_I < p_Names.Length; ++l_I)
            {
                string l_Target = p_Names[l_I];
                for (int l_J = 0; l_J < l_Loaded.Length; ++l_J)
                {
                    if (l_Loaded[l_J] != null && string.Equals(l_Loaded[l_J].name, l_Target, StringComparison.Ordinal))
                        return l_Loaded[l_J];
                }
            }

            return null;
        }

        private void EnsureMaterials()
        {
            if (m_UnlitShader == null)
            {
                m_UnlitShader = FindShaderByPriority(
                    "Universal Render Pipeline/Unlit",
                    "Custom/SimpleLit",
                    "Custom/Glowing",
                    "Sprites/Default",
                    "Unlit/Color"
                );
            }

            if (m_AdditiveShader == null)
            {
                m_AdditiveShader = FindShaderByPriority(
                    "Universal Render Pipeline/Particles/Unlit",
                    "Custom/Additive",
                    "Custom/Glowing",
                    "Legacy Shaders/Particles/Additive",
                    "Sprites/Default"
                );
            }

            // Trail shader MUST support vertex colors (never pick URP/Unlit before Sprites/Default)
            if (m_TrailShader == null)
            {
                m_TrailShader = FindShaderByPriority(
                    "Universal Render Pipeline/Particles/Unlit",
                    "Sprites/Default",
                    "Particles/Standard Unlit",
                    "Legacy Shaders/Particles/Additive"
                );
            }

            if (m_TransparentShader == null)
            {
                m_TransparentShader = FindShaderByPriority(
                    "Universal Render Pipeline/Particles/Unlit",
                    "Sprites/Default",
                    "Universal Render Pipeline/Unlit"
                );
            }

            if (m_HandleMaterial == null)
                m_HandleMaterial = CreateMat(new Color(0.11f, 0.12f, 0.15f, 1f));

            if (m_WhiteCoreMaterial == null)
            {
                var l_CoreShader = FindShaderByPriority("Custom/Glowing", "Universal Render Pipeline/Unlit", "Sprites/Default") ?? m_UnlitShader;
                m_WhiteCoreMaterial = CreateMaterialSafe(l_CoreShader);
                SetMatColor(m_WhiteCoreMaterial, new Color(1.35f, 1.35f, 1.35f, 1f));
            }

            if (m_PodiumBaseMaterial == null)
                m_PodiumBaseMaterial = CreatePodiumBaseMat();

            if (m_CrownMaterial == null)
            {
                var l_CrownShader = FindShaderByPriority("Custom/Glowing", "Universal Render Pipeline/Unlit", "Sprites/Default") ?? m_UnlitShader;
                m_CrownMaterial = CreateMaterialSafe(l_CrownShader);
                SetMatColor(m_CrownMaterial, new Color(1.25f, 1.05f, 0.12f, 1f));
            }

            if (m_NameTagBackdropMaterial == null)
                m_NameTagBackdropMaterial = CreateTransparentAlphaMat(new Color(0.05f, 0.07f, 0.12f, 0.78f), 2995);

            EnsureTekoFontAndOutlineMaterial();
            EnsureSharedMeshes();
        }

        private void EnsureTekoFontAndOutlineMaterial()
        {
            if (m_TekoFont == null || !m_TekoFont)
            {
                m_TekoFont = Resources.FindObjectsOfTypeAll<TMP_FontAsset>()
                    .FirstOrDefault(t => t != null && t.name == "Teko-Medium SDF");
            }

            if (m_OutlinedFontMaterial == null && m_TekoFont != null && m_TekoFont.material != null)
            {
                m_OutlinedFontMaterial = new Material(m_TekoFont.material)
                {
                    name = "SteamMP_OutlinedTekoMat"
                };

                m_OutlinedFontMaterial.EnableKeyword(ShaderUtilities.Keyword_Outline);
                if (m_OutlinedFontMaterial.HasProperty(ShaderUtilities.ID_OutlineWidth))
                    m_OutlinedFontMaterial.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.18f);
                if (m_OutlinedFontMaterial.HasProperty(ShaderUtilities.ID_OutlineColor))
                    m_OutlinedFontMaterial.SetColor(ShaderUtilities.ID_OutlineColor, new Color(0f, 0f, 0f, 0.92f));

                m_OutlinedFontMaterial.EnableKeyword(ShaderUtilities.Keyword_Underlay);
                if (m_OutlinedFontMaterial.HasProperty(ShaderUtilities.ID_UnderlayColor))
                    m_OutlinedFontMaterial.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(0f, 0f, 0f, 0.72f));
                if (m_OutlinedFontMaterial.HasProperty(ShaderUtilities.ID_UnderlayOffsetX))
                    m_OutlinedFontMaterial.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0.35f);
                if (m_OutlinedFontMaterial.HasProperty(ShaderUtilities.ID_UnderlayOffsetY))
                    m_OutlinedFontMaterial.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -0.35f);
                if (m_OutlinedFontMaterial.HasProperty(ShaderUtilities.ID_UnderlaySoftness))
                    m_OutlinedFontMaterial.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0.25f);
            }
        }

        private void EnsureSharedMeshes()
        {
            if (m_SharedPodiumDiscMesh == null)
                m_SharedPodiumDiscMesh = BuildPodiumDiscMesh(32, 0.54f, 0.60f, 0.009f, -0.024f);

            if (m_SharedPodiumRingMesh == null)
                m_SharedPodiumRingMesh = BuildFlatRingMesh(32, 0.556f, 0.592f, 0.0105f);

            if (m_SharedCrownMesh == null)
                m_SharedCrownMesh = BuildCrownMesh(5, 0.105f, 0.130f, 0.055f, 0.145f);

            if (m_SharedNameTagPillMesh == null)
                m_SharedNameTagPillMesh = BuildRoundedPillMesh(6);
        }

        private static Mesh BuildPodiumDiscMesh(int p_Segments, float p_TopRadius, float p_BottomRadius, float p_TopY, float p_BottomY)
        {
            // Top cap center + top ring + bottom ring -> sleek low-profile bevelled circular disc
            int l_VertCount = 1 + (p_Segments + 1) * 2;
            var l_Verts = new Vector3[l_VertCount];
            var l_Norms = new Vector3[l_VertCount];
            var l_Tris = new int[p_Segments * 3 + p_Segments * 6];

            l_Verts[0] = new Vector3(0f, p_TopY, 0f);
            l_Norms[0] = Vector3.up;

            int l_TopStart = 1;
            int l_BotStart = 1 + (p_Segments + 1);

            for (int l_I = 0; l_I <= p_Segments; ++l_I)
            {
                float l_Angle = (float)l_I / p_Segments * Mathf.PI * 2f;
                float l_Cos = Mathf.Cos(l_Angle);
                float l_Sin = Mathf.Sin(l_Angle);

                l_Verts[l_TopStart + l_I] = new Vector3(l_Cos * p_TopRadius, p_TopY, l_Sin * p_TopRadius);
                l_Norms[l_TopStart + l_I] = Vector3.up;

                l_Verts[l_BotStart + l_I] = new Vector3(l_Cos * p_BottomRadius, p_BottomY, l_Sin * p_BottomRadius);
                l_Norms[l_BotStart + l_I] = new Vector3(l_Cos, 0.35f, l_Sin).normalized;
            }

            int l_T = 0;
            for (int l_I = 0; l_I < p_Segments; ++l_I)
            {
                // Top cap (clockwise when viewed from +Y -> normal +Y)
                l_Tris[l_T++] = 0;
                l_Tris[l_T++] = l_TopStart + l_I + 1;
                l_Tris[l_T++] = l_TopStart + l_I;

                // Bevelled outer skirt
                int l_T0 = l_TopStart + l_I;
                int l_T1 = l_TopStart + l_I + 1;
                int l_B0 = l_BotStart + l_I;
                int l_B1 = l_BotStart + l_I + 1;

                l_Tris[l_T++] = l_T0;
                l_Tris[l_T++] = l_T1;
                l_Tris[l_T++] = l_B0;

                l_Tris[l_T++] = l_B0;
                l_Tris[l_T++] = l_T1;
                l_Tris[l_T++] = l_B1;
            }

            var l_Mesh = new Mesh { name = "SteamMP_PodiumDisc" };
            l_Mesh.vertices = l_Verts;
            l_Mesh.normals = l_Norms;
            l_Mesh.triangles = l_Tris;
            l_Mesh.RecalculateBounds();
            return l_Mesh;
        }

        private static Mesh BuildFlatRingMesh(int p_Segments, float p_InnerRadius, float p_OuterRadius, float p_Y)
        {
            int l_VertCount = (p_Segments + 1) * 2;
            var l_Verts = new Vector3[l_VertCount];
            var l_Norms = new Vector3[l_VertCount];
            var l_UVs = new Vector2[l_VertCount];
            var l_Tris = new int[p_Segments * 6];

            for (int l_I = 0; l_I <= p_Segments; ++l_I)
            {
                float l_Frac = (float)l_I / p_Segments;
                float l_Angle = l_Frac * Mathf.PI * 2f;
                float l_Cos = Mathf.Cos(l_Angle);
                float l_Sin = Mathf.Sin(l_Angle);

                int l_V = l_I * 2;
                l_Verts[l_V] = new Vector3(l_Cos * p_InnerRadius, p_Y, l_Sin * p_InnerRadius);
                l_Norms[l_V] = Vector3.up;
                l_UVs[l_V] = new Vector2(l_Frac, 0f);

                l_Verts[l_V + 1] = new Vector3(l_Cos * p_OuterRadius, p_Y, l_Sin * p_OuterRadius);
                l_Norms[l_V + 1] = Vector3.up;
                l_UVs[l_V + 1] = new Vector2(l_Frac, 1f);
            }

            int l_T = 0;
            for (int l_I = 0; l_I < p_Segments; ++l_I)
            {
                int l_V0 = l_I * 2;
                int l_V1 = l_V0 + 1;
                int l_V2 = l_V0 + 2;
                int l_V3 = l_V0 + 3;

                l_Tris[l_T++] = l_V0;
                l_Tris[l_T++] = l_V2;
                l_Tris[l_T++] = l_V1;

                l_Tris[l_T++] = l_V1;
                l_Tris[l_T++] = l_V2;
                l_Tris[l_T++] = l_V3;
            }

            var l_Mesh = new Mesh { name = "SteamMP_PodiumRing" };
            l_Mesh.vertices = l_Verts;
            l_Mesh.normals = l_Norms;
            l_Mesh.uv = l_UVs;
            l_Mesh.triangles = l_Tris;
            l_Mesh.RecalculateBounds();
            return l_Mesh;
        }

        private static Mesh BuildCrownMesh(int p_Points, float p_BottomRadius, float p_TopRadius, float p_BandHeight, float p_TipHeight)
        {
            // Double-sided lightweight 5-point royal crown (outer + inner faces for clean silhouette from any angle)
            int l_Sides = p_Points * 2;
            int l_HalfVerts = l_Sides * 2; // bottom ring + alternating valley/peak top ring
            var l_Verts = new Vector3[l_HalfVerts * 2];
            var l_Tris = new int[l_Sides * 6 * 2];

            for (int l_I = 0; l_I < l_Sides; ++l_I)
            {
                float l_Angle = (float)l_I / l_Sides * Mathf.PI * 2f;
                float l_Cos = Mathf.Cos(l_Angle);
                float l_Sin = Mathf.Sin(l_Angle);
                bool l_IsPeak = (l_I % 2) == 0;
                float l_YTop = l_IsPeak ? p_TipHeight : p_BandHeight;
                float l_RTop = l_IsPeak ? p_TopRadius * 1.06f : p_TopRadius;

                Vector3 l_Bot = new Vector3(l_Cos * p_BottomRadius, 0f, l_Sin * p_BottomRadius);
                Vector3 l_Top = new Vector3(l_Cos * l_RTop, l_YTop, l_Sin * l_RTop);

                // Outer face vertices
                l_Verts[l_I * 2] = l_Bot;
                l_Verts[l_I * 2 + 1] = l_Top;

                // Inner face vertices
                l_Verts[l_HalfVerts + l_I * 2] = l_Bot * 0.96f;
                l_Verts[l_HalfVerts + l_I * 2 + 1] = l_Top * 0.96f;
            }

            int l_T = 0;
            for (int l_I = 0; l_I < l_Sides; ++l_I)
            {
                int l_Next = (l_I + 1) % l_Sides;

                // Outer wall
                int l_B0 = l_I * 2;
                int l_T0 = l_B0 + 1;
                int l_B1 = l_Next * 2;
                int l_T1 = l_B1 + 1;

                l_Tris[l_T++] = l_B0;
                l_Tris[l_T++] = l_T0;
                l_Tris[l_T++] = l_B1;

                l_Tris[l_T++] = l_B1;
                l_Tris[l_T++] = l_T0;
                l_Tris[l_T++] = l_T1;

                // Inner wall (reversed winding)
                int l_IB0 = l_HalfVerts + l_B0;
                int l_IT0 = l_HalfVerts + l_T0;
                int l_IB1 = l_HalfVerts + l_B1;
                int l_IT1 = l_HalfVerts + l_T1;

                l_Tris[l_T++] = l_IB0;
                l_Tris[l_T++] = l_IB1;
                l_Tris[l_T++] = l_IT0;

                l_Tris[l_T++] = l_IB1;
                l_Tris[l_T++] = l_IT1;
                l_Tris[l_T++] = l_IT0;
            }

            var l_Mesh = new Mesh { name = "SteamMP_LeaderCrown" };
            l_Mesh.vertices = l_Verts;
            l_Mesh.triangles = l_Tris;
            l_Mesh.RecalculateNormals();
            l_Mesh.RecalculateBounds();
            return l_Mesh;
        }

        private static Mesh BuildRoundedPillMesh(int p_CornerSteps)
        {
            // Unit 1x1 rounded rectangle facing -Z (matching TextMeshPro front face)
            const float l_HalfW = 0.5f;
            const float l_HalfH = 0.5f;
            const float l_Rx = 0.14f;
            const float l_Ry = 0.28f;

            int l_PerimCount = (p_CornerSteps + 1) * 4;
            var l_Verts = new Vector3[1 + l_PerimCount];
            var l_Norms = new Vector3[1 + l_PerimCount];
            var l_UVs = new Vector2[1 + l_PerimCount];
            var l_Tris = new int[l_PerimCount * 3];

            l_Verts[0] = Vector3.zero;
            l_Norms[0] = Vector3.back;
            l_UVs[0] = new Vector2(0.5f, 0.5f);

            float[] l_Cx = { l_HalfW - l_Rx, -(l_HalfW - l_Rx), -(l_HalfW - l_Rx), l_HalfW - l_Rx };
            float[] l_Cy = { l_HalfH - l_Ry, l_HalfH - l_Ry, -(l_HalfH - l_Ry), -(l_HalfH - l_Ry) };
            float[] l_StartA = { 0f, Mathf.PI * 0.5f, Mathf.PI, Mathf.PI * 1.5f };

            int l_V = 1;
            for (int l_Corner = 0; l_Corner < 4; ++l_Corner)
            {
                for (int l_S = 0; l_S <= p_CornerSteps; ++l_S)
                {
                    float l_A = l_StartA[l_Corner] + (float)l_S / p_CornerSteps * (Mathf.PI * 0.5f);
                    float l_X = l_Cx[l_Corner] + Mathf.Cos(l_A) * l_Rx;
                    float l_Y = l_Cy[l_Corner] + Mathf.Sin(l_A) * l_Ry;
                    l_Verts[l_V] = new Vector3(l_X, l_Y, 0f);
                    l_Norms[l_V] = Vector3.back;
                    l_UVs[l_V] = new Vector2(l_X + 0.5f, l_Y + 0.5f);
                    l_V++;
                }
            }

            int l_T = 0;
            for (int l_I = 0; l_I < l_PerimCount; ++l_I)
            {
                int l_Cur = 1 + l_I;
                int l_Next = 1 + ((l_I + 1) % l_PerimCount);

                // Winding so front face normal points toward -Z (viewer, matching TextMeshPro)
                l_Tris[l_T++] = 0;
                l_Tris[l_T++] = l_Next;
                l_Tris[l_T++] = l_Cur;
            }

            var l_Mesh = new Mesh { name = "SteamMP_NameTagPill" };
            l_Mesh.vertices = l_Verts;
            l_Mesh.normals = l_Norms;
            l_Mesh.uv = l_UVs;
            l_Mesh.triangles = l_Tris;
            l_Mesh.RecalculateBounds();
            return l_Mesh;
        }

        private static Material CreateMaterialSafe(Shader p_Shader)
        {
            if (p_Shader == null)
            {
                var l_Loaded = Resources.FindObjectsOfTypeAll<Shader>();
                for (int l_I = 0; l_I < l_Loaded.Length; ++l_I)
                {
                    if (l_Loaded[l_I] != null && l_Loaded[l_I].isSupported)
                    {
                        p_Shader = l_Loaded[l_I];
                        break;
                    }
                }
            }

            return p_Shader != null ? new Material(p_Shader) : null;
        }

        private Material CreateOuterBladeMat(Color p_Color)
        {
            var l_Mat = CreateMaterialSafe(m_AdditiveShader ?? m_UnlitShader);
            ConfigureAdditiveMaterial(l_Mat, p_Color, 0.60f, 1.40f, CullMode.Back, 3001);
            return l_Mat;
        }

        private Material CreateGlowingAccentMat(Color p_Color)
        {
            var l_Shader = FindShaderByPriority("Custom/Glowing", "Universal Render Pipeline/Unlit", "Sprites/Default") ?? m_UnlitShader;
            var l_Mat = CreateMaterialSafe(l_Shader);
            SetMatColor(l_Mat, new Color(p_Color.r * 1.25f, p_Color.g * 1.25f, p_Color.b * 1.25f, 1f));
            return l_Mat;
        }

        private static bool IsBeatSimpleLitShader(Material p_Mat)
            => p_Mat != null && p_Mat.shader != null
               && p_Mat.shader.name.IndexOf("SimpleLit", StringComparison.OrdinalIgnoreCase) >= 0;

        private static void DisablePodiumBloom(Material p_Mat)
        {
            if (p_Mat == null)
                return;

            if (p_Mat.HasProperty("_Glow"))
                p_Mat.SetFloat("_Glow", 0f);
            if (p_Mat.HasProperty("_BloomIntensity"))
                p_Mat.SetFloat("_BloomIntensity", 0f);
            if (p_Mat.HasProperty("_Specular"))
                p_Mat.SetFloat("_Specular", 0f);
            if (p_Mat.HasProperty("_Smoothness"))
                p_Mat.SetFloat("_Smoothness", 0.15f);
        }

        private Material CreatePodiumBaseMat()
        {
            var l_Mat = CreateMaterialSafe(m_UnlitShader);
            DisablePodiumBloom(l_Mat);
            float l_Alpha = IsBeatSimpleLitShader(l_Mat) ? 0f : 1f;
            SetMatColor(l_Mat, new Color(0.038f, 0.046f, 0.072f, l_Alpha));
            return l_Mat;
        }

        private Material CreatePodiumRingMat(Color p_Color)
        {
            // Use opaque SimpleLit (no additive/Sprites-Default bloom alpha write) so player platforms stay subtle and glare-free.
            var l_Mat = CreateMaterialSafe(m_UnlitShader ?? m_TransparentShader);
            DisablePodiumBloom(l_Mat);
            if (l_Mat != null && l_Mat.HasProperty("_Cull"))
                l_Mat.SetFloat("_Cull", (float)CullMode.Off);
            ApplyPodiumRingColor(l_Mat, p_Color, 0.34f, false);
            return l_Mat;
        }

        private static void ApplyPodiumRingColor(Material p_Mat, Color p_BaseColor, float p_Intensity, bool p_IsFailed)
        {
            if (p_Mat == null)
                return;

            float l_Alpha = IsBeatSimpleLitShader(p_Mat)
                ? 0f
                : (p_IsFailed ? 0.28f : 0.42f);

            SetMatColor(p_Mat, new Color(
                Mathf.Clamp01(p_BaseColor.r * p_Intensity),
                Mathf.Clamp01(p_BaseColor.g * p_Intensity),
                Mathf.Clamp01(p_BaseColor.b * p_Intensity),
                l_Alpha
            ));
        }

        private Material CreateTrailMat()
        {
            var l_Mat = CreateMaterialSafe(m_TrailShader ?? Shader.Find("Sprites/Default"));
            ConfigureAdditiveMaterial(l_Mat, Color.white, 1.0f, 1.0f, CullMode.Off, 3002);
            return l_Mat;
        }

        private Material CreateTransparentAlphaMat(Color p_Color, int p_RenderQueue)
        {
            var l_Mat = CreateMaterialSafe(m_TransparentShader ?? Shader.Find("Sprites/Default"));
            if (l_Mat == null)
                return null;

            l_Mat.SetOverrideTag("RenderType", "Transparent");
            if (l_Mat.HasProperty("_Surface")) l_Mat.SetFloat("_Surface", 1.0f);
            if (l_Mat.HasProperty("_Blend")) l_Mat.SetFloat("_Blend", 0.0f);
            if (l_Mat.HasProperty("_SrcBlend")) l_Mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (l_Mat.HasProperty("_DstBlend")) l_Mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (l_Mat.HasProperty("_ZWrite")) l_Mat.SetFloat("_ZWrite", 0.0f);
            if (l_Mat.HasProperty("_Cull")) l_Mat.SetFloat("_Cull", (float)CullMode.Off);
            l_Mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            l_Mat.renderQueue = p_RenderQueue;
            SetMatColor(l_Mat, p_Color);
            return l_Mat;
        }

        private static void ConfigureAdditiveMaterial(Material p_Mat, Color p_Color, float p_Alpha, float p_HdrMul, CullMode p_Cull, int p_RenderQueue)
        {
            if (p_Mat == null)
                return;

            p_Mat.SetOverrideTag("RenderType", "Transparent");
            if (p_Mat.HasProperty("_Surface")) p_Mat.SetFloat("_Surface", 1.0f);
            if (p_Mat.HasProperty("_Blend")) p_Mat.SetFloat("_Blend", 2.0f); // URP Additive
            if (p_Mat.HasProperty("_SrcBlend")) p_Mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (p_Mat.HasProperty("_DstBlend")) p_Mat.SetFloat("_DstBlend", (float)BlendMode.One);
            if (p_Mat.HasProperty("_ZWrite")) p_Mat.SetFloat("_ZWrite", 0.0f);
            if (p_Mat.HasProperty("_Cull")) p_Mat.SetFloat("_Cull", (float)p_Cull);
            p_Mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            p_Mat.renderQueue = p_RenderQueue;

            var l_Tint = new Color(p_Color.r * p_HdrMul, p_Color.g * p_HdrMul, p_Color.b * p_HdrMul, p_Alpha);
            SetMatColor(p_Mat, l_Tint);
        }

        private static void SetBladeMatColor(Material p_Mat, Color p_Color)
        {
            if (p_Mat == null)
                return;

            float l_Alpha = p_Mat.renderQueue >= 3000 ? 0.60f : 1.0f;
            float l_Hdr = p_Mat.renderQueue >= 3000 ? 1.40f : 1.25f;
            SetMatColor(p_Mat, new Color(p_Color.r * l_Hdr, p_Color.g * l_Hdr, p_Color.b * l_Hdr, l_Alpha));
        }

        private Material CreateMat(Color p_Color)
        {
            var l_Mat = CreateMaterialSafe(m_UnlitShader);
            SetMatColor(l_Mat, p_Color);
            return l_Mat;
        }

        private static void SetMatColor(Material p_Mat, Color p_Color)
        {
            if (p_Mat == null)
                return;

            if (p_Mat.HasProperty("_Color"))
                p_Mat.SetColor("_Color", p_Color);
            if (p_Mat.HasProperty("_BaseColor"))
                p_Mat.SetColor("_BaseColor", p_Color);
        }

        private static void SetLayerRecursive(GameObject p_Obj, int p_Layer)
        {
            if (p_Obj == null)
                return;

            p_Obj.layer = p_Layer;
            var l_Transform = p_Obj.transform;
            int l_Count = l_Transform.childCount;
            for (int l_I = 0; l_I < l_Count; ++l_I)
            {
                var l_Child = l_Transform.GetChild(l_I);
                if (l_Child != null)
                    SetLayerRecursive(l_Child.gameObject, p_Layer);
            }
        }

        private static void DestroySharedAsset<T>(ref T p_Asset) where T : UnityEngine.Object
        {
            if (p_Asset != null)
            {
                GameObject.Destroy(p_Asset);
                p_Asset = null;
            }
        }

        private void SyncLobbyAvatars()
        {
            if (m_LobbyManager == null || !m_LobbyManager.IsInLobby || !SteamAPI.IsSteamRunning())
            {
                DeactivateAllPopups();
                ClearPendingPopups();
                ClearAvatars();
                return;
            }

            var l_Scene = Core.GameLifecycle.ActiveScene;
            if (l_Scene != Core.GameScene.Playing && l_Scene != Core.GameScene.Menu)
            {
                DeactivateAllPopups();
                ClearPendingPopups();
                ClearAvatars();
                return;
            }

            bool l_IsMenu = l_Scene == Core.GameScene.Menu;
            bool l_ShowAvatarsCfg = SMConfig.Instance != null && SMConfig.Instance.ShowAvatars;
            bool l_RenderVisible = ShouldRenderAvatars();

            // If avatars are disabled and nobody is being spectated, clean up everything
            if (!l_ShowAvatarsCfg && (l_IsMenu || m_SpectatedSteamId == 0))
            {
                DeactivateAllPopups();
                ClearPendingPopups();
                ClearAvatars();
                return;
            }

            if (l_RenderVisible)
            {
                EnsureMaterials();
                EnsurePopupPool();
            }

            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            var l_AllMembers = m_LobbyManager.GetMembersSnapshot();
            var l_Remotes = l_AllMembers
                .Where(m => m.SteamId.m_SteamID != l_LocalId)
                .OrderBy(m => m.SteamId.m_SteamID)
                .ToList();

            var l_RemoteIdSet = new HashSet<ulong>(l_Remotes.Select(m => m.SteamId.m_SteamID));
            var l_ToRemove = m_Avatars.Keys.Where(id => !l_RemoteIdSet.Contains(id)).ToList();
            for (int l_I = 0; l_I < l_ToRemove.Count; ++l_I)
                DestroyAvatarEntry(l_ToRemove[l_I]);

            for (int l_I = 0; l_I < l_Remotes.Count; ++l_I)
            {
                var l_Member = l_Remotes[l_I];
                ulong l_SteamId = l_Member.SteamId.m_SteamID;

                // In Menu: fan remote players along a wide semicircle behind the translucent curved UI panels
                // so every player gets a distinct azimuth slot and nobody stands directly behind another player.
                // During Gameplay spectate: place the spectated friend directly on track (0,0,0) facing +Z
                // so Beat Saber's real cubes, walls, and sabers align 1:1 with their swings and the music.
                bool l_IsSpectated = !l_IsMenu && m_SpectatedSteamId != 0 && l_SteamId == m_SpectatedSteamId;
                var l_Pos = l_IsSpectated ? Vector3.zero : ComputeRemoteAvatarPosition(l_I, l_IsMenu);
                var l_Rot = l_IsSpectated ? Quaternion.identity : Quaternion.LookRotation(new Vector3(-l_Pos.x, 0f, -l_Pos.z).normalized, Vector3.up);

                if (m_Avatars.TryGetValue(l_SteamId, out var l_Existing) && l_Existing.Root == null)
                {
                    DestroyAvatarEntry(l_SteamId);
                    l_Existing = null;
                }

                bool l_ShowVisual = l_RenderVisible && !m_HiddenPlayers.Contains(l_SteamId);
                bool l_NeedTracking = l_ShowVisual || l_IsSpectated;
                bool l_HideMenuSabers = l_IsMenu && !SMConfig.Instance.ShowSabersInMenu;
                bool l_ShowBladeAndTrail = l_ShowVisual && !l_IsSpectated && !l_HideMenuSabers;
                bool l_ShowSaberRoot = l_ShowVisual && !l_IsSpectated;
                bool l_ShowPodium = l_ShowVisual && SMConfig.Instance.ShowPodiums && !l_IsSpectated;
                bool l_ShowTag = l_ShowVisual && SMConfig.Instance.ShowNameTags && !l_IsSpectated;

                // If a tracking-only spectator avatar now needs visuals (or saber/trail style changed), rebuild it
                bool l_WantRealSabers = SMConfig.Instance != null && SMConfig.Instance.UseRealSaberModels && SaberModelProvider.IsReady;
                bool l_WantTrails = SMConfig.Instance != null && SMConfig.Instance.ShowRemoteSaberTrails;
                if (l_Existing != null && l_ShowVisual
                    && (l_Existing.IsTrackingOnly || l_Existing.BuiltWithRealSabers != l_WantRealSabers || l_Existing.BuiltWithTrails != l_WantTrails))
                {
                    var l_Old = l_Existing;
                    m_Avatars.Remove(l_SteamId);
                    var l_Rebuilt = CreateAvatarObject(l_Member, l_Pos, l_Rot);
                    CopyPoseState(l_Old, l_Rebuilt);
                    DestroyAvatarResources(l_Old);
                    m_Avatars[l_SteamId] = l_Rebuilt;
                    l_Existing = l_Rebuilt;
                }

                if (l_Existing != null)
                {
                    bool l_Moved = Vector3.SqrMagnitude(l_Existing.Root.transform.position - l_Pos) > 0.01f;
                    l_Existing.Root.transform.position = l_Pos;
                    l_Existing.Root.transform.rotation = l_Rot;
                    l_Existing.IsSpectated = l_IsSpectated;
                    l_Existing.VisualHidden = !l_ShowVisual;

                    if (l_Existing.VisualRoot != null && l_Existing.VisualRoot.activeSelf != l_ShowVisual)
                        l_Existing.VisualRoot.SetActive(l_ShowVisual);

                    if (l_Existing.PodiumRoot != null && l_Existing.PodiumRoot.activeSelf != l_ShowPodium)
                        l_Existing.PodiumRoot.SetActive(l_ShowPodium);

                    if (l_Existing.NameTagRoot != null && l_Existing.NameTagRoot.activeSelf != l_ShowTag)
                        l_Existing.NameTagRoot.SetActive(l_ShowTag);

                    if (l_Existing.CrownRoot != null && (!l_ShowVisual || l_IsMenu || !SMConfig.Instance.ShowLeaderCrown))
                        l_Existing.CrownRoot.SetActive(false);

                    // Restore head renderers if no longer spectated
                    if (!l_IsSpectated && l_Existing.IsHeadHiddenCloseUp)
                        SetHeadRenderersVisible(l_Existing, true);

                    ApplySaberVisibility(l_Existing, l_ShowSaberRoot, l_ShowBladeAndTrail);

                    if (l_Moved)
                    {
                        l_Existing.LeftTrail?.Clear();
                        l_Existing.RightTrail?.Clear();
                    }

                    if (l_Existing.Root.activeSelf != l_NeedTracking)
                    {
                        l_Existing.Root.SetActive(l_NeedTracking);
                        if (l_NeedTracking)
                        {
                            l_Existing.LeftTrail?.Clear();
                            l_Existing.RightTrail?.Clear();
                        }
                    }
                }
                else if (l_ShowVisual)
                {
                    var l_Avatar = CreateAvatarObject(l_Member, l_Pos, l_Rot);
                    l_Avatar.IsSpectated = l_IsSpectated;
                    l_Avatar.VisualHidden = false;
                    ApplySaberVisibility(l_Avatar, l_ShowSaberRoot, l_ShowBladeAndTrail);
                    if (l_Avatar.PodiumRoot != null)
                        l_Avatar.PodiumRoot.SetActive(l_ShowPodium);
                    if (l_Avatar.NameTagRoot != null)
                        l_Avatar.NameTagRoot.SetActive(l_ShowTag);
                    m_Avatars[l_SteamId] = l_Avatar;
                }
                else if (l_IsSpectated)
                {
                    var l_TrackingAvatar = CreateTrackingOnlyAvatarObject(l_Member, l_Pos, l_Rot);
                    l_TrackingAvatar.IsSpectated = true;
                    l_TrackingAvatar.VisualHidden = true;
                    m_Avatars[l_SteamId] = l_TrackingAvatar;
                }
            }

            if (m_Avatars.Count > 0)
                ApplyAvatarStateAndSkinsImmediate(l_AllMembers, true);
        }

        internal static Vector3 ComputeRemoteAvatarPosition(int p_RemoteIndex, bool p_IsMenu)
        {
            if (p_RemoteIndex < 0)
                p_RemoteIndex = 0;

            float l_Side = (p_RemoteIndex % 2 == 0) ? -1f : 1f;
            int l_Pair = p_RemoteIndex / 2;

            float l_AngleDeg;
            float l_Radius;

            if (p_IsMenu)
            {
                // Spread remote players along a wide curved semicircle behind the translucent menu screens (curvR ~4.25m)
                // so every slot gets a distinct azimuth (>= 22 deg apart) and nobody stands directly behind another player.
                // Slots 0..1 (players 2-3): +-34 deg, slots 2..3 (players 4-5): +-58 deg, slots 4..5 (players 6-7): +-84 deg, etc.
                switch (l_Pair)
                {
                    case 0:  l_AngleDeg = 34f;  l_Radius = 5.70f; break;
                    case 1:  l_AngleDeg = 58f;  l_Radius = 5.55f; break;
                    case 2:  l_AngleDeg = 84f;  l_Radius = 5.30f; break;
                    case 3:  l_AngleDeg = 108f; l_Radius = 5.20f; break;
                    case 4:  l_AngleDeg = 132f; l_Radius = 5.20f; break;
                    case 5:  l_AngleDeg = 156f; l_Radius = 5.20f; break;
                    case 6:  l_AngleDeg = 12f;  l_Radius = 6.30f; break;
                    default:
                        if (p_RemoteIndex == 14)
                        {
                            l_Side = 1f;
                            l_AngleDeg = 180f;
                            l_Radius = 5.25f;
                        }
                        else
                        {
                            int l_Extra = l_Pair - 7;
                            l_AngleDeg = 46f + (l_Extra % 5) * 24f;
                            l_Radius = 7.45f + (l_Extra / 5) * 1.85f;
                        }
                        break;
                }
            }
            else
            {
                // Gameplay flanking arc outside the center note highway (-22..+22 deg stays clear).
                // Front arc holds 8 remote players (9-player room) with 18 deg spacing; outer staggered arc fills windows between them.
                switch (l_Pair)
                {
                    case 0:  l_AngleDeg = 29f; l_Radius = 9.80f; break;
                    case 1:  l_AngleDeg = 47f; l_Radius = 9.50f; break;
                    case 2:  l_AngleDeg = 65f; l_Radius = 9.20f; break;
                    case 3:  l_AngleDeg = 83f; l_Radius = 9.00f; break;
                    case 4:  l_AngleDeg = 38f; l_Radius = 13.60f; break;
                    case 5:  l_AngleDeg = 56f; l_Radius = 13.30f; break;
                    case 6:  l_AngleDeg = 74f; l_Radius = 13.00f; break;
                    default:
                        int l_Extra = l_Pair - 7;
                        l_AngleDeg = 92f + (l_Extra % 4) * 18f;
                        l_Radius = 12.80f + (l_Extra / 4) * 2.50f;
                        break;
                }
            }

            float l_Rad = l_AngleDeg * Mathf.Deg2Rad;
            return new Vector3(l_Side * Mathf.Sin(l_Rad) * l_Radius, 0f, Mathf.Cos(l_Rad) * l_Radius);
        }

        private static void CopyPoseState(RemoteAvatar p_From, RemoteAvatar p_To)
        {
            if (p_From == null || p_To == null)
                return;

            p_To.TargetHeadPos = p_From.TargetHeadPos;
            p_To.TargetHeadRot = p_From.TargetHeadRot;
            p_To.TargetLeftPos = p_From.TargetLeftPos;
            p_To.TargetLeftRot = p_From.TargetLeftRot;
            p_To.TargetRightPos = p_From.TargetRightPos;
            p_To.TargetRightRot = p_From.TargetRightRot;
            p_To.HeadVel = p_From.HeadVel;
            p_To.LeftVel = p_From.LeftVel;
            p_To.RightVel = p_From.RightVel;
            p_To.LastPoseRxTime = p_From.LastPoseRxTime;
            p_To.HasPose = p_From.HasPose;
            p_To.NeedsSnapPose = p_From.HasPose;
            p_To.PoseBufferHead = p_From.PoseBufferHead;
            p_To.PoseBufferCount = p_From.PoseBufferCount;
            p_To.HasClockOffset = p_From.HasClockOffset;
            p_To.ClockOffset = p_From.ClockOffset;
            p_To.LastSenderTime = p_From.LastSenderTime;
            p_To.UsesTimestampedBuffer = p_From.UsesTimestampedBuffer;
            Array.Copy(p_From.PoseBuffer, p_To.PoseBuffer, PoseJitterBufferCapacity);
            p_To.HasPopupBaseline = p_From.HasPopupBaseline;
            p_To.LastFcMilestone = p_From.LastFcMilestone;
            p_To.LastPopupFailed = p_From.LastPopupFailed;
        }

        private static void ApplySaberVisibility(RemoteAvatar p_Avatar, bool p_ShowSaberRoot, bool p_ShowBladeAndTrail)
        {
            if (p_Avatar == null)
                return;

            if (p_Avatar.LeftSaberRoot != null && p_Avatar.LeftSaberRoot.activeSelf != p_ShowSaberRoot)
                p_Avatar.LeftSaberRoot.SetActive(p_ShowSaberRoot);
            if (p_Avatar.RightSaberRoot != null && p_Avatar.RightSaberRoot.activeSelf != p_ShowSaberRoot)
                p_Avatar.RightSaberRoot.SetActive(p_ShowSaberRoot);

            if (p_Avatar.LeftBladeGroup != null && p_Avatar.LeftBladeGroup.activeSelf != p_ShowBladeAndTrail)
                p_Avatar.LeftBladeGroup.SetActive(p_ShowBladeAndTrail);
            if (p_Avatar.RightBladeGroup != null && p_Avatar.RightBladeGroup.activeSelf != p_ShowBladeAndTrail)
                p_Avatar.RightBladeGroup.SetActive(p_ShowBladeAndTrail);

            bool l_Emit = p_ShowSaberRoot && p_ShowBladeAndTrail && p_Avatar.HasPose && !p_Avatar.VisualHidden;
            if (p_Avatar.LeftTrail != null)
            {
                if (!p_ShowBladeAndTrail)
                    p_Avatar.LeftTrail.Clear();
                p_Avatar.LeftTrail.SetEmitting(l_Emit);
            }
            if (p_Avatar.RightTrail != null)
            {
                if (!p_ShowBladeAndTrail)
                    p_Avatar.RightTrail.Clear();
                p_Avatar.RightTrail.SetEmitting(l_Emit);
            }
        }

        private static void DestroyRendererMaterial(Renderer p_Renderer)
        {
            if (p_Renderer != null && p_Renderer.sharedMaterial != null)
                GameObject.Destroy(p_Renderer.sharedMaterial);
        }

        private static void DestroyAvatarResources(RemoteAvatar p_Avatar)
        {
            if (p_Avatar == null)
                return;

            DestroyRendererMaterial(p_Avatar.HeadRenderer);
            DestroyRendererMaterial(p_Avatar.VisorRenderer);
            DestroyRendererMaterial(p_Avatar.TorsoRenderer);
            DestroyRendererMaterial(p_Avatar.LeftPalmRenderer);
            DestroyRendererMaterial(p_Avatar.RightPalmRenderer);

            if (p_Avatar.PodiumRingMat != null) GameObject.Destroy(p_Avatar.PodiumRingMat);
            if (p_Avatar.LeftBladeMat != null) GameObject.Destroy(p_Avatar.LeftBladeMat);
            if (p_Avatar.RightBladeMat != null) GameObject.Destroy(p_Avatar.RightBladeMat);
            if (p_Avatar.LeftCollarMat != null) GameObject.Destroy(p_Avatar.LeftCollarMat);
            if (p_Avatar.RightCollarMat != null) GameObject.Destroy(p_Avatar.RightCollarMat);
            if (p_Avatar.LeftTrailMat != null) GameObject.Destroy(p_Avatar.LeftTrailMat);
            if (p_Avatar.RightTrailMat != null) GameObject.Destroy(p_Avatar.RightTrailMat);
            if (p_Avatar.Root != null) GameObject.Destroy(p_Avatar.Root);
        }

        private void DestroyAvatarEntry(ulong p_SteamId)
        {
            if (!m_Avatars.TryGetValue(p_SteamId, out var l_Avatar))
                return;

            DestroyAvatarResources(l_Avatar);
            m_Avatars.Remove(p_SteamId);
        }

        private RemoteAvatar CreateTrackingOnlyAvatarObject(LobbyMemberState p_Member, Vector3 p_WorldPos, Quaternion p_WorldRot)
        {
            var l_Root = new GameObject($"SteamAvatar_{p_Member.SteamId.m_SteamID}");
            l_Root.transform.position = p_WorldPos;
            l_Root.transform.rotation = p_WorldRot;

            var l_Head = new GameObject("Head").transform;
            l_Head.SetParent(l_Root.transform, false);
            l_Head.localPosition = new Vector3(0f, 1.6f, 0f);

            var l_Left = new GameObject("LeftHand").transform;
            l_Left.SetParent(l_Root.transform, false);
            l_Left.localPosition = new Vector3(-0.25f, 1.0f, 0.35f);

            var l_Right = new GameObject("RightHand").transform;
            l_Right.SetParent(l_Root.transform, false);
            l_Right.localPosition = new Vector3(0.25f, 1.0f, 0.35f);

            SetLayerRecursive(l_Root, LayerAvatar);

            var l_Avatar = new RemoteAvatar
            {
                SteamId = p_Member.SteamId,
                Root = l_Root,
                Head = l_Head,
                LeftHand = l_Left,
                RightHand = l_Right,
                IsTrackingOnly = true,
                VisualHidden = true
            };
            InitPopupBaseline(l_Avatar, p_Member);
            return l_Avatar;
        }

        private static void StripConflictingCloneComponents(GameObject p_RootObj)
        {
            if (p_RootObj == null)
                return;

            var l_Components = p_RootObj.GetComponentsInChildren<Component>(true);
            for (int l_I = 0; l_I < l_Components.Length; ++l_I)
            {
                var l_Comp = l_Components[l_I];
                if (l_Comp == null)
                    continue;

                string l_TypeName = l_Comp.GetType().Name;
                if (s_StripCloneComponentNames.Contains(l_TypeName))
                    GameObject.Destroy(l_Comp);
            }
        }

        private static Renderer[] CollectHeadRenderers(Transform p_Head, BeatAvatarVisualController p_BeatVisual, Renderer p_HeadFallback, Renderer p_VisorFallback)
        {
            var l_List = new List<Renderer>(8);
            if (p_Head != null)
            {
                var l_ChildRenderers = p_Head.GetComponentsInChildren<Renderer>(true);
                for (int l_I = 0; l_I < l_ChildRenderers.Length; ++l_I)
                {
                    if (l_ChildRenderers[l_I] != null && !l_List.Contains(l_ChildRenderers[l_I]))
                        l_List.Add(l_ChildRenderers[l_I]);
                }
            }

            if (p_BeatVisual != null)
            {
                AddRendererFromComponent(l_List, p_BeatVisual._headTopMeshFilter);
                AddRendererFromComponent(l_List, p_BeatVisual._glassesMeshFilter);
                AddRendererFromComponent(l_List, p_BeatVisual._facialHairMeshFilter);
                if (p_BeatVisual._eyesSprite != null && !l_List.Contains(p_BeatVisual._eyesSprite))
                    l_List.Add(p_BeatVisual._eyesSprite);
                if (p_BeatVisual._mouthSprite != null && !l_List.Contains(p_BeatVisual._mouthSprite))
                    l_List.Add(p_BeatVisual._mouthSprite);
            }

            if (p_HeadFallback != null && !l_List.Contains(p_HeadFallback))
                l_List.Add(p_HeadFallback);
            if (p_VisorFallback != null && !l_List.Contains(p_VisorFallback))
                l_List.Add(p_VisorFallback);

            return l_List.ToArray();
        }

        private static void AddRendererFromComponent(List<Renderer> p_List, Component p_Comp)
        {
            if (p_Comp == null)
                return;
            var l_Rend = p_Comp.GetComponent<Renderer>();
            if (l_Rend != null && !p_List.Contains(l_Rend))
                p_List.Add(l_Rend);
        }

        private RemoteAvatar CreateAvatarObject(LobbyMemberState p_Member, Vector3 p_WorldPos, Quaternion p_WorldRot)
        {
            EnsureMaterials();

            var l_Root = new GameObject($"SteamAvatar_{p_Member.SteamId.m_SteamID}");
            l_Root.transform.position = p_WorldPos;
            l_Root.transform.rotation = p_WorldRot;

            var l_VisualRoot = new GameObject("VisualRoot");
            l_VisualRoot.transform.SetParent(l_Root.transform, false);

            var l_Skin = p_Member.AvatarSkin;
            var l_LeftColor = AvatarSkinPacket.ToColor(l_Skin?.leftSaberColor, s_DefaultLeftSaberColor);
            var l_RightColor = AvatarSkinPacket.ToColor(l_Skin?.rightSaberColor, s_DefaultRightSaberColor);
            var l_InitialLightColor = ResolveAvatarLightColor(p_Member);

            var l_Avatar = new RemoteAvatar
            {
                SteamId = p_Member.SteamId,
                Root = l_Root,
                VisualRoot = l_VisualRoot,
                LeftBladeMat = CreateOuterBladeMat(l_LeftColor),
                RightBladeMat = CreateOuterBladeMat(l_RightColor),
                LeftCollarMat = CreateGlowingAccentMat(l_LeftColor),
                RightCollarMat = CreateGlowingAccentMat(l_RightColor),
                LeftTrailMat = CreateTrailMat(),
                RightTrailMat = CreateTrailMat(),
                AppliedLeftColor = l_LeftColor,
                AppliedRightColor = l_RightColor,
                PodiumPulsePhase = (p_Member.SteamId.m_SteamID % 17UL) * 0.37f
            };
            InitPopupBaseline(l_Avatar, p_Member);

            // 1. Try cloning native Beat Saber BeatAvatarVisualController
            var l_PartsModel = EnsureAvatarPartsModel();
            var l_TemplateVisual = FindTemplateVisual();

            if (l_TemplateVisual != null && l_PartsModel != null)
            {
                var l_BeatObj = GameObject.Instantiate(l_TemplateVisual.gameObject, l_VisualRoot.transform, false);
                l_BeatObj.SetActive(true);
                l_BeatObj.transform.localPosition = Vector3.zero;
                l_BeatObj.transform.localRotation = Quaternion.identity;

                l_Avatar.BeatVisual = l_BeatObj.GetComponent<BeatAvatarVisualController>();
                var l_BeatPose = l_BeatObj.GetComponent<BeatAvatarPoseController>();

                if (l_BeatPose != null && l_BeatPose._leftHandTransform != null && l_BeatPose._rightHandTransform != null)
                {
                    l_Avatar.Head = l_BeatPose._headTransform;
                    l_Avatar.LeftHand = l_BeatPose._leftHandTransform;
                    l_Avatar.RightHand = l_BeatPose._rightHandTransform;
                    l_Avatar.Torso = l_BeatPose._bodyTransform;
                    l_Avatar.HeadBodyOffset = l_BeatPose._headBodyOffset;
                }

                // Strip all conflicting pose/animator/tween controllers so nothing fights our pose updates
                StripConflictingCloneComponents(l_BeatObj);

                if (l_Avatar.BeatVisual != null && l_Avatar.BeatVisual._avatarPartsModel == null)
                {
                    typeof(BeatAvatarVisualController)
                        .GetField("_avatarPartsModel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                        ?.SetValue(l_Avatar.BeatVisual, l_PartsModel);
                }

                if (l_Avatar.BeatVisual != null)
                {
                    if (l_Skin != null)
                    {
                        try
                        {
                            l_Avatar.BeatVisual.UpdateAvatarVisual(l_Skin.ToAvatarData());
                            l_Avatar.AppliedSkinSignature = p_Member.AvatarSkinSignature;
                        }
                        catch (Exception l_Ex)
                        {
                            Logger.Instance?.Warning($"[AvatarSyncManager] UpdateAvatarVisual failed: {l_Ex.Message}");
                        }
                    }

                    ApplyAvatarLightColor(l_Avatar, l_InitialLightColor);
                }

                if (l_Avatar.Head != null && l_Avatar.LeftHand != null && l_Avatar.RightHand != null)
                {
                    // Set Avatar layer (10) on BeatAvatar body before attaching sabers on Layer 12
                    SetLayerRecursive(l_VisualRoot, LayerAvatar);

                    l_Avatar.LeftTrail = AttachSaberOnly(
                        "LeftSaber", l_Avatar.LeftHand, l_Root.transform,
                        l_Avatar.LeftBladeMat, l_Avatar.LeftCollarMat, l_Avatar.LeftTrailMat, l_LeftColor,
                        out l_Avatar.LeftSaberRoot, out l_Avatar.LeftBladeGroup, out l_Avatar.LeftSaberModel);

                    l_Avatar.RightTrail = AttachSaberOnly(
                        "RightSaber", l_Avatar.RightHand, l_Root.transform,
                        l_Avatar.RightBladeMat, l_Avatar.RightCollarMat, l_Avatar.RightTrailMat, l_RightColor,
                        out l_Avatar.RightSaberRoot, out l_Avatar.RightBladeGroup, out l_Avatar.RightSaberModel);

                    l_Avatar.BuiltWithRealSabers = l_Avatar.LeftSaberModel != null || l_Avatar.RightSaberModel != null;
                    l_Avatar.BuiltWithTrails = l_Avatar.LeftTrail != null || l_Avatar.RightTrail != null;

                    l_Avatar.HeadRenderers = CollectHeadRenderers(l_Avatar.Head, l_Avatar.BeatVisual, null, null);
                }
                else
                {
                    GameObject.Destroy(l_BeatObj);
                    l_Avatar.BeatVisual = null;
                    l_Avatar.Head = null;
                }
            }

            // 2. Fallback stylized avatar tinted with the remote player's BeatAvatar colors
            if (l_Avatar.Head == null)
            {
                l_Avatar.BaseHeadColor = AvatarSkinPacket.ToColor(l_Skin?.headTopPrimaryColor, new Color(0.85f, 0.88f, 0.95f, 1f));
                l_Avatar.BaseVisorColor = AvatarSkinPacket.ToColor(l_Skin?.glassesColor, new Color(0.12f, 0.14f, 0.20f, 1f));
                l_Avatar.BaseTorsoColor = AvatarSkinPacket.ToColor(l_Skin?.clothesPrimaryColor, new Color(0.25f, 0.55f, 0.95f, 1f));
                l_Avatar.BaseHandColor = AvatarSkinPacket.ToColor(l_Skin?.handsColor, new Color(0.85f, 0.88f, 0.95f, 1f));

                var l_Head = new GameObject("Head");
                l_Head.transform.SetParent(l_VisualRoot.transform, false);
                l_Head.transform.localPosition = new Vector3(0f, 1.6f, 0f);

                var l_HeadMesh = CreatePart("HeadSphere", PrimitiveType.Sphere, l_Head.transform, CreateMat(l_Avatar.BaseHeadColor));
                l_HeadMesh.transform.localScale = new Vector3(0.26f, 0.28f, 0.26f);

                var l_Visor = CreatePart("Visor", PrimitiveType.Cube, l_Head.transform, CreateMat(l_Avatar.BaseVisorColor));
                l_Visor.transform.localPosition = new Vector3(0f, 0.02f, 0.11f);
                l_Visor.transform.localScale = new Vector3(0.19f, 0.08f, 0.08f);

                var l_Torso = CreatePart("Torso", PrimitiveType.Capsule, l_VisualRoot.transform, CreateMat(l_Avatar.BaseTorsoColor));
                l_Torso.transform.localPosition = new Vector3(0f, 1.1f, 0f);
                l_Torso.transform.localScale = new Vector3(0.28f, 0.32f, 0.18f);

                var l_Left = CreateHandObject("LeftHand", l_VisualRoot.transform, CreateMat(l_Avatar.BaseHandColor), out var l_LeftPalm);
                l_Left.transform.localPosition = new Vector3(-0.25f, 1.0f, 0.35f);

                var l_Right = CreateHandObject("RightHand", l_VisualRoot.transform, CreateMat(l_Avatar.BaseHandColor), out var l_RightPalm);
                l_Right.transform.localPosition = new Vector3(0.25f, 1.0f, 0.35f);

                SetLayerRecursive(l_VisualRoot, LayerAvatar);

                l_Avatar.Head = l_Head.transform;
                l_Avatar.Torso = l_Torso.transform;
                l_Avatar.LeftHand = l_Left.transform;
                l_Avatar.RightHand = l_Right.transform;
                l_Avatar.HeadRenderer = l_HeadMesh.GetComponent<Renderer>();
                l_Avatar.VisorRenderer = l_Visor.GetComponent<Renderer>();
                l_Avatar.TorsoRenderer = l_Torso.GetComponent<Renderer>();
                l_Avatar.LeftPalmRenderer = l_LeftPalm;
                l_Avatar.RightPalmRenderer = l_RightPalm;
                l_Avatar.HeadRenderers = CollectHeadRenderers(l_Avatar.Head, null, l_Avatar.HeadRenderer, l_Avatar.VisorRenderer);

                l_Avatar.LeftTrail = AttachSaberOnly(
                    "LeftSaber", l_Avatar.LeftHand, l_Root.transform,
                    l_Avatar.LeftBladeMat, l_Avatar.LeftCollarMat, l_Avatar.LeftTrailMat, l_LeftColor,
                    out l_Avatar.LeftSaberRoot, out l_Avatar.LeftBladeGroup, out l_Avatar.LeftSaberModel);

                l_Avatar.RightTrail = AttachSaberOnly(
                    "RightSaber", l_Avatar.RightHand, l_Root.transform,
                    l_Avatar.RightBladeMat, l_Avatar.RightCollarMat, l_Avatar.RightTrailMat, l_RightColor,
                    out l_Avatar.RightSaberRoot, out l_Avatar.RightBladeGroup, out l_Avatar.RightSaberModel);

                l_Avatar.BuiltWithRealSabers = l_Avatar.LeftSaberModel != null || l_Avatar.RightSaberModel != null;
                l_Avatar.BuiltWithTrails = l_Avatar.LeftTrail != null || l_Avatar.RightTrail != null;

                ApplyAvatarLightColor(l_Avatar, l_InitialLightColor);
            }

            // 3. 3D Glowing Status Podium (Layer 10)
            CreatePodiumVisual(l_Avatar, p_Member);

            // 4. 3D Golden Leader Crown (Layer 10, hidden until player is #1 in >=2p gameplay)
            CreateLeaderCrownVisual(l_Avatar);

            // 5. Floating NameTag with dark translucent pill backdrop + outlined Teko TMP (Layer 5 UI)
            CreateNameTagVisual(l_Avatar, p_Member);

            l_Root.layer = LayerAvatar;
            return l_Avatar;
        }

        private void CreatePodiumVisual(RemoteAvatar p_Avatar, LobbyMemberState p_Member)
        {
            var l_PodiumRoot = new GameObject("PodiumRoot");
            l_PodiumRoot.transform.SetParent(p_Avatar.Root.transform, false);
            l_PodiumRoot.transform.localPosition = Vector3.zero;

            var l_DiscObj = new GameObject("PodiumDisc");
            l_DiscObj.transform.SetParent(l_PodiumRoot.transform, false);
            var l_DiscFilter = l_DiscObj.AddComponent<MeshFilter>();
            l_DiscFilter.sharedMesh = m_SharedPodiumDiscMesh;
            var l_DiscRenderer = l_DiscObj.AddComponent<MeshRenderer>();
            if (m_PodiumBaseMaterial != null)
                l_DiscRenderer.sharedMaterial = m_PodiumBaseMaterial;
            ConfigureNoShadowRenderer(l_DiscRenderer);

            Color l_InitialRingColor = ResolvePodiumColor(p_Member, Core.GameLifecycle.ActiveScene == Core.GameScene.Menu);
            p_Avatar.PodiumBaseColor = l_InitialRingColor;
            p_Avatar.PodiumIsFailed = p_Member.Failed || p_Member.Quit;
            p_Avatar.PodiumRingMat = CreatePodiumRingMat(l_InitialRingColor);

            var l_RingObj = new GameObject("PodiumRing");
            l_RingObj.transform.SetParent(l_PodiumRoot.transform, false);
            var l_RingFilter = l_RingObj.AddComponent<MeshFilter>();
            l_RingFilter.sharedMesh = m_SharedPodiumRingMesh;
            var l_RingRenderer = l_RingObj.AddComponent<MeshRenderer>();
            if (p_Avatar.PodiumRingMat != null)
                l_RingRenderer.sharedMaterial = p_Avatar.PodiumRingMat;
            ConfigureNoShadowRenderer(l_RingRenderer);

            SetLayerRecursive(l_PodiumRoot, LayerAvatar);
            l_PodiumRoot.SetActive(SMConfig.Instance.ShowPodiums);
            p_Avatar.PodiumRoot = l_PodiumRoot;
        }

        private void CreateLeaderCrownVisual(RemoteAvatar p_Avatar)
        {
            var l_CrownObj = new GameObject("LeaderCrown");
            l_CrownObj.transform.SetParent(p_Avatar.Root.transform, false);
            l_CrownObj.transform.localPosition = new Vector3(0f, 1.94f, 0f);

            var l_Filter = l_CrownObj.AddComponent<MeshFilter>();
            l_Filter.sharedMesh = m_SharedCrownMesh;
            var l_Renderer = l_CrownObj.AddComponent<MeshRenderer>();
            if (m_CrownMaterial != null)
                l_Renderer.sharedMaterial = m_CrownMaterial;
            ConfigureNoShadowRenderer(l_Renderer);

            SetLayerRecursive(l_CrownObj, LayerAvatar);
            l_CrownObj.SetActive(false);
            p_Avatar.CrownRoot = l_CrownObj;
        }

        private void CreateNameTagVisual(RemoteAvatar p_Avatar, LobbyMemberState p_Member)
        {
            var l_TagRoot = new GameObject("NameTag");
            l_TagRoot.transform.SetParent(p_Avatar.Root.transform, false);
            l_TagRoot.transform.localPosition = new Vector3(0f, 2.45f, 0f);

            var l_TextObj = new GameObject("Label");
            l_TextObj.transform.SetParent(l_TagRoot.transform, false);
            l_TextObj.transform.localPosition = Vector3.zero;

            var l_TMP = l_TextObj.AddComponent<TextMeshPro>();
            if (m_TekoFont != null)
                l_TMP.font = m_TekoFont;
            if (m_OutlinedFontMaterial != null)
                l_TMP.fontSharedMaterial = m_OutlinedFontMaterial;

            l_TMP.fontSize = 2.4f;
            l_TMP.alignment = TextAlignmentOptions.Center;
            l_TMP.textWrappingMode = TextWrappingModes.NoWrap;
            l_TMP.overflowMode = TextOverflowModes.Overflow;
            l_TMP.richText = true;
            l_TMP.color = Color.white;
            if (l_TMP.rectTransform != null)
                l_TMP.rectTransform.sizeDelta = new Vector2(4.2f, 1.2f);

            SetLayerRecursive(l_TagRoot, LayerUI);
            l_TagRoot.SetActive(SMConfig.Instance.ShowNameTags);

            p_Avatar.NameTagRoot = l_TagRoot;
            p_Avatar.NameTagBackdrop = null;
            p_Avatar.NameTag = l_TMP;

            UpdateAvatarNameTagIfDirty(p_Avatar, p_Member, Core.GameLifecycle.ActiveScene, true);
        }

        private GameObject CreateHandObject(string p_Name, Transform p_Parent, Material p_HandMat, out Renderer p_PalmRenderer)
        {
            var l_Hand = new GameObject(p_Name);
            l_Hand.transform.SetParent(p_Parent, false);

            var l_Palm = CreatePart("Palm", PrimitiveType.Sphere, l_Hand.transform, p_HandMat);
            l_Palm.transform.localScale = new Vector3(0.11f, 0.11f, 0.11f);
            p_PalmRenderer = l_Palm.GetComponent<Renderer>();
            return l_Hand;
        }

        private RemoteSaberRibbonTrail AttachSaberOnly(
            string p_Name,
            Transform p_HandParent,
            Transform p_AvatarRoot,
            Material p_BladeMat,
            Material p_CollarMat,
            Material p_TrailMat,
            Color p_SaberColor,
            out GameObject p_SaberRoot,
            out GameObject p_BladeGroup,
            out SaberModelController p_RealSaberModel)
        {
            var l_Saber = new GameObject(p_Name);
            l_Saber.transform.SetParent(p_HandParent, false);
            p_SaberRoot = l_Saber;
            p_RealSaberModel = null;

            p_BladeGroup = new GameObject("BladeGroup");
            p_BladeGroup.transform.SetParent(l_Saber.transform, false);

            bool l_UseReal = SMConfig.Instance != null && SMConfig.Instance.UseRealSaberModels && SaberModelProvider.IsReady;
            if (l_UseReal)
                p_RealSaberModel = SaberModelProvider.CreateSaber(p_BladeGroup.transform, p_SaberColor);

            if (p_RealSaberModel == null)
            {
                // Fallback procedural saber: dark metallic handle + accent collar + glowing blade
                var l_Handle = CreatePart("Handle", PrimitiveType.Cylinder, l_Saber.transform, m_HandleMaterial);
                l_Handle.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                l_Handle.transform.localPosition = new Vector3(0f, 0f, 0.05f);
                l_Handle.transform.localScale = new Vector3(0.030f, 0.09f, 0.030f);

                var l_Collar = CreatePart("Collar", PrimitiveType.Cylinder, l_Saber.transform, p_CollarMat);
                l_Collar.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                l_Collar.transform.localPosition = new Vector3(0f, 0f, 0.125f);
                l_Collar.transform.localScale = new Vector3(0.036f, 0.012f, 0.036f);

                var l_Core = CreatePart("BladeCore", PrimitiveType.Cylinder, p_BladeGroup.transform, m_WhiteCoreMaterial);
                l_Core.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                l_Core.transform.localPosition = new Vector3(0f, 0f, 0.58f);
                l_Core.transform.localScale = new Vector3(0.020f, 0.448f, 0.020f);

                var l_Halo = CreatePart("BladeHalo", PrimitiveType.Cylinder, p_BladeGroup.transform, p_BladeMat);
                l_Halo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                l_Halo.transform.localPosition = new Vector3(0f, 0f, 0.58f);
                l_Halo.transform.localScale = new Vector3(0.048f, 0.455f, 0.048f);
            }

            // Blade base & tip markers for 2-edge ribbon trail (used by both native & procedural sabers)
            var l_BaseMarker = new GameObject("BladeBase");
            l_BaseMarker.transform.SetParent(p_BladeGroup.transform, false);
            l_BaseMarker.transform.localPosition = new Vector3(0f, 0f, 0.13f);

            var l_TipMarker = new GameObject("BladeTip");
            l_TipMarker.transform.SetParent(p_BladeGroup.transform, false);
            l_TipMarker.transform.localPosition = new Vector3(0f, 0f, 1.03f);

            SetLayerRecursive(l_Saber, LayerSabers);

            // Skip spawning ribbon trail completely when disabled for maximum gameplay FPS
            if (SMConfig.Instance == null || !SMConfig.Instance.ShowRemoteSaberTrails)
                return null;

            // Parent trail mesh under stationary AvatarRoot so it cleans up automatically with the avatar
            var l_TrailObj = new GameObject(p_Name + "_RibbonTrail");
            l_TrailObj.transform.SetParent(p_AvatarRoot, false);
            l_TrailObj.transform.localPosition = Vector3.zero;
            l_TrailObj.transform.localRotation = Quaternion.identity;
            l_TrailObj.transform.localScale = Vector3.one;

            var l_Trail = l_TrailObj.AddComponent<RemoteSaberRibbonTrail>();
            l_Trail.Initialize(l_BaseMarker.transform, l_TipMarker.transform, p_TrailMat, p_SaberColor, LayerSabers);
            return l_Trail;
        }

        private static GameObject CreatePart(string p_Name, PrimitiveType p_Type, Transform p_Parent, Material p_Material)
        {
            var l_Obj = GameObject.CreatePrimitive(p_Type);
            l_Obj.name = p_Name;
            l_Obj.transform.SetParent(p_Parent, false);

            var l_Col = l_Obj.GetComponent<Collider>();
            if (l_Col != null)
                GameObject.Destroy(l_Col);

            var l_Renderer = l_Obj.GetComponent<Renderer>();
            if (l_Renderer != null)
            {
                if (p_Material != null)
                    l_Renderer.sharedMaterial = p_Material;
                ConfigureNoShadowRenderer(l_Renderer);
            }

            return l_Obj;
        }

        private static void ConfigureNoShadowRenderer(Renderer p_Renderer)
        {
            if (p_Renderer == null)
                return;

            p_Renderer.shadowCastingMode = ShadowCastingMode.Off;
            p_Renderer.receiveShadows = false;
            p_Renderer.lightProbeUsage = LightProbeUsage.Off;
            p_Renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        private void ClearAvatars()
        {
            foreach (var l_Kv in m_Avatars)
                DestroyAvatarResources(l_Kv.Value);
            m_Avatars.Clear();
            m_LeaderSteamId = 0;
        }

        private static string GetDifficultyShortLabel(int p_Diff)
        {
            switch (p_Diff)
            {
                case 0: return "E";
                case 1: return "N";
                case 2: return "H";
                case 3: return "EX";
                case 4: return "EX+";
                default: return null;
            }
        }

        private string FormatNameTag(LobbyMemberState p_Member, Core.GameScene p_Scene)
        {
            string l_SafeName = UI.ScoreFormatHelper.EscapeTMP(p_Member.Name);
            string l_DiffBadge = string.Empty;
            if (m_LobbyManager.FreeDifficulty && p_Member.SelectedDifficulty >= 0)
            {
                string l_Diff = GetDifficultyShortLabel(p_Member.SelectedDifficulty);
                if (!string.IsNullOrEmpty(l_Diff))
                    l_DiffBadge = $" <color=#A5D8FF>[{l_Diff}]</color>";
            }

            if (p_Scene == Core.GameScene.Menu)
            {
                string l_HostPrefix = p_Member.IsHost ? "<color=#FFD700>[HOST]</color> " : string.Empty;
                string l_Tag;
                if (p_Member.InGame)
                    l_Tag = "<color=#00E5FF>[IN GAME]</color>";
                else if (p_Member.HasMissingRequirements)
                    l_Tag = "<color=#FB923C>[MISSING MOD]</color>";
                else if (!p_Member.HasSong)
                    l_Tag = "<color=#FB923C>[NO MAP]</color>";
                else if (m_LobbyManager.CurrentMatchId != 0 && p_Member.LoadedMatchId == m_LobbyManager.CurrentMatchId)
                    l_Tag = "<color=#38BDF8>[LOADING]</color>";
                else if (p_Member.IsReady)
                    l_Tag = "<color=#2EE87A>[READY]</color>";
                else
                    l_Tag = "<color=#F59E0B>[WAIT]</color>";

                return $"{l_HostPrefix}{l_SafeName}{l_DiffBadge}\n<size=76%>{l_Tag}</size>";
            }

            string l_Grade = UI.ScoreFormatHelper.GetRankLabel(p_Member.LiveAccuracy);
            string l_ComboTag;
            if (p_Member.Quit)
                l_ComboTag = "<color=#FB923C>QUIT</color>";
            else if (p_Member.Failed)
                l_ComboTag = "<color=#EF4444>FAIL</color>";
            else if (p_Member.IsPaused)
                l_ComboTag = "<color=#F59E0B>PAUSED</color>";
            else if (p_Member.FullCombo)
                l_ComboTag = "<color=#2EE87A>FC</color>";
            else
                l_ComboTag = $"{p_Member.LiveMisses} {UI.SMLoc.Pick("miss", "пром.")}";

            return $"{l_SafeName}{l_DiffBadge}\n<size=74%>[{l_Grade}] {p_Member.LiveAccuracy:F1}% | {p_Member.LiveScore:N0} | {p_Member.LiveCombo}x ({l_ComboTag})</size>";
        }

        private int ComputeMemberStatusBits(LobbyMemberState p_Member)
        {
            int l_Bits = 0;
            if (p_Member.IsHost) l_Bits |= 1 << 0;
            if (p_Member.IsReady) l_Bits |= 1 << 1;
            if (p_Member.HasSong) l_Bits |= 1 << 2;
            if (p_Member.HasMissingRequirements) l_Bits |= 1 << 3;
            if (p_Member.InGame) l_Bits |= 1 << 4;
            if (p_Member.IsPaused) l_Bits |= 1 << 5;
            if (p_Member.Failed) l_Bits |= 1 << 6;
            if (p_Member.Quit) l_Bits |= 1 << 7;
            if (p_Member.Finished) l_Bits |= 1 << 8;
            if (m_LobbyManager.FreeDifficulty) l_Bits |= 1 << 9;
            if (m_LobbyManager.CurrentMatchId != 0 && p_Member.LoadedMatchId == m_LobbyManager.CurrentMatchId) l_Bits |= 1 << 10;
            return l_Bits;
        }

        private void UpdateAvatarNameTagIfDirty(RemoteAvatar p_Avatar, LobbyMemberState p_Member, Core.GameScene p_Scene, bool p_Force)
        {
            if (p_Avatar == null || p_Avatar.NameTag == null || p_Member == null)
                return;

            int l_AccTenths = Mathf.RoundToInt(p_Member.LiveAccuracy * 10f);
            int l_StatusBits = ComputeMemberStatusBits(p_Member);

            if (!p_Force
                && p_Avatar.HasTagCache
                && p_Avatar.LastTagScene == p_Scene
                && p_Avatar.LastTagScore == p_Member.LiveScore
                && p_Avatar.LastTagAccTenths == l_AccTenths
                && p_Avatar.LastTagCombo == p_Member.LiveCombo
                && p_Avatar.LastTagMisses == p_Member.LiveMisses
                && p_Avatar.LastTagStatusBits == l_StatusBits
                && p_Avatar.LastTagDifficulty == p_Member.SelectedDifficulty
                && string.Equals(p_Avatar.LastTagName, p_Member.Name, StringComparison.Ordinal))
            {
                return;
            }

            p_Avatar.HasTagCache = true;
            p_Avatar.LastTagScene = p_Scene;
            p_Avatar.LastTagName = p_Member.Name;
            p_Avatar.LastTagScore = p_Member.LiveScore;
            p_Avatar.LastTagAccTenths = l_AccTenths;
            p_Avatar.LastTagCombo = p_Member.LiveCombo;
            p_Avatar.LastTagMisses = p_Member.LiveMisses;
            p_Avatar.LastTagStatusBits = l_StatusBits;
            p_Avatar.LastTagDifficulty = p_Member.SelectedDifficulty;

            string l_NewText = FormatNameTag(p_Member, p_Scene);
            if (string.Equals(p_Avatar.LastTagString, l_NewText, StringComparison.Ordinal))
                return;

            p_Avatar.LastTagString = l_NewText;
            p_Avatar.NameTag.text = l_NewText;

            if (p_Avatar.NameTagBackdrop != null)
            {
                Vector2 l_Pref = p_Avatar.NameTag.GetPreferredValues(l_NewText);
                if (IsFinite(l_Pref.x) && IsFinite(l_Pref.y))
                {
                    float l_Width = Mathf.Clamp(l_Pref.x + 0.32f, 0.90f, 3.60f);
                    float l_Height = Mathf.Clamp(l_Pref.y + 0.16f, 0.42f, 1.15f);
                    p_Avatar.NameTagBackdrop.localScale = new Vector3(l_Width, l_Height, 1f);
                }
            }
        }

        private Color ResolvePodiumColor(LobbyMemberState p_Member, bool p_IsMenu)
        {
            if (p_Member == null)
                return s_PodiumPlayingColor;

            if (p_Member.Failed || p_Member.Quit)
                return s_PodiumFailedColor;

            if (p_Member.IsPaused)
                return s_PodiumPausedColor;

            if (!p_IsMenu)
                return s_PodiumPlayingColor;

            // Menu scene state priorities
            if (p_Member.InGame)
                return s_PodiumPlayingColor;

            if (!p_Member.HasSong || p_Member.HasMissingRequirements)
                return s_PodiumMissingColor;

            if (m_LobbyManager.CurrentMatchId != 0 && p_Member.LoadedMatchId == m_LobbyManager.CurrentMatchId)
                return s_PodiumDownloadingColor;

            if (p_Member.IsHost)
                return s_PodiumHostColor;

            if (p_Member.IsReady)
                return s_PodiumReadyColor;

            return s_PodiumWaitingColor;
        }

        private static Color ResolveAvatarLightColor(LobbyMemberState p_Member)
        {
            if (p_Member == null)
                return s_LightActiveColor;

            if (p_Member.Failed || p_Member.Quit)
                return s_LightFailedColor;

            if (p_Member.IsPaused)
                return s_LightPausedColor;

            return s_LightActiveColor;
        }

        private static void ApplyAvatarLightColor(RemoteAvatar p_Avatar, Color p_LightColor)
        {
            if (p_Avatar == null || p_Avatar.IsTrackingOnly || p_Avatar.AppliedLightColor == p_LightColor)
                return;

            p_Avatar.AppliedLightColor = p_LightColor;

            if (p_Avatar.BeatVisual != null)
            {
                try { p_Avatar.BeatVisual.SetLightColor(p_LightColor); }
                catch { }
            }
            else
            {
                if (p_Avatar.HeadRenderer != null)
                    SetMatColor(p_Avatar.HeadRenderer.sharedMaterial, MultiplyRgb(p_Avatar.BaseHeadColor, p_LightColor));
                if (p_Avatar.VisorRenderer != null)
                    SetMatColor(p_Avatar.VisorRenderer.sharedMaterial, MultiplyRgb(p_Avatar.BaseVisorColor, p_LightColor));
                if (p_Avatar.TorsoRenderer != null)
                    SetMatColor(p_Avatar.TorsoRenderer.sharedMaterial, MultiplyRgb(p_Avatar.BaseTorsoColor, p_LightColor));
                if (p_Avatar.LeftPalmRenderer != null)
                    SetMatColor(p_Avatar.LeftPalmRenderer.sharedMaterial, MultiplyRgb(p_Avatar.BaseHandColor, p_LightColor));
                if (p_Avatar.RightPalmRenderer != null)
                    SetMatColor(p_Avatar.RightPalmRenderer.sharedMaterial, MultiplyRgb(p_Avatar.BaseHandColor, p_LightColor));
            }
        }

        private static Color MultiplyRgb(Color p_Base, Color p_Tint)
            => new Color(p_Base.r * p_Tint.r, p_Base.g * p_Tint.g, p_Base.b * p_Tint.b, p_Base.a);

        private void RefreshAvatarTagsOnly()
        {
            // Zero-alloc dirty flag; drained at <= 10 Hz in OnUpdate()
            m_TagsDirty = true;
        }

        private void ApplyAvatarStateAndSkinsImmediate(IReadOnlyList<LobbyMemberState> p_AllMembers, bool p_IncludeSkins)
        {
            var l_Scene = Core.GameLifecycle.ActiveScene;
            bool l_IsMenu = l_Scene == Core.GameScene.Menu;

            // Compute #1 leader across ALL active participants (including local player!)
            ulong l_NewLeaderId = 0;
            if (!l_IsMenu && SMConfig.Instance.ShowLeaderCrown)
            {
                int l_ActiveCount = 0;
                int l_BestScore = 0;
                float l_BestAcc = -1f;
                ulong l_BestId = 0;

                for (int l_I = 0; l_I < p_AllMembers.Count; ++l_I)
                {
                    var l_M = p_AllMembers[l_I];
                    if (l_M == null)
                        continue;

                    if (l_M.InGame || l_M.Finished || l_M.LiveScore > 0)
                        l_ActiveCount++;

                    if (l_M.Failed || l_M.Quit || l_M.LiveScore <= 0)
                        continue;

                    bool l_Better = l_M.LiveScore > l_BestScore
                        || (l_M.LiveScore == l_BestScore && l_M.LiveAccuracy > l_BestAcc)
                        || (l_M.LiveScore == l_BestScore && Mathf.Approximately(l_M.LiveAccuracy, l_BestAcc) && (l_BestId == 0 || l_M.SteamId.m_SteamID < l_BestId));

                    if (l_Better)
                    {
                        l_BestScore = l_M.LiveScore;
                        l_BestAcc = l_M.LiveAccuracy;
                        l_BestId = l_M.SteamId.m_SteamID;
                    }
                }

                if (l_ActiveCount >= 2 && l_BestScore > 0)
                    l_NewLeaderId = l_BestId;
            }
            m_LeaderSteamId = l_NewLeaderId;

            for (int l_I = 0; l_I < p_AllMembers.Count; ++l_I)
            {
                var l_Member = p_AllMembers[l_I];
                if (l_Member == null || !m_Avatars.TryGetValue(l_Member.SteamId.m_SteamID, out var l_Avatar))
                    continue;

                if (l_Avatar.IsTrackingOnly)
                    continue;

                UpdateAvatarNameTagIfDirty(l_Avatar, l_Member, l_Scene, false);

                // Update podium base color & failed state
                l_Avatar.PodiumBaseColor = ResolvePodiumColor(l_Member, l_IsMenu);
                l_Avatar.PodiumIsFailed = l_Member.Failed || l_Member.Quit;

                // Update BeatAvatar / fallback visual light tinting
                ApplyAvatarLightColor(l_Avatar, ResolveAvatarLightColor(l_Member));

                // Update 3D leader crown active state
                if (l_Avatar.CrownRoot != null)
                {
                    bool l_ShowCrown = !l_IsMenu
                        && SMConfig.Instance.ShowLeaderCrown
                        && !l_Avatar.VisualHidden
                        && !l_Avatar.IsHeadHiddenCloseUp
                        && m_LeaderSteamId != 0
                        && m_LeaderSteamId == l_Avatar.SteamId.m_SteamID;

                    if (l_Avatar.CrownRoot.activeSelf != l_ShowCrown)
                        l_Avatar.CrownRoot.SetActive(l_ShowCrown);
                }

                if (!p_IncludeSkins || l_Member.AvatarSkin == null)
                    continue;

                var l_LeftColor = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.leftSaberColor, s_DefaultLeftSaberColor);
                var l_RightColor = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.rightSaberColor, s_DefaultRightSaberColor);

                if (l_Avatar.AppliedLeftColor != l_LeftColor)
                {
                    l_Avatar.AppliedLeftColor = l_LeftColor;
                    SetBladeMatColor(l_Avatar.LeftBladeMat, l_LeftColor);
                    SetMatColor(l_Avatar.LeftCollarMat, new Color(l_LeftColor.r * 1.25f, l_LeftColor.g * 1.25f, l_LeftColor.b * 1.25f, 1f));
                    if (l_Avatar.LeftSaberModel != null)
                        SaberModelProvider.ApplyColor(l_Avatar.LeftSaberModel, l_LeftColor);
                    l_Avatar.LeftTrail?.SetColor(l_LeftColor);
                }

                if (l_Avatar.AppliedRightColor != l_RightColor)
                {
                    l_Avatar.AppliedRightColor = l_RightColor;
                    SetBladeMatColor(l_Avatar.RightBladeMat, l_RightColor);
                    SetMatColor(l_Avatar.RightCollarMat, new Color(l_RightColor.r * 1.25f, l_RightColor.g * 1.25f, l_RightColor.b * 1.25f, 1f));
                    if (l_Avatar.RightSaberModel != null)
                        SaberModelProvider.ApplyColor(l_Avatar.RightSaberModel, l_RightColor);
                    l_Avatar.RightTrail?.SetColor(l_RightColor);
                }

                string l_Sig = l_Member.AvatarSkinSignature;
                bool l_SkinChanged = l_Avatar.AppliedSkinSignature != l_Sig
                    && (!string.IsNullOrEmpty(l_Sig) || l_Avatar.AppliedSkinSignature == null);

                if (l_SkinChanged)
                {
                    l_Avatar.AppliedSkinSignature = l_Sig;
                    if (l_Avatar.BeatVisual != null)
                    {
                        try
                        {
                            l_Avatar.BeatVisual.UpdateAvatarVisual(l_Member.AvatarSkin.ToAvatarData());
                            l_Avatar.BeatVisual.SetLightColor(l_Avatar.AppliedLightColor == Color.clear ? s_LightActiveColor : l_Avatar.AppliedLightColor);
                            if (l_Avatar.IsHeadHiddenCloseUp)
                                SetHeadRenderersVisible(l_Avatar, false);
                        }
                        catch { }
                    }
                    else
                    {
                        l_Avatar.BaseHeadColor = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.headTopPrimaryColor, l_Avatar.BaseHeadColor);
                        l_Avatar.BaseVisorColor = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.glassesColor, l_Avatar.BaseVisorColor);
                        l_Avatar.BaseTorsoColor = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.clothesPrimaryColor, l_Avatar.BaseTorsoColor);
                        l_Avatar.BaseHandColor = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.handsColor, l_Avatar.BaseHandColor);

                        Color l_Tint = l_Avatar.AppliedLightColor == Color.clear ? s_LightActiveColor : l_Avatar.AppliedLightColor;
                        l_Avatar.AppliedLightColor = Color.clear; // Force reapply tinted base colors
                        ApplyAvatarLightColor(l_Avatar, l_Tint);
                    }
                }
            }
        }

        // =====================================================================
        // Pooled 3D Floating Popups (MISS / FC milestones / FAIL)
        // =====================================================================

        private void EnsurePopupPool()
        {
            if (m_PopupPoolBuilt || m_PumpObject == null)
                return;

            EnsureTekoFontAndOutlineMaterial();

            m_PopupPoolRoot = new GameObject("BSPlus_SteamMultiplayer_PopupPool");
            m_PopupPoolRoot.transform.SetParent(m_PumpObject.transform, false);

            for (int l_I = 0; l_I < PopupPoolSize; ++l_I)
            {
                var l_Obj = new GameObject($"Popup_{l_I}");
                l_Obj.transform.SetParent(m_PopupPoolRoot.transform, false);
                l_Obj.layer = LayerUI;

                var l_TMP = l_Obj.AddComponent<TextMeshPro>();
                if (m_TekoFont != null)
                    l_TMP.font = m_TekoFont;
                if (m_OutlinedFontMaterial != null)
                    l_TMP.fontSharedMaterial = m_OutlinedFontMaterial;

                l_TMP.fontSize = 3.2f;
                l_TMP.fontStyle = FontStyles.Bold;
                l_TMP.alignment = TextAlignmentOptions.Center;
                l_TMP.textWrappingMode = TextWrappingModes.NoWrap;
                l_TMP.overflowMode = TextOverflowModes.Overflow;
                l_TMP.richText = false;
                if (l_TMP.rectTransform != null)
                    l_TMP.rectTransform.sizeDelta = new Vector2(3.6f, 0.9f);

                l_Obj.SetActive(false);

                m_PopupPool[l_I] = new PopupSlot
                {
                    Obj = l_Obj,
                    Tmp = l_TMP,
                    Active = false
                };
            }

            m_PopupPoolBuilt = true;
        }

        private void DeactivateAllPopups()
        {
            for (int l_I = 0; l_I < PopupPoolSize; ++l_I)
            {
                var l_Slot = m_PopupPool[l_I];
                if (l_Slot == null)
                    continue;

                l_Slot.Active = false;
                if (l_Slot.Obj != null && l_Slot.Obj.activeSelf)
                    l_Slot.Obj.SetActive(false);
            }
        }

        private void ClearPendingPopups()
        {
            lock (m_PopupQueueLock)
            {
                m_PendingPopupHead = 0;
                m_PendingPopupCount = 0;
            }
        }

        private static int GetCurrentReachedFcMilestone(LobbyMemberState p_Member)
        {
            if (p_Member == null || p_Member.Failed || !p_Member.FullCombo || p_Member.LiveMisses > 0)
                return 0;

            int l_Reached = 0;
            for (int l_I = 0; l_I < s_FcMilestones.Length; ++l_I)
            {
                if (p_Member.LiveCombo >= s_FcMilestones[l_I])
                    l_Reached = s_FcMilestones[l_I];
                else
                    break;
            }
            return l_Reached;
        }

        private static void InitPopupBaseline(RemoteAvatar p_Avatar, LobbyMemberState p_Member)
        {
            if (p_Avatar == null || p_Member == null)
                return;

            p_Avatar.HasPopupBaseline = true;
            p_Avatar.LastPopupFailed = p_Member.Failed;
            p_Avatar.LastFcMilestone = GetCurrentReachedFcMilestone(p_Member);
        }

        private void EnqueuePendingPopup(in PendingPopup p_Item)
        {
            lock (m_PopupQueueLock)
            {
                if (m_PendingPopupCount >= PendingPopupQueueSize)
                {
                    m_PendingPopupHead = (m_PendingPopupHead + 1) % PendingPopupQueueSize;
                    m_PendingPopupCount--;
                }

                int l_Tail = (m_PendingPopupHead + m_PendingPopupCount) % PendingPopupQueueSize;
                m_PendingPopups[l_Tail] = p_Item;
                m_PendingPopupCount++;
            }
        }

        private void HandleRemotePlayerScoreUpdated(LobbyMemberState p_Member, int p_MissDelta)
        {
            m_TagsDirty = true;

            if (p_Member == null || !SMConfig.Instance.ShowAvatarPopups)
                return;

            if (Core.GameLifecycle.ActiveScene != Core.GameScene.Playing)
                return;

            ulong l_SteamId = p_Member.SteamId.m_SteamID;
            if (!m_Avatars.TryGetValue(l_SteamId, out var l_Avatar) || l_Avatar == null)
                return;

            // Reset match-local tracking if a fresh song started at 0
            if (p_Member.LiveScore == 0 && p_Member.LiveCombo == 0 && !p_Member.Failed && p_Member.LiveMisses == 0)
            {
                l_Avatar.LastFcMilestone = 0;
                l_Avatar.LastPopupFailed = false;
                l_Avatar.HasPopupBaseline = true;
                return;
            }

            if (!l_Avatar.HasPopupBaseline)
            {
                InitPopupBaseline(l_Avatar, p_Member);
                if (!p_Member.Failed && p_MissDelta <= 0)
                    return;
            }

            // 1. Newly Failed -> FAIL popup (crimson)
            if (p_Member.Failed && !l_Avatar.LastPopupFailed)
            {
                l_Avatar.LastPopupFailed = true;
                EnqueuePendingPopup(new PendingPopup
                {
                    SteamId = l_SteamId,
                    Text = "FAIL",
                    Color = s_PopupFailColor,
                    Duration = 1.15f,
                    RiseDistance = 0.72f,
                    BaseScale = 1.20f,
                    FlashPodium = true,
                    FlashColor = s_PodiumFailedColor,
                    FlashDuration = 0.60f
                });
                return;
            }

            // 2. Miss delta > 0 -> MISS popup (red)
            if (p_MissDelta > 0 && !p_Member.Failed)
            {
                EnqueuePendingPopup(new PendingPopup
                {
                    SteamId = l_SteamId,
                    Text = "MISS",
                    Color = s_PopupMissColor,
                    Duration = 0.88f,
                    RiseDistance = 0.58f,
                    BaseScale = 1.00f,
                    FlashPodium = true,
                    FlashColor = s_PodiumFailedColor,
                    FlashDuration = 0.35f
                });
                return;
            }

            // 3. 0-miss FullCombo crossing 100 / 250 / 500 / 1000+ combo milestones -> FC popup
            if (!p_Member.Failed && p_Member.FullCombo && p_Member.LiveMisses == 0)
            {
                int l_CrossedIdx = -1;
                for (int l_I = 0; l_I < s_FcMilestones.Length; ++l_I)
                {
                    if (p_Member.LiveCombo >= s_FcMilestones[l_I] && l_Avatar.LastFcMilestone < s_FcMilestones[l_I])
                        l_CrossedIdx = l_I;
                }

                if (l_CrossedIdx >= 0)
                {
                    l_Avatar.LastFcMilestone = s_FcMilestones[l_CrossedIdx];
                    Color l_FcColor = s_FcMilestoneColors[l_CrossedIdx];
                    EnqueuePendingPopup(new PendingPopup
                    {
                        SteamId = l_SteamId,
                        Text = s_FcMilestoneLabels[l_CrossedIdx],
                        Color = l_FcColor,
                        Duration = 1.15f,
                        RiseDistance = 0.72f,
                        BaseScale = 1.15f,
                        FlashPodium = true,
                        FlashColor = l_FcColor,
                        FlashDuration = 0.45f
                    });
                }
            }
        }

        private void DrainPendingPopups(float p_Now)
        {
            while (true)
            {
                PendingPopup l_Item;
                lock (m_PopupQueueLock)
                {
                    if (m_PendingPopupCount <= 0)
                        return;

                    l_Item = m_PendingPopups[m_PendingPopupHead];
                    m_PendingPopupHead = (m_PendingPopupHead + 1) % PendingPopupQueueSize;
                    m_PendingPopupCount--;
                }

                if (!SMConfig.Instance.ShowAvatarPopups || Core.GameLifecycle.ActiveScene != Core.GameScene.Playing)
                    continue;

                if (!m_Avatars.TryGetValue(l_Item.SteamId, out var l_Avatar) || l_Avatar == null || l_Avatar.VisualHidden || l_Avatar.IsTrackingOnly)
                    continue;

                if (l_Item.FlashPodium && l_Avatar.PodiumRingMat != null)
                {
                    l_Avatar.PodiumFlashColor = l_Item.FlashColor;
                    l_Avatar.PodiumFlashDuration = l_Item.FlashDuration;
                    l_Avatar.PodiumFlashUntil = p_Now + l_Item.FlashDuration;
                }

                // Do not pop giant text directly into spectator camera if head is hidden close-up
                if (l_Avatar.IsSpectated && l_Avatar.IsHeadHiddenCloseUp)
                    continue;

                EnsurePopupPool();
                if (!m_PopupPoolBuilt || l_Avatar.Head == null)
                    continue;

                SpawnPopupFromPool(l_Avatar, in l_Item);
            }
        }

        private void SpawnPopupFromPool(RemoteAvatar p_Avatar, in PendingPopup p_Item)
        {
            PopupSlot l_BestSlot = null;
            float l_MaxProgress = -1f;

            for (int l_I = 0; l_I < PopupPoolSize; ++l_I)
            {
                var l_Slot = m_PopupPool[l_I];
                if (l_Slot == null)
                    continue;

                if (!l_Slot.Active)
                {
                    l_BestSlot = l_Slot;
                    break;
                }

                float l_Prog = l_Slot.Duration > 0.001f ? l_Slot.Elapsed / l_Slot.Duration : 1f;
                if (l_Prog > l_MaxProgress)
                {
                    l_MaxProgress = l_Prog;
                    l_BestSlot = l_Slot;
                }
            }

            if (l_BestSlot == null || l_BestSlot.Obj == null || l_BestSlot.Tmp == null)
                return;

            // Deterministic small lateral stagger so rapid events don't stack on identical pixels
            int l_Lane = (m_PopupStaggerCounter++) % 3;
            float l_Lateral = l_Lane == 0 ? 0f : (l_Lane == 1 ? -0.18f : 0.18f);

            Vector3 l_HeadWorld = p_Avatar.Head.position;
            Vector3 l_Right = p_Avatar.Root != null ? p_Avatar.Root.transform.right : Vector3.right;

            l_BestSlot.Active = true;
            l_BestSlot.Elapsed = 0f;
            l_BestSlot.Duration = p_Item.Duration;
            l_BestSlot.RiseDistance = p_Item.RiseDistance;
            l_BestSlot.BaseColor = p_Item.Color;
            l_BestSlot.BaseScale = p_Item.BaseScale;
            l_BestSlot.StartPos = l_HeadWorld + Vector3.up * 0.42f + l_Right * l_Lateral;

            l_BestSlot.Tmp.text = p_Item.Text;
            l_BestSlot.Tmp.color = p_Item.Color;
            l_BestSlot.Obj.transform.position = l_BestSlot.StartPos;
            l_BestSlot.Obj.transform.localScale = Vector3.one * (p_Item.BaseScale * 0.7f);
            if (!l_BestSlot.Obj.activeSelf)
                l_BestSlot.Obj.SetActive(true);
        }

        private void UpdateActivePopups(float p_Dt, Vector3 p_ViewerPos)
        {
            if (!m_PopupPoolBuilt)
                return;

            for (int l_I = 0; l_I < PopupPoolSize; ++l_I)
            {
                var l_Slot = m_PopupPool[l_I];
                if (l_Slot == null || !l_Slot.Active)
                    continue;

                l_Slot.Elapsed += p_Dt;
                if (l_Slot.Elapsed >= l_Slot.Duration)
                {
                    l_Slot.Active = false;
                    if (l_Slot.Obj != null && l_Slot.Obj.activeSelf)
                        l_Slot.Obj.SetActive(false);
                    continue;
                }

                float l_P = l_Slot.Elapsed / l_Slot.Duration;
                float l_EaseOut = 1f - (1f - l_P) * (1f - l_P);
                Vector3 l_Pos = l_Slot.StartPos + Vector3.up * (l_Slot.RiseDistance * l_EaseOut);
                l_Slot.Obj.transform.position = l_Pos;

                // Distance-scaled punch-in animation
                Vector3 l_Dir = l_Pos - p_ViewerPos;
                float l_Dist = l_Dir.magnitude;
                float l_DistScale = Mathf.Clamp(l_Dist * 0.19f, 0.70f, 1.55f);
                float l_Punch = l_P < 0.16f
                    ? Mathf.Lerp(0.65f, 1.18f, l_P / 0.16f)
                    : Mathf.Lerp(1.18f, 0.96f, (l_P - 0.16f) / 0.84f);
                float l_Scale = l_Slot.BaseScale * l_DistScale * l_Punch;
                l_Slot.Obj.transform.localScale = new Vector3(l_Scale, l_Scale, l_Scale);

                // Smooth fade-out over final 40% of lifetime
                float l_Alpha = l_P < 0.60f ? 1f : Mathf.Clamp01(1f - (l_P - 0.60f) / 0.40f);
                l_Slot.Tmp.color = new Color(l_Slot.BaseColor.r, l_Slot.BaseColor.g, l_Slot.BaseColor.b, l_Alpha);

                if (l_Dist > 0.01f)
                    l_Slot.Obj.transform.rotation = Quaternion.LookRotation(l_Dir, Vector3.up);
            }
        }

        // =====================================================================
        // Pose Reception, Velocity Lead & Frame-Rate-Independent Smoothing
        // =====================================================================

        private static bool IsFinite(float p_V)
            => !float.IsNaN(p_V) && !float.IsInfinity(p_V);

        private static bool IsFinite(Vector3 p_V)
            => IsFinite(p_V.x) && IsFinite(p_V.y) && IsFinite(p_V.z);

        private static bool IsValidQuaternion(Quaternion p_Q)
        {
            if (!IsFinite(p_Q.x) || !IsFinite(p_Q.y) || !IsFinite(p_Q.z) || !IsFinite(p_Q.w))
                return false;
            float l_MagSq = p_Q.x * p_Q.x + p_Q.y * p_Q.y + p_Q.z * p_Q.z + p_Q.w * p_Q.w;
            return l_MagSq > 0.0001f && l_MagSq < 100f;
        }

        private static void ComputeAngularVelocity(Quaternion p_PrevRot, Quaternion p_NewRot, float p_PacketDt, float p_MaxDegPerSec, out Vector3 p_Axis, out float p_SpeedDeg)
        {
            Quaternion l_Delta = p_NewRot * Quaternion.Inverse(p_PrevRot);
            l_Delta.ToAngleAxis(out float l_Angle, out Vector3 l_Axis);

            if (l_Angle > 180f)
                l_Angle -= 360f;

            if (IsFinite(l_Axis) && l_Axis.sqrMagnitude > 0.0001f && Mathf.Abs(l_Angle) > 0.1f && Mathf.Abs(l_Angle) < 170f)
            {
                p_Axis = l_Axis.normalized;
                p_SpeedDeg = Mathf.Clamp(l_Angle / p_PacketDt, -p_MaxDegPerSec, p_MaxDegPerSec);
            }
            else
            {
                p_Axis = Vector3.up;
                p_SpeedDeg = 0f;
            }
        }

        private void HandleAvatarPoseReceived(CSteamID p_Sender, AvatarPosePacket p_Pose)
        {
            if (p_Pose == null)
                return;

            ulong l_SenderId = p_Sender.m_SteamID;
            if (!m_IsPlaying && (m_SpectatedSteamId == 0 || m_SpectatedSteamId != l_SenderId))
                return;

            if (!m_Avatars.TryGetValue(l_SenderId, out var l_Avatar))
                return;

            var l_HP = new Vector3(p_Pose.hx, p_Pose.hy, p_Pose.hz);
            var l_HR = new Quaternion(p_Pose.hrx, p_Pose.hry, p_Pose.hrz, p_Pose.hrw);
            var l_LP = new Vector3(p_Pose.lx, p_Pose.ly, p_Pose.lz);
            var l_LR = new Quaternion(p_Pose.lrx, p_Pose.lry, p_Pose.lrz, p_Pose.lrw);
            var l_RP = new Vector3(p_Pose.rx, p_Pose.ry, p_Pose.rz);
            var l_RR = new Quaternion(p_Pose.rrx, p_Pose.rry, p_Pose.rrz, p_Pose.rrw);

            if (!IsFinite(l_HP) || !IsFinite(l_LP) || !IsFinite(l_RP)
                || !IsValidQuaternion(l_HR) || !IsValidQuaternion(l_LR) || !IsValidQuaternion(l_RR))
            {
                return;
            }

            l_HR = Quaternion.Normalize(l_HR);
            l_LR = Quaternion.Normalize(l_LR);
            l_RR = Quaternion.Normalize(l_RR);

            float l_Now = Time.realtimeSinceStartup;
            bool l_HasSenderTimestamp = p_Pose.t > 0.001f && !float.IsNaN(p_Pose.t) && !float.IsInfinity(p_Pose.t);
            float l_PrevSenderTime = l_Avatar.LastSenderTime;

            if (l_HasSenderTimestamp)
            {
                // Drop out-of-order late UDP packets while still handling peer restarts (jump back >= 2s)
                if (l_Avatar.UsesTimestampedBuffer && l_Avatar.PoseBufferCount > 0)
                {
                    float l_DeltaSender = p_Pose.t - l_Avatar.LastSenderTime;
                    if (l_DeltaSender <= 0f)
                    {
                        if (l_DeltaSender > -2.0f)
                            return;

                        // Peer restarted game clock -> reset jitter buffer cleanly
                        l_Avatar.PoseBufferHead = 0;
                        l_Avatar.PoseBufferCount = 0;
                        l_Avatar.HasClockOffset = false;
                    }
                }

                float l_RawOffset = l_Now - p_Pose.t;
                if (!l_Avatar.HasClockOffset || Mathf.Abs(l_RawOffset - l_Avatar.ClockOffset) > ClockOffsetHardResyncThreshold)
                {
                    l_Avatar.ClockOffset = l_RawOffset;
                    l_Avatar.HasClockOffset = true;
                }
                else
                {
                    l_Avatar.ClockOffset += (l_RawOffset - l_Avatar.ClockOffset) * ClockOffsetSlewRate;
                }

                l_Avatar.PoseBuffer[l_Avatar.PoseBufferHead] = new RemoteAvatar.PoseSample
                {
                    SenderTime = p_Pose.t,
                    LocalRxTime = l_Now,
                    HeadPos = l_HP,
                    HeadRot = l_HR,
                    LeftPos = l_LP,
                    LeftRot = l_LR,
                    RightPos = l_RP,
                    RightRot = l_RR
                };
                l_Avatar.PoseBufferHead = (l_Avatar.PoseBufferHead + 1) % PoseJitterBufferCapacity;
                if (l_Avatar.PoseBufferCount < PoseJitterBufferCapacity)
                    l_Avatar.PoseBufferCount++;

                l_Avatar.LastSenderTime = p_Pose.t;
                l_Avatar.UsesTimestampedBuffer = true;
            }
            else if (l_Avatar.UsesTimestampedBuffer)
            {
                l_Avatar.UsesTimestampedBuffer = false;
                l_Avatar.PoseBufferHead = 0;
                l_Avatar.PoseBufferCount = 0;
                l_Avatar.HasClockOffset = false;
            }

            if (l_Avatar.HasPose)
            {
                float l_PacketDt = (l_HasSenderTimestamp && l_PrevSenderTime > 0f && p_Pose.t > l_PrevSenderTime)
                    ? (p_Pose.t - l_PrevSenderTime)
                    : (l_Now - l_Avatar.LastPoseRxTime);

                if (l_PacketDt >= 0.005f && l_PacketDt <= 0.25f)
                {
                    float l_InvDt = 1f / l_PacketDt;
                    l_Avatar.HeadVel = Vector3.ClampMagnitude((l_HP - l_Avatar.TargetHeadPos) * l_InvDt, MaxHeadSpeedMps);
                    l_Avatar.LeftVel = Vector3.ClampMagnitude((l_LP - l_Avatar.TargetLeftPos) * l_InvDt, MaxHandSpeedMps);
                    l_Avatar.RightVel = Vector3.ClampMagnitude((l_RP - l_Avatar.TargetRightPos) * l_InvDt, MaxHandSpeedMps);

                    ComputeAngularVelocity(l_Avatar.TargetHeadRot, l_HR, l_PacketDt, MaxHeadAngSpeedDeg, out l_Avatar.HeadAngAxis, out l_Avatar.HeadAngSpeedDeg);
                    ComputeAngularVelocity(l_Avatar.TargetLeftRot, l_LR, l_PacketDt, MaxHandAngSpeedDeg, out l_Avatar.LeftAngAxis, out l_Avatar.LeftAngSpeedDeg);
                    ComputeAngularVelocity(l_Avatar.TargetRightRot, l_RR, l_PacketDt, MaxHandAngSpeedDeg, out l_Avatar.RightAngAxis, out l_Avatar.RightAngSpeedDeg);
                }
                else
                {
                    l_Avatar.HeadVel = Vector3.zero;
                    l_Avatar.LeftVel = Vector3.zero;
                    l_Avatar.RightVel = Vector3.zero;
                    l_Avatar.HeadAngSpeedDeg = 0f;
                    l_Avatar.LeftAngSpeedDeg = 0f;
                    l_Avatar.RightAngSpeedDeg = 0f;
                }
            }

            l_Avatar.TargetHeadPos = l_HP;
            l_Avatar.TargetHeadRot = l_HR;
            l_Avatar.TargetLeftPos = l_LP;
            l_Avatar.TargetLeftRot = l_LR;
            l_Avatar.TargetRightPos = l_RP;
            l_Avatar.TargetRightRot = l_RR;
            l_Avatar.LastPoseRxTime = l_Now;

            if (!l_Avatar.HasPose)
            {
                l_Avatar.HasPose = true;
                l_Avatar.NeedsSnapPose = true;

                if (!l_Avatar.IsTrackingOnly && !l_Avatar.VisualHidden && !l_Avatar.IsSpectated)
                {
                    bool l_IsMenu = Core.GameLifecycle.ActiveScene == Core.GameScene.Menu;
                    bool l_ShowTrail = !(l_IsMenu && !SMConfig.Instance.ShowSabersInMenu);
                    if (l_Avatar.LeftTrail != null)
                    {
                        l_Avatar.LeftTrail.Clear();
                        l_Avatar.LeftTrail.SetEmitting(l_ShowTrail);
                    }
                    if (l_Avatar.RightTrail != null)
                    {
                        l_Avatar.RightTrail.Clear();
                        l_Avatar.RightTrail.SetEmitting(l_ShowTrail);
                    }
                }
            }
        }

        private static Quaternion PredictRotation(Quaternion p_BaseRot, Vector3 p_Axis, float p_AngSpeedDeg, float p_LeadSeconds)
        {
            if (p_LeadSeconds <= 0.0001f || Mathf.Abs(p_AngSpeedDeg) < 0.5f)
                return p_BaseRot;

            float l_DeltaDeg = Mathf.Clamp(p_AngSpeedDeg * p_LeadSeconds, -32f, 32f);
            return Quaternion.AngleAxis(l_DeltaDeg, p_Axis) * p_BaseRot;
        }

        private static void StepAvatarPose(RemoteAvatar p_Avatar, float p_Dt, float p_Now)
        {
            if (p_Avatar == null || !p_Avatar.HasPose || p_Avatar.Head == null || p_Avatar.LeftHand == null || p_Avatar.RightHand == null)
                return;

            int l_Frame = Time.frameCount;
            if (p_Avatar.LastPoseFrame == l_Frame)
                return;
            p_Avatar.LastPoseFrame = l_Frame;

            bool l_Snap = p_Avatar.NeedsSnapPose;
            p_Avatar.NeedsSnapPose = false;

            Vector3 l_HP;
            Quaternion l_HR;
            Vector3 l_LP;
            Quaternion l_LR;
            Vector3 l_RP;
            Quaternion l_RR;

            if (l_Snap)
            {
                l_HP = p_Avatar.TargetHeadPos;
                l_HR = p_Avatar.TargetHeadRot;
                l_LP = p_Avatar.TargetLeftPos;
                l_LR = p_Avatar.TargetLeftRot;
                l_RP = p_Avatar.TargetRightPos;
                l_RR = p_Avatar.TargetRightRot;
            }
            else if (p_Avatar.UsesTimestampedBuffer && p_Avatar.HasClockOffset && p_Avatar.PoseBufferCount >= 2)
            {
                // Timestamped jitter-buffer playback (50ms when spectated at 60 Hz, 75ms for side avatars)
                float l_BufferDelay = p_Avatar.IsSpectated ? SpectatorPoseDelaySeconds : PoseJitterBufferDelay;
                float l_RenderSenderTime = (p_Now - p_Avatar.ClockOffset) - l_BufferDelay;
                int l_Count = p_Avatar.PoseBufferCount;
                int l_OldestIdx = (p_Avatar.PoseBufferHead - l_Count + PoseJitterBufferCapacity) % PoseJitterBufferCapacity;
                int l_NewestIdx = (p_Avatar.PoseBufferHead - 1 + PoseJitterBufferCapacity) % PoseJitterBufferCapacity;

                ref var l_Oldest = ref p_Avatar.PoseBuffer[l_OldestIdx];
                ref var l_Newest = ref p_Avatar.PoseBuffer[l_NewestIdx];

                Vector3 l_SampleHP, l_SampleLP, l_SampleRP;
                Quaternion l_SampleHR, l_SampleLR, l_SampleRR;

                if (l_RenderSenderTime <= l_Oldest.SenderTime)
                {
                    l_SampleHP = l_Oldest.HeadPos;  l_SampleHR = l_Oldest.HeadRot;
                    l_SampleLP = l_Oldest.LeftPos;  l_SampleLR = l_Oldest.LeftRot;
                    l_SampleRP = l_Oldest.RightPos; l_SampleRR = l_Oldest.RightRot;
                }
                else if (l_RenderSenderTime >= l_Newest.SenderTime)
                {
                    // Brief packet gap: softly extrapolate up to MaxVelocityLeadSeconds, decaying smoothly to zero
                    float l_Overrun = l_RenderSenderTime - l_Newest.SenderTime;
                    float l_Lead = Mathf.Min(l_Overrun, MaxVelocityLeadSeconds)
                        * (1f - Mathf.Clamp01(l_Overrun / (VelocityLeadDecaySeconds + 0.04f)));

                    l_SampleHP = l_Newest.HeadPos + Vector3.ClampMagnitude(p_Avatar.HeadVel * l_Lead, MaxHeadLeadOffset);
                    l_SampleLP = l_Newest.LeftPos + Vector3.ClampMagnitude(p_Avatar.LeftVel * l_Lead, MaxHandLeadOffset);
                    l_SampleRP = l_Newest.RightPos + Vector3.ClampMagnitude(p_Avatar.RightVel * l_Lead, MaxHandLeadOffset);

                    l_SampleHR = PredictRotation(l_Newest.HeadRot, p_Avatar.HeadAngAxis, p_Avatar.HeadAngSpeedDeg, l_Lead);
                    l_SampleLR = PredictRotation(l_Newest.LeftRot, p_Avatar.LeftAngAxis, p_Avatar.LeftAngSpeedDeg, l_Lead);
                    l_SampleRR = PredictRotation(l_Newest.RightRot, p_Avatar.RightAngAxis, p_Avatar.RightAngSpeedDeg, l_Lead);
                }
                else
                {
                    // Find bracketing pair (A.SenderTime <= l_RenderSenderTime <= B.SenderTime)
                    int l_IdxA = l_OldestIdx;
                    int l_IdxB = l_NewestIdx;
                    for (int l_I = 0; l_I < l_Count - 1; ++l_I)
                    {
                        int l_Cur = (l_OldestIdx + l_I) % PoseJitterBufferCapacity;
                        int l_Nxt = (l_Cur + 1) % PoseJitterBufferCapacity;
                        if (p_Avatar.PoseBuffer[l_Nxt].SenderTime >= l_RenderSenderTime)
                        {
                            l_IdxA = l_Cur;
                            l_IdxB = l_Nxt;
                            break;
                        }
                    }

                    ref var l_A = ref p_Avatar.PoseBuffer[l_IdxA];
                    ref var l_B = ref p_Avatar.PoseBuffer[l_IdxB];
                    float l_Span = l_B.SenderTime - l_A.SenderTime;
                    float l_T = l_Span > 0.0001f ? Mathf.Clamp01((l_RenderSenderTime - l_A.SenderTime) / l_Span) : 1f;

                    l_SampleHP = Vector3.Lerp(l_A.HeadPos, l_B.HeadPos, l_T);
                    l_SampleHR = Quaternion.Slerp(l_A.HeadRot, l_B.HeadRot, l_T);
                    l_SampleLP = Vector3.Lerp(l_A.LeftPos, l_B.LeftPos, l_T);
                    l_SampleLR = Quaternion.Slerp(l_A.LeftRot, l_B.LeftRot, l_T);
                    l_SampleRP = Vector3.Lerp(l_A.RightPos, l_B.RightPos, l_T);
                    l_SampleRR = Quaternion.Slerp(l_A.RightRot, l_B.RightRot, l_T);
                }

                float l_Alpha = 1f - Mathf.Exp(-PoseJitterSmoothRate * p_Dt);
                l_HP = Vector3.Lerp(p_Avatar.Head.localPosition, l_SampleHP, l_Alpha);
                l_HR = Quaternion.Slerp(p_Avatar.Head.localRotation, l_SampleHR, l_Alpha);
                if (p_Avatar.IsSpectated)
                {
                    // Use exact interpolated 60 Hz hand keyframes with zero extra low-pass lag so fast 7+ NPS swings cut cleanly
                    l_LP = l_SampleLP;
                    l_LR = l_SampleLR;
                    l_RP = l_SampleRP;
                    l_RR = l_SampleRR;
                }
                else
                {
                    l_LP = Vector3.Lerp(p_Avatar.LeftHand.localPosition, l_SampleLP, l_Alpha);
                    l_LR = Quaternion.Slerp(p_Avatar.LeftHand.localRotation, l_SampleLR, l_Alpha);
                    l_RP = Vector3.Lerp(p_Avatar.RightHand.localPosition, l_SampleRP, l_Alpha);
                    l_RR = Quaternion.Slerp(p_Avatar.RightHand.localRotation, l_SampleRR, l_Alpha);
                }
            }
            else
            {
                // Legacy 85B peer or first sample: clamped 25ms velocity lead + exponential smoothing
                float l_Age = Mathf.Max(0f, p_Now - p_Avatar.LastPoseRxTime);
                float l_Lead = MaxVelocityLeadSeconds * (1f - Mathf.Clamp01(l_Age / VelocityLeadDecaySeconds));

                Vector3 l_PredHP = p_Avatar.TargetHeadPos + Vector3.ClampMagnitude(p_Avatar.HeadVel * l_Lead, MaxHeadLeadOffset);
                Vector3 l_PredLP = p_Avatar.TargetLeftPos + Vector3.ClampMagnitude(p_Avatar.LeftVel * l_Lead, MaxHandLeadOffset);
                Vector3 l_PredRP = p_Avatar.TargetRightPos + Vector3.ClampMagnitude(p_Avatar.RightVel * l_Lead, MaxHandLeadOffset);

                Quaternion l_PredHR = PredictRotation(p_Avatar.TargetHeadRot, p_Avatar.HeadAngAxis, p_Avatar.HeadAngSpeedDeg, l_Lead);
                Quaternion l_PredLR = PredictRotation(p_Avatar.TargetLeftRot, p_Avatar.LeftAngAxis, p_Avatar.LeftAngSpeedDeg, l_Lead);
                Quaternion l_PredRR = PredictRotation(p_Avatar.TargetRightRot, p_Avatar.RightAngAxis, p_Avatar.RightAngSpeedDeg, l_Lead);

                // FPS-independent exponential smoothing
                float l_Alpha = 1f - Mathf.Exp(-PoseSmoothRate * p_Dt);

                l_HP = Vector3.Lerp(p_Avatar.Head.localPosition, l_PredHP, l_Alpha);
                l_HR = Quaternion.Slerp(p_Avatar.Head.localRotation, l_PredHR, l_Alpha);
                l_LP = Vector3.Lerp(p_Avatar.LeftHand.localPosition, l_PredLP, l_Alpha);
                l_LR = Quaternion.Slerp(p_Avatar.LeftHand.localRotation, l_PredLR, l_Alpha);
                l_RP = Vector3.Lerp(p_Avatar.RightHand.localPosition, l_PredRP, l_Alpha);
                l_RR = Quaternion.Slerp(p_Avatar.RightHand.localRotation, l_PredRR, l_Alpha);
            }

            p_Avatar.Head.SetLocalPositionAndRotation(l_HP, l_HR);
            p_Avatar.LeftHand.SetLocalPositionAndRotation(l_LP, l_LR);
            p_Avatar.RightHand.SetLocalPositionAndRotation(l_RP, l_RR);

            if (p_Avatar.Torso != null)
            {
                Vector3 l_TorsoPos;
                if (p_Avatar.HeadBodyOffset != null)
                    l_TorsoPos = l_HP + (l_HR * p_Avatar.HeadBodyOffset.headNeckOffset) + Vector3.down * p_Avatar.HeadBodyOffset.verticalOffset;
                else
                    l_TorsoPos = new Vector3(l_HP.x, Mathf.Max(0.6f, l_HP.y - 0.48f), l_HP.z);

                p_Avatar.Torso.SetLocalPositionAndRotation(l_TorsoPos, Quaternion.Euler(0f, l_HR.eulerAngles.y, 0f));
            }

            if (p_Avatar.NameTagRoot != null && !p_Avatar.VisualHidden && !p_Avatar.IsSpectated)
                p_Avatar.NameTagRoot.transform.localPosition = new Vector3(l_HP.x, l_HP.y + 0.82f, l_HP.z);
        }

        private static void SetHeadRenderersVisible(RemoteAvatar p_Avatar, bool p_Visible)
        {
            if (p_Avatar == null)
                return;

            p_Avatar.IsHeadHiddenCloseUp = !p_Visible;
            var l_Renderers = p_Avatar.HeadRenderers;
            if (l_Renderers != null)
            {
                for (int l_I = 0; l_I < l_Renderers.Length; ++l_I)
                {
                    if (l_Renderers[l_I] != null)
                        l_Renderers[l_I].enabled = p_Visible;
                }
            }

            if (!p_Visible && p_Avatar.CrownRoot != null && p_Avatar.CrownRoot.activeSelf)
                p_Avatar.CrownRoot.SetActive(false);
        }

        private void RefreshSceneReferencesIfNeeded(Core.GameScene p_Scene, float p_Now)
        {
            if (p_Now < m_NextSceneRefLookupTime)
                return;

            bool l_NeedLookup = false;
            if (p_Scene == Core.GameScene.Playing)
                l_NeedLookup = m_PlayerTransforms == null || !m_PlayerTransforms;
            else if (p_Scene == Core.GameScene.Menu)
                l_NeedLookup = m_MenuLeftHand == null || !m_MenuLeftHand.isActiveAndEnabled
                    || m_MenuRightHand == null || !m_MenuRightHand.isActiveAndEnabled
                    || m_MenuCenterAdjust == null || !m_MenuCenterAdjust;

            if (m_CachedMainCamera == null || !m_CachedMainCamera || !m_CachedMainCamera.isActiveAndEnabled)
                l_NeedLookup = true;

            if (!l_NeedLookup)
                return;

            m_NextSceneRefLookupTime = p_Now + 0.5f;

            if (m_CachedMainCamera == null || !m_CachedMainCamera || !m_CachedMainCamera.isActiveAndEnabled)
                m_CachedMainCamera = Camera.main;

            if (p_Scene == Core.GameScene.Playing)
            {
                if (m_PlayerTransforms == null || !m_PlayerTransforms)
                {
                    var l_Found = Resources.FindObjectsOfTypeAll<PlayerTransforms>();
                    for (int l_I = 0; l_I < l_Found.Length; ++l_I)
                    {
                        if (l_Found[l_I] != null && l_Found[l_I].gameObject.activeInHierarchy)
                        {
                            m_PlayerTransforms = l_Found[l_I];
                            break;
                        }
                    }
                    if (m_PlayerTransforms == null && l_Found.Length > 0)
                        m_PlayerTransforms = l_Found[0];
                }
            }
            else if (p_Scene == Core.GameScene.Menu)
            {
                if (m_MenuLeftHand == null || !m_MenuLeftHand.isActiveAndEnabled
                    || m_MenuRightHand == null || !m_MenuRightHand.isActiveAndEnabled)
                {
                    var l_Controllers = Resources.FindObjectsOfTypeAll<VRController>();
                    for (int l_I = 0; l_I < l_Controllers.Length; ++l_I)
                    {
                        var l_Ctrl = l_Controllers[l_I];
                        if (l_Ctrl == null || !l_Ctrl.isActiveAndEnabled)
                            continue;
                        if (l_Ctrl.node == UnityEngine.XR.XRNode.LeftHand)
                            m_MenuLeftHand = l_Ctrl;
                        else if (l_Ctrl.node == UnityEngine.XR.XRNode.RightHand)
                            m_MenuRightHand = l_Ctrl;
                    }
                }

                if (m_MenuCenterAdjust == null || !m_MenuCenterAdjust)
                {
                    var l_Adjusts = Resources.FindObjectsOfTypeAll<VRCenterAdjust>();
                    for (int l_I = 0; l_I < l_Adjusts.Length; ++l_I)
                    {
                        if (l_Adjusts[l_I] != null && l_Adjusts[l_I].gameObject.activeInHierarchy)
                        {
                            m_MenuCenterAdjust = l_Adjusts[l_I];
                            break;
                        }
                    }
                }
            }
        }

        private void SendLocalPose(Vector3 p_HP, Quaternion p_HR, Vector3 p_LP, Quaternion p_LR, Vector3 p_RP, Quaternion p_RR)
        {
            m_SendPoseScratch.hx = p_HP.x; m_SendPoseScratch.hy = p_HP.y; m_SendPoseScratch.hz = p_HP.z;
            m_SendPoseScratch.hrx = p_HR.x; m_SendPoseScratch.hry = p_HR.y; m_SendPoseScratch.hrz = p_HR.z; m_SendPoseScratch.hrw = p_HR.w;
            m_SendPoseScratch.lx = p_LP.x; m_SendPoseScratch.ly = p_LP.y; m_SendPoseScratch.lz = p_LP.z;
            m_SendPoseScratch.lrx = p_LR.x; m_SendPoseScratch.lry = p_LR.y; m_SendPoseScratch.lrz = p_LR.z; m_SendPoseScratch.lrw = p_LR.w;
            m_SendPoseScratch.rx = p_RP.x; m_SendPoseScratch.ry = p_RP.y; m_SendPoseScratch.rz = p_RP.z;
            m_SendPoseScratch.rrx = p_RR.x; m_SendPoseScratch.rry = p_RR.y; m_SendPoseScratch.rrz = p_RR.z; m_SendPoseScratch.rrw = p_RR.w;
            m_SendPoseScratch.t = Time.realtimeSinceStartup;
            m_LobbyManager.SendAvatarPose(m_SendPoseScratch);
        }

        private void OnUpdate()
        {
            if (!m_IsPlaying)
                return;

            var l_Scene = Core.GameLifecycle.ActiveScene;
            bool l_IsMenu = l_Scene == Core.GameScene.Menu;
            if (l_IsMenu && !m_MenuLobbyVisible)
                return;

            float l_Now = Time.realtimeSinceStartup;
            float l_Dt = Mathf.Clamp(Time.deltaTime, 0.0001f, 0.1f);

            RefreshSceneReferencesIfNeeded(l_Scene, l_Now);

            // 1. Send local pose at 60 Hz during gameplay (30 Hz in menu)
            float l_SendInterval = l_IsMenu ? MenuSendInterval : GameplaySendInterval;
            if (!SuppressLocalPoseSend && l_Now - m_LastSendTime >= l_SendInterval)
            {
                if (!l_IsMenu && m_PlayerTransforms != null && m_PlayerTransforms)
                {
                    m_LastSendTime = l_Now;
                    SendLocalPose(
                        m_PlayerTransforms.headPseudoLocalPos, m_PlayerTransforms.headPseudoLocalRot,
                        m_PlayerTransforms.leftHandPseudoLocalPos, m_PlayerTransforms.leftHandPseudoLocalRot,
                        m_PlayerTransforms.rightHandPseudoLocalPos, m_PlayerTransforms.rightHandPseudoLocalRot
                    );
                }
                else if (l_IsMenu && m_CachedMainCamera != null && m_CachedMainCamera)
                {
                    m_LastSendTime = l_Now;
                    var l_HP = m_CachedMainCamera.transform.position;
                    var l_HR = m_CachedMainCamera.transform.rotation;
                    var l_LP = (m_MenuLeftHand != null && m_MenuLeftHand) ? m_MenuLeftHand.position : l_HP + new Vector3(-0.25f, -0.5f, 0.3f);
                    var l_LR = (m_MenuLeftHand != null && m_MenuLeftHand) ? m_MenuLeftHand.rotation : Quaternion.identity;
                    var l_RP = (m_MenuRightHand != null && m_MenuRightHand) ? m_MenuRightHand.position : l_HP + new Vector3(0.25f, -0.5f, 0.3f);
                    var l_RR = (m_MenuRightHand != null && m_MenuRightHand) ? m_MenuRightHand.rotation : Quaternion.identity;

                    // Convert Menu poses into VRCenterAdjust-local space so room offsets/rotations never misalign friends
                    if (m_MenuCenterAdjust != null && m_MenuCenterAdjust)
                    {
                        Transform l_CenterT = m_MenuCenterAdjust.transform;
                        Quaternion l_InvRot = Quaternion.Inverse(l_CenterT.rotation);
                        l_HP = l_CenterT.InverseTransformPoint(l_HP);
                        l_HR = l_InvRot * l_HR;
                        l_LP = l_CenterT.InverseTransformPoint(l_LP);
                        l_LR = l_InvRot * l_LR;
                        l_RP = l_CenterT.InverseTransformPoint(l_RP);
                        l_RR = l_InvRot * l_RR;
                    }

                    SendLocalPose(l_HP, l_HR, l_LP, l_LR, l_RP, l_RR);
                }
            }

            // 2. Throttled 10 Hz dirty-checked NameTag, Podium, Crown & BeatAvatar LightColor refresh
            if (m_TagsDirty && l_Now - m_LastTagRefreshTime >= TagRefreshInterval)
            {
                m_TagsDirty = false;
                m_LastTagRefreshTime = l_Now;
                if (m_Avatars.Count > 0)
                    ApplyAvatarStateAndSkinsImmediate(m_LobbyManager.GetMembersSnapshot(), false);
            }

            // 3. Drain queued 3D popups from OnRemotePlayerScoreUpdated
            DrainPendingPopups(l_Now);

            Vector3 l_ViewerPos = (m_CachedMainCamera != null && m_CachedMainCamera)
                ? m_CachedMainCamera.transform.position
                : ((m_PlayerTransforms != null && m_PlayerTransforms) ? m_PlayerTransforms.headWorldPos : Vector3.zero);

            float l_ScaleLerp = 1f - Mathf.Exp(-12f * l_Dt);
            bool l_ShowNameTagsCfg = SMConfig.Instance.ShowNameTags;
            bool l_ShowCrownCfg = !l_IsMenu && SMConfig.Instance.ShowLeaderCrown;

            // 4. Per-avatar pose stepping, close-up spectator head hide, NameTag billboarding/scaling, podium pulse, crown animation
            foreach (var l_Avatar in m_Avatars.Values)
            {
                if (l_Avatar == null || l_Avatar.Root == null || !l_Avatar.Root.activeSelf)
                    continue;

                StepAvatarPose(l_Avatar, l_Dt, l_Now);

                if (l_Avatar.IsTrackingOnly || l_Avatar.VisualHidden)
                    continue;

                // Close-up spectator head hide (< 0.75m with 0.82m hysteresis) to prevent camera clipping into head geometry
                if (l_Avatar.IsSpectated && l_Avatar.Head != null)
                {
                    float l_HeadDistSq = (l_ViewerPos - l_Avatar.Head.position).sqrMagnitude;
                    if (!l_Avatar.IsHeadHiddenCloseUp && l_HeadDistSq < CloseUpHeadHideDistSq)
                        SetHeadRenderersVisible(l_Avatar, false);
                    else if (l_Avatar.IsHeadHiddenCloseUp && l_HeadDistSq > CloseUpHeadShowDistSq)
                        SetHeadRenderersVisible(l_Avatar, true);
                }
                else if (l_Avatar.IsHeadHiddenCloseUp)
                {
                    SetHeadRenderersVisible(l_Avatar, true);
                }

                // NameTag visibility, smooth distance-based scale clamping & yaw-clamped billboarding
                if (l_Avatar.NameTagRoot != null)
                {
                    bool l_ShowTag = l_ShowNameTagsCfg && !l_Avatar.IsSpectated;
                    if (l_Avatar.NameTagRoot.activeSelf != l_ShowTag)
                        l_Avatar.NameTagRoot.SetActive(l_ShowTag);

                    if (l_ShowTag)
                    {
                        Transform l_TagT = l_Avatar.NameTagRoot.transform;
                        Vector3 l_Dir = l_TagT.position - l_ViewerPos;
                        float l_DistSq = l_Dir.sqrMagnitude;
                        if (l_DistSq > 0.001f)
                        {
                            float l_Dist = Mathf.Sqrt(l_DistSq);
                            float l_TargetScale = Mathf.Clamp(l_Dist * 0.20f, 0.65f, 1.45f);
                            l_Avatar.CurrentTagScale = Mathf.Lerp(l_Avatar.CurrentTagScale, l_TargetScale, l_ScaleLerp);
                            float l_S = l_Avatar.CurrentTagScale;
                            l_TagT.localScale = new Vector3(l_S, l_S, l_S);

                            float l_Horiz = Mathf.Sqrt(l_Dir.x * l_Dir.x + l_Dir.z * l_Dir.z);
                            if (l_Horiz > 0.001f)
                            {
                                float l_MaxY = l_Horiz * 0.45f; // clamp pitch ~24 deg
                                Vector3 l_ClampedDir = new Vector3(l_Dir.x, Mathf.Clamp(l_Dir.y, -l_MaxY, l_MaxY), l_Dir.z);
                                l_TagT.rotation = Quaternion.LookRotation(l_ClampedDir, Vector3.up);
                            }
                        }
                    }
                }

                // 3D Leader Crown gentle bob & spin
                if (l_Avatar.CrownRoot != null)
                {
                    bool l_ShouldShowCrown = l_ShowCrownCfg
                        && !l_Avatar.IsHeadHiddenCloseUp
                        && m_LeaderSteamId != 0
                        && m_LeaderSteamId == l_Avatar.SteamId.m_SteamID;

                    if (l_Avatar.CrownRoot.activeSelf != l_ShouldShowCrown)
                        l_Avatar.CrownRoot.SetActive(l_ShouldShowCrown);

                    if (l_ShouldShowCrown && l_Avatar.Head != null)
                    {
                        Vector3 l_HP = l_Avatar.Head.localPosition;
                        float l_Bob = Mathf.Sin(l_Now * 3.0f) * 0.025f;
                        l_Avatar.CrownRoot.transform.localPosition = new Vector3(l_HP.x, l_HP.y + 0.46f + l_Bob, l_HP.z);
                        l_Avatar.CrownRoot.transform.localRotation = Quaternion.Euler(0f, (l_Now * 45f) % 360f, 0f);
                    }
                }

                // Podium glowing perimeter ring pulse & event flash (throttled to 20 Hz to avoid per-frame material churn)
                if (l_Avatar.PodiumRoot != null && l_Avatar.PodiumRoot.activeSelf && l_Avatar.PodiumRingMat != null
                    && l_Now - l_Avatar.LastPodiumPulseTime >= PodiumPulseInterval)
                {
                    l_Avatar.LastPodiumPulseTime = l_Now;
                    Color l_RingColor = l_Avatar.PodiumBaseColor;
                    float l_Intensity;

                    if (l_Now < l_Avatar.PodiumFlashUntil && l_Avatar.PodiumFlashDuration > 0.001f)
                    {
                        float l_Rem = Mathf.Clamp01((l_Avatar.PodiumFlashUntil - l_Now) / l_Avatar.PodiumFlashDuration);
                        l_RingColor = Color.Lerp(l_RingColor, l_Avatar.PodiumFlashColor, l_Rem);
                        l_Intensity = Mathf.Lerp(0.38f, 0.62f, l_Rem);
                    }
                    else if (l_Avatar.PodiumIsFailed)
                    {
                        l_Intensity = 0.18f;
                    }
                    else
                    {
                        l_Intensity = 0.34f + 0.05f * Mathf.Sin(l_Now * 2.2f + l_Avatar.PodiumPulsePhase);
                    }

                    ApplyPodiumRingColor(l_Avatar.PodiumRingMat, l_RingColor, l_Intensity, l_Avatar.PodiumIsFailed);
                }
            }

            // 5. Update active pooled 3D floating popups
            UpdateActivePopups(l_Dt, l_ViewerPos);
        }
    }
}
