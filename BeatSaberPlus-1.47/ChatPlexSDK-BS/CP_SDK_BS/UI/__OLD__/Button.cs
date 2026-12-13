using IPA.Utilities;
using System;
using System.Linq;
using TMPro;
using UnityEngine;

namespace CP_SDK_BS.UI
{
    /// <summary>
    /// Button helper class
    /// </summary>
    public class Button
    {
        private static UnityEngine.UI.Button CreateFromTemplate(Transform p_Parent, bool p_Primary, string p_Text, Action p_Action, string p_HoverHint, float? p_PreferedWidth, float? p_PreferedHeight)
        {
            UnityEngine.UI.Button l_Template = null;
            var l_DetailView = Resources.FindObjectsOfTypeAll<StandardLevelDetailView>().FirstOrDefault();
            if (l_DetailView != null)
                l_Template = p_Primary ? l_DetailView._actionButton : l_DetailView._practiceButton;

            if (l_Template == null)
            {
                var l_MainMenu = Resources.FindObjectsOfTypeAll<MainMenuViewController>().FirstOrDefault();
                if (l_MainMenu != null)
                    l_Template = p_Primary ? l_MainMenu._soloButton : l_MainMenu._optionsButton;
            }

            GameObject l_ButtonObject;
            if (l_Template != null)
            {
                l_ButtonObject = UnityEngine.Object.Instantiate(l_Template.gameObject, p_Parent);
            }
            else
            {
                l_ButtonObject = new GameObject("BSPlusButton", typeof(RectTransform), typeof(UnityEngine.UI.Button));
                l_ButtonObject.transform.SetParent(p_Parent, false);
            }

            l_ButtonObject.SetActive(false);

            foreach (var l_Comp in l_ButtonObject.GetComponentsInChildren<Component>(true))
            {
                if (l_Comp != null && l_Comp.GetType().Name.Contains("LocalizedTextMeshPro"))
                    UnityEngine.Object.DestroyImmediate(l_Comp);
            }

            var l_TMP = l_ButtonObject.GetComponentInChildren<TextMeshProUGUI>(true);
            if (l_TMP != null)
                l_TMP.text = p_Text;

            var l_Button = l_ButtonObject.GetComponent<UnityEngine.UI.Button>();
            l_Button.onClick.RemoveAllListeners();
            l_Button.onClick.AddListener(() => p_Action?.Invoke());

            var l_Layout = l_ButtonObject.GetComponent<UnityEngine.UI.LayoutElement>() ?? l_ButtonObject.AddComponent<UnityEngine.UI.LayoutElement>();
            if (p_PreferedWidth.HasValue)
                l_Layout.preferredWidth = p_PreferedWidth.Value;
            if (p_PreferedHeight.HasValue)
                l_Layout.preferredHeight = p_PreferedHeight.Value;

            if (!string.IsNullOrEmpty(p_HoverHint))
            {
                var l_HoverController = Resources.FindObjectsOfTypeAll<HMUI.HoverHintController>().FirstOrDefault();
                if (l_HoverController != null)
                {
                    HMUI.HoverHint l_HoverHint = l_ButtonObject.GetComponent<HMUI.HoverHint>() ?? l_ButtonObject.AddComponent<HMUI.HoverHint>();
                    l_HoverHint.text = p_HoverHint;
                    l_HoverHint.SetField("_hoverHintController", l_HoverController);
                }
            }

            l_ButtonObject.SetActive(true);
            return l_Button;
        }

        public static UnityEngine.UI.Button Create(Transform p_Parent, string p_Text, Action p_Action, string p_HoverHint = null, float? p_PreferedWidth = null, float? p_PreferedHeight = null)
            => CreateFromTemplate(p_Parent, false, p_Text, p_Action, p_HoverHint, p_PreferedWidth, p_PreferedHeight);

        public static UnityEngine.UI.Button CreatePrimary(Transform p_Parent, string p_Text, Action p_Action, string p_HoverHint = null, float? p_PreferedWidth = null, float? p_PreferedHeight = null)
            => CreateFromTemplate(p_Parent, true, p_Text, p_Action, p_HoverHint, p_PreferedWidth, p_PreferedHeight);
    }
}
