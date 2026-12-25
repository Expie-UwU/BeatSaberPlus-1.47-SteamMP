using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace CP_SDK_BS.UI
{
    /// <summary>
    /// Helpers for game font
    /// </summary>
    public static class GameFont
    {
        private static TMP_FontAsset    m_BaseGameFont                  = null;
        private static Material         m_BaseGameFontSharedMaterial    = null;
        private static TMP_FontAsset    m_OSFallbackFont                = null;
        private static Font             m_OSFallbackUnityFont           = null;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Get main game font
        /// </summary>
        /// <returns></returns>
        public static TMP_FontAsset GetGameFont()
        {
            if (m_BaseGameFont)
                return m_BaseGameFont;

            m_BaseGameFont = FindBestGameFontAsset();
            if (m_BaseGameFont)
            {
                TryAssignTMPDefaultFont(m_BaseGameFont);
                EnsureFallbackFonts(m_BaseGameFont);
            }

            return m_BaseGameFont;
        }
        /// <summary>
        /// Preserve/refresh Teko-Medium SDF fallbackFontAssetTable on menu scene load,
        /// and add an OS Segoe UI dynamic TMP_FontAsset fallback ONLY when SiraLocalizer is not installed.
        /// </summary>
        public static void RefreshGameFontFallbacks()
        {
            try
            {
                var l_AllTeko = Resources.FindObjectsOfTypeAll<TMP_FontAsset>()
                    .Where(t => t && t.name == "Teko-Medium SDF")
                    .ToList();

                if (l_AllTeko.Count == 0)
                    return;

                if (!m_BaseGameFont)
                    m_BaseGameFont = SelectPreferredFontAsset(l_AllTeko);

                if (!m_BaseGameFont)
                    return;

                TryAssignTMPDefaultFont(m_BaseGameFont);

                if (m_BaseGameFont.fallbackFontAssetTable == null)
                    m_BaseGameFont.fallbackFontAssetTable = new List<TMP_FontAsset>();

                m_BaseGameFont.fallbackFontAssetTable.RemoveAll(f => !f);

                /// Preserve any fallback fonts (e.g. SiraLocalizer Cyrillic/CJK fallbacks) present on any loaded Teko-Medium SDF asset
                for (int l_I = 0; l_I < l_AllTeko.Count; ++l_I)
                {
                    var l_Other = l_AllTeko[l_I];
                    if (ReferenceEquals(l_Other, m_BaseGameFont) || l_Other.fallbackFontAssetTable == null)
                        continue;

                    for (int l_J = 0; l_J < l_Other.fallbackFontAssetTable.Count; ++l_J)
                    {
                        var l_Fallback = l_Other.fallbackFontAssetTable[l_J];
                        if (l_Fallback && !m_BaseGameFont.fallbackFontAssetTable.Contains(l_Fallback))
                            m_BaseGameFont.fallbackFontAssetTable.Add(l_Fallback);
                    }
                }

                EnsureFallbackFonts(m_BaseGameFont);
            }
            catch (Exception l_Ex)
            {
                CP_SDK.ChatPlexSDK.Logger.Warning($"[CP_SDK_BS.UI][GameFont.RefreshGameFontFallbacks] {l_Ex.Message}");
            }
        }
        /// <summary>
        /// Ensure dynamic OS fallback font is attached when SiraLocalizer is absent
        /// </summary>
        private static void EnsureFallbackFonts(TMP_FontAsset p_BaseFont)
        {
            if (!p_BaseFont)
                return;

            /// When SiraLocalizer is installed, let SiraLocalizer own Cyrillic/CJK fallbacks cleanly
            if (IPA.Loader.PluginManager.GetPluginFromId("SiraLocalizer") != null)
                return;

            try
            {
                if (!m_OSFallbackFont)
                {
                    if (!m_OSFallbackUnityFont)
                        m_OSFallbackUnityFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial" }, 32);

                    if (m_OSFallbackUnityFont)
                    {
                        UnityEngine.Object.DontDestroyOnLoad(m_OSFallbackUnityFont);
                        m_OSFallbackFont = TMP_FontAsset.CreateFontAsset(m_OSFallbackUnityFont);
                        if (m_OSFallbackFont)
                        {
                            m_OSFallbackFont.name = "Segoe UI SDF (CP_SDK OS Fallback)";
                            m_OSFallbackFont.atlasPopulationMode = AtlasPopulationMode.Dynamic;
                            m_OSFallbackFont.isMultiAtlasTexturesEnabled = true;
                            UnityEngine.Object.DontDestroyOnLoad(m_OSFallbackFont);
                        }
                    }
                }

                if (!m_OSFallbackFont)
                    return;

                var l_ShaderSource = GetGameFontSharedMaterial() ?? p_BaseFont.material;
                if (m_OSFallbackFont.material && l_ShaderSource && l_ShaderSource.shader)
                {
                    m_OSFallbackFont.material.shader = l_ShaderSource.shader;
                    m_OSFallbackFont.material.EnableKeyword("CURVED");
                    m_OSFallbackFont.material.EnableKeyword("UNITY_UI_CLIP_RECT");
                }

                if (p_BaseFont.fallbackFontAssetTable == null)
                    p_BaseFont.fallbackFontAssetTable = new List<TMP_FontAsset>();

                p_BaseFont.fallbackFontAssetTable.RemoveAll(f => !f);

                if (!p_BaseFont.fallbackFontAssetTable.Contains(m_OSFallbackFont))
                    p_BaseFont.fallbackFontAssetTable.Add(m_OSFallbackFont);
            }
            catch (Exception l_Ex)
            {
                CP_SDK.ChatPlexSDK.Logger.Warning($"[CP_SDK_BS.UI][GameFont.EnsureFallbackFonts] {l_Ex.Message}");
            }
        }
        /// <summary>
        /// Find best loaded Teko-Medium SDF asset (preferring one with fallback fonts already populated)
        /// </summary>
        private static TMP_FontAsset FindBestGameFontAsset()
        {
            var l_All = Resources.FindObjectsOfTypeAll<TMP_FontAsset>()
                .Where(t => t && t.name == "Teko-Medium SDF")
                .ToList();

            return SelectPreferredFontAsset(l_All);
        }
        private static TMP_FontAsset SelectPreferredFontAsset(List<TMP_FontAsset> p_Candidates)
        {
            if (p_Candidates == null || p_Candidates.Count == 0)
                return null;

            return p_Candidates.FirstOrDefault(t => t.fallbackFontAssetTable != null && t.fallbackFontAssetTable.Any(f => f))
                ?? p_Candidates[0];
        }
        /// <summary>
        /// Assign fallback TMP default font asset when LiberationSans SDF is missing
        /// </summary>
        private static void TryAssignTMPDefaultFont(TMP_FontAsset p_Font)
        {
            try
            {
                if (TMP_Settings.instance != null && TMP_Settings.defaultFontAsset == null)
                {
                    var l_Field = typeof(TMP_Settings).GetField("m_defaultFontAsset", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    l_Field?.SetValue(TMP_Settings.instance, p_Font);
                }
            }
            catch { }
        }
        /// <summary>
        /// Get main game font curved material
        /// </summary>
        /// <returns></returns>
        public static Material GetGameFontSharedMaterial()
        {
            if (m_BaseGameFontSharedMaterial)
                return m_BaseGameFontSharedMaterial;

            var l_Template = Resources.FindObjectsOfTypeAll<Material>().LastOrDefault(t => t && t.name == "Teko-Medium SDF Curved Softer")
                          ?? (m_BaseGameFont ? m_BaseGameFont.material : null)
                          ?? FindBestGameFontAsset()?.material;
            if (!l_Template)
                return null;

            m_BaseGameFontSharedMaterial = Material.Instantiate(l_Template);
            m_BaseGameFontSharedMaterial.name = "Teko-Medium SDF Curved Softer (CP_SDK Clone)";
            m_BaseGameFontSharedMaterial.EnableKeyword("CURVED");
            m_BaseGameFontSharedMaterial.EnableKeyword("UNITY_UI_CLIP_RECT");
            return m_BaseGameFontSharedMaterial;
        }
    }
}
