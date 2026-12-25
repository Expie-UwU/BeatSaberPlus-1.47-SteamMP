using HarmonyLib;
using UnityEngine;

namespace BeatSaberPlus_GameTweaker.Patches
{
    /// <summary>
    /// SaberClashEffect remover
    /// </summary>
    [HarmonyPatch(typeof(SaberClashEffect))]
    [HarmonyPatch(nameof(SaberClashEffect.Start))]
    public class PSaberClashEffect : SaberClashEffect
    {
        /// <summary>
        /// SaberClashEffect instance
        /// </summary>
        private static SaberClashEffect m_Instance              = null;
        /// <summary>
        /// SparkleParticleSystem instance
        /// </summary>
        private static ParticleSystem m_SparkleParticleSystem   = null;
        /// <summary>
        /// GlowParticleSystem instance
        /// </summary>
        private static ParticleSystem m_GlowParticleSystem      = null;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Postfix
        /// </summary>
        /// <param name="__instance">SaberClashEffect instance</param>
        /// <param name="____sparkleParticleSystem">SparkleParticleSystem instance</param>
        /// <param name="____glowParticleSystem">GlowParticleSystem instance</param>
        internal static void Postfix(SaberClashEffect __instance, ParticleSystem ____sparkleParticleSystem, ParticleSystem ____glowParticleSystem)
        {
            /// Cache effect instance
            m_Instance              = __instance;
            m_SparkleParticleSystem = ____sparkleParticleSystem;
            m_GlowParticleSystem    = ____glowParticleSystem;

            if (GTConfig.Instance.Enabled)
            {
                /// Apply
                SetRemoveClashEffects(GTConfig.Instance.RemoveSaberClashEffects);
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Set if the effect remover is enabled
        /// </summary>
        /// <param name="p_Enabled">New state</param>
        internal static void SetRemoveClashEffects(bool p_Enabled)
        {
            /// SaberClashEffect.LateUpdate re-enables particle emission while sabers clash,
            /// so disable the component itself when clash effects should be hidden.
            if (m_Instance != null && m_Instance)
                m_Instance.enabled = !p_Enabled;

            if (p_Enabled)
            {
                if (m_SparkleParticleSystem != null && m_SparkleParticleSystem)
                    m_SparkleParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (m_GlowParticleSystem != null && m_GlowParticleSystem)
                    m_GlowParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            else
            {
                if (m_SparkleParticleSystem != null && m_SparkleParticleSystem)
                    m_SparkleParticleSystem.Play();
                if (m_GlowParticleSystem != null && m_GlowParticleSystem)
                    m_GlowParticleSystem.Play();
            }
        }
    }
}
