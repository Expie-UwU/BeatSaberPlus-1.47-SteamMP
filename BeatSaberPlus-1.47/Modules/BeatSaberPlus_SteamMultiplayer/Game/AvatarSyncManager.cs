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
        private const float SendInterval = 0.05f;
        private const float LerpSpeed = 18f;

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

            public Vector3 TargetHeadPos = new Vector3(0f, 1.6f, 0f);
            public Quaternion TargetHeadRot = Quaternion.identity;
            public Vector3 TargetLeftPos = new Vector3(-0.25f, 1.0f, 0.35f);
            public Quaternion TargetLeftRot = Quaternion.identity;
            public Vector3 TargetRightPos = new Vector3(0.25f, 1.0f, 0.35f);
            public Quaternion TargetRightRot = Quaternion.identity;
            public bool HasPose;
        }

        private class AvatarPump : MonoBehaviour
        {
            internal Action OnUpdate;
            private void Update() => OnUpdate?.Invoke();
        }

        private readonly SteamLobbyManager m_LobbyManager;
        private readonly Dictionary<ulong, RemoteAvatar> m_Avatars = new Dictionary<ulong, RemoteAvatar>();

        private GameObject m_PumpObject;
        private PlayerTransforms m_PlayerTransforms;
        private VRController m_MenuLeftHand;
        private VRController m_MenuRightHand;
        private AvatarPartsModel m_CachedPartsModel;
        private Shader m_UnlitShader;
        private Material m_RedSaberMaterial;
        private Material m_BlueSaberMaterial;
        private Material m_HandleMaterial;

        private ulong m_LastPublishedLobbyId;
        private bool m_IsPlaying;
        private float m_LastSendTime;

        public AvatarSyncManager(SteamLobbyManager p_LobbyManager)
        {
            m_LobbyManager = p_LobbyManager;
        }

        public void Initialize()
        {
            m_LobbyManager.OnAvatarPoseReceived += HandleAvatarPoseReceived;
            m_LobbyManager.OnStateChanged += OnLobbyStateChanged;

            m_PumpObject = new GameObject("BSPlus_SteamMultiplayer_AvatarPump");
            GameObject.DontDestroyOnLoad(m_PumpObject);
            var l_Pump = m_PumpObject.AddComponent<AvatarPump>();
            l_Pump.OnUpdate = OnUpdate;
        }

        public void Shutdown()
        {
            m_LobbyManager.OnAvatarPoseReceived -= HandleAvatarPoseReceived;
            m_LobbyManager.OnStateChanged -= OnLobbyStateChanged;
            ClearAvatars();

            if (m_PumpObject != null)
            {
                GameObject.Destroy(m_PumpObject);
                m_PumpObject = null;
            }
        }

        public void OnSceneChanged(CP_SDK.EGenericScene p_Scene)
        {
            m_IsPlaying = (p_Scene == CP_SDK.EGenericScene.Playing || p_Scene == CP_SDK.EGenericScene.Menu)
                && SMConfig.Instance.ShowAvatars
                && m_LobbyManager.IsInLobby;

            m_PlayerTransforms = null;
            m_MenuLeftHand = null;
            m_MenuRightHand = null;
            m_LastSendTime = 0f;

            if (!m_IsPlaying)
            {
                ClearAvatars();
                return;
            }

            PublishLocalSkinIfNeeded(true);
            SpawnLobbyAvatars();
        }

        private void OnLobbyStateChanged()
        {
            PublishLocalSkinIfNeeded(false);

            var l_Scene = CP_SDK.ChatPlexSDK.ActiveGenericScene;
            bool l_ShouldShow = (l_Scene == CP_SDK.EGenericScene.Playing || l_Scene == CP_SDK.EGenericScene.Menu)
                && SMConfig.Instance.ShowAvatars
                && m_LobbyManager.IsInLobby;

            m_IsPlaying = l_ShouldShow;

            if (!l_ShouldShow)
            {
                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(ClearAvatars);
                return;
            }

            if (SteamAPI.IsSteamRunning())
            {
                var l_LocalId = SteamUser.GetSteamID().m_SteamID;
                var l_RemoteIds = m_LobbyManager.GetMembersSnapshot()
                    .Where(m => m.SteamId.m_SteamID != l_LocalId)
                    .Select(m => m.SteamId.m_SteamID)
                    .OrderBy(id => id)
                    .ToList();

                bool l_Changed = l_RemoteIds.Count != m_Avatars.Count
                    || l_RemoteIds.Any(id => !m_Avatars.ContainsKey(id));

                if (l_Changed)
                {
                    CP_SDK.Unity.MTMainThreadInvoker.Enqueue(SpawnLobbyAvatars);
                    return;
                }
            }

            RefreshAvatarTagsAndSkins();
        }

        private void PublishLocalSkinIfNeeded(bool p_Force)
        {
            if (!m_LobbyManager.IsInLobby)
            {
                m_LastPublishedLobbyId = 0;
                return;
            }

            var l_LobbyId = m_LobbyManager.LobbyId.m_SteamID;
            if (!p_Force && m_LastPublishedLobbyId == l_LobbyId)
                return;

            var l_Skin = TryReadLocalAvatarSkin();
            if (l_Skin != null)
            {
                m_LastPublishedLobbyId = l_LobbyId;
                m_LobbyManager.PublishLocalAvatarSkin(l_Skin);
            }
        }

        private AvatarPartsModel EnsureAvatarPartsModel()
        {
            if (m_CachedPartsModel != null)
                return m_CachedPartsModel;

            try
            {
                var l_Existing = Resources.FindObjectsOfTypeAll<BeatAvatarVisualController>()
                    .FirstOrDefault(x => x != null && x._avatarPartsModel != null);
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
            try
            {
                var l_Visual = Resources.FindObjectsOfTypeAll<BeatAvatarVisualController>()
                    .FirstOrDefault(x => x != null && x._avatarData != null);

                if (l_Visual != null && l_Visual._avatarData != null)
                    return AvatarSkinPacket.FromAvatarData(l_Visual._avatarData);

                var l_SavePath = Path.Combine(Application.persistentDataPath, AvatarDataModel.kAvatarDataFileName);
                if (File.Exists(l_SavePath))
                {
                    var l_Json = File.ReadAllText(l_SavePath);
                    var l_Save = JsonConvert.DeserializeObject<AvatarSaveData>(l_Json);
                    if (l_Save != null)
                        return AvatarSkinPacket.FromSaveData(l_Save);
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[AvatarSyncManager.TryReadLocalAvatarSkin] {l_Ex.Message}");
            }

            return null;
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
        }

        private Material CreateMat(Color p_Color)
        {
            var l_Mat = m_UnlitShader != null ? new Material(m_UnlitShader) : new Material(Shader.Find("Standard"));
            l_Mat.color = p_Color;
            if (l_Mat.HasProperty("_BaseColor"))
                l_Mat.SetColor("_BaseColor", p_Color);
            return l_Mat;
        }

        private void SpawnLobbyAvatars()
        {
            ClearAvatars();

            if (!SteamAPI.IsSteamRunning())
                return;

            EnsureMaterials();

            bool l_IsMenu = CP_SDK.ChatPlexSDK.ActiveGenericScene == CP_SDK.EGenericScene.Menu;
            var l_LocalId = SteamUser.GetSteamID().m_SteamID;
            var l_Remotes = m_LobbyManager.GetMembersSnapshot()
                .Where(m => m.SteamId.m_SteamID != l_LocalId)
                .OrderBy(m => m.SteamId.m_SteamID)
                .ToList();

            for (int l_I = 0; l_I < l_Remotes.Count; ++l_I)
            {
                var l_Member = l_Remotes[l_I];
                int l_Ring = l_I / 2;
                float l_Side = (l_I % 2 == 0) ? -1f : 1f;
                float l_X = l_IsMenu ? l_Side * (2.2f + l_Ring * 1.8f) : l_Side * (5.6f + l_Ring * 2.6f);
                float l_Z = l_IsMenu ? (2.6f + l_Ring * 1.0f) : (8.4f + l_Ring * 2.0f);
                var l_Rot = Quaternion.LookRotation(new Vector3(-l_X, 0f, -l_Z).normalized, Vector3.up);

                var l_Avatar = CreateAvatarObject(l_Member, new Vector3(l_X, 0f, l_Z), l_Rot);
                m_Avatars[l_Member.SteamId.m_SteamID] = l_Avatar;
            }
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

            // Try cloning native Beat Saber BeatAvatarVisualController if loaded in scene/resources
            var l_PartsModel = EnsureAvatarPartsModel();
            var l_TemplateVisual = Resources.FindObjectsOfTypeAll<BeatAvatarVisualController>()
                .FirstOrDefault(x => x != null && x.GetComponent<BeatAvatarPoseController>() != null);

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
                    try { l_Avatar.BeatVisual.UpdateAvatarVisual(l_Skin.ToAvatarData()); }
                    catch (Exception l_Ex) { Logger.Instance?.Warning($"[AvatarSyncManager] UpdateAvatarVisual failed: {l_Ex.Message}"); }
                }

                if (l_Avatar.BeatPose != null && l_Avatar.BeatPose._leftHandTransform != null && l_Avatar.BeatPose._rightHandTransform != null)
                {
                    AttachSaberOnly("LeftSaber", l_Avatar.BeatPose._leftHandTransform, m_RedSaberMaterial);
                    AttachSaberOnly("RightSaber", l_Avatar.BeatPose._rightHandTransform, m_BlueSaberMaterial);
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

                var l_Left = CreateHandWithSaber("LeftHand", l_Root.transform, CreateMat(l_HandColor), m_RedSaberMaterial, out var l_LeftPalm);
                l_Left.transform.localPosition = new Vector3(-0.25f, 1.0f, 0.35f);

                var l_Right = CreateHandWithSaber("RightHand", l_Root.transform, CreateMat(l_HandColor), m_BlueSaberMaterial, out var l_RightPalm);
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
            }

            // Floating nametag above avatar using Beat Saber Teko font
            var l_TagObj = new GameObject("NameTag");
            l_TagObj.transform.SetParent(l_Root.transform, false);
            l_TagObj.transform.localPosition = new Vector3(0f, 2.25f, 0f);
            var l_TMP = l_TagObj.AddComponent<TextMeshPro>();
            var l_Font = Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault(t => t.name == "Teko-Medium SDF");
            if (l_Font != null)
                l_TMP.font = l_Font;
            l_TMP.text = p_Member.Name;
            l_TMP.fontSize = 2.6f;
            l_TMP.alignment = TextAlignmentOptions.Center;
            l_TMP.color = Color.white;
            l_Avatar.NameTag = l_TMP;

            return l_Avatar;
        }

        private GameObject CreateHandWithSaber(string p_Name, Transform p_Parent, Material p_HandMat, Material p_BladeMat, out Renderer p_PalmRenderer)
        {
            var l_Hand = new GameObject(p_Name);
            l_Hand.transform.SetParent(p_Parent, false);

            var l_Palm = CreatePart("Palm", PrimitiveType.Sphere, l_Hand.transform, p_HandMat);
            l_Palm.transform.localScale = new Vector3(0.11f, 0.11f, 0.11f);
            p_PalmRenderer = l_Palm.GetComponent<Renderer>();

            AttachSaberOnly("Saber", l_Hand.transform, p_BladeMat);
            return l_Hand;
        }

        private void AttachSaberOnly(string p_Name, Transform p_Parent, Material p_BladeMat)
        {
            var l_Saber = new GameObject(p_Name);
            l_Saber.transform.SetParent(p_Parent, false);

            var l_Handle = CreatePart("Handle", PrimitiveType.Cylinder, l_Saber.transform, m_HandleMaterial);
            l_Handle.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            l_Handle.transform.localPosition = new Vector3(0f, 0f, 0.05f);
            l_Handle.transform.localScale = new Vector3(0.032f, 0.09f, 0.032f);

            var l_Blade = CreatePart("Blade", PrimitiveType.Cylinder, l_Saber.transform, p_BladeMat);
            l_Blade.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            l_Blade.transform.localPosition = new Vector3(0f, 0f, 0.58f);
            l_Blade.transform.localScale = new Vector3(0.024f, 0.45f, 0.024f);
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
                if (l_Kv.Value.Root != null)
                    GameObject.Destroy(l_Kv.Value.Root);
            }
            m_Avatars.Clear();
        }

        private void RefreshAvatarTagsAndSkins()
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
                    {
                        var l_Status = l_Member.Failed ? " [FAIL]" : "";
                        l_Avatar.NameTag.text = $"{l_Member.Name}\n<size=75%>{l_Member.LiveAccuracy:F1}% | {l_Member.LiveScore}{l_Status}</size>";
                    }

                    if (l_Member.AvatarSkin != null)
                    {
                        if (l_Avatar.BeatVisual != null)
                        {
                            try { l_Avatar.BeatVisual.UpdateAvatarVisual(l_Member.AvatarSkin.ToAvatarData()); }
                            catch { }
                        }
                        else
                        {
                            if (l_Avatar.HeadRenderer != null)
                                l_Avatar.HeadRenderer.sharedMaterial.color = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.headTopPrimaryColor, l_Avatar.HeadRenderer.sharedMaterial.color);
                            if (l_Avatar.VisorRenderer != null)
                                l_Avatar.VisorRenderer.sharedMaterial.color = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.glassesColor, l_Avatar.VisorRenderer.sharedMaterial.color);
                            if (l_Avatar.TorsoRenderer != null)
                                l_Avatar.TorsoRenderer.sharedMaterial.color = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.clothesPrimaryColor, l_Avatar.TorsoRenderer.sharedMaterial.color);
                            if (l_Avatar.LeftPalmRenderer != null)
                                l_Avatar.LeftPalmRenderer.sharedMaterial.color = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.handsColor, l_Avatar.LeftPalmRenderer.sharedMaterial.color);
                            if (l_Avatar.RightPalmRenderer != null)
                                l_Avatar.RightPalmRenderer.sharedMaterial.color = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.handsColor, l_Avatar.RightPalmRenderer.sharedMaterial.color);
                            if (l_Avatar.PlatformRenderer != null)
                                l_Avatar.PlatformRenderer.sharedMaterial.color = AvatarSkinPacket.ToColor(l_Member.AvatarSkin.clothesSecondaryColor, l_Avatar.PlatformRenderer.sharedMaterial.color);
                        }
                    }
                }
            });
        }

        private void HandleAvatarPoseReceived(CSteamID p_Sender, AvatarPosePacket p_Pose)
        {
            if (!m_IsPlaying)
                return;

            if (!m_Avatars.TryGetValue(p_Sender.m_SteamID, out var l_Avatar))
                return;

            l_Avatar.TargetHeadPos = new Vector3(p_Pose.hx, p_Pose.hy, p_Pose.hz);
            l_Avatar.TargetHeadRot = new Quaternion(p_Pose.hrx, p_Pose.hry, p_Pose.hrz, p_Pose.hrw);
            l_Avatar.TargetLeftPos = new Vector3(p_Pose.lx, p_Pose.ly, p_Pose.lz);
            l_Avatar.TargetLeftRot = new Quaternion(p_Pose.lrx, p_Pose.lry, p_Pose.lrz, p_Pose.lrw);
            l_Avatar.TargetRightPos = new Vector3(p_Pose.rx, p_Pose.ry, p_Pose.rz);
            l_Avatar.TargetRightRot = new Quaternion(p_Pose.rrx, p_Pose.rry, p_Pose.rrz, p_Pose.rrw);
            l_Avatar.HasPose = true;
        }

        private void OnUpdate()
        {
            if (!m_IsPlaying)
                return;

            if (m_PlayerTransforms == null && CP_SDK.ChatPlexSDK.ActiveGenericScene == CP_SDK.EGenericScene.Playing)
                m_PlayerTransforms = Resources.FindObjectsOfTypeAll<PlayerTransforms>().FirstOrDefault();

            if (Time.realtimeSinceStartup - m_LastSendTime >= SendInterval)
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
                else if (CP_SDK.ChatPlexSDK.ActiveGenericScene == CP_SDK.EGenericScene.Menu && Camera.main != null)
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
                if (l_Avatar.HasPose)
                {
                    if (l_Avatar.BeatPose != null)
                    {
                        var l_HP = Vector3.Lerp(l_Avatar.Head.localPosition, l_Avatar.TargetHeadPos, l_T);
                        var l_HR = Quaternion.Slerp(l_Avatar.Head.localRotation, l_Avatar.TargetHeadRot, l_T);
                        var l_LP = Vector3.Lerp(l_Avatar.LeftHand.localPosition, l_Avatar.TargetLeftPos, l_T);
                        var l_LR = Quaternion.Slerp(l_Avatar.LeftHand.localRotation, l_Avatar.TargetLeftRot, l_T);
                        var l_RP = Vector3.Lerp(l_Avatar.RightHand.localPosition, l_Avatar.TargetRightPos, l_T);
                        var l_RR = Quaternion.Slerp(l_Avatar.RightHand.localRotation, l_Avatar.TargetRightRot, l_T);

                        l_Avatar.BeatPose.UpdateTransforms(l_HP, l_LP, l_RP, l_HR, l_LR, l_RR);
                        l_Avatar.BeatPose.UpdateBodyPosition();
                    }
                    else
                    {
                        l_Avatar.Head.localPosition = Vector3.Lerp(l_Avatar.Head.localPosition, l_Avatar.TargetHeadPos, l_T);
                        l_Avatar.Head.localRotation = Quaternion.Slerp(l_Avatar.Head.localRotation, l_Avatar.TargetHeadRot, l_T);

                        l_Avatar.LeftHand.localPosition = Vector3.Lerp(l_Avatar.LeftHand.localPosition, l_Avatar.TargetLeftPos, l_T);
                        l_Avatar.LeftHand.localRotation = Quaternion.Slerp(l_Avatar.LeftHand.localRotation, l_Avatar.TargetLeftRot, l_T);

                        l_Avatar.RightHand.localPosition = Vector3.Lerp(l_Avatar.RightHand.localPosition, l_Avatar.TargetRightPos, l_T);
                        l_Avatar.RightHand.localRotation = Quaternion.Slerp(l_Avatar.RightHand.localRotation, l_Avatar.TargetRightRot, l_T);

                        var l_TorsoPos = new Vector3(l_Avatar.Head.localPosition.x, Mathf.Max(0.6f, l_Avatar.Head.localPosition.y - 0.48f), l_Avatar.Head.localPosition.z);
                        l_Avatar.Torso.localPosition = l_TorsoPos;
                        l_Avatar.Torso.localRotation = Quaternion.Euler(0f, l_Avatar.Head.localEulerAngles.y, 0f);
                    }
                }

                if (l_Avatar.NameTag != null)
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
