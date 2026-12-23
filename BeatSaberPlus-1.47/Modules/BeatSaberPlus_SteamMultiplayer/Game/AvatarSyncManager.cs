using BeatSaber.BeatAvatarSDK;
using ChatPlexMod_SteamMultiplayer.Network;
using Newtonsoft.Json;
using Steamworks;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.Game
{
    /// <summary>
    /// Synchronizes and renders 3D avatars, BeatAvatar skins, and sabers for remote Steam lobby players.
    /// </summary>
    internal class AvatarSyncManager
    {
        private const float SendInterval = 0.033f;
        private const float LerpSpeed = 26f;

        private class RemoteAvatar
        {
            public CSteamID SteamId;
            public GameObject Root;
            public Transform Head;
            public Transform Torso;
            public Transform LeftHand;
            public Transform RightHand;
            public TextMeshPro NameTag;
            public BeatAvatarVisualController BeatVisual;
            public BeatAvatarPoseController BeatPose;
            public Renderer HeadRenderer;
            public Renderer VisorRenderer;
            public Renderer TorsoRenderer;
            public Renderer LeftPalmRenderer;
            public Renderer RightPalmRenderer;
            public Renderer PlatformRenderer;
            public Material LeftBladeMat;
            public Material RightBladeMat;
            public Material LeftTrailMat;
            public Material RightTrailMat;
            public TrailRenderer LeftTrail;
            public TrailRenderer RightTrail;
            public GameObject LeftBladeGroup;
            public GameObject RightBladeGroup;

            public Vector3 TargetHeadPos = new Vector3(0f, 1.6f, 0f);
            public Quaternion TargetHeadRot = Quaternion.identity;
            public Vector3 TargetLeftPos = new Vector3(-0.25f, 1.0f, 0.35f);
            public Quaternion TargetLeftRot = Quaternion.identity;
            public Vector3 TargetRightPos = new Vector3(0.25f, 1.0f, 0.35f);
            public Quaternion TargetRightRot = Quaternion.identity;
            public bool HasPose;
            public bool NeedsSnapPose;
            public int LastPoseFrame = -1;
            public string AppliedSkinSignature;
            public Color AppliedLeftColor = Color.clear;
            public Color AppliedRightColor = Color.clear;
        }

        private class AvatarPump : MonoBehaviour
        {
            internal Action OnUpdate;
            private void Update() => OnUpdate?.Invoke();
        }

        private readonly SteamLobbyManager m_LobbyManager;
        private readonly Dictionary<ulong, RemoteAvatar> m_Avatars = new Dictionary<ulong, RemoteAvatar>();
        private readonly HashSet<ulong> m_HiddenPlayers = new HashSet<ulong>();

        private GameObject m_PumpObject;
        private PlayerTransforms m_PlayerTransforms;
        private VRController m_MenuLeftHand;
        private VRController m_MenuRightHand;
        private AvatarPartsModel m_CachedPartsModel;
        private BeatAvatarVisualController m_CachedTemplateVisual;
        private Shader m_UnlitShader;
        private Material m_RedSaberMaterial;
        private Material m_BlueSaberMaterial;
        private Material m_HandleMaterial;
        private Material m_WhiteCoreMaterial;

        private ulong m_LastPublishedLobbyId;
        private string m_LastPublishedSkinSignature;
        private bool m_IsPlaying;
        private bool m_MenuLobbyVisible;
        private bool m_SyncQueued;
        private float m_LastSendTime;
        private ulong m_SpectatedSteamId;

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
            SyncLobbyAvatars();
        }

        public bool TryGetSmoothedWorldHands(ulong p_SteamId, out Vector3 p_LeftPos, out Quaternion p_LeftRot, out Vector3 p_RightPos, out Quaternion p_RightRot)
        {
            if (m_Avatars.TryGetValue(p_SteamId, out var l_Avatar)
                && l_Avatar.HasPose
                && l_Avatar.LeftHand != null
                && l_Avatar.RightHand != null)
            {
                // Advance interpolation here once per frame so SaberManager.Update never trails AvatarPump.Update by 1 frame.
                StepAvatarPose(l_Avatar, Mathf.Clamp01(Time.deltaTime * LerpSpeed));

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
            m_LobbyManager.OnAvatarPoseReceived += HandleAvatarPoseReceived;
            m_LobbyManager.OnStateChanged += OnLobbyStateChanged;
            m_LobbyManager.OnScoreChanged += RefreshAvatarTagsOnly;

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
            var l_Scene = CP_SDK.ChatPlexSDK.ActiveGenericScene;
            m_IsPlaying = (l_Scene == CP_SDK.EGenericScene.Playing || l_Scene == CP_SDK.EGenericScene.Menu)
                && SMConfig.Instance.ShowAvatars
                && m_LobbyManager.IsInLobby;

            ScheduleSyncAvatars();
        }

        public void Shutdown()
        {
            m_LobbyManager.OnAvatarPoseReceived -= HandleAvatarPoseReceived;
            m_LobbyManager.OnStateChanged -= OnLobbyStateChanged;
            m_LobbyManager.OnScoreChanged -= RefreshAvatarTagsOnly;
            ClearAvatars();
            m_HiddenPlayers.Clear();

            if (m_PumpObject != null)
            {
                GameObject.Destroy(m_PumpObject);
                m_PumpObject = null;
            }

            if (m_RedSaberMaterial != null)
            {
                GameObject.Destroy(m_RedSaberMaterial);
                m_RedSaberMaterial = null;
            }
            if (m_BlueSaberMaterial != null)
            {
                GameObject.Destroy(m_BlueSaberMaterial);
                m_BlueSaberMaterial = null;
            }
            if (m_HandleMaterial != null)
            {
                GameObject.Destroy(m_HandleMaterial);
                m_HandleMaterial = null;
            }
            if (m_WhiteCoreMaterial != null)
            {
                GameObject.Destroy(m_WhiteCoreMaterial);
                m_WhiteCoreMaterial = null;
            }
            m_UnlitShader = null;
        }

        public void SetMenuLobbyVisible(bool p_Visible)
        {
            if (m_MenuLobbyVisible == p_Visible)
                return;

            m_MenuLobbyVisible = p_Visible;
            ScheduleSyncAvatars();
        }

        private bool ShouldRenderAvatars()
        {
            if (!SMConfig.Instance.ShowAvatars || !m_LobbyManager.IsInLobby)
                return false;

            var l_Scene = CP_SDK.ChatPlexSDK.ActiveGenericScene;
            if (l_Scene == CP_SDK.EGenericScene.Playing)
                return true;

            if (l_Scene == CP_SDK.EGenericScene.Menu)
                return m_MenuLobbyVisible;

            return false;
        }

        public void OnSceneChanged(CP_SDK.EGenericScene p_Scene)
        {
            bool l_InSupportedScene = (p_Scene == CP_SDK.EGenericScene.Playing || p_Scene == CP_SDK.EGenericScene.Menu)
                && m_LobbyManager.IsInLobby;

            m_IsPlaying = l_InSupportedScene && SMConfig.Instance.ShowAvatars;
            m_PlayerTransforms = null;
            m_MenuLeftHand = null;
            m_MenuRightHand = null;
            m_CachedTemplateVisual = null;
            m_LastSendTime = 0f;
            m_SpectatedSteamId = 0;

            // Always rebuild avatar roots cleanly across Menu <-> GameCore scene loads
            ClearAvatars();

            if (!l_InSupportedScene)
                return;

            PublishLocalSkinIfNeeded(true);
            SyncLobbyAvatars();
        }

        private void ScheduleSyncAvatars()
        {
            if (m_SyncQueued)
                return;

            m_SyncQueued = true;
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                m_SyncQueued = false;
                SyncLobbyAvatars();
            });
        }

        private void OnLobbyStateChanged()
        {
            PublishLocalSkinIfNeeded(false);

            var l_Scene = CP_SDK.ChatPlexSDK.ActiveGenericScene;
            m_IsPlaying = (l_Scene == CP_SDK.EGenericScene.Playing || l_Scene == CP_SDK.EGenericScene.Menu)
                && SMConfig.Instance.ShowAvatars
                && m_LobbyManager.IsInLobby;

            ScheduleSyncAvatars();
        }

        private void PublishLocalSkinIfNeeded(bool p_Force)
        {
            if (!m_LobbyManager.IsInLobby)
            {
                m_LastPublishedLobbyId = 0;
                m_LastPublishedSkinSignature = null;
                return;
            }

            var l_LobbyId = m_LobbyManager.LobbyId.m_SteamID;
            var l_Skin = TryReadLocalAvatarSkin();
            if (l_Skin == null)
                return;

            string l_Sig = $"{l_LobbyId}:{JsonConvert.SerializeObject(l_Skin)}";
            if (!p_Force && m_LastPublishedLobbyId == l_LobbyId && m_LastPublishedSkinSignature == l_Sig)
                return;

            m_LastPublishedLobbyId = l_LobbyId;
            m_LastPublishedSkinSignature = l_Sig;
            m_LobbyManager.PublishLocalAvatarSkin(l_Skin);
        }

        private static bool IsRemoteAvatarObject(GameObject p_Obj)
            => p_Obj != null && p_Obj.transform.root != null && p_Obj.transform.root.name.StartsWith("SteamAvatar_", StringComparison.Ordinal);

        private BeatAvatarVisualController FindTemplateVisual()
        {
            if (m_CachedTemplateVisual != null && m_CachedTemplateVisual && !IsRemoteAvatarObject(m_CachedTemplateVisual.gameObject))
                return m_CachedTemplateVisual;

            m_CachedTemplateVisual = Resources.FindObjectsOfTypeAll<BeatAvatarVisualController>()
                .FirstOrDefault(x => x != null && !IsRemoteAvatarObject(x.gameObject) && x.GetComponent<BeatAvatarPoseController>() != null);
            return m_CachedTemplateVisual;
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

        private AvatarSkinPacket TryReadLocalAvatarSkin()
        {
            AvatarSkinPacket l_Packet = null;
            try
            {
                var l_Visual = Resources.FindObjectsOfTypeAll<BeatAvatarVisualController>()
                    .FirstOrDefault(x => x != null && !IsRemoteAvatarObject(x.gameObject) && x._avatarData != null);

                if (l_Visual != null && l_Visual._avatarData != null)
                {
                    l_Packet = AvatarSkinPacket.FromAvatarData(l_Visual._avatarData);
                }
                else
                {
                    var l_SavePath = Path.Combine(Application.persistentDataPath, AvatarDataModel.kAvatarDataFileName);
                    if (File.Exists(l_SavePath))
                    {
                        var l_Json = File.ReadAllText(l_SavePath);
                        var l_Save = JsonConvert.DeserializeObject<AvatarSaveData>(l_Json);
                        if (l_Save != null)
                            l_Packet = AvatarSkinPacket.FromSaveData(l_Save);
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
                var l_Left = l_ColorScheme != null ? l_ColorScheme.saberAColor : new Color(1.0f, 0.18f, 0.22f, 1f);
                var l_Right = l_ColorScheme != null ? l_ColorScheme.saberBColor : new Color(0.15f, 0.55f, 1.0f, 1f);
                l_Packet.leftSaberColor = AvatarSkinPacket.ToArr(l_Left);
                l_Packet.rightSaberColor = AvatarSkinPacket.ToArr(l_Right);
            }
            catch { }

            return l_Packet;
        }

        private void EnsureMaterials()
        {
            if (m_UnlitShader != null)
                return;

            m_UnlitShader = Shader.Find("Universal Render Pipeline/Unlit")
                         ?? Shader.Find("Custom/SimpleLit")
                         ?? Shader.Find("Custom/Glowing")
                         ?? Shader.Find("Sprites/Default")
                         ?? Resources.FindObjectsOfTypeAll<Shader>().FirstOrDefault(s => s != null && (s.name == "Universal Render Pipeline/Unlit" || s.name == "Custom/SimpleLit" || s.name == "Sprites/Default"))
                         ?? Shader.Find("Unlit/Color");

            m_RedSaberMaterial = CreateMat(new Color(1.0f, 0.18f, 0.22f, 1f));
            m_BlueSaberMaterial = CreateMat(new Color(0.15f, 0.55f, 1.0f, 1f));
            m_HandleMaterial = CreateMat(new Color(0.15f, 0.15f, 0.18f, 1f));
            m_WhiteCoreMaterial = CreateMat(Color.white);
        }

        private Material CreateOuterBladeMat(Color p_Color)
        {
            var l_Tint = new Color(p_Color.r, p_Color.g, p_Color.b, 0.62f);
            var l_ParticlesShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (l_ParticlesShader != null)
            {
                var l_Mat = new Material(l_ParticlesShader);
                l_Mat.SetOverrideTag("RenderType", "Transparent");
                l_Mat.SetFloat("_Surface", 1.0f);
                l_Mat.SetFloat("_Blend", 0.0f);
                l_Mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                l_Mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                l_Mat.SetFloat("_ZWrite", 0.0f);
                l_Mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                l_Mat.renderQueue = 3000;
                SetMatColor(l_Mat, l_Tint);
                return l_Mat;
            }

            var l_SpritesShader = Shader.Find("Sprites/Default");
            if (l_SpritesShader != null)
            {
                var l_Mat = new Material(l_SpritesShader);
                SetMatColor(l_Mat, l_Tint);
                return l_Mat;
            }

            return CreateMat(p_Color);
        }

        private static void SetBladeMatColor(Material p_Mat, Color p_Color)
        {
            if (p_Mat == null)
                return;

            float l_Alpha = p_Mat.renderQueue >= 3000 ? 0.62f : 1.0f;
            SetMatColor(p_Mat, new Color(p_Color.r, p_Color.g, p_Color.b, l_Alpha));
        }

        private Material CreateMat(Color p_Color)
        {
            var l_Mat = m_UnlitShader != null ? new Material(m_UnlitShader) : new Material(Shader.Find("Standard"));
            SetMatColor(l_Mat, p_Color);
            return l_Mat;
        }

        private static void SetMatColor(Material p_Mat, Color p_Color)
        {
            if (p_Mat == null)
                return;

            p_Mat.color = p_Color;
            if (p_Mat.HasProperty("_BaseColor"))
                p_Mat.SetColor("_BaseColor", p_Color);
        }

        private Material CreateTrailMat()
        {
            var l_ParticlesShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (l_ParticlesShader != null)
            {
                var l_Mat = new Material(l_ParticlesShader);
                l_Mat.SetOverrideTag("RenderType", "Transparent");
                l_Mat.SetFloat("_Surface", 1.0f);
                l_Mat.SetFloat("_Blend", 0.0f);
                l_Mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                l_Mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                l_Mat.SetFloat("_ZWrite", 0.0f);
                l_Mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                l_Mat.renderQueue = 3000;
                SetMatColor(l_Mat, Color.white);
                return l_Mat;
            }

            var l_Shader = m_UnlitShader ?? Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
            var l_Fallback = new Material(l_Shader);
            SetMatColor(l_Fallback, Color.white);
            return l_Fallback;
        }

        private void SyncLobbyAvatars()
        {
            if (!m_LobbyManager.IsInLobby || !SMConfig.Instance.ShowAvatars || !SteamAPI.IsSteamRunning())
            {
                ClearAvatars();
                return;
            }

            var l_Scene = CP_SDK.ChatPlexSDK.ActiveGenericScene;
            if (l_Scene != CP_SDK.EGenericScene.Playing && l_Scene != CP_SDK.EGenericScene.Menu)
            {
                ClearAvatars();
                return;
            }

            bool l_RenderVisible = ShouldRenderAvatars();
            bool l_IsMenu = l_Scene == CP_SDK.EGenericScene.Menu;

            if (l_RenderVisible)
                EnsureMaterials();

            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            var l_Remotes = m_LobbyManager.GetMembersSnapshot()
                .Where(m => m.SteamId.m_SteamID != l_LocalId)
                .OrderBy(m => m.SteamId.m_SteamID)
                .ToList();

            var l_RemoteIdSet = new HashSet<ulong>(l_Remotes.Select(m => m.SteamId.m_SteamID));
            var l_ToRemove = m_Avatars.Keys.Where(id => !l_RemoteIdSet.Contains(id)).ToList();
            foreach (var l_Id in l_ToRemove)
                DestroyAvatarEntry(l_Id);

            for (int l_I = 0; l_I < l_Remotes.Count; ++l_I)
            {
                var l_Member = l_Remotes[l_I];
                int l_Ring = l_I / 2;
                float l_Side = (l_I % 2 == 0) ? -1f : 1f;
                // In Menu: stand neatly outside the 3 curved UI panels so avatars never block controls/text.
                // During Gameplay spectate: place the spectated friend directly on track (0,0,0) facing +Z
                // so Beat Saber's real cubes, walls, and sabers align 1:1 with their swings and the music.
                bool l_IsSpectated = !l_IsMenu && m_SpectatedSteamId != 0 && l_Member.SteamId.m_SteamID == m_SpectatedSteamId;
                float l_X = l_IsMenu ? l_Side * (3.55f + l_Ring * 1.4f) : l_Side * (5.6f + l_Ring * 2.6f);
                float l_Z = l_IsMenu ? (2.05f + l_Ring * 1.1f) : (8.4f + l_Ring * 2.0f);
                var l_Pos = l_IsSpectated ? Vector3.zero : new Vector3(l_X, 0f, l_Z);
                var l_Rot = l_IsSpectated ? Quaternion.identity : Quaternion.LookRotation(new Vector3(-l_X, 0f, -l_Z).normalized, Vector3.up);

                if (m_Avatars.TryGetValue(l_Member.SteamId.m_SteamID, out var l_Existing) && l_Existing.Root == null)
                {
                    DestroyAvatarEntry(l_Member.SteamId.m_SteamID);
                    l_Existing = null;
                }

                bool l_MemberVisible = l_RenderVisible && !m_HiddenPlayers.Contains(l_Member.SteamId.m_SteamID);
                bool l_HideMenuSabers = l_IsMenu && !SMConfig.Instance.ShowSabersInMenu;
                bool l_ShowBladeAndTrail = !l_IsSpectated && !l_HideMenuSabers;

                if (l_Existing != null)
                {
                    bool l_Moved = Vector3.SqrMagnitude(l_Existing.Root.transform.position - l_Pos) > 0.01f;
                    l_Existing.Root.transform.position = l_Pos;
                    l_Existing.Root.transform.rotation = l_Rot;
                    ApplySaberVisibility(l_Existing, !l_IsSpectated, l_ShowBladeAndTrail);
                    if (l_Existing.NameTag != null)
                        l_Existing.NameTag.gameObject.SetActive(SMConfig.Instance.ShowNameTags);
                    if (l_Moved)
                    {
                        l_Existing.LeftTrail?.Clear();
                        l_Existing.RightTrail?.Clear();
                    }
                    if (l_Existing.Root.activeSelf != l_MemberVisible)
                    {
                        l_Existing.Root.SetActive(l_MemberVisible);
                        if (l_MemberVisible)
                        {
                            l_Existing.LeftTrail?.Clear();
                            l_Existing.RightTrail?.Clear();
                        }
                    }
                }
                else if (l_MemberVisible)
                {
                    var l_Avatar = CreateAvatarObject(l_Member, l_Pos, l_Rot);
                    ApplySaberVisibility(l_Avatar, !l_IsSpectated, l_ShowBladeAndTrail);
                    if (l_Avatar.NameTag != null)
                        l_Avatar.NameTag.gameObject.SetActive(SMConfig.Instance.ShowNameTags);
                    m_Avatars[l_Member.SteamId.m_SteamID] = l_Avatar;
                }
            }

            if (l_RenderVisible && m_Avatars.Count > 0)
                ApplyAvatarTagsAndSkinsImmediate(l_Remotes);
        }

        private static void ApplySaberVisibility(RemoteAvatar p_Avatar, bool p_ShowSaberRoot, bool p_ShowBladeAndTrail)
        {
            if (p_Avatar == null)
                return;

            if (p_Avatar.LeftTrail != null && p_Avatar.LeftTrail.transform.parent != null)
                p_Avatar.LeftTrail.transform.parent.gameObject.SetActive(p_ShowSaberRoot);
            if (p_Avatar.RightTrail != null && p_Avatar.RightTrail.transform.parent != null)
                p_Avatar.RightTrail.transform.parent.gameObject.SetActive(p_ShowSaberRoot);

            if (p_Avatar.LeftBladeGroup != null)
                p_Avatar.LeftBladeGroup.SetActive(p_ShowBladeAndTrail);
            if (p_Avatar.RightBladeGroup != null)
                p_Avatar.RightBladeGroup.SetActive(p_ShowBladeAndTrail);

            if (p_Avatar.LeftTrail != null)
            {
                p_Avatar.LeftTrail.enabled = p_ShowBladeAndTrail;
                p_Avatar.LeftTrail.emitting = p_ShowBladeAndTrail && p_Avatar.HasPose;
                if (!p_ShowBladeAndTrail)
                    p_Avatar.LeftTrail.Clear();
            }
            if (p_Avatar.RightTrail != null)
            {
                p_Avatar.RightTrail.enabled = p_ShowBladeAndTrail;
                p_Avatar.RightTrail.emitting = p_ShowBladeAndTrail && p_Avatar.HasPose;
                if (!p_ShowBladeAndTrail)
                    p_Avatar.RightTrail.Clear();
            }
        }

        private static void DestroyRendererMaterial(Renderer p_Renderer)
        {
            if (p_Renderer != null && p_Renderer.sharedMaterial != null)
                GameObject.Destroy(p_Renderer.sharedMaterial);
        }

        private void DestroyAvatarEntry(ulong p_SteamId)
        {
            if (!m_Avatars.TryGetValue(p_SteamId, out var l_Avatar))
                return;

            DestroyRendererMaterial(l_Avatar.HeadRenderer);
            DestroyRendererMaterial(l_Avatar.VisorRenderer);
            DestroyRendererMaterial(l_Avatar.TorsoRenderer);
            DestroyRendererMaterial(l_Avatar.LeftPalmRenderer);
            DestroyRendererMaterial(l_Avatar.RightPalmRenderer);
            DestroyRendererMaterial(l_Avatar.PlatformRenderer);

            if (l_Avatar.LeftBladeMat != null) GameObject.Destroy(l_Avatar.LeftBladeMat);
            if (l_Avatar.RightBladeMat != null) GameObject.Destroy(l_Avatar.RightBladeMat);
            if (l_Avatar.LeftTrailMat != null) GameObject.Destroy(l_Avatar.LeftTrailMat);
            if (l_Avatar.RightTrailMat != null) GameObject.Destroy(l_Avatar.RightTrailMat);
            if (l_Avatar.Root != null) GameObject.Destroy(l_Avatar.Root);
            m_Avatars.Remove(p_SteamId);
        }

        private RemoteAvatar CreateAvatarObject(LobbyMemberState p_Member, Vector3 p_WorldPos, Quaternion p_WorldRot)
        {
            var l_Root = new GameObject($"SteamAvatar_{p_Member.SteamId.m_SteamID}");
            l_Root.transform.position = p_WorldPos;
            l_Root.transform.rotation = p_WorldRot;

            var l_Skin = p_Member.AvatarSkin;

            var l_Avatar = new RemoteAvatar
            {
                SteamId = p_Member.SteamId,
                Root = l_Root,
                PlatformRenderer = null
            };

            var l_LeftColor = AvatarSkinPacket.ToColor(l_Skin?.leftSaberColor, new Color(1.0f, 0.18f, 0.22f, 1f));
            var l_RightColor = AvatarSkinPacket.ToColor(l_Skin?.rightSaberColor, new Color(0.15f, 0.55f, 1.0f, 1f));
            l_Avatar.LeftBladeMat = CreateOuterBladeMat(l_LeftColor);
            l_Avatar.RightBladeMat = CreateOuterBladeMat(l_RightColor);
            l_Avatar.LeftTrailMat = CreateTrailMat();
            l_Avatar.RightTrailMat = CreateTrailMat();

            // Try cloning native Beat Saber BeatAvatarVisualController if loaded in scene/resources
            var l_PartsModel = EnsureAvatarPartsModel();
            var l_TemplateVisual = FindTemplateVisual();

            if (l_TemplateVisual != null && l_PartsModel != null)
            {
                var l_BeatObj = GameObject.Instantiate(l_TemplateVisual.gameObject, l_Root.transform, false);
                l_BeatObj.SetActive(true);
                l_BeatObj.transform.localPosition = Vector3.zero;
                l_BeatObj.transform.localRotation = Quaternion.identity;

                l_Avatar.BeatVisual = l_BeatObj.GetComponent<BeatAvatarVisualController>();
                l_Avatar.BeatPose = l_BeatObj.GetComponent<BeatAvatarPoseController>();

                if (l_Avatar.BeatVisual != null && l_Avatar.BeatVisual._avatarPartsModel == null)
                {
                    typeof(BeatAvatarVisualController)
                        .GetField("_avatarPartsModel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                        ?.SetValue(l_Avatar.BeatVisual, l_PartsModel);
                }

                if (l_Skin != null && l_Avatar.BeatVisual != null)
                {
                    try
                    {
                        l_Avatar.BeatVisual.UpdateAvatarVisual(l_Skin.ToAvatarData());
                        l_Avatar.AppliedSkinSignature = p_Member.AvatarSkinSignature;
                    }
                    catch (Exception l_Ex) { Logger.Instance?.Warning($"[AvatarSyncManager] UpdateAvatarVisual failed: {l_Ex.Message}"); }
                }

                if (l_Avatar.BeatPose != null && l_Avatar.BeatPose._leftHandTransform != null && l_Avatar.BeatPose._rightHandTransform != null)
                {
                    l_Avatar.LeftTrail = AttachSaberOnly("LeftSaber", l_Avatar.BeatPose._leftHandTransform, l_Avatar.LeftBladeMat, l_Avatar.LeftTrailMat, l_LeftColor, out l_Avatar.LeftBladeGroup);
                    l_Avatar.RightTrail = AttachSaberOnly("RightSaber", l_Avatar.BeatPose._rightHandTransform, l_Avatar.RightBladeMat, l_Avatar.RightTrailMat, l_RightColor, out l_Avatar.RightBladeGroup);
                    l_Avatar.Head = l_Avatar.BeatPose._headTransform;
                    l_Avatar.LeftHand = l_Avatar.BeatPose._leftHandTransform;
                    l_Avatar.RightHand = l_Avatar.BeatPose._rightHandTransform;
                    l_Avatar.Torso = l_Avatar.BeatPose._bodyTransform;
                }
            }

            // Fallback stylized avatar tinted with the remote player's BeatAvatar colors
            if (l_Avatar.Head == null)
            {
                var l_HeadColor = AvatarSkinPacket.ToColor(l_Skin?.headTopPrimaryColor, new Color(0.85f, 0.88f, 0.95f, 1f));
                var l_VisorColor = AvatarSkinPacket.ToColor(l_Skin?.glassesColor, new Color(0.12f, 0.14f, 0.2f, 1f));
                var l_TorsoColor = AvatarSkinPacket.ToColor(l_Skin?.clothesPrimaryColor, new Color(0.25f, 0.55f, 0.95f, 1f));
                var l_HandColor = AvatarSkinPacket.ToColor(l_Skin?.handsColor, new Color(0.85f, 0.88f, 0.95f, 1f));

                var l_Head = new GameObject("Head");
                l_Head.transform.SetParent(l_Root.transform, false);
                l_Head.transform.localPosition = new Vector3(0f, 1.6f, 0f);

                var l_HeadMesh = CreatePart("HeadSphere", PrimitiveType.Sphere, l_Head.transform, CreateMat(l_HeadColor));
                l_HeadMesh.transform.localScale = new Vector3(0.26f, 0.28f, 0.26f);

                var l_Visor = CreatePart("Visor", PrimitiveType.Cube, l_Head.transform, CreateMat(l_VisorColor));
                l_Visor.transform.localPosition = new Vector3(0f, 0.02f, 0.11f);
                l_Visor.transform.localScale = new Vector3(0.19f, 0.08f, 0.08f);

                var l_Torso = CreatePart("Torso", PrimitiveType.Capsule, l_Root.transform, CreateMat(l_TorsoColor));
                l_Torso.transform.localPosition = new Vector3(0f, 1.1f, 0f);
                l_Torso.transform.localScale = new Vector3(0.28f, 0.32f, 0.18f);

                var l_Left = CreateHandWithSaber("LeftHand", l_Root.transform, CreateMat(l_HandColor), l_Avatar.LeftBladeMat, l_Avatar.LeftTrailMat, l_LeftColor, out var l_LeftPalm, out var l_LeftTrail, out var l_LeftBladeGroup);
                l_Left.transform.localPosition = new Vector3(-0.25f, 1.0f, 0.35f);

                var l_Right = CreateHandWithSaber("RightHand", l_Root.transform, CreateMat(l_HandColor), l_Avatar.RightBladeMat, l_Avatar.RightTrailMat, l_RightColor, out var l_RightPalm, out var l_RightTrail, out var l_RightBladeGroup);
                l_Right.transform.localPosition = new Vector3(0.25f, 1.0f, 0.35f);

                l_Avatar.Head = l_Head.transform;
                l_Avatar.Torso = l_Torso.transform;
                l_Avatar.LeftHand = l_Left.transform;
                l_Avatar.RightHand = l_Right.transform;
                l_Avatar.HeadRenderer = l_HeadMesh.GetComponent<Renderer>();
                l_Avatar.VisorRenderer = l_Visor.GetComponent<Renderer>();
                l_Avatar.TorsoRenderer = l_Torso.GetComponent<Renderer>();
                l_Avatar.LeftPalmRenderer = l_LeftPalm;
                l_Avatar.RightPalmRenderer = l_RightPalm;
                l_Avatar.LeftTrail = l_LeftTrail;
                l_Avatar.RightTrail = l_RightTrail;
                l_Avatar.LeftBladeGroup = l_LeftBladeGroup;
                l_Avatar.RightBladeGroup = l_RightBladeGroup;
            }

            // Floating nametag above avatar using Beat Saber Teko font
            var l_TagObj = new GameObject("NameTag");
            l_TagObj.transform.SetParent(l_Root.transform, false);
            l_TagObj.transform.localPosition = new Vector3(0f, 2.25f, 0f);
            var l_TMP = l_TagObj.AddComponent<TextMeshPro>();
            var l_Font = Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault(t => t.name == "Teko-Medium SDF");
            if (l_Font != null)
                l_TMP.font = l_Font;
            l_TMP.text = FormatNameTag(p_Member);
            l_TMP.fontSize = 2.6f;
            l_TMP.alignment = TextAlignmentOptions.Center;
            l_TMP.color = Color.white;
            l_TagObj.SetActive(SMConfig.Instance.ShowNameTags);
            l_Avatar.NameTag = l_TMP;

            return l_Avatar;
        }

        private GameObject CreateHandWithSaber(string p_Name, Transform p_Parent, Material p_HandMat, Material p_BladeMat, Material p_TrailMat, Color p_TrailColor, out Renderer p_PalmRenderer, out TrailRenderer p_Trail, out GameObject p_BladeGroup)
        {
            var l_Hand = new GameObject(p_Name);
            l_Hand.transform.SetParent(p_Parent, false);

            var l_Palm = CreatePart("Palm", PrimitiveType.Sphere, l_Hand.transform, p_HandMat);
            l_Palm.transform.localScale = new Vector3(0.11f, 0.11f, 0.11f);
            p_PalmRenderer = l_Palm.GetComponent<Renderer>();

            p_Trail = AttachSaberOnly("Saber", l_Hand.transform, p_BladeMat, p_TrailMat, p_TrailColor, out p_BladeGroup);
            return l_Hand;
        }

        private TrailRenderer AttachSaberOnly(string p_Name, Transform p_Parent, Material p_BladeMat, Material p_TrailMat, Color p_TrailColor, out GameObject p_BladeGroup)
        {
            var l_Saber = new GameObject(p_Name);
            l_Saber.transform.SetParent(p_Parent, false);

            var l_Handle = CreatePart("Handle", PrimitiveType.Cylinder, l_Saber.transform, m_HandleMaterial);
            l_Handle.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            l_Handle.transform.localPosition = new Vector3(0f, 0f, 0.05f);
            l_Handle.transform.localScale = new Vector3(0.032f, 0.09f, 0.032f);

            p_BladeGroup = new GameObject("BladeGroup");
            p_BladeGroup.transform.SetParent(l_Saber.transform, false);

            var l_Blade = CreatePart("Blade", PrimitiveType.Cylinder, p_BladeGroup.transform, p_BladeMat);
            l_Blade.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            l_Blade.transform.localPosition = new Vector3(0f, 0f, 0.58f);
            l_Blade.transform.localScale = new Vector3(0.026f, 0.45f, 0.026f);

            var l_Core = CreatePart("BladeCore", PrimitiveType.Cylinder, p_BladeGroup.transform, m_WhiteCoreMaterial);
            l_Core.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            l_Core.transform.localPosition = new Vector3(0f, 0f, 0.58f);
            l_Core.transform.localScale = new Vector3(0.012f, 0.445f, 0.012f);

            var l_Tip = new GameObject("TrailTip");
            l_Tip.transform.SetParent(l_Saber.transform, false);
            l_Tip.transform.localPosition = new Vector3(0f, 0f, 0.88f);

            var l_Trail = l_Tip.AddComponent<TrailRenderer>();
            l_Trail.time = 0.11f;
            l_Trail.startWidth = 0.06f;
            l_Trail.endWidth = 0.0f;
            l_Trail.minVertexDistance = 0.025f;
            l_Trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            l_Trail.receiveShadows = false;
            l_Trail.emitting = false;
            l_Trail.sharedMaterial = p_TrailMat;
            l_Trail.startColor = new Color(p_TrailColor.r, p_TrailColor.g, p_TrailColor.b, 0.6f);
            l_Trail.endColor = new Color(p_TrailColor.r, p_TrailColor.g, p_TrailColor.b, 0f);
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
            if (l_Renderer != null && p_Material != null)
                l_Renderer.sharedMaterial = p_Material;

            return l_Obj;
        }

        private void ClearAvatars()
        {
            foreach (var l_Kv in m_Avatars)
            {
                DestroyRendererMaterial(l_Kv.Value.HeadRenderer);
                DestroyRendererMaterial(l_Kv.Value.VisorRenderer);
                DestroyRendererMaterial(l_Kv.Value.TorsoRenderer);
                DestroyRendererMaterial(l_Kv.Value.LeftPalmRenderer);
                DestroyRendererMaterial(l_Kv.Value.RightPalmRenderer);
                DestroyRendererMaterial(l_Kv.Value.PlatformRenderer);

                if (l_Kv.Value.LeftBladeMat != null) GameObject.Destroy(l_Kv.Value.LeftBladeMat);
                if (l_Kv.Value.RightBladeMat != null) GameObject.Destroy(l_Kv.Value.RightBladeMat);
                if (l_Kv.Value.LeftTrailMat != null) GameObject.Destroy(l_Kv.Value.LeftTrailMat);
                if (l_Kv.Value.RightTrailMat != null) GameObject.Destroy(l_Kv.Value.RightTrailMat);
                if (l_Kv.Value.Root != null)
                    GameObject.Destroy(l_Kv.Value.Root);
            }
            m_Avatars.Clear();
        }

        private static string FormatNameTag(LobbyMemberState p_Member)
        {
            if (CP_SDK.ChatPlexSDK.ActiveGenericScene == CP_SDK.EGenericScene.Menu)
            {
                var l_Tag = p_Member.InGame
                    ? "<color=#55CCFF>[IN GAME]</color>"
                    : (p_Member.IsReady ? "<color=#55FF55>[READY]</color>" : "<color=#FFAA00>[WAIT]</color>");
                return $"{p_Member.Name}\n<size=75%>{l_Tag}</size>";
            }

            string l_Grade = UI.ScoreFormatHelper.GetRankLabel(p_Member.LiveAccuracy);
            string l_ComboTag = p_Member.Quit ? "<color=#FF8844>QUIT</color>"
                : (p_Member.Failed ? "<color=#FF5555>FAIL</color>"
                : (p_Member.IsPaused ? "<color=#FFCC33>PAUSED</color>"
                : (p_Member.FullCombo ? "<color=#55FF55>FC</color>" : $"{p_Member.LiveMisses}m")));
            return $"{p_Member.Name}\n<size=75%>[{l_Grade}] {p_Member.LiveAccuracy:F1}% | {p_Member.LiveScore:N0} ({l_ComboTag})</size>";
        }

        private void RefreshAvatarTagsOnly()
        {
            if (!m_IsPlaying || m_Avatars.Count == 0)
                return;

            var l_Snapshot = m_LobbyManager.GetMembersSnapshot();
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                foreach (var l_Member in l_Snapshot)
                {
                    if (!m_Avatars.TryGetValue(l_Member.SteamId.m_SteamID, out var l_Avatar))
                        continue;

                    if (l_Avatar.NameTag != null)
                        l_Avatar.NameTag.text = FormatNameTag(l_Member);
                }
            });
        }

        private void ApplyAvatarTagsAndSkinsImmediate(IReadOnlyList<LobbyMemberState> p_Snapshot)
        {
            foreach (var l_Member in p_Snapshot)
            {
                if (!m_Avatars.TryGetValue(l_Member.SteamId.m_SteamID, out var l_Avatar))
                    continue;

                if (l_Avatar.NameTag != null)
                    l_Avatar.NameTag.text = FormatNameTag(l_Member);

                if (l_Member.AvatarSkin != null)
                {
                    var l_LeftColor = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.leftSaberColor, new Color(1.0f, 0.18f, 0.22f, 1f));
                    var l_RightColor = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.rightSaberColor, new Color(0.15f, 0.55f, 1.0f, 1f));
                    if (l_Avatar.AppliedLeftColor != l_LeftColor)
                    {
                        l_Avatar.AppliedLeftColor = l_LeftColor;
                        SetBladeMatColor(l_Avatar.LeftBladeMat, l_LeftColor);
                        if (l_Avatar.LeftTrail != null)
                        {
                            l_Avatar.LeftTrail.startColor = new Color(l_LeftColor.r, l_LeftColor.g, l_LeftColor.b, 0.6f);
                            l_Avatar.LeftTrail.endColor = new Color(l_LeftColor.r, l_LeftColor.g, l_LeftColor.b, 0f);
                        }
                    }

                    if (l_Avatar.AppliedRightColor != l_RightColor)
                    {
                        l_Avatar.AppliedRightColor = l_RightColor;
                        SetBladeMatColor(l_Avatar.RightBladeMat, l_RightColor);
                        if (l_Avatar.RightTrail != null)
                        {
                            l_Avatar.RightTrail.startColor = new Color(l_RightColor.r, l_RightColor.g, l_RightColor.b, 0.6f);
                            l_Avatar.RightTrail.endColor = new Color(l_RightColor.r, l_RightColor.g, l_RightColor.b, 0f);
                        }
                    }

                    string l_Sig = l_Member.AvatarSkinSignature;
                    bool l_SkinChanged = l_Avatar.AppliedSkinSignature != l_Sig
                        && (!string.IsNullOrEmpty(l_Sig) || l_Avatar.AppliedSkinSignature == null);

                    if (l_SkinChanged)
                    {
                        l_Avatar.AppliedSkinSignature = l_Sig;
                        if (l_Avatar.BeatVisual != null)
                        {
                            try { l_Avatar.BeatVisual.UpdateAvatarVisual(l_Member.AvatarSkin.ToAvatarData()); }
                            catch { }
                        }
                        else
                        {
                            if (l_Avatar.HeadRenderer != null)
                                SetMatColor(l_Avatar.HeadRenderer.sharedMaterial, AvatarSkinPacket.ToColor(l_Member.AvatarSkin.headTopPrimaryColor, l_Avatar.HeadRenderer.sharedMaterial.color));
                            if (l_Avatar.VisorRenderer != null)
                                SetMatColor(l_Avatar.VisorRenderer.sharedMaterial, AvatarSkinPacket.ToColor(l_Member.AvatarSkin.glassesColor, l_Avatar.VisorRenderer.sharedMaterial.color));
                            if (l_Avatar.TorsoRenderer != null)
                                SetMatColor(l_Avatar.TorsoRenderer.sharedMaterial, AvatarSkinPacket.ToColor(l_Member.AvatarSkin.clothesPrimaryColor, l_Avatar.TorsoRenderer.sharedMaterial.color));
                            if (l_Avatar.LeftPalmRenderer != null)
                                SetMatColor(l_Avatar.LeftPalmRenderer.sharedMaterial, AvatarSkinPacket.ToColor(l_Member.AvatarSkin.handsColor, l_Avatar.LeftPalmRenderer.sharedMaterial.color));
                            if (l_Avatar.RightPalmRenderer != null)
                                SetMatColor(l_Avatar.RightPalmRenderer.sharedMaterial, AvatarSkinPacket.ToColor(l_Member.AvatarSkin.handsColor, l_Avatar.RightPalmRenderer.sharedMaterial.color));
                            if (l_Avatar.PlatformRenderer != null)
                                SetMatColor(l_Avatar.PlatformRenderer.sharedMaterial, AvatarSkinPacket.ToColor(l_Member.AvatarSkin.clothesSecondaryColor, l_Avatar.PlatformRenderer.sharedMaterial.color));
                        }
                    }
                }
            }
        }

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

        private void HandleAvatarPoseReceived(CSteamID p_Sender, AvatarPosePacket p_Pose)
        {
            if (!m_IsPlaying || p_Pose == null)
                return;

            if (!m_Avatars.TryGetValue(p_Sender.m_SteamID, out var l_Avatar))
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

            l_Avatar.TargetHeadPos = l_HP;
            l_Avatar.TargetHeadRot = Quaternion.Normalize(l_HR);
            l_Avatar.TargetLeftPos = l_LP;
            l_Avatar.TargetLeftRot = Quaternion.Normalize(l_LR);
            l_Avatar.TargetRightPos = l_RP;
            l_Avatar.TargetRightRot = Quaternion.Normalize(l_RR);
            if (!l_Avatar.HasPose)
            {
                l_Avatar.HasPose = true;
                l_Avatar.NeedsSnapPose = true;
                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
                {
                    bool l_IsMenu = CP_SDK.ChatPlexSDK.ActiveGenericScene == CP_SDK.EGenericScene.Menu;
                    bool l_ShowTrail = !(l_IsMenu && !SMConfig.Instance.ShowSabersInMenu);
                    if (l_Avatar.LeftTrail != null)
                    {
                        l_Avatar.LeftTrail.Clear();
                        l_Avatar.LeftTrail.emitting = l_ShowTrail && l_Avatar.LeftTrail.enabled;
                    }
                    if (l_Avatar.RightTrail != null)
                    {
                        l_Avatar.RightTrail.Clear();
                        l_Avatar.RightTrail.emitting = l_ShowTrail && l_Avatar.RightTrail.enabled;
                    }
                });
            }
        }

        private static void StepAvatarPose(RemoteAvatar p_Avatar, float p_T)
        {
            if (p_Avatar == null || !p_Avatar.HasPose || p_Avatar.Head == null || p_Avatar.LeftHand == null || p_Avatar.RightHand == null)
                return;

            int l_Frame = Time.frameCount;
            if (p_Avatar.LastPoseFrame == l_Frame)
                return;
            p_Avatar.LastPoseFrame = l_Frame;

            bool l_Snap = p_Avatar.NeedsSnapPose;
            p_Avatar.NeedsSnapPose = false;

            var l_HP = l_Snap ? p_Avatar.TargetHeadPos : Vector3.Lerp(p_Avatar.Head.localPosition, p_Avatar.TargetHeadPos, p_T);
            var l_HR = l_Snap ? p_Avatar.TargetHeadRot : Quaternion.Slerp(p_Avatar.Head.localRotation, p_Avatar.TargetHeadRot, p_T);
            var l_LP = l_Snap ? p_Avatar.TargetLeftPos : Vector3.Lerp(p_Avatar.LeftHand.localPosition, p_Avatar.TargetLeftPos, p_T);
            var l_LR = l_Snap ? p_Avatar.TargetLeftRot : Quaternion.Slerp(p_Avatar.LeftHand.localRotation, p_Avatar.TargetLeftRot, p_T);
            var l_RP = l_Snap ? p_Avatar.TargetRightPos : Vector3.Lerp(p_Avatar.RightHand.localPosition, p_Avatar.TargetRightPos, p_T);
            var l_RR = l_Snap ? p_Avatar.TargetRightRot : Quaternion.Slerp(p_Avatar.RightHand.localRotation, p_Avatar.TargetRightRot, p_T);

            if (p_Avatar.BeatPose != null)
            {
                p_Avatar.BeatPose.UpdateTransforms(l_HP, l_LP, l_RP, l_HR, l_LR, l_RR);
            }
            else
            {
                p_Avatar.Head.localPosition = l_HP;
                p_Avatar.Head.localRotation = l_HR;

                p_Avatar.LeftHand.localPosition = l_LP;
                p_Avatar.LeftHand.localRotation = l_LR;

                p_Avatar.RightHand.localPosition = l_RP;
                p_Avatar.RightHand.localRotation = l_RR;

                if (p_Avatar.Torso != null)
                {
                    var l_TorsoPos = new Vector3(l_HP.x, Mathf.Max(0.6f, l_HP.y - 0.48f), l_HP.z);
                    p_Avatar.Torso.localPosition = l_TorsoPos;
                    p_Avatar.Torso.localRotation = Quaternion.Euler(0f, l_HR.eulerAngles.y, 0f);
                }
            }

            if (p_Avatar.NameTag != null)
            {
                bool l_ShowTag = SMConfig.Instance.ShowNameTags;
                if (p_Avatar.NameTag.gameObject.activeSelf != l_ShowTag)
                    p_Avatar.NameTag.gameObject.SetActive(l_ShowTag);
                if (l_ShowTag)
                    p_Avatar.NameTag.transform.localPosition = new Vector3(l_HP.x, l_HP.y + 0.48f, l_HP.z);
            }
        }

        private void OnUpdate()
        {
            if (!m_IsPlaying)
                return;

            var l_Scene = CP_SDK.ChatPlexSDK.ActiveGenericScene;
            if (l_Scene == CP_SDK.EGenericScene.Menu && !m_MenuLobbyVisible)
                return;

            if (m_PlayerTransforms == null && l_Scene == CP_SDK.EGenericScene.Playing)
                m_PlayerTransforms = Resources.FindObjectsOfTypeAll<PlayerTransforms>().FirstOrDefault();

            if (!SuppressLocalPoseSend && Time.realtimeSinceStartup - m_LastSendTime >= SendInterval)
            {
                if (m_PlayerTransforms != null)
                {
                    m_LastSendTime = Time.realtimeSinceStartup;
                    var l_HP = m_PlayerTransforms.headPseudoLocalPos;
                    var l_HR = m_PlayerTransforms.headPseudoLocalRot;
                    var l_LP = m_PlayerTransforms.leftHandPseudoLocalPos;
                    var l_LR = m_PlayerTransforms.leftHandPseudoLocalRot;
                    var l_RP = m_PlayerTransforms.rightHandPseudoLocalPos;
                    var l_RR = m_PlayerTransforms.rightHandPseudoLocalRot;

                    m_LobbyManager.SendAvatarPose(new AvatarPosePacket
                    {
                        hx = l_HP.x, hy = l_HP.y, hz = l_HP.z,
                        hrx = l_HR.x, hry = l_HR.y, hrz = l_HR.z, hrw = l_HR.w,
                        lx = l_LP.x, ly = l_LP.y, lz = l_LP.z,
                        lrx = l_LR.x, lry = l_LR.y, lrz = l_LR.z, lrw = l_LR.w,
                        rx = l_RP.x, ry = l_RP.y, rz = l_RP.z,
                        rrx = l_RR.x, rry = l_RR.y, rrz = l_RR.z, rrw = l_RR.w
                    });
                }
                else if (l_Scene == CP_SDK.EGenericScene.Menu && Camera.main != null)
                {
                    if (m_MenuLeftHand == null || !m_MenuLeftHand.isActiveAndEnabled
                        || m_MenuRightHand == null || !m_MenuRightHand.isActiveAndEnabled)
                    {
                        var l_Controllers = Resources.FindObjectsOfTypeAll<VRController>();
                        m_MenuLeftHand = l_Controllers.FirstOrDefault(c => c != null && c.isActiveAndEnabled && c.node == UnityEngine.XR.XRNode.LeftHand);
                        m_MenuRightHand = l_Controllers.FirstOrDefault(c => c != null && c.isActiveAndEnabled && c.node == UnityEngine.XR.XRNode.RightHand);
                    }

                    m_LastSendTime = Time.realtimeSinceStartup;
                    var l_HP = Camera.main.transform.position;
                    var l_HR = Camera.main.transform.rotation;
                    var l_LP = m_MenuLeftHand != null ? m_MenuLeftHand.position : l_HP + new Vector3(-0.25f, -0.5f, 0.3f);
                    var l_LR = m_MenuLeftHand != null ? m_MenuLeftHand.rotation : Quaternion.identity;
                    var l_RP = m_MenuRightHand != null ? m_MenuRightHand.position : l_HP + new Vector3(0.25f, -0.5f, 0.3f);
                    var l_RR = m_MenuRightHand != null ? m_MenuRightHand.rotation : Quaternion.identity;

                    m_LobbyManager.SendAvatarPose(new AvatarPosePacket
                    {
                        hx = l_HP.x, hy = l_HP.y, hz = l_HP.z,
                        hrx = l_HR.x, hry = l_HR.y, hrz = l_HR.z, hrw = l_HR.w,
                        lx = l_LP.x, ly = l_LP.y, lz = l_LP.z,
                        lrx = l_LR.x, lry = l_LR.y, lrz = l_LR.z, lrw = l_LR.w,
                        rx = l_RP.x, ry = l_RP.y, rz = l_RP.z,
                        rrx = l_RR.x, rry = l_RR.y, rrz = l_RR.z, rrw = l_RR.w
                    });
                }
            }

            float l_T = Mathf.Clamp01(Time.deltaTime * LerpSpeed);
            foreach (var l_Avatar in m_Avatars.Values)
            {
                StepAvatarPose(l_Avatar, l_T);

                if (l_Avatar.NameTag != null)
                {
                    bool l_ShowTag = SMConfig.Instance.ShowNameTags;
                    if (l_Avatar.NameTag.gameObject.activeSelf != l_ShowTag)
                        l_Avatar.NameTag.gameObject.SetActive(l_ShowTag);

                    if (l_ShowTag)
                    {
                        var l_ViewerPos = m_PlayerTransforms != null
                            ? m_PlayerTransforms.headWorldPos
                            : (Camera.main != null ? Camera.main.transform.position : Vector3.zero);
                        var l_Dir = l_Avatar.NameTag.transform.position - l_ViewerPos;
                        if (l_Dir.sqrMagnitude > 0.001f)
                            l_Avatar.NameTag.transform.rotation = Quaternion.LookRotation(l_Dir);
                    }
                }
            }
        }
    }
}
