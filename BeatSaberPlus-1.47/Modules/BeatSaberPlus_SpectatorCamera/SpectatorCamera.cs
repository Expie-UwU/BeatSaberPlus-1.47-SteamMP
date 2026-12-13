using System;
using UnityEngine;

namespace ChatPlexMod_SpectatorCamera
{
    /// <summary>
    /// Smooth desktop spectator camera with customizable FOV and stabilization.
    /// </summary>
    internal class SpectatorCamera : CP_SDK.ModuleBase<SpectatorCamera>
    {
        public override CP_SDK.EIModuleBaseType             Type            => CP_SDK.EIModuleBaseType.Integrated;
        public override string                              Name            => "Spectator Camera";
        public override string                              Description     => "Desktop spectator camera with FOV & head stabilization";
        public override bool                                UseChatFeatures => false;
        public override bool                                IsEnabled       { get => SCConfig.Instance.Enabled; set { SCConfig.Instance.Enabled = value; SCConfig.Instance.Save(); } }
        public override CP_SDK.EIModuleBaseActivationType   ActivationType  => CP_SDK.EIModuleBaseActivationType.OnStart;

        private class CameraFollower : MonoBehaviour
        {
            internal Camera SpecCam;
            private Camera m_MainCam;
            private bool m_HasInitPose;

            private void LateUpdate()
            {
                if (SpecCam == null)
                    return;

                if (m_MainCam == null || !m_MainCam.isActiveAndEnabled)
                    m_MainCam = Camera.main;

                if (m_MainCam == null)
                    return;

                var l_Cfg = SCConfig.Instance;
                SpecCam.fieldOfView = Mathf.Clamp(l_Cfg.FOV, 50f, 130f);
                SpecCam.cullingMask = m_MainCam.cullingMask;
                SpecCam.clearFlags = m_MainCam.clearFlags;
                SpecCam.backgroundColor = m_MainCam.backgroundColor;
                SpecCam.nearClipPlane = m_MainCam.nearClipPlane;
                SpecCam.farClipPlane = m_MainCam.farClipPlane;

                var l_MainTf = m_MainCam.transform;
                var l_TargetPos = l_MainTf.position + (l_MainTf.forward * l_Cfg.ZOffset) + (Vector3.up * l_Cfg.YOffset);
                var l_TargetRot = l_MainTf.rotation;

                if (!m_HasInitPose)
                {
                    transform.position = l_TargetPos;
                    transform.rotation = l_TargetRot;
                    m_HasInitPose = true;
                    return;
                }

                float l_PosT = l_Cfg.PosSmooth <= 0.1f ? 1f : Mathf.Clamp01(Time.unscaledDeltaTime * (20f / l_Cfg.PosSmooth));
                float l_RotT = l_Cfg.RotSmooth <= 0.1f ? 1f : Mathf.Clamp01(Time.unscaledDeltaTime * (20f / l_Cfg.RotSmooth));

                transform.position = Vector3.Lerp(transform.position, l_TargetPos, l_PosT);
                transform.rotation = Quaternion.Slerp(transform.rotation, l_TargetRot, l_RotT);
            }
        }

        private GameObject m_CamObj;
        private Camera m_SpecCam;
        private UI.SettingsView m_SettingsView;

        protected override void OnEnable()
        {
            CP_SDK_BS.Game.Logic.OnMenuSceneLoaded += EnsureCamera;
            CP_SDK.ChatPlexSDK.OnGenericSceneChange += OnSceneChanged;
            EnsureCamera();
        }

        protected override void OnDisable()
        {
            CP_SDK_BS.Game.Logic.OnMenuSceneLoaded -= EnsureCamera;
            CP_SDK.ChatPlexSDK.OnGenericSceneChange -= OnSceneChanged;
            DestroyCamera();
            CP_SDK.UI.UISystem.DestroyUI(ref m_SettingsView);
        }

        protected override (CP_SDK.UI.IViewController, CP_SDK.UI.IViewController, CP_SDK.UI.IViewController) GetSettingsViewControllersImplementation()
        {
            if (m_SettingsView == null)
                m_SettingsView = CP_SDK.UI.UISystem.CreateViewController<UI.SettingsView>();

            return (m_SettingsView, null, null);
        }

        private void OnSceneChanged(CP_SDK.EGenericScene _)
        {
            EnsureCamera();
        }

        internal void ApplySettings()
        {
            if (m_SpecCam != null)
                m_SpecCam.fieldOfView = Mathf.Clamp(SCConfig.Instance.FOV, 50f, 130f);
        }

        private void EnsureCamera()
        {
            if (m_CamObj != null)
                return;

            try
            {
                m_CamObj = new GameObject("BeatSaberPlus_SpectatorCamera");
                GameObject.DontDestroyOnLoad(m_CamObj);

                m_SpecCam = m_CamObj.AddComponent<Camera>();
                m_SpecCam.stereoTargetEye = StereoTargetEyeMask.None;
                m_SpecCam.depth = 10f;
                m_SpecCam.fieldOfView = SCConfig.Instance.FOV;
                m_SpecCam.enabled = true;

                var l_Follower = m_CamObj.AddComponent<CameraFollower>();
                l_Follower.SpecCam = m_SpecCam;
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error("[SpectatorCamera.EnsureCamera] Error:");
                Logger.Instance?.Error(l_Ex);
            }
        }

        private void DestroyCamera()
        {
            if (m_CamObj != null)
            {
                GameObject.Destroy(m_CamObj);
                m_CamObj = null;
                m_SpecCam = null;
            }
        }
    }
}
