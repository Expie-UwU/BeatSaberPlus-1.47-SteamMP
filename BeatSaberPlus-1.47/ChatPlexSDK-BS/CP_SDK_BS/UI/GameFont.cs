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

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Get main game font
        /// </summary>
        /// <returns></returns>
        public static TMP_FontAsset GetGameFont()
        {
            if (m_BaseGameFont != null)
                return m_BaseGameFont;

            m_BaseGameFont = Resources.FindObjectsOfTypeAll<TMP_FontAsset>().Where(t => t.name == "Teko-Medium SDF").FirstOrDefault();
            if (m_BaseGameFont != null)
                TryAssignTMPDefaultFont(m_BaseGameFont);

            return m_BaseGameFont;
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
            if (m_BaseGameFontSharedMaterial != null)
                return m_BaseGameFontSharedMaterial;

            var l_Template = Resources.FindObjectsOfTypeAll<Material>().LastOrDefault(t => t.name == "Teko-Medium SDF Curved Softer")
                          ?? GetGameFont()?.material;
            if (l_Template == null)
                return null;

            m_BaseGameFontSharedMaterial = Material.Instantiate(l_Template);
            m_BaseGameFontSharedMaterial.name = "Teko-Medium SDF Curved Softer (CP_SDK Clone)";
            m_BaseGameFontSharedMaterial.EnableKeyword("CURVED");
            m_BaseGameFontSharedMaterial.EnableKeyword("UNITY_UI_CLIP_RECT");
            return m_BaseGameFontSharedMaterial;
        }
    }
}
