using BeatSaberMarkupLanguage;
using HMUI;
using System;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Native Beat Saber FlowCoordinator for SteamMP Multiplayer.
    /// Presents the Center LobbyView, Left Panel (Modifiers / Quick Songs / Settings), and Right Players/Results panel.
    /// </summary>
    internal sealed class SteamMPFlowCoordinator : FlowCoordinator
    {
        private ViewController m_MainVC;
        private ViewController m_LeftVC;
        private ViewController m_RightVC;
        private bool m_IsPresented;

        internal bool IsPresented => m_IsPresented && isActivated;

        public override void DidActivate(bool p_FirstActivation, bool p_AddedToHierarchy, bool p_ScreenSystemEnabling)
        {
            m_IsPresented = true;

            if (p_FirstActivation)
            {
                SetTitle("STEAM CO-OP");
                showBackButton = true;
            }

            if (p_AddedToHierarchy && m_MainVC != null)
            {
                ProvideInitialViewControllers(m_MainVC, m_LeftVC, m_RightVC);
            }
        }

        public override void DidDeactivate(bool p_RemovedFromHierarchy, bool p_ScreenSystemDisabling)
        {
            if (p_RemovedFromHierarchy)
                m_IsPresented = false;

            SteamMultiplayer.Instance?.RefreshAvatarMenuVisibility();
        }

        public override void BackButtonWasPressed(ViewController p_TopViewController)
        {
            Dismiss();
        }

        internal void Present(
            ViewController p_Main,
            ViewController p_Left,
            ViewController p_Right,
            bool p_Immediately = false,
            Action p_Finished = null)
        {
            m_MainVC = p_Main;
            m_LeftVC = p_Left;
            m_RightVC = p_Right;

            if (IsPresented)
            {
                if (m_LeftVC != null)
                    SetLeftScreenViewController(m_LeftVC, ViewController.AnimationType.None);
                if (m_RightVC != null)
                    SetRightScreenViewController(m_RightVC, ViewController.AnimationType.None);
                p_Finished?.Invoke();
                return;
            }

            var l_MainFC = BeatSaberUI.MainFlowCoordinator;
            if (l_MainFC == null)
                return;

            l_MainFC.PresentFlowCoordinator(
                this,
                p_Finished,
                ViewController.AnimationDirection.Horizontal,
                p_Immediately,
                false
            );
        }

        internal void SwitchLeftViewController(ViewController p_Left)
        {
            m_LeftVC = p_Left;
            if (IsPresented && m_LeftVC != null)
                SetLeftScreenViewController(m_LeftVC, ViewController.AnimationType.None);
        }

        internal void Dismiss(bool p_Immediately = false, Action p_Finished = null)
        {
            if (!IsPresented)
            {
                p_Finished?.Invoke();
                return;
            }

            var l_MainFC = BeatSaberUI.MainFlowCoordinator;
            if (l_MainFC == null)
            {
                m_IsPresented = false;
                p_Finished?.Invoke();
                return;
            }

            l_MainFC.DismissFlowCoordinator(
                this,
                ViewController.AnimationDirection.Horizontal,
                p_Finished,
                p_Immediately
            );
        }
    }
}
