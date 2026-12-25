using HarmonyLib;
using IPA;
using IPA.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;
using VRUIControls;

namespace ChatPlexSDK_BS
{
    /// <summary>
    /// Main plugin class
    /// </summary>
    [Plugin(RuntimeOptions.SingleStartInit)]
    public class Plugin
    {
        internal static Hive.Versioning.Version Version     => IPA.Loader.PluginManager.GetPluginFromId("ChatPlexSDK_BS").HVersion;
        internal static string                  HarmonyID   => "com.github.hardcpp.chatplexsdk_bs";

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        private static Harmony              m_Harmony;
        private static BasicUIAudioManager  m_BasicUIAudioManager = null;
        private static Material             m_UINoGlowMaterial;
        private static TMP_FontAsset        m_UIFontAsset;
        private static VRGraphicRaycaster   m_VRGraphicRaycasterCache;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        private HMUI.ScreenSystem   m_HMUIScreenSystem;
        private List<GameObject>    m_HMUIDeactivatedScreens = new List<GameObject>();

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Called when the plugin is first loaded by IPA (either when the game starts or when the plugin is enabled if it starts disabled).
        /// </summary>
        /// <param name="p_Logger">Logger instance</param>
        [Init]
        public Plugin(IPA.Logging.Logger p_Logger)
        {
            CP_SDK.ChatPlexSDK.Configure(
                new CP_SDK.Logging.IPALogger(p_Logger),
                "BeatSaber",
                "./",
                CP_SDK.ERenderPipeline.BuiltIn
            );
            CP_SDK.ChatPlexSDK.OnAssemblyLoaded();

            CP_SDK.Unity.FontManager.Setup(p_TMPFontAssetSetup: (p_Input) =>
            {
                var l_MainFont = Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault(t => t.name == "Teko-Medium SDF");
                if (l_MainFont && p_Input)
                {
                    p_Input.material.shader = l_MainFont.material.shader;
                    p_Input.material.SetColor("_FaceColor", p_Input.material.GetColor("_FaceColor"));
                    p_Input.material.EnableKeyword("CURVED");
                    p_Input.material.EnableKeyword("UNITY_UI_CLIP_RECT");
                }

                return p_Input;
            });

            PatchUI();
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////


        [OnStart]
        public void OnApplicationStart()
        {
            CP_SDK.ChatPlexSDK.OnUnityReady();

            try
            {
                CP_SDK.ChatPlexSDK.Logger.Debug("Applying Harmony patches.");

                /// Setup harmony
                m_Harmony = new Harmony(HarmonyID);
                m_Harmony.PatchAll(Assembly.GetExecutingAssembly());
                
                CP_SDK.ChatPlexSDK.Logger.Debug("Init helpers.");
                CP_SDK_BS.Game.BeatMapsClient.Init();
                CP_SDK_BS.Game.Levels.Init();
                CP_SDK_BS.Game.Logic.Init();

                CP_SDK.ChatPlexSDK.InitModules();

                /// Register mod button
                if (CP_SDK.ChatPlexSDK.GetModules().Any(x => x.Type == CP_SDK.EIModuleBaseType.Integrated))
                {
                    CP_SDK.UI.FlowCoordinators.MainFlowCoordinator.OverrideTitle("SteamMP Suite");

                    CP_SDK.ChatPlexSDK.Logger.Debug("Adding menu button.");

                    m_BSMLInstalled = IsBSMLInstalled();
                    if (m_BSMLInstalled)
                        TrySubscribeBSMLMainMenuInit();

                    CP_SDK_BS.Game.Logic.OnMenuSceneLoaded += Logic_OnMenuSceneLoaded;
                }
            }
            catch (Exception exception)
            {
                CP_SDK.ChatPlexSDK.Logger.Error("[ChatPlexSDK_BS][Plugin.OnEnable] Error:");
                CP_SDK.ChatPlexSDK.Logger.Error(exception);
            }
        }

        [OnExit]
        public void OnApplicationQuit() 
        {
            try
            {
                UnsubscribeBSMLMainMenuInit();
                UnregisterBSMLMenuButtons();
                CP_SDK_BS.Game.SongCoreBridge.Shutdown();
                CP_SDK.ChatPlexSDK.StopModules();
                CP_SDK.ChatPlexSDK.OnUnityExit();
                CP_SDK.ChatPlexSDK.OnAssemblyExit();
            
                m_Harmony?.UnpatchSelf();
            }
            catch (Exception exception)
            {
                CP_SDK.ChatPlexSDK.Logger.Error("[ChatPlexSDK_BS][Plugin.OnExit] Error:");
                CP_SDK.ChatPlexSDK.Logger.Error(exception);
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        private Transform                              m_ModMenuRoot;
        private CP_SDK.UI.Components.CFloatingPanel    m_ModMenuPanel;
        private ModMenuFloatingView                    m_ModMenuView;
        private GameObject                             m_MenuTrackerObj;
        private MainMenuViewController                 m_MainMenuVC;
        private bool                                   m_IsScreenPresented;
        private float                                  m_LastModMenuBadgeRefresh;

        private bool                                   m_BSMLInstalled;
        private EventInfo                              m_BSMLMainMenuInitEvent;
        private Action                                 m_BSMLMainMenuInitHandler;
        private Type                                   m_BSMLBeatSaberUIType;
        private FieldInfo                              m_BSMLDiContainerField;
        private Type                                   m_BSMLMenuButtonsType;
        private Type                                   m_BSMLMenuButtonType;
        private Coroutine                              m_PendingOpenModuleCoroutine;

        private bool                                   m_BSMLRegistered;
        private object                                 m_BSMLMenuButtonsInstance;
        private MethodInfo                             m_BSMLUnregisterMethod;
        private readonly List<object>                  m_BSMLButtons = new List<object>();
        private object                                 m_BSMLSteamMPButton;
        private object                                 m_BSMLCamera2Button;
        private PropertyInfo                           m_BSMLBtnTextProp;
        private PropertyInfo                           m_BSMLBtnInteractableProp;
        private CP_SDK.IModuleBase                     m_BSMLCachedSteamMPMod;
        private PropertyInfo                           m_BSMLBadgeProp;
        private string                                 m_LastBSMLSteamMPLabel;
        private float                                  m_LastBSMLRefreshTime;

        private sealed class MenuVisibilityTracker : MonoBehaviour
        {
            internal Action OnTick;
            private void Update() => OnTick?.Invoke();
        }

        private sealed class ModMenuFloatingView : CP_SDK.UI.ViewController<ModMenuFloatingView>
        {
            private Action m_OpenModMenu;
            private Action m_OpenSteamMP;
            private Action m_OpenCamera2;
            private CP_SDK.XUI.XUISecondaryButton m_SteamMPBtn;
            private CP_SDK.XUI.XUISecondaryButton m_Camera2Btn;
            private CP_SDK.IModuleBase m_CachedSteamMPMod;
            private PropertyInfo m_MenuBadgeProp;
            private string m_LastSteamMPLabel;

            public void Configure(Action p_OpenModMenu, Action p_OpenSteamMP, Action p_OpenCamera2)
            {
                m_OpenModMenu = p_OpenModMenu;
                m_OpenSteamMP = p_OpenSteamMP;
                m_OpenCamera2 = p_OpenCamera2;
            }

            protected override void OnViewCreation()
            {
                CP_SDK.XUI.Templates.FullRectLayout(
                    CP_SDK.XUI.Templates.TitleBar("SteamMP Suite"),
                    CP_SDK.XUI.XUIPrimaryButton.Make("Mod Menu", () => m_OpenModMenu?.Invoke()),
                    CP_SDK.XUI.XUISecondaryButton.Make("Steam Multiplayer", () => m_OpenSteamMP?.Invoke())
                        .Bind(ref m_SteamMPBtn),
                    CP_SDK.XUI.XUISecondaryButton.Make("Camera2", () => m_OpenCamera2?.Invoke())
                        .Bind(ref m_Camera2Btn)
                )
                .SetSpacing(1.5f)
                .SetPadding(2)
                .SetBackground(true, null, true)
                .BuildUI(transform);

                RefreshModuleButtons();
            }

            protected override void OnViewActivation()
            {
                RefreshModuleButtons();
            }

            public void RefreshModuleButtons()
            {
                try
                {
                    var l_Modules = CP_SDK.ChatPlexSDK.GetModules();
                    var l_SteamMP = l_Modules.FirstOrDefault(x => x.Name == "Steam Multiplayer");
                    var l_Camera2 = l_Modules.FirstOrDefault(x => x.Name == "Camera2");

                    if (m_SteamMPBtn != null && m_SteamMPBtn.Element != null)
                    {
                        bool l_Present = l_SteamMP != null;
                        bool l_Enabled = l_Present && l_SteamMP.IsEnabled;
                        m_SteamMPBtn.SetActive(l_Present);
                        m_SteamMPBtn.SetInteractable(l_Enabled);

                        string l_Label = "Steam Multiplayer";
                        if (l_Enabled)
                        {
                            if (!ReferenceEquals(m_CachedSteamMPMod, l_SteamMP))
                            {
                                m_CachedSteamMPMod = l_SteamMP;
                                m_MenuBadgeProp = l_SteamMP.GetType().GetProperty(
                                    "MenuBadgeText",
                                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                                );
                            }

                            var l_DynamicLabel = m_MenuBadgeProp?.GetValue(l_SteamMP) as string;
                            if (!string.IsNullOrEmpty(l_DynamicLabel))
                                l_Label = l_DynamicLabel;
                        }

                        if (!string.Equals(m_LastSteamMPLabel, l_Label, StringComparison.Ordinal))
                        {
                            m_LastSteamMPLabel = l_Label;
                            m_SteamMPBtn.SetText(l_Label);
                        }
                    }

                    if (m_Camera2Btn != null && m_Camera2Btn.Element != null)
                    {
                        bool l_Present = l_Camera2 != null;
                        bool l_Enabled = l_Present && l_Camera2.IsEnabled;
                        m_Camera2Btn.SetActive(l_Present);
                        m_Camera2Btn.SetInteractable(l_Enabled);
                    }
                }
                catch
                {
                }
            }
        }

        private void RefreshVRGraphicRaycasters()
        {
            try
            {
                m_VRGraphicRaycasterCache = Resources.FindObjectsOfTypeAll<VRGraphicRaycaster>()
                    .FirstOrDefault(y => y != null && y._physicsRaycaster != null && y.gameObject.scene.name != "DontDestroyOnLoad");

                if (!m_VRGraphicRaycasterCache)
                    return;

                var l_Phys = m_VRGraphicRaycasterCache._physicsRaycaster;

                if (CP_SDK.UI.ScreenSystem.Instance != null)
                {
                    foreach (var l_Ray in CP_SDK.UI.ScreenSystem.Instance.GetComponentsInChildren<VRGraphicRaycaster>(true))
                        l_Ray.SetField("_physicsRaycaster", l_Phys);
                }

                if (m_ModMenuRoot != null)
                {
                    foreach (var l_Ray in m_ModMenuRoot.GetComponentsInChildren<VRGraphicRaycaster>(true))
                        l_Ray.SetField("_physicsRaycaster", l_Phys);
                }
            }
            catch (Exception l_Ex)
            {
                CP_SDK.ChatPlexSDK.Logger.Warning($"[ChatPlexSDK_BS][RefreshVRGraphicRaycasters] {l_Ex.Message}");
            }
        }

        private static bool IsBSMLInstalled()
            => IPA.Loader.PluginManager.GetPluginFromId("BeatSaberMarkupLanguage") != null;

        private void EnsureBSMLTypesCached()
        {
            if (m_BSMLMenuButtonsType != null && m_BSMLMenuButtonType != null && m_BSMLBeatSaberUIType != null)
                return;

            foreach (var l_Asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (m_BSMLMenuButtonsType == null)
                    m_BSMLMenuButtonsType = l_Asm.GetType("BeatSaberMarkupLanguage.MenuButtons.MenuButtons", false);
                if (m_BSMLMenuButtonType == null)
                    m_BSMLMenuButtonType = l_Asm.GetType("BeatSaberMarkupLanguage.MenuButtons.MenuButton", false);
                if (m_BSMLBeatSaberUIType == null)
                    m_BSMLBeatSaberUIType = l_Asm.GetType("BeatSaberMarkupLanguage.BeatSaberUI", false);

                if (m_BSMLMenuButtonsType != null && m_BSMLMenuButtonType != null && m_BSMLBeatSaberUIType != null)
                    break;
            }

            if (m_BSMLBeatSaberUIType != null && m_BSMLDiContainerField == null)
                m_BSMLDiContainerField = m_BSMLBeatSaberUIType.GetField("diContainer", BindingFlags.NonPublic | BindingFlags.Static);
        }

        private bool IsBSMLReady()
        {
            EnsureBSMLTypesCached();
            if (m_BSMLMenuButtonsType == null || m_BSMLMenuButtonType == null)
                return false;

            /// Avoid triggering BSML's "Tried getting DiContainer/MenuButtons too early!" error before Zenject finishes installing
            if (m_BSMLDiContainerField != null)
            {
                var l_Di = m_BSMLDiContainerField.GetValue(null) as Zenject.DiContainer;
                if (l_Di == null || l_Di.IsInstalling)
                    return false;
            }

            return true;
        }

        private void TrySubscribeBSMLMainMenuInit()
        {
            if (m_BSMLMainMenuInitEvent != null && m_BSMLMainMenuInitHandler != null)
                return;

            try
            {
                Type l_AwaiterType = Type.GetType("BeatSaberMarkupLanguage.Util.MainMenuAwaiter, BSML", false);
                if (l_AwaiterType == null)
                {
                    foreach (var l_Asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        l_AwaiterType = l_Asm.GetType("BeatSaberMarkupLanguage.Util.MainMenuAwaiter", false);
                        if (l_AwaiterType != null)
                            break;
                    }
                }

                if (l_AwaiterType == null)
                    return;

                var l_Event = l_AwaiterType.GetEvent("MainMenuInitializing", BindingFlags.Public | BindingFlags.Static);
                if (l_Event == null)
                    return;

                Action l_Handler = OnBSMLMainMenuInitializing;
                l_Event.AddEventHandler(null, l_Handler);

                m_BSMLMainMenuInitEvent   = l_Event;
                m_BSMLMainMenuInitHandler = l_Handler;
            }
            catch (Exception l_Ex)
            {
                CP_SDK.ChatPlexSDK.Logger.Warning($"[ChatPlexSDK_BS][TrySubscribeBSMLMainMenuInit] {l_Ex.InnerException?.Message ?? l_Ex.Message}");
            }
        }

        private void UnsubscribeBSMLMainMenuInit()
        {
            if (m_BSMLMainMenuInitEvent == null || m_BSMLMainMenuInitHandler == null)
                return;

            try
            {
                m_BSMLMainMenuInitEvent.RemoveEventHandler(null, m_BSMLMainMenuInitHandler);
            }
            catch { }

            m_BSMLMainMenuInitEvent   = null;
            m_BSMLMainMenuInitHandler = null;
        }

        private void OnBSMLMainMenuInitializing()
        {
            TryRegisterBSMLMenuButtons();
            RefreshLeftModMenuVisibility();
        }

        private bool TryRegisterBSMLMenuButtons()
        {
            try
            {
                if (!IsBSMLReady())
                    return false;

                var l_InstanceProp = m_BSMLMenuButtonsType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                var l_CurrentInstance = l_InstanceProp?.GetValue(null);
                if (l_CurrentInstance == null)
                    return false;

                if (m_BSMLRegistered)
                {
                    if (ReferenceEquals(l_CurrentInstance, m_BSMLMenuButtonsInstance))
                        return true;

                    /// BSML recreated MenuButtons after a menu soft reload (Settings -> OK / language switch)
                    CP_SDK.ChatPlexSDK.Logger.Info("[ChatPlexSDK_BS] Detected new BSML MenuButtons instance after soft reload; re-registering buttons.");
                    m_BSMLButtons.Clear();
                    m_BSMLSteamMPButton       = null;
                    m_BSMLCamera2Button       = null;
                    m_BSMLMenuButtonsInstance = null;
                    m_LastBSMLSteamMPLabel    = null;
                    m_BSMLRegistered          = false;
                }

                var l_RegisterMethod = m_BSMLMenuButtonsType.GetMethod("RegisterButton", new[] { m_BSMLMenuButtonType });
                var l_UnregisterMethod = m_BSMLMenuButtonsType.GetMethod("UnregisterButton", new[] { m_BSMLMenuButtonType });
                var l_Ctor = m_BSMLMenuButtonType.GetConstructor(new[] { typeof(string), typeof(string), typeof(Action), typeof(bool) });
                if (l_RegisterMethod == null || l_Ctor == null)
                    return false;

                var l_Modules = CP_SDK.ChatPlexSDK.GetModules();
                var l_SteamMP = l_Modules.FirstOrDefault(x => x.Name == "Steam Multiplayer");
                var l_Camera2 = l_Modules.FirstOrDefault(x => x.Name == "Camera2");

                var l_ModBtn = l_Ctor.Invoke(new object[] { "SteamMP Suite", "Open SteamMP 1.47 Mod Suite Menu", new Action(OnModButtonPressed), true });
                l_RegisterMethod.Invoke(l_CurrentInstance, new[] { l_ModBtn });
                m_BSMLButtons.Add(l_ModBtn);

                if (l_SteamMP != null)
                {
                    m_BSMLSteamMPButton = l_Ctor.Invoke(new object[] { "Steam Multiplayer", "Open Steam Co-op Multiplayer Lobby", new Action(OnSteamMultiplayerPressed), l_SteamMP.IsEnabled });
                    l_RegisterMethod.Invoke(l_CurrentInstance, new[] { m_BSMLSteamMPButton });
                    m_BSMLButtons.Add(m_BSMLSteamMPButton);
                }

                if (l_Camera2 != null)
                {
                    m_BSMLCamera2Button = l_Ctor.Invoke(new object[] { "Camera2", "Open Camera2 Settings", new Action(OnCamera2Pressed), l_Camera2.IsEnabled });
                    l_RegisterMethod.Invoke(l_CurrentInstance, new[] { m_BSMLCamera2Button });
                    m_BSMLButtons.Add(m_BSMLCamera2Button);
                }

                m_BSMLMenuButtonsInstance = l_CurrentInstance;
                m_BSMLUnregisterMethod = l_UnregisterMethod;
                m_BSMLBtnTextProp = m_BSMLMenuButtonType.GetProperty("Text", BindingFlags.Public | BindingFlags.Instance);
                m_BSMLBtnInteractableProp = m_BSMLMenuButtonType.GetProperty("Interactable", BindingFlags.Public | BindingFlags.Instance);
                m_BSMLRegistered = true;

                if (m_ModMenuRoot != null && m_ModMenuRoot.gameObject.activeSelf)
                    m_ModMenuRoot.gameObject.SetActive(false);

                RefreshBSMLMenuButtons();
                CP_SDK.ChatPlexSDK.Logger.Info("[ChatPlexSDK_BS] Registered SteamMP Suite buttons in native BSML MODS tab.");
                return true;
            }
            catch (Exception l_Ex)
            {
                CP_SDK.ChatPlexSDK.Logger.Warning($"[ChatPlexSDK_BS][TryRegisterBSMLMenuButtons] {l_Ex.InnerException?.Message ?? l_Ex.Message}");
                return false;
            }
        }

        private void UnregisterBSMLMenuButtons()
        {
            if (!m_BSMLRegistered || m_BSMLMenuButtonsInstance == null || m_BSMLUnregisterMethod == null)
                return;

            try
            {
                foreach (var l_Btn in m_BSMLButtons)
                {
                    if (l_Btn != null)
                        m_BSMLUnregisterMethod.Invoke(m_BSMLMenuButtonsInstance, new[] { l_Btn });
                }
            }
            catch
            {
            }

            m_BSMLButtons.Clear();
            m_BSMLSteamMPButton = null;
            m_BSMLCamera2Button = null;
            m_BSMLRegistered = false;
        }

        private void RefreshBSMLMenuButtons()
        {
            if (!m_BSMLRegistered)
                return;

            try
            {
                var l_Modules = CP_SDK.ChatPlexSDK.GetModules();
                var l_SteamMP = l_Modules.FirstOrDefault(x => x.Name == "Steam Multiplayer");
                var l_Camera2 = l_Modules.FirstOrDefault(x => x.Name == "Camera2");

                if (m_BSMLSteamMPButton != null && l_SteamMP != null)
                {
                    bool l_Enabled = l_SteamMP.IsEnabled;
                    m_BSMLBtnInteractableProp?.SetValue(m_BSMLSteamMPButton, l_Enabled);

                    string l_Label = "Steam Multiplayer";
                    if (l_Enabled)
                    {
                        if (!ReferenceEquals(m_BSMLCachedSteamMPMod, l_SteamMP))
                        {
                            m_BSMLCachedSteamMPMod = l_SteamMP;
                            m_BSMLBadgeProp = l_SteamMP.GetType().GetProperty(
                                "MenuBadgeText",
                                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                            );
                        }

                        var l_Dynamic = m_BSMLBadgeProp?.GetValue(l_SteamMP) as string;
                        if (!string.IsNullOrEmpty(l_Dynamic))
                            l_Label = l_Dynamic;
                    }

                    if (!string.Equals(m_LastBSMLSteamMPLabel, l_Label, StringComparison.Ordinal))
                    {
                        m_LastBSMLSteamMPLabel = l_Label;
                        m_BSMLBtnTextProp?.SetValue(m_BSMLSteamMPButton, l_Label);
                    }
                }

                if (m_BSMLCamera2Button != null && l_Camera2 != null)
                    m_BSMLBtnInteractableProp?.SetValue(m_BSMLCamera2Button, l_Camera2.IsEnabled);
            }
            catch
            {
            }
        }

        /// <summary>
        /// On menu scene loaded
        /// </summary>
        private void Logic_OnMenuSceneLoaded()
        {
            m_MainMenuVC = Resources.FindObjectsOfTypeAll<MainMenuViewController>().FirstOrDefault();
            RefreshVRGraphicRaycasters();

            if (m_MenuTrackerObj == null)
            {
                m_MenuTrackerObj = new GameObject("BeatSaberPlus_MenuTracker");
                GameObject.DontDestroyOnLoad(m_MenuTrackerObj);
                var l_Tracker = m_MenuTrackerObj.AddComponent<MenuVisibilityTracker>();
                l_Tracker.OnTick = RefreshLeftModMenuVisibility;
            }

            m_BSMLInstalled = IsBSMLInstalled();
            if (m_BSMLInstalled)
            {
                TrySubscribeBSMLMainMenuInit();
                TryRegisterBSMLMenuButtons();
                RefreshLeftModMenuVisibility();
                return;
            }

            if (m_ModMenuPanel != null)
            {
                RefreshLeftModMenuVisibility();
                return;
            }

            try
            {
                m_ModMenuRoot = new GameObject("BeatSaberPlus_LeftModMenu").transform;
                GameObject.DontDestroyOnLoad(m_ModMenuRoot);

                m_ModMenuPanel = CP_SDK.UI.UISystem.FloatingPanelFactory.Create("BSPlusLeftMenu", m_ModMenuRoot);
                m_ModMenuPanel.SetSize(new Vector2(48f, 38f));
                m_ModMenuPanel.SetTransformDirect(new Vector3(-2.45f, 1.42f, 1.85f), new Vector3(0f, -45f, 0f));
                m_ModMenuPanel.SetBackground(true);
                m_ModMenuPanel.SetRadius(140f);

                m_ModMenuView = CP_SDK.UI.UISystem.CreateViewController<ModMenuFloatingView>();
                m_ModMenuView.Configure(OnModButtonPressed, OnSteamMultiplayerPressed, OnCamera2Pressed);
                m_ModMenuPanel.SetViewController(m_ModMenuView);

                RefreshLeftModMenuVisibility();
            }
            catch (Exception l_Ex)
            {
                CP_SDK.ChatPlexSDK.Logger.Error("[ChatPlexSDK_BS][Plugin.Logic_OnMenuSceneLoaded] Failed to create left mod menu:");
                CP_SDK.ChatPlexSDK.Logger.Error(l_Ex);
            }
        }

        private void RefreshLeftModMenuVisibility()
        {
            if (CP_SDK.ChatPlexSDK.ActiveGenericScene != CP_SDK.EGenericScene.Menu)
            {
                if (m_ModMenuRoot != null && m_ModMenuRoot.gameObject.activeSelf)
                    m_ModMenuRoot.gameObject.SetActive(false);
                return;
            }

            if (m_BSMLInstalled)
            {
                if (m_ModMenuRoot != null && m_ModMenuRoot.gameObject.activeSelf)
                    m_ModMenuRoot.gameObject.SetActive(false);

                if (Time.realtimeSinceStartup - m_LastBSMLRefreshTime >= 0.5f)
                {
                    m_LastBSMLRefreshTime = Time.realtimeSinceStartup;
                    if (TryRegisterBSMLMenuButtons())
                        RefreshBSMLMenuButtons();
                }
                return;
            }

            if (m_ModMenuRoot == null)
                return;

            if (m_MainMenuVC == null)
                m_MainMenuVC = Resources.FindObjectsOfTypeAll<MainMenuViewController>().FirstOrDefault();

            bool l_Visible = !m_IsScreenPresented
                && m_MainMenuVC != null
                && m_MainMenuVC.isActiveAndEnabled;

            bool l_WasVisible = m_ModMenuRoot.gameObject.activeSelf;
            if (l_WasVisible != l_Visible)
            {
                m_ModMenuRoot.gameObject.SetActive(l_Visible);
                if (l_Visible)
                {
                    m_LastModMenuBadgeRefresh = Time.realtimeSinceStartup;
                    m_ModMenuView?.RefreshModuleButtons();
                }
            }
            else if (l_Visible && Time.realtimeSinceStartup - m_LastModMenuBadgeRefresh >= 0.5f)
            {
                m_LastModMenuBadgeRefresh = Time.realtimeSinceStartup;
                m_ModMenuView?.RefreshModuleButtons();
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        private static void EnsureInputModuleEnabled()
        {
            var l_Input = Resources.FindObjectsOfTypeAll<UnityEngine.EventSystems.BaseInputModule>()
                .FirstOrDefault(m => m != null && m.gameObject.activeInHierarchy);
            if (l_Input != null && !l_Input.enabled)
                l_Input.enabled = true;
        }

        private void RunWhenMainFlowReady(Action p_Action)
        {
            var l_GameMFC = Resources.FindObjectsOfTypeAll<global::MainFlowCoordinator>().FirstOrDefault();
            if (l_GameMFC == null || !l_GameMFC.isInTransition)
            {
                EnsureInputModuleEnabled();
                p_Action?.Invoke();
                EnsureInputModuleEnabled();
                return;
            }

            if (m_PendingOpenModuleCoroutine != null)
            {
                CP_SDK.Unity.MTCoroutineStarter.Stop(m_PendingOpenModuleCoroutine);
                m_PendingOpenModuleCoroutine = null;
            }

            m_PendingOpenModuleCoroutine = CP_SDK.Unity.MTCoroutineStarter.Start(Coroutine_RunAfterMainFlowTransition(l_GameMFC, p_Action));
        }

        private System.Collections.IEnumerator Coroutine_RunAfterMainFlowTransition(global::MainFlowCoordinator p_GameMFC, Action p_Action)
        {
            float l_Deadline = Time.realtimeSinceStartup + 2.0f;
            while (p_GameMFC != null && p_GameMFC.isInTransition && Time.realtimeSinceStartup < l_Deadline)
                yield return null;

            m_PendingOpenModuleCoroutine = null;

            if (CP_SDK.ChatPlexSDK.ActiveGenericScene != CP_SDK.EGenericScene.Menu)
                yield break;

            EnsureInputModuleEnabled();
            p_Action?.Invoke();
            EnsureInputModuleEnabled();
        }

        /// <summary>
        /// When the mod button is pressed
        /// </summary>
        private void OnModButtonPressed()
            => RunWhenMainFlowReady(() => CP_SDK.UI.FlowCoordinators.MainFlowCoordinator.Instance().Present(true));

        private void OnSteamMultiplayerPressed()
            => OpenIntegratedModule("Steam Multiplayer");

        private void OnCamera2Pressed()
            => OpenIntegratedModule("Camera2");

        private void OpenIntegratedModule(string p_ModuleName)
        {
            RunWhenMainFlowReady(() =>
            {
                var l_FC = CP_SDK.UI.FlowCoordinators.MainFlowCoordinator.Instance();
                l_FC.Present(true);

                var l_Mod = CP_SDK.ChatPlexSDK.GetModules().FirstOrDefault(x => x.Name == p_ModuleName);
                if (l_Mod != null && l_Mod.IsEnabled)
                {
                    var l_Views = l_Mod.GetSettingsViewControllers();
                    if (l_Views.Item1 != null)
                        l_FC.ChangeViewControllers(l_Views.Item1, l_Views.Item2, l_Views.Item3);
                }
            });
        }
        /// <summary>
        /// On text message received
        /// </summary>
        /// <param name="p_Service">Source service</param>
        /// <param name="p_Message">Message</param>
        private void Service_Discrete_OnTextMessageReceived(CP_SDK.Chat.Interfaces.IChatService p_Service, CP_SDK.Chat.Interfaces.IChatMessage p_Message)
        {
            if (p_Message.Message.Length > 2 && p_Message.Message[0] == '!')
            {
                string l_LMessage = p_Message.Message.ToLower();

                if (l_LMessage.StartsWith("!bsplusversion"))
                {
                    p_Service.SendTextMessage(p_Message.Channel,
                        $"! @{p_Message.Sender.DisplayName} The current BS+ version is "
                        + $"{Version.Major}.{Version.Minor}.{Version.Patch}!"
                        + $" The game version is "
                        + $"{Application.version}");
                }
                else if (l_LMessage.StartsWith("!bsprofile"))
                {
                    var l_Message = $"! @{p_Message.Sender.DisplayName} You can find the streamer's ";

                    if (IPA.Loader.PluginManager.GetPluginFromId("ScoreSaber") != null)
                        l_Message += $" ScoreSaber Profile at https://scoresaber.com/u/{CP_SDK_BS.Game.UserPlatform.GetUserID() ?? "unk"} ";

                    if (IPA.Loader.PluginManager.GetPluginFromId("BeatLeader") != null)
                        l_Message += $" BeatLeader Profile at https://www.beatleader.xyz/u/{CP_SDK_BS.Game.UserPlatform.GetUserID() ?? "unk"} ";

                    p_Service.SendTextMessage(p_Message.Channel, l_Message);
                }
                /*else if (l_LMessage.StartsWith("!score") && CP_SDK.ChatPlexSDK.ActiveGenericScene == CP_SDK.EGenericScene.Menu)
                {
                    var l_LevelCompletionData = SDK.Game.Logic.LevelCompletionData;
                    if (l_LevelCompletionData != null)
                    {
                        var l_MaxMultiplied     = l_LevelCompletionData.MaxMultipliedScore;
                        var l_MultipliedScore   = l_LevelCompletionData.Results.multipliedScore;
                        var l_Percentage        = SDK.Game.Levels.GetScorePercentage(l_MaxMultiplied, l_MultipliedScore);

                        p_Service.SendTextMessage(
                            p_Message.Channel,
                            $"! Acc: {(l_Percentage * 100):F2}"
                        );
                    }
                }*/
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Patch UI system
        /// </summary>
        private void PatchUI()
        {
            CP_SDK.UI.UISystem.FloatingPanelFactory = new CP_SDK_BS.UI.DefaultFactoriesOverrides.BS_FloatingPanelFactory();

            CP_SDK.UI.UISystem.UILayer = LayerMask.NameToLayer("UI");

            CP_SDK.UI.UISystem.Override_UnityComponent_Image            = typeof(HMUI.ImageView);
            CP_SDK.UI.UISystem.Override_UnityComponent_TextMeshProUGUI  = typeof(HMUI.CurvedTextMeshPro);

            CP_SDK.UI.UISystem.Override_GetUIFont = () =>
            {
                if (!m_UIFontAsset)
                    m_UIFontAsset = CP_SDK_BS.UI.GameFont.GetGameFont()
                                 ?? Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault(t => t.name == "Teko-Medium SDF")
                                 ?? Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault();

                return m_UIFontAsset;
            };
            CP_SDK.UI.UISystem.Override_GetUIFontSharedMaterial = () => CP_SDK_BS.UI.GameFont.GetGameFontSharedMaterial();

            CP_SDK.UI.UISystem.Override_GetUIMaterial = () =>
            {
                if (m_UINoGlowMaterial == null)
                {
                    m_UINoGlowMaterial = Resources.FindObjectsOfTypeAll<Material>().Where(x => x.name == "UINoGlow").FirstOrDefault();

                    if (m_UINoGlowMaterial != null)
                    {
                        m_UINoGlowMaterial = Material.Instantiate(m_UINoGlowMaterial);
                        m_UINoGlowMaterial.name += " (CP_SDK Clone)";
                    }
                }

                return m_UINoGlowMaterial;
            };
            CP_SDK.UI.UISystem.Override_OnClick = (p_MonoBehavior) =>
            {
                if (!m_BasicUIAudioManager || CP_SDK.ChatPlexSDK.ActiveGenericScene != CP_SDK.EGenericScene.Menu)
                    m_BasicUIAudioManager = Resources.FindObjectsOfTypeAll<BasicUIAudioManager>().FirstOrDefault();

                m_BasicUIAudioManager?.HandleButtonClickEvent();
            };

            CP_SDK.UI.UISystem.OnScreenCreated = (x) =>
            {
                if (x.GetComponent<VRGraphicRaycaster>())
                    return;

                if (!m_VRGraphicRaycasterCache)
                    m_VRGraphicRaycasterCache = Resources.FindObjectsOfTypeAll<VRGraphicRaycaster>().FirstOrDefault(y => y._physicsRaycaster != null);

                if (m_VRGraphicRaycasterCache)
                    x.gameObject.AddComponent<VRGraphicRaycaster>().SetField("_physicsRaycaster", m_VRGraphicRaycasterCache._physicsRaycaster);
            };

            ////////////////////////////////////////////////////////////////////////////
            ////////////////////////////////////////////////////////////////////////////

            CP_SDK.UI.ScreenSystem.OnCreated += () =>
            {
                var l_Instance = CP_SDK.UI.ScreenSystem.Instance;
                l_Instance.LeftScreen.SetTransformDirect(new Vector3(-2.47f, 0.00f, -1.30f), new Vector3(0.0f, -55.0f, 0.0f));
                l_Instance.LeftScreen.SetRadius(140.0f);

                l_Instance.TopScreen.SetRadius(140.0f);
                l_Instance.MainScreen.SetRadius(140.0f);

                l_Instance.RightScreen.SetTransformDirect(new Vector3(2.47f, 0.00f, -1.30f), new Vector3(0.0f, 55.0f, 0.0f));
                l_Instance.RightScreen.SetRadius(140.0f);
            };
            CP_SDK.UI.ScreenSystem.OnPresent += ScreenSystem_OnPresent;
            CP_SDK.UI.ScreenSystem.OnDismiss += ScreenSystem_OnDismiss;

            ////////////////////////////////////////////////////////////////////////////
            ////////////////////////////////////////////////////////////////////////////

            /// Fix Shader & font fallbacks on menu reload
            CP_SDK_BS.Game.Logic.OnMenuSceneLoaded += () =>
            {
                if (m_UINoGlowMaterial)
                {
                    var l_OriginalMaterial = Resources.FindObjectsOfTypeAll<Material>().FirstOrDefault(x => x.name == "UINoGlow");
                    if (l_OriginalMaterial)
                        m_UINoGlowMaterial.shader = l_OriginalMaterial.shader;
                }

                var l_CurvedFontMat = CP_SDK_BS.UI.GameFont.GetGameFontSharedMaterial();
                if (l_CurvedFontMat)
                {
                    var l_OrigFontMat = Resources.FindObjectsOfTypeAll<Material>().LastOrDefault(t => t.name == "Teko-Medium SDF Curved Softer");
                    if (l_OrigFontMat)
                        l_CurvedFontMat.shader = l_OrigFontMat.shader;
                    l_CurvedFontMat.EnableKeyword("CURVED");
                    l_CurvedFontMat.EnableKeyword("UNITY_UI_CLIP_RECT");
                }

                CP_SDK_BS.UI.GameFont.RefreshGameFontFallbacks();
                m_UIFontAsset = CP_SDK_BS.UI.GameFont.GetGameFont() ?? m_UIFontAsset;
            };
        }
        /// <summary>
        /// Screen system on present
        /// </summary>
        private void ScreenSystem_OnPresent()
        {
            void DeactivateScreenSafe(HMUI.Screen p_HMUIScreen)
            {
                if (!p_HMUIScreen || !p_HMUIScreen.gameObject.activeSelf)
                    return;

                m_HMUIDeactivatedScreens.Add(p_HMUIScreen.gameObject);
                p_HMUIScreen.gameObject.SetActive(false);
            }

            if (m_HMUIScreenSystem == null || !m_HMUIScreenSystem)
            {
                m_HMUIDeactivatedScreens.Clear();
                m_HMUIScreenSystem = CP_SDK_BS.UI.HMUIUIUtils.GameHMUIScreenSystem;
            }

            if (!m_HMUIScreenSystem)
                return;

            m_IsScreenPresented = true;
            RefreshLeftModMenuVisibility();

            m_HMUIDeactivatedScreens.Clear();
            DeactivateScreenSafe(m_HMUIScreenSystem.leftScreen);
            DeactivateScreenSafe(m_HMUIScreenSystem.mainScreen);
            DeactivateScreenSafe(m_HMUIScreenSystem.rightScreen);
            DeactivateScreenSafe(m_HMUIScreenSystem.bottomScreen);
            DeactivateScreenSafe(m_HMUIScreenSystem.topScreen);

            CP_SDK.UI.ScreenSystem.Instance.transform.localScale = m_HMUIScreenSystem.transform.localScale;
            RefreshVRGraphicRaycasters();
        }
        /// <summary>
        /// Screen system on dismiss
        /// </summary>
        private void ScreenSystem_OnDismiss()
        {
            for (var l_I = 0; l_I < m_HMUIDeactivatedScreens.Count; ++l_I)
            {
                if (m_HMUIDeactivatedScreens[l_I])
                    m_HMUIDeactivatedScreens[l_I].SetActive(true);
            }

            m_HMUIDeactivatedScreens.Clear();

            m_IsScreenPresented = false;
            RefreshLeftModMenuVisibility();
        }
    }
}
