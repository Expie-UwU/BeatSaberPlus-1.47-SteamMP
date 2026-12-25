using HarmonyLib;
using System.Collections.Generic;
using UnityEngine;

namespace BeatSaberPlus_NoteTweaker.Patches
{
    /// <summary>
    /// BombNoteController patch
    /// </summary>
    [HarmonyPatch(typeof(BombNoteController))]
    [HarmonyPatch(nameof(BombNoteController.Init))]
    public class PBombNoteController : BombNoteController
    {
        private static readonly int   SIMPLE_COLOR_ID = Shader.PropertyToID("_SimpleColor");
        private static readonly int   COLOR_ID        = Shader.PropertyToID("_Color");
        private static readonly int   BASE_COLOR_ID   = Shader.PropertyToID("_BaseColor");
        private static readonly Color DEFAULT_COLOR   = new Color(0.251f, 0.251f, 0.251f, 1.000f);

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        private static bool     m_Enabled           = false;
        private static bool     m_TempEnabled       = false;
        private static Color    m_Color             = DEFAULT_COLOR;
        private static Material m_SharedMaterial    = null;
        private static bool     m_ShouldRecolorize  = false;
        private static Vector3  m_Scale;
        private static float    m_InvScale;
        private static Vector3  m_TempScale;
        private static float    m_TempInvScale;
        private static readonly HashSet<int> m_ScaledInstances = new HashSet<int>();

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        internal static void ApplyBombMaterialColor(Material p_Mat, Color p_Color)
        {
            if (p_Mat == null || !p_Mat)
                return;

            if (p_Mat.HasProperty(SIMPLE_COLOR_ID))
                p_Mat.SetColor(SIMPLE_COLOR_ID, p_Color);
            else if (p_Mat.HasProperty(COLOR_ID))
                p_Mat.SetColor(COLOR_ID, p_Color);
            else if (p_Mat.HasProperty(BASE_COLOR_ID))
                p_Mat.SetColor(BASE_COLOR_ID, p_Color);
        }

        /// <summary>
        /// Postfix Init
        /// </summary>
        internal static void Postfix(BombNoteController __instance, CuttableBySaber ____cuttableBySaber)
        {
            if (!m_SharedMaterial)
            {
                var l_Renderer = __instance.GetComponentInChildren<Renderer>();
                if (l_Renderer != null)
                    m_SharedMaterial = l_Renderer.sharedMaterial;
            }

            if (m_ShouldRecolorize && m_SharedMaterial)
            {
                ApplyBombMaterialColor(m_SharedMaterial, m_Color);
                m_ShouldRecolorize = false;
            }

            var l_InstanceId = __instance.GetInstanceID();
            var l_Collider = ____cuttableBySaber != null
                ? (____cuttableBySaber.GetComponent<SphereCollider>() ?? ____cuttableBySaber.GetComponentInChildren<SphereCollider>())
                : null;

            if (!m_Enabled && !m_TempEnabled)
            {
                if (m_ScaledInstances.Remove(l_InstanceId))
                {
                    __instance.transform.localScale = Vector3.one;
                    if (l_Collider != null)
                        l_Collider.radius = 0.18f;
                }
                return;
            }

            m_ScaledInstances.Add(l_InstanceId);
            __instance.transform.localScale = m_TempEnabled ? m_TempScale : m_Scale;
            if (l_Collider != null)
                l_Collider.radius = 0.18f * (m_TempEnabled ? m_TempInvScale : m_InvScale);
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Set from configuration
        /// </summary>
        /// <param name="p_OnSceneSwitch">Reset on scene switch</param>
        internal static void SetFromConfig(bool p_OnSceneSwitch)
        {
            var l_Profile   = NTConfig.Instance.GetActiveProfile();
            var l_BombScale = FilterScale(NTConfig.Instance.Enabled ? l_Profile.BombsScale : 1.0f);

            m_Enabled               = IsScaleAllowed() ? NTConfig.Instance.Enabled : false;
            m_ShouldRecolorize      = true;
            m_Color                 = (m_Enabled && l_Profile.BombsOverrideColor) ? l_Profile.BombsColor : DEFAULT_COLOR;
            m_Scale                 = (     l_BombScale) * Vector3.one;
            m_InvScale              =  1f / l_BombScale;

            if (p_OnSceneSwitch)
            {
                m_TempEnabled = false;
                m_ScaledInstances.Clear();
            }

            if (m_SharedMaterial)
            {
                if (CP_SDK_BS.Game.Logic.ActiveScene == CP_SDK_BS.Game.Logic.ESceneType.Playing)
                    ApplyBombMaterialColor(m_SharedMaterial, m_Color);
                else
                    ApplyBombMaterialColor(m_SharedMaterial, DEFAULT_COLOR);
            }
        }
        /// <summary>
        /// Set temp config
        /// </summary>
        /// <param name="p_Enabled">Is it enabled</param>
        /// <param name="p_Scale">New scale</param>
        public static void SetTemp(bool p_Enabled, float p_Scale)
        {
            if (!IsScaleAllowed())
                return;

            p_Scale = FilterScale(p_Scale);

            m_TempEnabled       = p_Enabled;
            m_TempScale         =       (p_Scale) * Vector3.one;
            m_TempInvScale      =  1f / (p_Scale);
        }
        /// <summary>
        /// Bomb color override
        /// </summary>
        /// <param name="p_Enabled">Is override enabled?</param>
        /// <param name="p_NewColor">New color</param>
        public static void SetBombColorOverride(bool p_Enabled, Color p_NewColor)
        {
            m_ShouldRecolorize = true;

            if (p_Enabled)
                m_Color = p_NewColor;
            else
            {
                var l_Profile = NTConfig.Instance.GetActiveProfile();
                m_Color = (m_Enabled && l_Profile.BombsOverrideColor) ? l_Profile.BombsColor : DEFAULT_COLOR;
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Is note scaling enabled
        /// </summary>
        /// <returns></returns>
        private static bool IsScaleAllowed()
        {
            if ((CP_SDK_BS.Game.Logic.LevelData?.Data?.gameplayModifiers?.proMode ?? false)
             || (CP_SDK_BS.Game.Logic.LevelData?.Data?.gameplayModifiers?.smallCubes ?? false)
             || (CP_SDK_BS.Game.Logic.LevelData?.Data?.gameplayModifiers?.strictAngles ?? false))
                return false;

            return true;
        }
        /// <summary>
        /// Filter note scaling
        /// </summary>
        /// <param name="p_Scale">Input scale</param>
        /// <returns></returns>
        private static float FilterScale(float p_Scale)
        {
            p_Scale = Mathf.Max(p_Scale, 0.4f);
            p_Scale = Mathf.Min(p_Scale, 1.5f);

            return p_Scale;
        }
    }
}
