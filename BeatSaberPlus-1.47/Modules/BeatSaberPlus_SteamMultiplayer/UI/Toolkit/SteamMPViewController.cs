using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.Components;
using HMUI;
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChatPlexMod_SteamMultiplayer.UI.Toolkit
{
    /// <summary>
    /// Base class for custom modals hosted inside a SteamMPViewController's native HMUI.ModalView.
    /// </summary>
    internal abstract class SteamMPModal : MonoBehaviour
    {
        internal SteamMPViewController VController { get; set; }
        internal ModalView HostModalView { get; set; }

        public virtual void OnShow() { }
        public virtual void OnClose() { }
    }

    /// <summary>
    /// Native HMUI.ViewController base with clean creation/activation hooks and BSML-backed HMUI.ModalView dialogs.
    /// </summary>
    internal abstract class SteamMPViewController : ViewController
    {
        protected CanvasGroup CGroup => GetComponent<CanvasGroup>();

        private bool m_ViewCreated;
        private readonly List<SteamMPModal> m_OpenCustomModals = new List<SteamMPModal>();

        private ModalView m_MessageModal;
        private UIText m_MessageModalText;
        private UIPrimaryButton m_MessageModalOkBtn;
        private Action m_MessageModalOkCallback;

        private ModalView m_ConfirmModal;
        private UIText m_ConfirmModalText;
        private UISecondaryButton m_ConfirmModalNoBtn;
        private UIPrimaryButton m_ConfirmModalYesBtn;
        private Action<bool> m_ConfirmModalCallback;

        private ModalView m_DropdownModal;
        private UIVerticalList m_DropdownList;
        private UISecondaryButton m_DropdownModalCancelBtn;
        private Action<string> m_DropdownCallback;

        protected virtual void OnViewCreation() { }
        protected virtual void OnViewActivation() { }
        protected virtual void OnViewDeactivation() { }
        protected virtual void OnViewDestruction() { }

        public override void DidActivate(bool p_FirstActivation, bool p_AddedToHierarchy, bool p_ScreenSystemEnabling)
        {
            if (p_FirstActivation && !m_ViewCreated)
            {
                m_ViewCreated = true;
                try
                {
                    OnViewCreation();
                }
                catch (Exception l_Ex)
                {
                    Logger.Instance?.Error($"[{GetType().Name}.OnViewCreation] Error:");
                    Logger.Instance?.Error(l_Ex);
                }
            }

            try
            {
                OnViewActivation();
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error($"[{GetType().Name}.OnViewActivation] Error:");
                Logger.Instance?.Error(l_Ex);
            }
        }

        public override void DidDeactivate(bool p_RemovedFromHierarchy, bool p_ScreenSystemDisabling)
        {
            CloseAllModals();

            try
            {
                OnViewDeactivation();
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error($"[{GetType().Name}.OnViewDeactivation] Error:");
                Logger.Instance?.Error(l_Ex);
            }
        }

        public override void OnDestroy()
        {
            try
            {
                OnViewDestruction();
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error($"[{GetType().Name}.OnViewDestruction] Error:");
                Logger.Instance?.Error(l_Ex);
            }

            base.OnDestroy();
        }

        internal T CreateModal<T>() where T : SteamMPModal
        {
            var l_ModalView = CreateNativeModalView(114f, 62f, false);
            var l_Comp = l_ModalView.gameObject.AddComponent<T>();
            l_Comp.VController = this;
            l_Comp.HostModalView = l_ModalView;
            return l_Comp;
        }

        internal void ShowModal(SteamMPModal p_Modal)
        {
            if (p_Modal == null || p_Modal.HostModalView == null)
                return;

            p_Modal.VController = this;
            if (!m_OpenCustomModals.Contains(p_Modal))
                m_OpenCustomModals.Add(p_Modal);

            p_Modal.HostModalView.Show(true, true);
            p_Modal.OnShow();
        }

        internal void CloseModal(SteamMPModal p_Modal)
        {
            if (p_Modal == null)
                return;

            m_OpenCustomModals.Remove(p_Modal);
            try { p_Modal.OnClose(); } catch { }
            if (p_Modal.HostModalView != null && p_Modal.HostModalView.isShown)
                p_Modal.HostModalView.Hide(true);
        }

        internal void CloseNonConfirmModals()
        {
            for (int l_I = m_OpenCustomModals.Count - 1; l_I >= 0; --l_I)
            {
                var l_M = m_OpenCustomModals[l_I];
                if (l_M == null) continue;
                try { l_M.OnClose(); } catch { }
                if (l_M.HostModalView != null && l_M.HostModalView.isShown)
                    l_M.HostModalView.Hide(false);
            }
            m_OpenCustomModals.Clear();

            if (m_MessageModal != null && m_MessageModal.isShown)
                m_MessageModal.Hide(false);
            if (m_DropdownModal != null && m_DropdownModal.isShown)
                m_DropdownModal.Hide(false);
        }

        internal void CloseAllModals()
        {
            CloseNonConfirmModals();

            if (m_ConfirmModal != null && m_ConfirmModal.isShown)
                m_ConfirmModal.Hide(false);
        }

        internal void ShowMessageModal(string p_Message, Action p_OnOk = null)
        {
            EnsureMessageModal();
            m_MessageModalOkCallback = p_OnOk;
            m_MessageModalText?.SetText(p_Message ?? string.Empty);
            m_MessageModalOkBtn?.SetText(SMLoc.Pick("OK", "ОК"));
            if (m_MessageModal != null && !m_MessageModal.isShown)
                m_MessageModal.Show(true, true);
        }

        internal void ShowConfirmationModal(string p_Message, Action<bool> p_Callback)
        {
            EnsureConfirmModal();
            m_ConfirmModalCallback = p_Callback;
            m_ConfirmModalText?.SetText(p_Message ?? string.Empty);
            m_ConfirmModalNoBtn?.SetText(SMLoc.Pick("No", "Нет"));
            m_ConfirmModalYesBtn?.SetText(SMLoc.Pick("Yes", "Да"));
            // Update in place if already shown to avoid HMUI ModalView Hide+Show same-frame blocker leak
            if (m_ConfirmModal != null && !m_ConfirmModal.isShown)
                m_ConfirmModal.Show(true, true);
        }

        internal void ShowDropdownModal(List<string> p_Options, string p_Selected, Action<string> p_Callback)
        {
            EnsureDropdownModal();
            m_DropdownCallback = p_Callback;
            m_DropdownModalCancelBtn?.SetText(SMLoc.Pick("Cancel", "Отмена"));

            var l_Items = new List<UIListItem>();
            UIListItem l_SelectedItem = null;
            if (p_Options != null)
            {
                for (int l_I = 0; l_I < p_Options.Count; ++l_I)
                {
                    var l_Opt = p_Options[l_I] ?? string.Empty;
                    var l_Item = new UITextListItem(l_Opt, null, TextAlignmentOptions.Center);
                    l_Items.Add(l_Item);
                    if (p_Selected != null && string.Equals(l_Opt, p_Selected, StringComparison.Ordinal))
                        l_SelectedItem = l_Item;
                }
            }

            m_DropdownList.SetListItems(l_Items);
            if (l_SelectedItem != null)
                m_DropdownList.SetSelectedListItem(l_SelectedItem, false);

            m_DropdownModal?.Show(true, true);
        }

        private sealed class ModalHostStub
        {
            [UIComponent("modal")]
            public ModalView Modal = null;
        }

        private ModalView CreateNativeModalView(float p_Width, float p_Height, bool p_ClickOffCloses)
        {
            var l_Host = new ModalHostStub();
            string l_ClickOff = p_ClickOffCloses ? "true" : "false";
            string l_Bsml = $"<modal id='modal' click-off-closes='{l_ClickOff}' show-event='Show' hide-event='Hide' move-to-center='true' size-delta-x='{p_Width:F0}' size-delta-y='{p_Height:F0}'/>";
            BSMLParser.Instance.Parse(l_Bsml, gameObject, l_Host);
            return l_Host.Modal;
        }

        private void EnsureMessageModal()
        {
            if (m_MessageModal != null)
                return;

            m_MessageModal = CreateNativeModalView(92f, 44f, true);
            UITemplates.ModalRectLayout(
                UIText.Make("")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(3.4f)
                    .SetWrapping(true)
                    .Bind(ref m_MessageModalText),

                UIHLayout.Make(
                    UIPrimaryButton.Make(SMLoc.Pick("OK", "ОК"), () =>
                    {
                        m_MessageModal.Hide(true);
                        var l_Cb = m_MessageModalOkCallback;
                        m_MessageModalOkCallback = null;
                        l_Cb?.Invoke();
                    })
                    .SetWidth(28f)
                    .SetHeight(6.5f)
                    .SetFontSize(3.0f)
                    .Bind(ref m_MessageModalOkBtn)
                )
                .SetPadding(0)
            )
            .SetWidth(88f)
            .SetHeight(40f)
            .SetPadding(3)
            .SetSpacing(2f)
            .BuildUI(m_MessageModal.transform);
        }

        private void EnsureConfirmModal()
        {
            if (m_ConfirmModal != null)
                return;

            m_ConfirmModal = CreateNativeModalView(96f, 48f, false);
            UITemplates.ModalRectLayout(
                UIText.Make("")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(3.2f)
                    .SetWrapping(true)
                    .Bind(ref m_ConfirmModalText),

                UIHLayout.Make(
                    UISecondaryButton.Make(SMLoc.Pick("No", "Нет"), () =>
                    {
                        m_ConfirmModal.Hide(false);
                        if (CGroup != null)
                            CGroup.blocksRaycasts = true;
                        var l_Cb = m_ConfirmModalCallback;
                        m_ConfirmModalCallback = null;
                        l_Cb?.Invoke(false);
                    })
                    .SetWidth(28f)
                    .SetHeight(6.5f)
                    .SetFontSize(3.0f)
                    .Bind(ref m_ConfirmModalNoBtn),

                    UIPrimaryButton.Make(SMLoc.Pick("Yes", "Да"), () =>
                    {
                        m_ConfirmModal.Hide(false);
                        if (CGroup != null)
                            CGroup.blocksRaycasts = true;
                        var l_Cb = m_ConfirmModalCallback;
                        m_ConfirmModalCallback = null;
                        l_Cb?.Invoke(true);
                    })
                    .SetWidth(28f)
                    .SetHeight(6.5f)
                    .SetFontSize(3.0f)
                    .Bind(ref m_ConfirmModalYesBtn)
                )
                .SetPadding(0)
                .SetSpacing(4f)
            )
            .SetWidth(92f)
            .SetHeight(44f)
            .SetPadding(3)
            .SetSpacing(2.5f)
            .BuildUI(m_ConfirmModal.transform);
        }

        private void EnsureDropdownModal()
        {
            if (m_DropdownModal != null)
                return;

            m_DropdownModal = CreateNativeModalView(78f, 62f, true);
            UITemplates.ModalRectLayout(
                UIHLayout.Make(
                    UIVerticalList.Make()
                        .OnListItemSelected(p_Item =>
                        {
                            if (p_Item is UITextListItem l_TextItem)
                            {
                                m_DropdownModal.Hide(true);
                                var l_Cb = m_DropdownCallback;
                                m_DropdownCallback = null;
                                l_Cb?.Invoke(l_TextItem.Text);
                            }
                        })
                        .Bind(ref m_DropdownList)
                )
                .SetWidth(70f)
                .SetHeight(44f)
                .SetPadding(0)
                .SetSpacing(0)
                .SetBackground(true, UIStyles.ListBGColor),

                UIHLayout.Make(
                    UISecondaryButton.Make(SMLoc.Pick("Cancel", "Отмена"), () =>
                    {
                        m_DropdownModal.Hide(true);
                        m_DropdownCallback = null;
                    })
                    .SetWidth(26f)
                    .SetHeight(6.0f)
                    .SetFontSize(2.8f)
                    .Bind(ref m_DropdownModalCancelBtn)
                )
                .SetPadding(0)
            )
            .SetWidth(74f)
            .SetHeight(58f)
            .SetPadding(2)
            .SetSpacing(2f)
            .BuildUI(m_DropdownModal.transform);
        }
    }
}
