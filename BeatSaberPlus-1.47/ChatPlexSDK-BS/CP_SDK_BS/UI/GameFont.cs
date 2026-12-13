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
            if (m_BaseGameFont || CP_SDK.ChatPlexSDK.ActiveGenericScene != CP_SDK.EGenericScene.Menu)
                return m_BaseGameFont;

            m_BaseGameFont = Resources.FindObjectsOfTypeAll<TMP_FontAsset>().Where(t => t.name == "Teko-Medium SDF").FirstOrDefault();
            return m_BaseGameFont;
        }
        /// <summary>
        /// Get main game font curved material
        /// </summary>
        /// <returns></returns>
        public static Material GetGameFontSharedMaterial()
        {
            if (m_BaseGameFontSharedMaterial || CP_SDK.ChatPlexSDK.ActiveGenericScene != CP_SDK.EGenericScene.Menu)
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
