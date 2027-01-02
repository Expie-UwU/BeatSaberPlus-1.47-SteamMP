using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.Components;
using BeatSaberMarkupLanguage.Components.Settings;
using HMUI;
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChatPlexMod_SteamMultiplayer.UI.Toolkit
{
    internal static class UIStyles
    {
        internal static readonly Color ListBGColor = new Color(0.05f, 0.08f, 0.15f, 0.24f);
        internal static readonly Color TitleBarBgColor = new Color(0.08f, 0.15f, 0.28f, 0.42f);

        private static Material s_NoGlowMat;
        private static Sprite s_RoundRectSprite;
        private static Sprite s_WhiteSprite;

        internal static Material GetNoGlowMaterial()
        {
            if (s_NoGlowMat != null && s_NoGlowMat)
                return s_NoGlowMat;

            s_NoGlowMat = Resources.FindObjectsOfTypeAll<Material>()
                .FirstOrDefault(m => m != null && m.name == "UINoGlow");
            return s_NoGlowMat;
        }

        internal static Sprite GetRoundRectSprite()
        {
            if (s_RoundRectSprite != null && s_RoundRectSprite)
                return s_RoundRectSprite;

            s_RoundRectSprite = Resources.FindObjectsOfTypeAll<Sprite>()
                .FirstOrDefault(s => s != null && s.name == "RoundRect10");
            if (s_RoundRectSprite == null)
                s_RoundRectSprite = Resources.FindObjectsOfTypeAll<Sprite>()
                    .FirstOrDefault(s => s != null && s.name.StartsWith("RoundRect", StringComparison.Ordinal));
            return s_RoundRectSprite;
        }

        internal static Sprite GetWhiteSprite()
        {
            if (s_WhiteSprite != null && s_WhiteSprite)
                return s_WhiteSprite;

            var l_Tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            l_Tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
            l_Tex.Apply(false, true);
            s_WhiteSprite = Sprite.Create(l_Tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 100f);
            return s_WhiteSprite;
        }

        internal static string EscapeTMP(string p_Text)
        {
            if (string.IsNullOrEmpty(p_Text))
                return string.Empty;

            return p_Text.Replace("<", "<\u200B");
        }
    }

    internal interface IUIElement
    {
        void BuildUI(Transform p_Parent);
    }

    internal sealed class UIButtonTextWrapper
    {
        private readonly TextMeshProUGUI m_TMP;
        internal UIButtonTextWrapper(TextMeshProUGUI p_TMP) => m_TMP = p_TMP;

        internal void SetMargins(float p_Left, float p_Top, float p_Right, float p_Bottom)
        {
            if (m_TMP != null)
                m_TMP.margin = new Vector4(p_Left, p_Top, p_Right, p_Bottom);
        }

        internal void SetAlign(TextAlignmentOptions p_Align)
        {
            if (m_TMP != null)
                m_TMP.alignment = p_Align;
        }
    }

    internal sealed class UIButtonComponent : MonoBehaviour
    {
        internal Button Button;
        internal ImageView BgImage;
        internal ImageView IconImageC;
        internal TextMeshProUGUI TMP;
        internal UIButtonTextWrapper TextC;

        internal void SetIconSprite(Sprite p_Sprite)
        {
            if (IconImageC == null)
                return;

            IconImageC.sprite = p_Sprite;
            IconImageC.gameObject.SetActive(p_Sprite != null);
        }
    }

    internal sealed class UILayoutComponent : MonoBehaviour
    {
        internal RectTransform RTransform;
        internal LayoutElement LElement;
        internal ContentSizeFitter CSizeFitter;
        internal HorizontalOrVerticalLayoutGroup HOrVLayoutGroup;
        internal GridLayoutGroup GridGroup;
        internal ImageView Background;
    }

    internal abstract class UILayoutBase<TSelf> : IUIElement where TSelf : UILayoutBase<TSelf>
    {
        protected readonly IUIElement[] m_Children;
        protected float? m_Width;
        protected float? m_Height;
        protected float? m_MinWidth;
        protected float? m_MinHeight;
        protected float m_Spacing = 1f;
        protected RectOffset m_Padding = new RectOffset(1, 1, 1, 1);
        protected bool m_HasBackground;
        protected Color m_BgColor = new Color(0f, 0f, 0f, 0.5f);
        protected bool m_RoundedBg = true;
        protected Image.FillMethod? m_FillMethod;
        protected float? m_FillAmount;
        protected bool m_Active = true;
        protected Action<UILayoutComponent> m_OnReady;

        public UILayoutComponent Element { get; protected set; }

        protected UILayoutBase(IUIElement[] p_Children)
        {
            m_Children = p_Children ?? Array.Empty<IUIElement>();
        }

        public TSelf SetWidth(float p_Width) { m_Width = p_Width; ApplySize(); return (TSelf)this; }
        public TSelf SetHeight(float p_Height) { m_Height = p_Height; ApplySize(); return (TSelf)this; }
        public TSelf SetMinWidth(float p_Width) { m_MinWidth = p_Width; ApplySize(); return (TSelf)this; }
        public TSelf SetMinHeight(float p_Height) { m_MinHeight = p_Height; ApplySize(); return (TSelf)this; }
        public TSelf SetSpacing(float p_Spacing) { m_Spacing = p_Spacing; return (TSelf)this; }

        public TSelf SetPadding(int p_All)
        {
            m_Padding = new RectOffset(p_All, p_All, p_All, p_All);
            return (TSelf)this;
        }

        public TSelf SetPadding(int p_Top, int p_Right, int p_Bottom, int p_Left)
        {
            m_Padding = new RectOffset(p_Left, p_Right, p_Top, p_Bottom);
            return (TSelf)this;
        }

        public TSelf SetBackground(bool p_Enabled, Color? p_Color = null, bool p_Rounded = true)
        {
            m_HasBackground = p_Enabled;
            if (p_Color.HasValue)
                m_BgColor = p_Color.Value;
            m_RoundedBg = p_Rounded;
            ApplyBackground();
            return (TSelf)this;
        }

        public TSelf SetBackgroundColor(Color p_Color)
        {
            m_BgColor = p_Color;
            if (Element?.Background != null)
                Element.Background.color = p_Color;
            return (TSelf)this;
        }

        public TSelf SetBackgroundFillMethod(Image.FillMethod p_Method)
        {
            m_FillMethod = p_Method;
            if (Element?.Background != null)
            {
                Element.Background.type = Image.Type.Filled;
                Element.Background.fillMethod = p_Method;
                Element.Background.fillOrigin = 0;
            }
            return (TSelf)this;
        }

        public TSelf SetBackgroundFillAmount(float p_Amount)
        {
            m_FillAmount = Mathf.Clamp01(p_Amount);
            if (Element?.Background != null)
                Element.Background.fillAmount = m_FillAmount.Value;
            return (TSelf)this;
        }

        public TSelf SetActive(bool p_Active)
        {
            m_Active = p_Active;
            if (Element != null && Element.gameObject != null)
                Element.gameObject.SetActive(p_Active);
            return (TSelf)this;
        }

        public TSelf OnReady(Action<UILayoutComponent> p_Callback)
        {
            m_OnReady += p_Callback;
            if (Element != null)
                p_Callback?.Invoke(Element);
            return (TSelf)this;
        }

        public TSelf Bind(ref TSelf p_Target)
        {
            p_Target = (TSelf)this;
            return (TSelf)this;
        }

        protected void ApplySize()
        {
            if (Element == null)
                return;

            if (m_Width.HasValue)
            {
                Element.LElement.preferredWidth = m_Width.Value;
                Element.LElement.minWidth = m_MinWidth ?? m_Width.Value;
            }
            else if (m_MinWidth.HasValue)
            {
                Element.LElement.minWidth = m_MinWidth.Value;
            }

            if (m_Height.HasValue)
            {
                Element.LElement.preferredHeight = m_Height.Value;
                Element.LElement.minHeight = m_MinHeight ?? m_Height.Value;
            }
            else if (m_MinHeight.HasValue)
            {
                Element.LElement.minHeight = m_MinHeight.Value;
            }
        }

        protected void ApplyBackground()
        {
            if (Element == null)
                return;

            if (m_HasBackground)
            {
                if (Element.Background == null)
                {
                    var l_Img = Element.gameObject.GetComponent<ImageView>() ?? Element.gameObject.AddComponent<ImageView>();
                    l_Img.material = UIStyles.GetNoGlowMaterial();
                    l_Img.raycastTarget = false;
                    l_Img._gradient = false;
                    Element.Background = l_Img;
                }

                Element.Background.enabled = true;
                Element.Background.color = m_BgColor;
                if (m_FillMethod.HasValue)
                {
                    Element.Background.sprite = UIStyles.GetWhiteSprite();
                    Element.Background.type = Image.Type.Filled;
                    Element.Background.fillMethod = m_FillMethod.Value;
                    Element.Background.fillOrigin = 0;
                    Element.Background.fillAmount = m_FillAmount ?? 1f;
                }
                else if (m_RoundedBg && UIStyles.GetRoundRectSprite() != null)
                {
                    Element.Background.sprite = UIStyles.GetRoundRectSprite();
                    Element.Background.type = Image.Type.Sliced;
                    Element.Background.pixelsPerUnitMultiplier = 2.0f;
                }
                else
                {
                    Element.Background.sprite = UIStyles.GetWhiteSprite();
                    Element.Background.type = Image.Type.Simple;
                }
            }
            else if (Element.Background != null)
            {
                Element.Background.enabled = false;
            }
        }

        public abstract void BuildUI(Transform p_Parent);
    }

    internal sealed class UIVLayout : UILayoutBase<UIVLayout>
    {
        private bool m_FullRect;

        private UIVLayout(IUIElement[] p_Children) : base(p_Children) { }

        internal static UIVLayout Make(params IUIElement[] p_Children) => new UIVLayout(p_Children);

        internal UIVLayout SetFullRect(bool p_FullRect) { m_FullRect = p_FullRect; return this; }

        public override void BuildUI(Transform p_Parent)
        {
            var l_Go = new GameObject("SteamMP_VLayout", typeof(RectTransform));
            l_Go.transform.SetParent(p_Parent, false);

            var l_RT = l_Go.GetComponent<RectTransform>();
            if (m_FullRect)
            {
                l_RT.anchorMin = Vector2.zero;
                l_RT.anchorMax = Vector2.one;
                l_RT.offsetMin = Vector2.zero;
                l_RT.offsetMax = Vector2.zero;
            }

            bool l_ParentHasLayout = p_Parent != null && p_Parent.GetComponent<LayoutGroup>() != null;
            bool l_Unconstrained = m_FullRect || l_ParentHasLayout;

            var l_Comp = l_Go.AddComponent<UILayoutComponent>();
            l_Comp.RTransform = l_RT;
            l_Comp.LElement = l_Go.AddComponent<LayoutElement>();
            l_Comp.CSizeFitter = l_Go.AddComponent<ContentSizeFitter>();
            l_Comp.CSizeFitter.horizontalFit = l_Unconstrained ? ContentSizeFitter.FitMode.Unconstrained : ContentSizeFitter.FitMode.PreferredSize;
            l_Comp.CSizeFitter.verticalFit = l_Unconstrained ? ContentSizeFitter.FitMode.Unconstrained : ContentSizeFitter.FitMode.PreferredSize;

            var l_VLG = l_Go.AddComponent<VerticalLayoutGroup>();
            l_VLG.padding = m_Padding;
            l_VLG.spacing = m_Spacing;
            l_VLG.childAlignment = TextAnchor.MiddleCenter;
            l_VLG.childControlWidth = true;
            l_VLG.childControlHeight = true;
            l_VLG.childForceExpandWidth = true;
            l_VLG.childForceExpandHeight = false;
            l_Comp.HOrVLayoutGroup = l_VLG;

            Element = l_Comp;
            ApplySize();
            ApplyBackground();

            for (int l_I = 0; l_I < m_Children.Length; ++l_I)
                m_Children[l_I]?.BuildUI(l_Go.transform);

            l_Go.SetActive(m_Active);
            m_OnReady?.Invoke(l_Comp);
        }
    }

    internal sealed class UIHLayout : UILayoutBase<UIHLayout>
    {
        private UIHLayout(IUIElement[] p_Children) : base(p_Children) { }

        internal static UIHLayout Make(params IUIElement[] p_Children) => new UIHLayout(p_Children);

        public override void BuildUI(Transform p_Parent)
        {
            var l_Go = new GameObject("SteamMP_HLayout", typeof(RectTransform));
            l_Go.transform.SetParent(p_Parent, false);

            bool l_ParentHasLayout = p_Parent != null && p_Parent.GetComponent<LayoutGroup>() != null;
            var l_Comp = l_Go.AddComponent<UILayoutComponent>();
            l_Comp.RTransform = l_Go.GetComponent<RectTransform>();
            l_Comp.LElement = l_Go.AddComponent<LayoutElement>();
            l_Comp.CSizeFitter = l_Go.AddComponent<ContentSizeFitter>();
            l_Comp.CSizeFitter.horizontalFit = l_ParentHasLayout ? ContentSizeFitter.FitMode.Unconstrained : ContentSizeFitter.FitMode.PreferredSize;
            l_Comp.CSizeFitter.verticalFit = l_ParentHasLayout ? ContentSizeFitter.FitMode.Unconstrained : ContentSizeFitter.FitMode.PreferredSize;

            var l_HLG = l_Go.AddComponent<HorizontalLayoutGroup>();
            l_HLG.padding = m_Padding;
            l_HLG.spacing = m_Spacing;
            l_HLG.childAlignment = TextAnchor.MiddleCenter;
            l_HLG.childControlWidth = true;
            l_HLG.childControlHeight = true;
            l_HLG.childForceExpandWidth = false;
            l_HLG.childForceExpandHeight = false;
            l_Comp.HOrVLayoutGroup = l_HLG;

            Element = l_Comp;
            ApplySize();
            ApplyBackground();

            for (int l_I = 0; l_I < m_Children.Length; ++l_I)
                m_Children[l_I]?.BuildUI(l_Go.transform);

            l_Go.SetActive(m_Active);
            m_OnReady?.Invoke(l_Comp);
        }
    }

    internal sealed class UIGLayout : UILayoutBase<UIGLayout>
    {
        private Vector2 m_CellSize = new Vector2(33f, 7.8f);
        private Vector2 m_CellSpacing = new Vector2(2f, 1.5f);
        private GridLayoutGroup.Constraint m_Constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        private int m_ConstraintCount = 3;
        private TextAnchor m_ChildAlign = TextAnchor.MiddleCenter;

        private UIGLayout(IUIElement[] p_Children) : base(p_Children) { }

        internal static UIGLayout Make(params IUIElement[] p_Children) => new UIGLayout(p_Children);

        internal UIGLayout SetCellSize(Vector2 p_Size) { m_CellSize = p_Size; return this; }
        internal UIGLayout SetSpacing(Vector2 p_Spacing) { m_CellSpacing = p_Spacing; return this; }
        internal UIGLayout SetConstraint(GridLayoutGroup.Constraint p_Constraint) { m_Constraint = p_Constraint; return this; }
        internal UIGLayout SetConstraintCount(int p_Count) { m_ConstraintCount = p_Count; return this; }
        internal UIGLayout SetChildAlign(TextAnchor p_Align) { m_ChildAlign = p_Align; return this; }

        public override void BuildUI(Transform p_Parent)
        {
            var l_Go = new GameObject("SteamMP_GLayout", typeof(RectTransform));
            l_Go.transform.SetParent(p_Parent, false);

            bool l_ParentHasLayout = p_Parent != null && p_Parent.GetComponent<LayoutGroup>() != null;
            var l_Comp = l_Go.AddComponent<UILayoutComponent>();
            l_Comp.RTransform = l_Go.GetComponent<RectTransform>();
            l_Comp.LElement = l_Go.AddComponent<LayoutElement>();
            l_Comp.CSizeFitter = l_Go.AddComponent<ContentSizeFitter>();
            l_Comp.CSizeFitter.horizontalFit = l_ParentHasLayout ? ContentSizeFitter.FitMode.Unconstrained : ContentSizeFitter.FitMode.PreferredSize;
            l_Comp.CSizeFitter.verticalFit = l_ParentHasLayout ? ContentSizeFitter.FitMode.Unconstrained : ContentSizeFitter.FitMode.PreferredSize;

            var l_Grid = l_Go.AddComponent<GridLayoutGroup>();
            l_Grid.padding = m_Padding;
            l_Grid.cellSize = m_CellSize;
            l_Grid.spacing = m_CellSpacing;
            l_Grid.constraint = m_Constraint;
            l_Grid.constraintCount = m_ConstraintCount;
            l_Grid.childAlignment = m_ChildAlign;
            l_Comp.GridGroup = l_Grid;

            Element = l_Comp;
            ApplySize();
            ApplyBackground();

            for (int l_I = 0; l_I < m_Children.Length; ++l_I)
                m_Children[l_I]?.BuildUI(l_Go.transform);

            l_Go.SetActive(m_Active);
            m_OnReady?.Invoke(l_Comp);
        }
    }

    internal sealed class UIText : IUIElement
    {
        private string m_Text;
        private TextAlignmentOptions m_Align = TextAlignmentOptions.Center;
        private float m_FontSize = 3.2f;
        private Color m_Color = Color.white;
        private TextOverflowModes m_Overflow = TextOverflowModes.Overflow;
        private bool m_Wrapping = true;
        private bool m_Active = true;
        private float? m_Width;
        private float? m_Height;

        internal CurvedTextMeshPro Element { get; private set; }

        private UIText(string p_Text) => m_Text = p_Text ?? string.Empty;

        internal static UIText Make(string p_Text) => new UIText(p_Text);

        internal UIText SetText(string p_Text)
        {
            m_Text = p_Text ?? string.Empty;
            if (Element != null)
                Element.text = m_Text;
            return this;
        }

        internal UIText SetAlign(TextAlignmentOptions p_Align)
        {
            m_Align = p_Align;
            if (Element != null)
                Element.alignment = p_Align;
            return this;
        }

        internal UIText SetFontSize(float p_Size)
        {
            m_FontSize = p_Size;
            if (Element != null)
                Element.fontSize = p_Size;
            return this;
        }

        internal UIText SetColor(Color p_Color)
        {
            m_Color = p_Color;
            if (Element != null)
                Element.color = p_Color;
            return this;
        }

        internal UIText SetOverflowMode(TextOverflowModes p_Mode)
        {
            m_Overflow = p_Mode;
            if (Element != null)
                Element.overflowMode = p_Mode;
            return this;
        }

        internal UIText SetWrapping(bool p_Wrap)
        {
            m_Wrapping = p_Wrap;
            if (Element != null)
                Element.textWrappingMode = p_Wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            return this;
        }

        internal UIText SetWidth(float p_Width) { m_Width = p_Width; return this; }
        internal UIText SetHeight(float p_Height) { m_Height = p_Height; return this; }

        internal UIText SetActive(bool p_Active)
        {
            m_Active = p_Active;
            if (Element != null)
                Element.gameObject.SetActive(p_Active);
            return this;
        }

        internal UIText Bind(ref UIText p_Target) { p_Target = this; return this; }

        public void BuildUI(Transform p_Parent)
        {
            var l_ParentRT = p_Parent as RectTransform;
            var l_TMP = BeatSaberUI.CreateCurvedUIText(l_ParentRT, m_Text);
            l_TMP.alignment = m_Align;
            l_TMP.fontSize = m_FontSize;
            l_TMP.color = m_Color;
            l_TMP.overflowMode = m_Overflow;
            l_TMP.textWrappingMode = m_Wrapping ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            l_TMP.richText = true;
            l_TMP.raycastTarget = false;

            var l_LE = l_TMP.gameObject.GetComponent<LayoutElement>() ?? l_TMP.gameObject.AddComponent<LayoutElement>();
            if (m_Width.HasValue) l_LE.preferredWidth = m_Width.Value;
            if (m_Height.HasValue) l_LE.preferredHeight = m_Height.Value;

            Element = l_TMP;
            l_TMP.gameObject.SetActive(m_Active);
        }
    }

    internal abstract class UIButtonBase<TSelf> : IUIElement where TSelf : UIButtonBase<TSelf>
    {
        protected readonly bool m_IsPrimary;
        protected string m_Label;
        protected Action m_OnClick;
        protected float m_FontSize = 3.0f;
        protected float? m_Width;
        protected float? m_Height;
        protected bool m_Interactable = true;
        protected bool m_Active = true;
        protected Color? m_BgColor;
        protected Action<UIButtonComponent> m_OnReady;

        public UIButtonComponent Element { get; protected set; }

        protected UIButtonBase(bool p_IsPrimary, string p_Label, Action p_OnClick)
        {
            m_IsPrimary = p_IsPrimary;
            m_Label = p_Label ?? string.Empty;
            m_OnClick = p_OnClick;
        }

        public TSelf SetText(string p_Text)
        {
            m_Label = p_Text ?? string.Empty;
            if (Element?.TMP != null)
                Element.TMP.text = m_Label;
            return (TSelf)this;
        }

        public TSelf SetFontSize(float p_Size)
        {
            m_FontSize = p_Size;
            if (Element?.TMP != null)
                Element.TMP.fontSize = p_Size;
            return (TSelf)this;
        }

        public TSelf SetWidth(float p_Width) { m_Width = p_Width; return (TSelf)this; }
        public TSelf SetHeight(float p_Height) { m_Height = p_Height; return (TSelf)this; }

        public TSelf SetInteractable(bool p_Interactable)
        {
            m_Interactable = p_Interactable;
            if (Element?.Button != null)
                Element.Button.interactable = p_Interactable;
            if (m_BgColor.HasValue)
                ApplyBackgroundColor();
            return (TSelf)this;
        }

        public TSelf SetActive(bool p_Active)
        {
            m_Active = p_Active;
            if (Element != null && Element.gameObject != null)
                Element.gameObject.SetActive(p_Active);
            return (TSelf)this;
        }

        public TSelf SetBackgroundColor(Color p_Color)
        {
            m_BgColor = p_Color;
            ApplyBackgroundColor();
            return (TSelf)this;
        }

        public TSelf OnReady(Action<UIButtonComponent> p_Callback)
        {
            m_OnReady += p_Callback;
            if (Element != null)
                p_Callback?.Invoke(Element);
            return (TSelf)this;
        }

        public TSelf Bind(ref TSelf p_Target) { p_Target = (TSelf)this; return (TSelf)this; }

        private bool m_CustomBgHooked;

        internal static Color ComputeStateBackgroundColor(Color p_BaseColor, NoTransitionsButton.SelectionState p_State)
        {
            switch (p_State)
            {
                case NoTransitionsButton.SelectionState.Highlighted:
                    return Color.Lerp(p_BaseColor, Color.white, 0.22f);
                case NoTransitionsButton.SelectionState.Pressed:
                    return Color.Lerp(p_BaseColor, Color.white, 0.35f);
                case NoTransitionsButton.SelectionState.Disabled:
                    p_BaseColor.a *= 0.45f;
                    return p_BaseColor;
                default:
                    return p_BaseColor;
            }
        }

        private Color ResolveCurrentBackgroundColor()
        {
            var l_Base = m_BgColor.Value;
            if (Element?.Button != null)
            {
                if (!Element.Button.interactable)
                    return ComputeStateBackgroundColor(l_Base, NoTransitionsButton.SelectionState.Disabled);
                if (Element.Button is NoTransitionsButton l_Ntb)
                    return ComputeStateBackgroundColor(l_Base, l_Ntb.selectionState);
            }
            if (!m_Interactable)
                return ComputeStateBackgroundColor(l_Base, NoTransitionsButton.SelectionState.Disabled);
            return l_Base;
        }

        private void ApplyBackgroundColor()
        {
            if (!m_BgColor.HasValue || Element?.BgImage == null)
                return;

            // Beat Saber buttons use ButtonStaticAnimations/Animation to drive BG color on hover/normal;
            // disable them for custom-colored buttons and drive subtle hover tint cleanly via NoTransitionsButton.
            if (!m_CustomBgHooked && Element.Button != null)
            {
                m_CustomBgHooked = true;
                foreach (var l_Beh in Element.Button.GetComponents<Behaviour>())
                {
                    if (l_Beh == null) continue;
                    string l_TName = l_Beh.GetType().Name;
                    if (l_TName == "ButtonStaticAnimations" || l_TName == "Animation")
                        l_Beh.enabled = false;
                }

                if (Element.Button is NoTransitionsButton l_Ntb)
                {
                    l_Ntb.selectionStateDidChangeEvent += p_State =>
                    {
                        if (!m_BgColor.HasValue || Element?.BgImage == null)
                            return;
                        Element.BgImage._gradient = false;
                        Element.BgImage.color = ComputeStateBackgroundColor(m_BgColor.Value, p_State);
                    };
                }
            }

            Element.BgImage._gradient = false;
            Element.BgImage.color = ResolveCurrentBackgroundColor();
        }

        private sealed class ButtonHost
        {
            [UIComponent("btn")]
            public Button Btn = null;

            private readonly Action m_Callback;
            public ButtonHost(Action p_Callback) => m_Callback = p_Callback;

            [UIAction("on-click")]
            public void HandleClick() => m_Callback?.Invoke();
        }

        public void BuildUI(Transform p_Parent)
        {
            var l_Host = new ButtonHost(() => m_OnClick?.Invoke());
            string l_Tag = m_IsPrimary ? "action-button" : "button";
            string l_Bsml = $"<{l_Tag} id='btn' text=' ' on-click='on-click'/>";
            BSMLParser.Instance.Parse(l_Bsml, p_Parent.gameObject, l_Host);

            var l_Btn = l_Host.Btn;
            if (l_Btn == null)
                return;

            // Remove BSML ContentSizeFitter conflict when inside a LayoutGroup or explicitly sized
            var l_Csf = l_Btn.GetComponent<ContentSizeFitter>();
            if (l_Csf != null && (m_Width.HasValue || m_Height.HasValue || (p_Parent != null && p_Parent.GetComponent<LayoutGroup>() != null)))
            {
                l_Csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                l_Csf.verticalFit = ContentSizeFitter.FitMode.Unconstrained;
            }

            // Remove vertical padding on both BSMLButton's own StackLayoutGroup and its Content child
            // so compact buttons and 2-line modifier buttons never vertically clip text.
            var l_BtnLG = l_Btn.GetComponent<LayoutGroup>();
            if (l_BtnLG != null)
                l_BtnLG.padding = new RectOffset(1, 1, 0, 0);

            var l_ContentTr = l_Btn.transform.Find("Content");
            if (l_ContentTr != null)
            {
                var l_ContentLG = l_ContentTr.GetComponent<LayoutGroup>();
                if (l_ContentLG != null)
                    l_ContentLG.padding = new RectOffset(1, 1, 0, 0);
                if (l_ContentTr is RectTransform l_ContentRT)
                {
                    l_ContentRT.anchorMin = Vector2.zero;
                    l_ContentRT.anchorMax = Vector2.one;
                    l_ContentRT.offsetMin = new Vector2(1.5f, 0f);
                    l_ContentRT.offsetMax = new Vector2(-1.5f, 0f);
                }
            }

            var l_Comp = l_Btn.gameObject.AddComponent<UIButtonComponent>();
            l_Comp.Button = l_Btn;
            l_Comp.TMP = l_Btn.GetComponentInChildren<TextMeshProUGUI>(true);
            if (l_Comp.TMP != null)
            {
                // Disable Polyglot localizer component if present on cloned BS button prefab
                foreach (var l_Mb in l_Comp.TMP.GetComponents<MonoBehaviour>())
                {
                    if (l_Mb != null && l_Mb.GetType().Name.IndexOf("LocalizedTextMeshPro", StringComparison.Ordinal) >= 0)
                        l_Mb.enabled = false;
                }

                l_Comp.TMP.text = m_Label;
                l_Comp.TMP.fontSize = m_FontSize;
                l_Comp.TMP.richText = true;
                l_Comp.TMP.margin = Vector4.zero;
                l_Comp.TMP.lineSpacing = -12f;
                l_Comp.TMP.overflowMode = TextOverflowModes.Ellipsis;
                l_Comp.TextC = new UIButtonTextWrapper(l_Comp.TMP);
            }

            // Locate BG ImageView inside the Beat Saber button prefab
            var l_BgTransform = l_Btn.transform.Find("BG");
            l_Comp.BgImage = l_BgTransform != null
                ? l_BgTransform.GetComponent<ImageView>()
                : l_Btn.GetComponentInChildren<ImageView>(true);

            // Optional hidden icon image for modifier buttons
            var l_IconGo = new GameObject("Icon", typeof(RectTransform));
            l_IconGo.transform.SetParent(l_Btn.transform, false);
            var l_IconImg = l_IconGo.AddComponent<ImageView>();
            l_IconImg.material = UIStyles.GetNoGlowMaterial();
            l_IconImg.preserveAspect = true;
            l_IconImg.raycastTarget = false;
            l_IconGo.SetActive(false);
            l_Comp.IconImageC = l_IconImg;

            var l_LE = l_Btn.gameObject.GetComponent<LayoutElement>() ?? l_Btn.gameObject.AddComponent<LayoutElement>();
            if (m_Width.HasValue)
            {
                l_LE.preferredWidth = m_Width.Value;
                l_LE.minWidth = m_Width.Value;
            }
            if (m_Height.HasValue)
            {
                l_LE.preferredHeight = m_Height.Value;
                l_LE.minHeight = m_Height.Value;
            }

            l_Btn.interactable = m_Interactable;
            Element = l_Comp;
            ApplyBackgroundColor();
            l_Btn.gameObject.SetActive(m_Active);
            m_OnReady?.Invoke(l_Comp);
        }
    }

    internal sealed class UIPrimaryButton : UIButtonBase<UIPrimaryButton>
    {
        private UIPrimaryButton(string p_Label, Action p_OnClick) : base(true, p_Label, p_OnClick) { }
        internal static UIPrimaryButton Make(string p_Label, Action p_OnClick) => new UIPrimaryButton(p_Label, p_OnClick);
    }

    internal sealed class UISecondaryButton : UIButtonBase<UISecondaryButton>
    {
        private UISecondaryButton(string p_Label, Action p_OnClick) : base(false, p_Label, p_OnClick) { }
        internal static UISecondaryButton Make(string p_Label, Action p_OnClick) => new UISecondaryButton(p_Label, p_OnClick);
    }

    internal sealed class UIToggleComponent : MonoBehaviour
    {
        internal ToggleSetting Setting;
        internal UIToggle Owner;
        internal bool GetValue() => Owner != null ? Owner.GetValue() : (Setting != null && Setting.Value);
    }

    internal sealed class UIToggle : IUIElement
    {
        private bool m_Value;
        private bool m_Interactable = true;
        private Action<bool> m_OnChanged;
        private bool m_SuppressCallback;
        private ToggleHost m_Host;

        internal UIToggleComponent Element { get; private set; }

        private UIToggle() { }
        internal static UIToggle Make() => new UIToggle();

        internal bool GetValue() => m_Value;

        internal UIToggle SetValue(bool p_Value, bool p_Notify = true)
        {
            m_Value = p_Value;
            if (Element?.Setting != null)
            {
                m_SuppressCallback = !p_Notify;
                try
                {
                    if (m_Host != null) m_Host.Val = p_Value;
                    Element.Setting.Value = p_Value;
                }
                finally
                {
                    m_SuppressCallback = false;
                }
            }
            return this;
        }

        internal UIToggle SetInteractable(bool p_Interactable)
        {
            m_Interactable = p_Interactable;
            if (Element?.Setting != null)
                Element.Setting.Interactable = p_Interactable;
            return this;
        }

        internal UIToggle OnValueChanged(Action<bool> p_Callback) { m_OnChanged += p_Callback; return this; }
        internal UIToggle Bind(ref UIToggle p_Target) { p_Target = this; return this; }

        private sealed class ToggleHost
        {
            private readonly UIToggle m_Owner;
            [UIComponent("toggle")] public ToggleSetting Setting = null;

            private bool m_Val;
            [UIValue("val")]
            public bool Val
            {
                get => m_Val;
                set
                {
                    if (m_Val == value) return;
                    m_Val = value;
                    m_Owner.HandleChanged(value);
                }
            }

            public ToggleHost(UIToggle p_Owner, bool p_Initial)
            {
                m_Owner = p_Owner;
                m_Val = p_Initial;
            }
        }

        private void HandleChanged(bool p_Value)
        {
            m_Value = p_Value;
            if (!m_SuppressCallback)
                m_OnChanged?.Invoke(p_Value);
        }

        public void BuildUI(Transform p_Parent)
        {
            m_Host = new ToggleHost(this, m_Value);
            BSMLParser.Instance.Parse(
                "<toggle-setting id='toggle' text=' ' value='val' apply-on-change='true' bind-value='true'/>",
                p_Parent.gameObject,
                m_Host
            );

            var l_Setting = m_Host.Setting;
            if (l_Setting != null)
            {
                if (l_Setting.TextMesh != null)
                    l_Setting.TextMesh.gameObject.SetActive(false);

                var l_NameText = l_Setting.transform.Find("NameText");
                if (l_NameText != null)
                    l_NameText.gameObject.SetActive(false);

                var l_SwitchView = l_Setting.transform.Find("SwitchView") as RectTransform;
                if (l_SwitchView != null)
                {
                    l_SwitchView.anchorMin = new Vector2(0.5f, 0.5f);
                    l_SwitchView.anchorMax = new Vector2(0.5f, 0.5f);
                    l_SwitchView.anchoredPosition = Vector2.zero;
                    l_SwitchView.localScale = new Vector3(0.62f, 0.62f, 1f);
                }

                var l_LE = l_Setting.gameObject.GetComponent<LayoutElement>() ?? l_Setting.gameObject.AddComponent<LayoutElement>();
                l_LE.preferredWidth = 15f;
                l_LE.minWidth = 14f;
                l_LE.preferredHeight = 4.5f;
                l_LE.minHeight = 4.3f;
                l_Setting.Interactable = m_Interactable;

                var l_Comp = l_Setting.gameObject.AddComponent<UIToggleComponent>();
                l_Comp.Setting = l_Setting;
                l_Comp.Owner = this;
                Element = l_Comp;
            }
        }
    }

    internal sealed class UISliderComponent : MonoBehaviour
    {
        internal SliderSetting Setting;
        internal UISlider Owner;
        internal float GetValue() => Owner != null ? Owner.GetValue() : (Setting != null ? Setting.Value : 0f);
    }

    internal sealed class UISlider : IUIElement
    {
        private float m_Min = 0f;
        private float m_Max = 1f;
        private float m_Increments = 0.1f;
        private bool m_IsInteger;
        private float m_Value;
        private bool m_Interactable = true;
        private Func<float, string> m_Formatter;
        private Action<float> m_OnChanged;
        private bool m_SuppressCallback;
        private SliderHost m_Host;

        internal UISliderComponent Element { get; private set; }

        private UISlider() { }
        internal static UISlider Make() => new UISlider();

        internal float GetValue() => m_Value;
        internal UISlider SetMinValue(float p_Min) { m_Min = p_Min; return this; }
        internal UISlider SetMaxValue(float p_Max) { m_Max = p_Max; return this; }
        internal UISlider SetIncrements(float p_Inc) { m_Increments = p_Inc; return this; }
        internal UISlider SetInteger(bool p_Int) { m_IsInteger = p_Int; return this; }
        internal UISlider SetFormatter(Func<float, string> p_Formatter) { m_Formatter = p_Formatter; return this; }
        internal UISlider OnValueChanged(Action<float> p_Callback) { m_OnChanged += p_Callback; return this; }
        internal UISlider Bind(ref UISlider p_Target) { p_Target = this; return this; }

        internal UISlider SetInteractable(bool p_Interactable)
        {
            m_Interactable = p_Interactable;
            if (Element?.Setting != null)
                Element.Setting.Interactable = p_Interactable;
            return this;
        }

        internal UISlider SetValue(float p_Value, bool p_Notify = true)
        {
            m_Value = Mathf.Clamp(p_Value, m_Min, m_Max);
            if (Element?.Setting != null)
            {
                m_SuppressCallback = !p_Notify;
                try
                {
                    if (m_Host != null)
                    {
                        if (m_IsInteger)
                            m_Host.IntVal = (int)Math.Round(m_Value);
                        else
                            m_Host.FloatVal = m_Value;
                    }
                    Element.Setting.Value = m_IsInteger ? (float)Math.Round(m_Value) : m_Value;
                }
                finally
                {
                    m_SuppressCallback = false;
                }
            }
            return this;
        }

        private sealed class SliderHost
        {
            private readonly UISlider m_Owner;
            [UIComponent("slider")] public SliderSetting Setting = null;

            private float m_FloatVal;
            [UIValue("fval")]
            public float FloatVal
            {
                get => m_FloatVal;
                set
                {
                    if (Mathf.Approximately(m_FloatVal, value)) return;
                    m_FloatVal = value;
                    m_Owner.HandleChanged(value);
                }
            }

            private int m_IntVal;
            [UIValue("ival")]
            public int IntVal
            {
                get => m_IntVal;
                set
                {
                    if (m_IntVal == value) return;
                    m_IntVal = value;
                    m_Owner.HandleChanged(value);
                }
            }

            [UIAction("fmt-float")]
            public string FormatFloat(float p_Value)
                => m_Owner.m_Formatter != null ? m_Owner.m_Formatter(p_Value) : p_Value.ToString("0.00");

            [UIAction("fmt-int")]
            public string FormatInt(int p_Value)
                => m_Owner.m_Formatter != null ? m_Owner.m_Formatter(p_Value) : p_Value.ToString();

            public SliderHost(UISlider p_Owner, float p_Initial)
            {
                m_Owner = p_Owner;
                m_FloatVal = p_Initial;
                m_IntVal = (int)Math.Round(p_Initial);
            }
        }

        private void HandleChanged(float p_Value)
        {
            m_Value = p_Value;
            if (!m_SuppressCallback)
                m_OnChanged?.Invoke(p_Value);
        }

        public void BuildUI(Transform p_Parent)
        {
            m_Host = new SliderHost(this, m_Value);
            string l_IntStr = m_IsInteger ? "true" : "false";
            string l_ValKey = m_IsInteger ? "ival" : "fval";
            string l_FmtKey = m_IsInteger ? "fmt-int" : "fmt-float";
            string l_Bsml = $"<slider-setting id='slider' text=' ' min='{m_Min.ToString(System.Globalization.CultureInfo.InvariantCulture)}' max='{m_Max.ToString(System.Globalization.CultureInfo.InvariantCulture)}' increment='{m_Increments.ToString(System.Globalization.CultureInfo.InvariantCulture)}' integer-only='{l_IntStr}' formatter='{l_FmtKey}' value='{l_ValKey}' apply-on-change='true' bind-value='true' show-buttons='true'/>";
            BSMLParser.Instance.Parse(l_Bsml, p_Parent.gameObject, m_Host);

            var l_Setting = m_Host.Setting;
            if (l_Setting != null)
            {
                var l_Title = l_Setting.transform.Find("Title");
                if (l_Title != null)
                    l_Title.gameObject.SetActive(false);
                var l_NameText = l_Setting.transform.Find("NameText");
                if (l_NameText != null)
                    l_NameText.gameObject.SetActive(false);

                var l_SliderTr = l_Setting.transform.Find("BSMLSlider") as RectTransform;
                if (l_SliderTr != null)
                {
                    l_SliderTr.anchorMin = Vector2.zero;
                    l_SliderTr.anchorMax = Vector2.one;
                    l_SliderTr.offsetMin = Vector2.zero;
                    l_SliderTr.offsetMax = Vector2.zero;

                    var l_SlidingArea = l_SliderTr.Find("SlidingArea") as RectTransform;
                    if (l_SlidingArea != null)
                    {
                        l_SlidingArea.offsetMin = new Vector2(l_SlidingArea.offsetMin.x, 0f);
                        l_SlidingArea.offsetMax = new Vector2(l_SlidingArea.offsetMax.x, 0f);
                    }

                    var l_ValText = l_SliderTr.Find("SlidingArea/Value")?.GetComponent<TMP_Text>();
                    if (l_ValText != null)
                    {
                        l_ValText.fontSize = 3.0f;
                        l_ValText.overflowMode = TextOverflowModes.Overflow;
                    }
                }

                var l_LE = l_Setting.gameObject.GetComponent<LayoutElement>() ?? l_Setting.gameObject.AddComponent<LayoutElement>();
                l_LE.preferredWidth = 70f;
                l_LE.minWidth = 60f;
                l_LE.preferredHeight = 5.0f;
                l_LE.minHeight = 4.8f;
                l_Setting.Interactable = m_Interactable;

                var l_Comp = l_Setting.gameObject.AddComponent<UISliderComponent>();
                l_Comp.Setting = l_Setting;
                l_Comp.Owner = this;
                Element = l_Comp;
            }
        }
    }

    internal sealed class UITextInputComponent : MonoBehaviour
    {
        internal StringSetting Setting;
        internal LayoutElement LElement;
        internal UITextInput Owner;
        internal string GetValue() => Owner != null ? Owner.GetValue() : string.Empty;
    }

    internal sealed class UITextInput : IUIElement
    {
        private string m_PlaceHolder;
        private string m_Value = string.Empty;
        private bool m_Interactable = true;
        private Action<string> m_OnChanged;
        private Action<UITextInputComponent> m_OnReady;
        private bool m_SuppressCallback;
        private InputHost m_Host;

        internal UITextInputComponent Element { get; private set; }

        private UITextInput(string p_PlaceHolder) => m_PlaceHolder = p_PlaceHolder ?? string.Empty;

        internal static UITextInput Make(string p_PlaceHolder) => new UITextInput(p_PlaceHolder);

        internal string GetValue() => m_Value;

        internal UITextInput SetPlaceHolder(string p_Text)
        {
            string l_Next = p_Text ?? string.Empty;
            if (string.Equals(m_PlaceHolder, l_Next, StringComparison.Ordinal))
                return this;

            m_PlaceHolder = l_Next;
            if (string.IsNullOrEmpty(m_Value))
                RefreshDisplayText();
            return this;
        }

        internal UITextInput SetValue(string p_Value, bool p_Notify = true)
        {
            m_Value = p_Value ?? string.Empty;
            if (Element?.Setting != null)
            {
                m_SuppressCallback = !p_Notify;
                try
                {
                    if (m_Host != null) m_Host.Val = m_Value;
                    Element.Setting.Text = m_Value;
                }
                finally
                {
                    m_SuppressCallback = false;
                }
            }
            return this;
        }

        internal UITextInput SetInteractable(bool p_Interactable)
        {
            m_Interactable = p_Interactable;
            if (Element?.Setting != null)
                Element.Setting.Interactable = p_Interactable;
            return this;
        }

        internal UITextInput OnValueChanged(Action<string> p_Callback) { m_OnChanged += p_Callback; return this; }
        internal UITextInput OnReady(Action<UITextInputComponent> p_Callback)
        {
            m_OnReady += p_Callback;
            if (Element != null) p_Callback?.Invoke(Element);
            return this;
        }
        internal UITextInput Bind(ref UITextInput p_Target) { p_Target = this; return this; }

        private void RefreshDisplayText()
        {
            if (Element?.Setting != null)
                Element.Setting.Text = m_Value;
        }

        private sealed class InputHost
        {
            private readonly UITextInput m_Owner;
            [UIComponent("input")] public StringSetting Setting = null;

            private string m_Val = string.Empty;
            [UIValue("val")]
            public string Val
            {
                get => m_Val;
                set
                {
                    string l_Next = value ?? string.Empty;
                    if (string.Equals(m_Val, l_Next, StringComparison.Ordinal)) return;
                    m_Val = l_Next;
                    m_Owner.HandleChanged(l_Next);
                }
            }

            [UIAction("fmt")]
            public string Format(string p_Value)
                => string.IsNullOrEmpty(p_Value)
                    ? $"<color=#8899AA>{m_Owner.m_PlaceHolder}</color>"
                    : UIStyles.EscapeTMP(p_Value);

            public InputHost(UITextInput p_Owner, string p_Initial)
            {
                m_Owner = p_Owner;
                m_Val = p_Initial ?? string.Empty;
            }
        }

        private void HandleChanged(string p_Value)
        {
            m_Value = p_Value ?? string.Empty;
            if (!m_SuppressCallback)
                m_OnChanged?.Invoke(m_Value);
        }

        public void BuildUI(Transform p_Parent)
        {
            m_Host = new InputHost(this, m_Value);
            BSMLParser.Instance.Parse(
                "<string-setting id='input' text=' ' value='val' formatter='fmt' apply-on-change='true' bind-value='true'/>",
                p_Parent.gameObject,
                m_Host
            );

            var l_Setting = m_Host.Setting;
            if (l_Setting == null)
                return;

            // Hide only the left label (NameText) — keep l_Setting.TextMesh active because it renders the input value!
            var l_NameText = l_Setting.transform.Find("NameText");
            if (l_NameText != null)
                l_NameText.gameObject.SetActive(false);

            var l_ValuePicker = l_Setting.transform.Find("ValuePicker") as RectTransform;
            if (l_ValuePicker != null)
            {
                l_ValuePicker.anchorMin = Vector2.zero;
                l_ValuePicker.anchorMax = Vector2.one;
                l_ValuePicker.offsetMin = Vector2.zero;
                l_ValuePicker.offsetMax = Vector2.zero;
            }

            var l_Comp = l_Setting.gameObject.AddComponent<UITextInputComponent>();
            l_Comp.Setting = l_Setting;
            l_Comp.Owner = this;
            l_Comp.LElement = l_Setting.gameObject.GetComponent<LayoutElement>() ?? l_Setting.gameObject.AddComponent<LayoutElement>();
            l_Comp.LElement.flexibleWidth = 1f;
            l_Comp.LElement.preferredHeight = 5.2f;

            l_Setting.Interactable = m_Interactable;
            Element = l_Comp;
            RefreshDisplayText();
            m_OnReady?.Invoke(l_Comp);
        }
    }

    internal sealed class UIImage : IUIElement
    {
        private Sprite m_Sprite;
        private float? m_Width;
        private float? m_Height;
        private bool m_Active = true;

        internal ImageView Element { get; private set; }

        private UIImage(Sprite p_Sprite) => m_Sprite = p_Sprite;
        internal static UIImage Make(Sprite p_Sprite) => new UIImage(p_Sprite);

        internal UIImage SetSprite(Sprite p_Sprite)
        {
            m_Sprite = p_Sprite;
            if (Element != null)
                Element.sprite = p_Sprite;
            return this;
        }

        internal UIImage SetWidth(float p_Width) { m_Width = p_Width; return this; }
        internal UIImage SetHeight(float p_Height) { m_Height = p_Height; return this; }

        internal UIImage SetActive(bool p_Active)
        {
            m_Active = p_Active;
            if (Element != null)
                Element.gameObject.SetActive(p_Active);
            return this;
        }

        internal UIImage Bind(ref UIImage p_Target) { p_Target = this; return this; }

        public void BuildUI(Transform p_Parent)
        {
            var l_Go = new GameObject("SteamMP_Image", typeof(RectTransform));
            l_Go.transform.SetParent(p_Parent, false);

            var l_Img = l_Go.AddComponent<ImageView>();
            l_Img.material = UIStyles.GetNoGlowMaterial();
            l_Img.sprite = m_Sprite;
            l_Img.preserveAspect = true;
            l_Img.raycastTarget = false;

            var l_LE = l_Go.AddComponent<LayoutElement>();
            if (m_Width.HasValue) { l_LE.preferredWidth = m_Width.Value; l_LE.minWidth = m_Width.Value; }
            if (m_Height.HasValue) { l_LE.preferredHeight = m_Height.Value; l_LE.minHeight = m_Height.Value; }

            Element = l_Img;
            l_Go.SetActive(m_Active);
        }
    }

    internal abstract class UIListItem
    {
        internal abstract string DisplayText { get; }
        internal virtual string SubText => null;
        internal virtual Sprite Icon => null;
    }

    internal class UITextListItem : UIListItem
    {
        internal string Text { get; }
        internal string Sub { get; }
        internal TextAlignmentOptions Align { get; }

        internal override string DisplayText => Text;
        internal override string SubText => Sub;

        internal UITextListItem(string p_Text, string p_SubText = null, TextAlignmentOptions p_Align = TextAlignmentOptions.MidlineLeft)
        {
            Text = p_Text ?? string.Empty;
            Sub = p_SubText;
            Align = p_Align;
        }
    }

    internal sealed class UIVerticalList : IUIElement
    {
        private readonly List<UIListItem> m_Items = new List<UIListItem>();
        private Action<UIListItem> m_OnSelected;
        private ListHost m_Host;

        internal CustomListTableData Element { get; private set; }

        private UIVerticalList() { }
        internal static UIVerticalList Make() => new UIVerticalList();

        internal UIVerticalList OnListItemSelected(Action<UIListItem> p_Callback, bool p_Add = true)
        {
            if (p_Add)
                m_OnSelected += p_Callback;
            else
                m_OnSelected -= p_Callback;
            return this;
        }

        internal UIVerticalList Bind(ref UIVerticalList p_Target) { p_Target = this; return this; }

        internal void SetListItems(List<UIListItem> p_Items)
        {
            m_Items.Clear();
            if (p_Items != null)
                m_Items.AddRange(p_Items);

            if (Element == null)
                return;

            Element.Data.Clear();
            for (int l_I = 0; l_I < m_Items.Count; ++l_I)
            {
                var l_Item = m_Items[l_I];
                Element.Data.Add(new CustomListTableData.CustomCellInfo(l_Item.DisplayText, l_Item.SubText, l_Item.Icon));
            }
            Element.TableView?.ReloadData();
        }

        internal void SetSelectedListItem(UIListItem p_Item, bool p_Notify = true)
        {
            if (Element?.TableView == null)
                return;

            int l_Idx = p_Item != null ? m_Items.IndexOf(p_Item) : -1;
            if (l_Idx >= 0)
                Element.TableView.SelectCellWithIdx(l_Idx, p_Notify);
            else
                Element.TableView.ClearSelection();
        }

        private sealed class ListHost
        {
            private readonly UIVerticalList m_Owner;
            [UIComponent("list")] public CustomListTableData ListData = null;

            public ListHost(UIVerticalList p_Owner) => m_Owner = p_Owner;

            [UIAction("select-cell")]
            public void OnSelectCell(TableView p_Table, int p_Row)
            {
                if (p_Row >= 0 && p_Row < m_Owner.m_Items.Count)
                    m_Owner.m_OnSelected?.Invoke(m_Owner.m_Items[p_Row]);
            }
        }

        public void BuildUI(Transform p_Parent)
        {
            m_Host = new ListHost(this);
            const string c_Bsml =
                "<horizontal child-expand-width='true' child-expand-height='true' spacing='1' pad='1'>" +
                "  <list id='list' expand-cell='true' list-style='Simple' cell-size='7' select-cell='select-cell'/>" +
                "  <vertical preferred-width='8' child-expand-height='true' spacing='1'>" +
                "    <page-button event-click='list#PageUp' direction='Up' pref-width='7' pref-height='10'/>" +
                "    <page-button event-click='list#PageDown' direction='Down' pref-width='7' pref-height='10'/>" +
                "  </vertical>" +
                "</horizontal>";

            BSMLParser.Instance.Parse(c_Bsml, p_Parent.gameObject, m_Host);
            Element = m_Host.ListData;
            if (Element != null && m_Items.Count > 0)
                SetListItems(new List<UIListItem>(m_Items));
        }
    }

    internal sealed class UIScrollableBox : IUIElement
    {
        private readonly float m_Height;
        private readonly IUIElement[] m_Children;
        private ScrollRect m_ScrollRect;
        private RectTransform m_ContentRect;

        internal UIScrollableBox(float p_Height, IUIElement[] p_Children)
        {
            m_Height = p_Height;
            m_Children = p_Children ?? Array.Empty<IUIElement>();
        }

        internal UIScrollableBox Bind(ref UIScrollableBox p_Target)
        {
            p_Target = this;
            return this;
        }

        internal void ScrollToBottom()
        {
            ApplyScrollToBottomImmediate();
            if (m_ScrollRect != null && m_ScrollRect.isActiveAndEnabled)
                m_ScrollRect.StartCoroutine(Coroutine_ScrollToBottomNextFrame());
        }

        private void ApplyScrollToBottomImmediate()
        {
            if (m_ScrollRect == null)
                return;

            try
            {
                Canvas.ForceUpdateCanvases();
                if (m_ContentRect != null)
                    LayoutRebuilder.ForceRebuildLayoutImmediate(m_ContentRect);
                m_ScrollRect.verticalNormalizedPosition = 0f;
            }
            catch
            {
            }
        }

        private System.Collections.IEnumerator Coroutine_ScrollToBottomNextFrame()
        {
            yield return null;
            ApplyScrollToBottomImmediate();
        }

        private sealed class ScrollHost
        {
            [UIObject("content")]
            public GameObject Content = null;
        }

        public void BuildUI(Transform p_Parent)
        {
            var l_Root = new GameObject("SteamMP_ScrollBox", typeof(RectTransform));
            l_Root.transform.SetParent(p_Parent, false);

            var l_Bg = l_Root.AddComponent<ImageView>();
            l_Bg.material = UIStyles.GetNoGlowMaterial();
            l_Bg._gradient = false;
            l_Bg.color = UIStyles.ListBGColor;
            if (UIStyles.GetRoundRectSprite() != null)
            {
                l_Bg.sprite = UIStyles.GetRoundRectSprite();
                l_Bg.type = Image.Type.Sliced;
                l_Bg.pixelsPerUnitMultiplier = 2.0f;
            }
            l_Bg.raycastTarget = false;

            var l_LE = l_Root.AddComponent<LayoutElement>();
            l_LE.preferredHeight = m_Height;
            l_LE.minHeight = m_Height;
            l_LE.flexibleWidth = 1f;

            var l_HLG = l_Root.AddComponent<HorizontalLayoutGroup>();
            l_HLG.padding = new RectOffset(2, 2, 1, 1);
            l_HLG.childControlWidth = true;
            l_HLG.childControlHeight = true;
            l_HLG.childForceExpandWidth = true;
            l_HLG.childForceExpandHeight = true;

            var l_Host = new ScrollHost();
            BSMLParser.Instance.Parse(
                "<scroll-view child-expand-width='true'><vertical id='content' horizontal-fit='Unconstrained' vertical-fit='PreferredSize' spacing='0.6' pad='1'/></scroll-view>",
                l_Root,
                l_Host
            );

            m_ScrollRect = l_Root.GetComponentInChildren<ScrollRect>(true);
            m_ContentRect = l_Host.Content != null ? l_Host.Content.GetComponent<RectTransform>() : null;

            var l_ContentTransform = l_Host.Content != null ? l_Host.Content.transform : l_Root.transform;
            for (int l_I = 0; l_I < m_Children.Length; ++l_I)
                m_Children[l_I]?.BuildUI(l_ContentTransform);
        }
    }

    internal static class UITemplates
    {
        internal static UIVLayout FullRectLayout(params IUIElement[] p_Children)
            => UIVLayout.Make(p_Children).SetFullRect(true);

        internal static UIVLayout FullRectLayoutMainView(params IUIElement[] p_Children)
            => UIVLayout.Make(p_Children).SetFullRect(true);

        internal static UIVLayout ModalRectLayout(params IUIElement[] p_Children)
            => UIVLayout.Make(p_Children)
                .SetFullRect(true)
                .SetBackground(true, new Color(0.05f, 0.08f, 0.15f, 0.96f), true);

        internal static UIHLayout TitleBar(string p_Title)
            => UIHLayout.Make(
                UIText.Make($"<b>{p_Title}</b>")
                    .SetAlign(TextAlignmentOptions.Center)
                    .SetFontSize(3.6f)
            )
            .SetPadding(1)
            .SetBackground(true, UIStyles.TitleBarBgColor, true);

        internal static UIScrollableBox ScrollableInfos(float p_Height, params IUIElement[] p_Children)
            => new UIScrollableBox(p_Height, p_Children);
    }
}
