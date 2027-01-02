using BeatSaberMarkupLanguage.FloatingScreen;
using HMUI;
using UnityEngine;
using UnityEngine.UI;

namespace ChatPlexMod_SteamMultiplayer.UI.Toolkit
{
    /// <summary>
    /// Wraps BSML's native FloatingScreen for in-game HUDs and the top lobby status banner.
    /// </summary>
    internal sealed class FloatingPanelWrapper
    {
        private FloatingScreen m_Screen;
        private ImageView m_BackgroundImage;
        private ViewController m_CurrentVC;
        private readonly bool m_HasBackground;

        internal RectTransform RTransform => m_Screen != null ? m_Screen.transform as RectTransform : null;

        private FloatingPanelWrapper(FloatingScreen p_Screen, bool p_HasBackground)
        {
            m_Screen = p_Screen;
            m_HasBackground = p_HasBackground;
            m_BackgroundImage = (m_HasBackground && m_Screen != null)
                ? m_Screen.GetComponentInChildren<ImageView>(true)
                : null;
        }

        internal static FloatingPanelWrapper Create(
            string p_Name,
            Transform p_Parent,
            Vector2 p_Size,
            Vector3 p_Position,
            Vector3 p_EulerAngles,
            float p_CurvatureRadius = 140f,
            bool p_HasBackground = false)
        {
            var l_Screen = FloatingScreen.CreateFloatingScreen(
                p_Size,
                false,
                p_Position,
                Quaternion.Euler(p_EulerAngles),
                p_CurvatureRadius,
                p_HasBackground
            );

            l_Screen.name = p_Name;
            if (p_Parent != null)
                l_Screen.transform.SetParent(p_Parent, true);

            return new FloatingPanelWrapper(l_Screen, p_HasBackground);
        }

        internal void SetBackgroundColor(Color p_Color)
        {
            if (!m_HasBackground)
                return;

            if (m_BackgroundImage == null && m_Screen != null)
                m_BackgroundImage = m_Screen.GetComponentInChildren<ImageView>(true);

            if (m_BackgroundImage != null)
            {
                m_BackgroundImage._gradient = false;
                m_BackgroundImage.color = p_Color;
            }
        }

        internal void SetViewController(ViewController p_ViewController)
        {
            m_CurrentVC = p_ViewController;
            if (m_Screen != null && p_ViewController != null)
                m_Screen.SetRootViewController(p_ViewController, ViewController.AnimationType.None);
        }

        internal void Destroy()
        {
            if (m_CurrentVC != null && m_CurrentVC)
            {
                if (m_Screen != null && m_Screen && m_Screen.gameObject.activeInHierarchy)
                    m_Screen.SetRootViewController(null, ViewController.AnimationType.None);
                Object.Destroy(m_CurrentVC.gameObject);
            }
            m_CurrentVC = null;

            if (m_Screen != null && m_Screen)
                Object.Destroy(m_Screen.gameObject);
            m_Screen = null;
            m_BackgroundImage = null;
        }
    }
}
