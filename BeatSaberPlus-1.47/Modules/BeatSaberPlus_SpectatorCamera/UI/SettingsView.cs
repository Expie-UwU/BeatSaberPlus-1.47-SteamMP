using CP_SDK.XUI;
using UnityEngine;

namespace ChatPlexMod_SpectatorCamera.UI
{
    internal sealed class SettingsView : CP_SDK.UI.ViewController<SettingsView>
    {
        private XUISlider m_FOV;
        private XUISlider m_PosSmooth;
        private XUISlider m_RotSmooth;
        private XUISlider m_ZOffset;
        private XUISlider m_YOffset;
        private bool m_PreventChanges;

        protected override sealed void OnViewCreation()
        {
            var l_Cfg = SCConfig.Instance;

            Templates.FullRectLayoutMainView(
                Templates.TitleBar("Spectator Camera (FOV & Stabilization)"),

                XUIText.Make("Field of View (FOV)"),
                XUISlider.Make()
                    .SetMinValue(60f).SetMaxValue(120f).SetIncrements(1f).SetInteger(true)
                    .SetValue(l_Cfg.FOV)
                    .OnValueChanged(_ => OnChanged())
                    .Bind(ref m_FOV),

                XUIText.Make("Position Stabilization (Smoothing)"),
                XUISlider.Make()
                    .SetMinValue(0f).SetMaxValue(15f).SetIncrements(0.5f)
                    .SetValue(l_Cfg.PosSmooth)
                    .OnValueChanged(_ => OnChanged())
                    .Bind(ref m_PosSmooth),

                XUIText.Make("Rotation Stabilization (Smoothing)"),
                XUISlider.Make()
                    .SetMinValue(0f).SetMaxValue(15f).SetIncrements(0.5f)
                    .SetValue(l_Cfg.RotSmooth)
                    .OnValueChanged(_ => OnChanged())
                    .Bind(ref m_RotSmooth),

                XUIText.Make("Camera Z Offset (Back/Forward)"),
                XUISlider.Make()
                    .SetMinValue(-1.5f).SetMaxValue(0.5f).SetIncrements(0.05f)
                    .SetValue(l_Cfg.ZOffset)
                    .OnValueChanged(_ => OnChanged())
                    .Bind(ref m_ZOffset),

                XUIText.Make("Camera Y Offset (Up/Down)"),
                XUISlider.Make()
                    .SetMinValue(-0.5f).SetMaxValue(0.5f).SetIncrements(0.05f)
                    .SetValue(l_Cfg.YOffset)
                    .OnValueChanged(_ => OnChanged())
                    .Bind(ref m_YOffset)
            )
            .SetBackground(true, null, true)
            .BuildUI(transform);
        }

        protected override sealed void OnViewDeactivation()
        {
            SCConfig.Instance.Save();
        }

        private void OnChanged()
        {
            if (m_PreventChanges)
                return;

            var l_Cfg = SCConfig.Instance;
            l_Cfg.FOV = m_FOV.Element.GetValue();
            l_Cfg.PosSmooth = m_PosSmooth.Element.GetValue();
            l_Cfg.RotSmooth = m_RotSmooth.Element.GetValue();
            l_Cfg.ZOffset = m_ZOffset.Element.GetValue();
            l_Cfg.YOffset = m_YOffset.Element.GetValue();
            l_Cfg.Save();

            SpectatorCamera.Instance?.ApplySettings();
        }
    }
}
