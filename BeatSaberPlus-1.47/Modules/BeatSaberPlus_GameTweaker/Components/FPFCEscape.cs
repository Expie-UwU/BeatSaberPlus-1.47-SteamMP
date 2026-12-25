using BGLib.Polyglot;
using System.Linq;
using TMPro;
using UnityEngine;

namespace BeatSaberPlus_GameTweaker.Components
{
    /// <summary>
    /// FPFC Escape component
    /// </summary>
    internal class FPFCEscape : MonoBehaviour
    {
        /// <summary>
        /// Pause menu manager instance
        /// </summary>
        private PauseMenuManager m_IPauseMenuManager;
        private PauseMenuManager m_PauseMenuManager
        {
            get
            {
                if (!m_IPauseMenuManager)
                    m_IPauseMenuManager = Resources.FindObjectsOfTypeAll<PauseMenuManager>().FirstOrDefault();

                return m_IPauseMenuManager;
            }
        }
        /// <summary>
        /// Pause controller instance
        /// </summary>
        private PauseController m_IPauseController;
        private PauseController m_PauseController
        {
            get
            {
                if (!m_IPauseController)
                    m_IPauseController = Resources.FindObjectsOfTypeAll<PauseController>().FirstOrDefault();

                return m_IPauseController;
            }
        }
        /// <summary>
        /// Is an FPFC pause requested
        /// </summary>
        private bool m_FPFCPause = false;
        /// <summary>
        /// Back button text
        /// </summary>
        private string m_BackButtonText = "";

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        private static LocalizedTextMeshProUGUI GetButtonLocalizedText(UnityEngine.UI.Button p_Button)
            => p_Button != null && p_Button ? p_Button.GetComponentInChildren<LocalizedTextMeshProUGUI>(true) : null;

        private static TextMeshProUGUI GetButtonText(UnityEngine.UI.Button p_Button)
            => p_Button != null && p_Button ? p_Button.GetComponentInChildren<TextMeshProUGUI>(true) : null;

        private void SetButtonsLocalizedEnabled(bool p_Enabled)
        {
            var l_Back     = GetButtonLocalizedText(m_PauseMenuManager._backButton);
            var l_Restart  = GetButtonLocalizedText(m_PauseMenuManager._restartButton);
            var l_Continue = GetButtonLocalizedText(m_PauseMenuManager._continueButton);

            if (l_Back != null)     l_Back.enabled     = p_Enabled;
            if (l_Restart != null)  l_Restart.enabled  = p_Enabled;
            if (l_Continue != null) l_Continue.enabled = p_Enabled;
        }

        /// <summary>
        /// Called every frame if the script is enabled.
        /// </summary>
        private void Update()
        {
            /// Don't activate in menu
            if (CP_SDK_BS.Game.Logic.ActiveScene != CP_SDK_BS.Game.Logic.ESceneType.Playing
                || CP_SDK_BS.Game.Logic.LevelData?.Type == CP_SDK_BS.Game.LevelType.Multiplayer)
                return;

            /// Wait for components
            if (m_PauseController == null || m_PauseMenuManager == null)
                return;

            try
            {
                /// Restore in case of not FPFC pause
                if (m_FPFCPause && !m_PauseMenuManager.enabled)
                {
                    SetButtonsLocalizedEnabled(true);
                    m_FPFCPause = false;
                }

                /// Is visible
                if (m_FPFCPause && m_PauseMenuManager.enabled)
                {
                    bool l_ShouldRestore = false;

                    /// Should resume
                    if (Input.GetKeyDown(KeyCode.Escape))
                    {
                        m_PauseMenuManager.ContinueButtonPressed();
                        l_ShouldRestore = true;
                    }
                    /// Menu button
                    else if (Input.GetKeyDown(KeyCode.M))
                    {
                        m_PauseMenuManager.MenuButtonPressed();
                        l_ShouldRestore = true;
                    }
                    /// Restart button
                    else if (Input.GetKeyDown(KeyCode.R))
                    {
                        m_PauseMenuManager.RestartButtonPressed();
                        l_ShouldRestore = true;
                    }
                    /// Continue button
                    else if (Input.GetKeyDown(KeyCode.C))
                    {
                        m_PauseMenuManager.ContinueButtonPressed();
                        l_ShouldRestore = true;
                    }

                    if (l_ShouldRestore)
                    {
                        SetButtonsLocalizedEnabled(true);
                        m_FPFCPause = false;
                    }
                    else
                    {
                        var l_BackText = GetButtonText(m_PauseMenuManager._backButton);
                        if (l_BackText != null)
                            l_BackText.text = m_BackButtonText;
                    }
                }
                /// Should pause
                else if (!m_PauseMenuManager.enabled && Input.GetKeyDown(KeyCode.Escape))
                {
                    /// PauseController.Pause() already invokes PauseMenuManager.ShowMenu() in 1.47.0
                    m_PauseController.Pause();
                    if (!m_PauseMenuManager.enabled)
                        return;

                    /// Disable localized
                    SetButtonsLocalizedEnabled(false);

                    /// Get buttons
                    var l_BackButton     = GetButtonText(m_PauseMenuManager._backButton);
                    var l_RestartButton  = GetButtonText(m_PauseMenuManager._restartButton);
                    var l_ContinueButton = GetButtonText(m_PauseMenuManager._continueButton);

                    if (l_BackButton != null)
                    {
                        l_BackButton.richText = true;
                        l_BackButton.text     = "<color=\"red\"><b>[Key M]</b> <color=#FFFFFFBF>" + l_BackButton.text;
                        m_BackButtonText      = l_BackButton.text;
                    }
                    if (l_RestartButton != null)
                    {
                        l_RestartButton.richText = true;
                        l_RestartButton.text     = "<color=\"red\"><b>[Key R]</b> <color=#FFFFFFBF>" + l_RestartButton.text;
                    }
                    if (l_ContinueButton != null)
                    {
                        l_ContinueButton.richText = true;
                        l_ContinueButton.text     = "<color=\"red\"><b>[Key C]</b> <color=#FFFFFFBF>" + l_ContinueButton.text;
                    }

                    m_FPFCPause = true;
                }
            }
            catch (System.Exception)
            {

            }
        }
    }
}
