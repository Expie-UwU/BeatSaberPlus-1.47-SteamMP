using BGLib.Polyglot;
using CP_SDK.Unity.Extensions;
using HarmonyLib;
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BeatSaberPlus_GameTweaker.Patches
{
    /// <summary>
    /// PlayerSettingsPanelController modifier
    /// </summary>
    [HarmonyPatch]
    public class PPlayerSettingsPanelController : PlayerSettingsPanelController
    {
        private static Toggle                                 m_LeftHandedToggle                                    = null;
        private static EnvironmentEffectsFilterPresetDropdown m_EnvironmentEffectsFilterDefaultPresetDropdown       = null;
        private static EnvironmentEffectsFilterPresetDropdown m_EnvironmentEffectsFilterExpertPlusPresetDropdown    = null;
        private static Toggle                                 m_ReduceDebrisToggle                                  = null;
        private static Toggle                                 m_NoTextsAndHudsToggle                                = null;
        private static Toggle                                 m_AdvanceHudToggle                                    = null;
        private static PlayerHeightSettingsController         m_PlayerHeightSettingsController                      = null;
        private static Toggle                                 m_AutomaticPlayerHeightToggle                         = null;
        private static FormattedFloatListSettingsController   m_SfxVolumeSettingsController                         = null;
        private static FormattedFloatListSettingsController   m_SaberTrailIntensitySettingsController               = null;
        private static Toggle                                 m_HideNoteSpawnEffectToggle                           = null;
        private static Toggle                                 m_AdaptiveSfxToggle                                   = null;
        private static NoteJumpDurationTypeSettingsDropdown   m_NoteJumpDurationTypeSettingsDropdown                = null;
        private static FormattedFloatListSettingsController   m_NoteJumpFixedDurationSettingsController             = null;
        private static NoteJumpStartBeatOffsetDropdown        m_NoteJumpStartBeatOffsetDropdown                     = null;

        private static GameObject                             m_OverrideLightsIntensitySetting                      = null;

        private static CP_SDK.UI.Components.CSlider m_CustomReactionTime;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Prefix
        /// </summary>
        [HarmonyPatch(typeof(PlayerSettingsPanelController))]
        [HarmonyPatch(nameof(PlayerSettingsPanelController.SetLayout), new Type[] { typeof(PlayerSettingsPanelController.PlayerSettingsPanelLayout) })]
        [HarmonyPrefix]
        internal static void SetLayout_Prefix(  ref Toggle                                  ____leftHandedToggle,
                                                ref EnvironmentEffectsFilterPresetDropdown  ____environmentEffectsFilterDefaultPresetDropdown,
                                                ref EnvironmentEffectsFilterPresetDropdown  ____environmentEffectsFilterExpertPlusPresetDropdown,
                                                ref Toggle                                  ____reduceDebrisToggle,
                                                ref Toggle                                  ____noTextsAndHudsToggle,
                                                ref Toggle                                  ____advanceHudToggle,
                                                ref PlayerHeightSettingsController          ____playerHeightSettingsController,
                                                ref Toggle                                  ____automaticPlayerHeightToggle,
                                                ref FormattedFloatListSettingsController    ____sfxVolumeSettingsController,
                                                ref FormattedFloatListSettingsController    ____saberTrailIntensitySettingsController,
                                                ref NoteJumpStartBeatOffsetDropdown         ____noteJumpStartBeatOffsetDropdown,
                                                ref Toggle                                  ____hideNoteSpawnEffectToggle,
                                                ref Toggle                                  ____adaptiveSfxToggle,
                                                ref NoteJumpDurationTypeSettingsDropdown    ____noteJumpDurationTypeSettingsDropdown,
                                                ref FormattedFloatListSettingsController    ____noteJumpFixedDurationSettingsController)
        {
            m_LeftHandedToggle                                  = ____leftHandedToggle;
            m_EnvironmentEffectsFilterDefaultPresetDropdown     = ____environmentEffectsFilterDefaultPresetDropdown;
            m_EnvironmentEffectsFilterExpertPlusPresetDropdown  = ____environmentEffectsFilterExpertPlusPresetDropdown;
            m_ReduceDebrisToggle                                = ____reduceDebrisToggle;
            m_NoTextsAndHudsToggle                              = ____noTextsAndHudsToggle;
            m_AdvanceHudToggle                                  = ____advanceHudToggle;
            m_PlayerHeightSettingsController                    = ____playerHeightSettingsController;
            m_AutomaticPlayerHeightToggle                       = ____automaticPlayerHeightToggle;
            m_SfxVolumeSettingsController                       = ____sfxVolumeSettingsController;
            m_SaberTrailIntensitySettingsController             = ____saberTrailIntensitySettingsController;
            m_NoteJumpStartBeatOffsetDropdown                   = ____noteJumpStartBeatOffsetDropdown;
            m_HideNoteSpawnEffectToggle                         = ____hideNoteSpawnEffectToggle;
            m_AdaptiveSfxToggle                                 = ____adaptiveSfxToggle;
            m_NoteJumpDurationTypeSettingsDropdown              = ____noteJumpDurationTypeSettingsDropdown;
            m_NoteJumpFixedDurationSettingsController           = ____noteJumpFixedDurationSettingsController;

            if (!GTConfig.Instance.Enabled)
                return;

            try
            {
                if (!m_CustomReactionTime && m_NoteJumpFixedDurationSettingsController && m_NoteJumpFixedDurationSettingsController.values != null && m_NoteJumpFixedDurationSettingsController.values.Length > 0)
                {
                    var l_StartReactTime        = m_NoteJumpFixedDurationSettingsController.values[0];
                    var l_NewReactionTimeList   = new List<float>();
                    for (float l_Value = l_StartReactTime; l_Value <= 1.000f; l_Value += 0.001f)
                        l_NewReactionTimeList.Add(l_Value);

                    if (m_NoteJumpFixedDurationSettingsController)
                    {
                        m_NoteJumpFixedDurationSettingsController.values = l_NewReactionTimeList.ToArray();
                        m_NoteJumpFixedDurationSettingsController.GetInitValues(out var _, out var __);
                        if (m_NoteJumpFixedDurationSettingsController.transform.childCount > 2)
                            m_NoteJumpFixedDurationSettingsController.transform.GetChild(2).transform.localScale = Vector3.zero;

                        m_CustomReactionTime = CP_SDK.UI.UISystem.SliderFactory.Create("", m_NoteJumpFixedDurationSettingsController.transform);
                        m_CustomReactionTime.RTransform.anchorMin = new Vector2(0.5f, 0.5f);
                        m_CustomReactionTime.RTransform.anchorMax = new Vector2(1.0f, 0.5f);
                        m_CustomReactionTime.RTransform.sizeDelta = new Vector2(0.0f, 5.0f);
                        m_CustomReactionTime.SetColor(ColorU.ToUnityColor("#404040"));
                        m_CustomReactionTime.SetMinValue(200);
                        m_CustomReactionTime.SetMaxValue(1000f);
                        m_CustomReactionTime.SetIncrements(1f);
                        m_CustomReactionTime.SetInteger(true);
                        m_CustomReactionTime.SetFormatter(CP_SDK.UI.ValueFormatters.MillisecondsShort);
                        m_CustomReactionTime.OnValueChanged((x) =>
                        {
                            var l_Values = m_NoteJumpFixedDurationSettingsController.values;
                            if (l_Values != null && l_Values.Length > 0)
                            {
                                int l_ValueIndex = Mathf.Clamp((int)(x - (l_StartReactTime * 1000f)), 0, l_Values.Length - 1);
                                m_NoteJumpFixedDurationSettingsController.SetValue(l_Values[l_ValueIndex], true);
                            }
                        });
                        m_CustomReactionTime.SetValue((int)(m_NoteJumpFixedDurationSettingsController.value * 1000f), false);
                    }
                }
            }
            catch (System.Exception)
            {

            }

            /// Apply
            SetReorderEnabled(GTConfig.Instance.PlayerOptions.ReorderPlayerSettings, GTConfig.Instance.PlayerOptions.OverrideLightIntensityOption);
            SetLightsOptionMerging(GTConfig.Instance.PlayerOptions.MergeLightPressetOptions);
        }
        /// <summary>
        /// Refresh prefix
        /// </summary>
        [HarmonyPatch(typeof(PlayerSettingsPanelController))]
        [HarmonyPatch(nameof(PlayerSettingsPanelController.Refresh), new Type[] { })]
        [HarmonyPostfix]
        internal static void Refresh_Postfix()
        {
            if (!GTConfig.Instance.Enabled)
                return;

            if (GTConfig.Instance.PlayerOptions.MergeLightPressetOptions
                && m_EnvironmentEffectsFilterDefaultPresetDropdown
                && m_EnvironmentEffectsFilterExpertPlusPresetDropdown)
            {
                try
                {
                    m_EnvironmentEffectsFilterExpertPlusPresetDropdown.SelectCellWithValue(m_EnvironmentEffectsFilterDefaultPresetDropdown.GetSelectedItemValue());
                }
                catch(System.Exception)
                {

                }
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        private static void SafeSetAsFirstSibling(Component p_Comp, bool p_UseParent)
        {
            if (p_Comp == null || !p_Comp)
                return;

            var l_Target = p_UseParent ? p_Comp.transform.parent : p_Comp.transform;
            if (l_Target != null && l_Target)
                l_Target.SetAsFirstSibling();
        }

        /// <summary>
        /// Set if the effect is enabled
        /// </summary>
        /// <param name="p_Enabled">New state</param>
        internal static void SetReorderEnabled(bool p_Enabled, bool p_AddOverrideLightsIntensityOption)
        {
            if (m_EnvironmentEffectsFilterDefaultPresetDropdown == null || m_NoteJumpStartBeatOffsetDropdown == null || m_SfxVolumeSettingsController == null)
                return;

            var l_LayoutGroup = m_EnvironmentEffectsFilterDefaultPresetDropdown.transform.parent?.parent?.GetComponent<VerticalLayoutGroup>();
            if (l_LayoutGroup != null)
                l_LayoutGroup.enabled = true;

            if (p_AddOverrideLightsIntensityOption && (m_OverrideLightsIntensitySetting == null || !m_OverrideLightsIntensitySetting))
            {
                var l_SourceParent = m_EnvironmentEffectsFilterDefaultPresetDropdown.transform.parent;
                if (l_SourceParent != null && l_SourceParent.parent != null)
                {
                    m_OverrideLightsIntensitySetting = GameObject.Instantiate(
                        l_SourceParent.gameObject,
                        l_SourceParent.parent
                    );

                    var l_DropdownGO = m_OverrideLightsIntensitySetting.transform.Find("SimpleTextDropDown")?.gameObject
                                    ?? m_OverrideLightsIntensitySetting.GetComponentInChildren<HMUI.SimpleTextDropdown>(true)?.gameObject
                                    ?? m_OverrideLightsIntensitySetting.GetComponentInChildren<HMUI.DropdownWithTableView>(true)?.gameObject;
                    if (l_DropdownGO != null)
                        GameObject.DestroyImmediate(l_DropdownGO);

                    var l_Localized = m_OverrideLightsIntensitySetting.GetComponentInChildren<LocalizedTextMeshProUGUI>(true);
                    if (l_Localized != null)
                        l_Localized.enabled = false;

                    var l_Label = m_OverrideLightsIntensitySetting.GetComponentInChildren<TextMeshProUGUI>(true);
                    if (l_Label != null)
                        l_Label.text = "Override lights intensity";

                    var l_Slider = CP_SDK.UI.UISystem.SliderFactory.Create("", m_OverrideLightsIntensitySetting.transform);
                    l_Slider.RTransform.anchorMin = new Vector2(0.5f, 0.5f);
                    l_Slider.RTransform.anchorMax = new Vector2(1.0f, 0.5f);
                    l_Slider.RTransform.sizeDelta = new Vector2(0.0f, 5.0f);
                    l_Slider.SetColor(ColorU.ToUnityColor("#404040"));
                    l_Slider.SetMinValue(0.0f);
                    l_Slider.SetMaxValue(10.0f);
                    l_Slider.SetIncrements(0.01f);
                    l_Slider.SetFormatter(CP_SDK.UI.ValueFormatters.Percentage);
                    l_Slider.SetValue(GTConfig.Instance.PlayerOptions.OverrideLightIntensity);
                    l_Slider.OnValueChanged((x) =>
                    {
                        GTConfig.Instance.PlayerOptions.OverrideLightIntensity = (float)x;
                        GTConfig.Instance.Save();
                    });
                }
            }
            else if (!p_AddOverrideLightsIntensityOption && m_OverrideLightsIntensitySetting != null && m_OverrideLightsIntensitySetting)
            {
                GameObject.DestroyImmediate(m_OverrideLightsIntensitySetting);
                m_OverrideLightsIntensitySetting = null;
            }

            if (p_Enabled)
            {
                SafeSetAsFirstSibling(m_SaberTrailIntensitySettingsController, true);
                SafeSetAsFirstSibling(m_HideNoteSpawnEffectToggle, true);
                SafeSetAsFirstSibling(m_ReduceDebrisToggle, true);
                SafeSetAsFirstSibling(m_AdaptiveSfxToggle, true);
                SafeSetAsFirstSibling(m_SfxVolumeSettingsController, true);
                SafeSetAsFirstSibling(m_LeftHandedToggle, true);
                SafeSetAsFirstSibling(m_AutomaticPlayerHeightToggle, true);
                SafeSetAsFirstSibling(m_EnvironmentEffectsFilterExpertPlusPresetDropdown, true);
                SafeSetAsFirstSibling(m_EnvironmentEffectsFilterDefaultPresetDropdown, true);
                if (m_OverrideLightsIntensitySetting != null && m_OverrideLightsIntensitySetting) m_OverrideLightsIntensitySetting.transform.SetAsFirstSibling();
                SafeSetAsFirstSibling(m_AdvanceHudToggle, true);
                SafeSetAsFirstSibling(m_NoTextsAndHudsToggle, true);
                SafeSetAsFirstSibling(m_NoteJumpFixedDurationSettingsController, false);
                SafeSetAsFirstSibling(m_NoteJumpStartBeatOffsetDropdown, true);
                SafeSetAsFirstSibling(m_NoteJumpDurationTypeSettingsDropdown, false);
                SafeSetAsFirstSibling(m_PlayerHeightSettingsController, false);
            }
            else
            {
                SafeSetAsFirstSibling(m_HideNoteSpawnEffectToggle, true);
                SafeSetAsFirstSibling(m_ReduceDebrisToggle, true);
                SafeSetAsFirstSibling(m_AdvanceHudToggle, true);
                SafeSetAsFirstSibling(m_NoTextsAndHudsToggle, true);
                SafeSetAsFirstSibling(m_SaberTrailIntensitySettingsController, true);
                if (m_OverrideLightsIntensitySetting != null && m_OverrideLightsIntensitySetting) m_OverrideLightsIntensitySetting.transform.SetAsFirstSibling();
                SafeSetAsFirstSibling(m_EnvironmentEffectsFilterExpertPlusPresetDropdown, true);
                SafeSetAsFirstSibling(m_EnvironmentEffectsFilterDefaultPresetDropdown, true);

                SafeSetAsFirstSibling(m_NoteJumpFixedDurationSettingsController, false);
                SafeSetAsFirstSibling(m_NoteJumpStartBeatOffsetDropdown, true);
                SafeSetAsFirstSibling(m_NoteJumpDurationTypeSettingsDropdown, false);

                SafeSetAsFirstSibling(m_AdaptiveSfxToggle, true);
                SafeSetAsFirstSibling(m_SfxVolumeSettingsController, true);
                SafeSetAsFirstSibling(m_LeftHandedToggle, true);
                SafeSetAsFirstSibling(m_PlayerHeightSettingsController, false);
                SafeSetAsFirstSibling(m_AutomaticPlayerHeightToggle, true);
            }
        }
        /// <summary>
        /// Should merge the two lights options
        /// </summary>
        /// <param name="p_Enabled"></param>
        internal static void SetLightsOptionMerging(bool p_Enabled)
        {
            if (m_EnvironmentEffectsFilterDefaultPresetDropdown)
            {
                m_EnvironmentEffectsFilterDefaultPresetDropdown.didSelectCellWithIdxEvent -= OnLightSettingChanged;

                if (p_Enabled)
                    m_EnvironmentEffectsFilterDefaultPresetDropdown.didSelectCellWithIdxEvent += OnLightSettingChanged;
            }

            if (m_EnvironmentEffectsFilterExpertPlusPresetDropdown)
                m_EnvironmentEffectsFilterExpertPlusPresetDropdown.transform.parent.gameObject.SetActive(!p_Enabled);
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// On light preset change, replicate to the hidden one
        /// </summary>
        /// <param name="p_CellIndex"></param>
        private static void OnLightSettingChanged(int p_CellIndex, EnvironmentEffectsFilterPreset p_Setting)
        {
            if (!m_EnvironmentEffectsFilterExpertPlusPresetDropdown)
                return;

            m_EnvironmentEffectsFilterExpertPlusPresetDropdown.SelectCellWithValue(p_Setting);
        }
    }
}
