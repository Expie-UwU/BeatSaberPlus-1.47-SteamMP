using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.MenuButtons;
using ChatPlexMod_SteamMultiplayer.Core;
using ChatPlexMod_SteamMultiplayer.Game;
using ChatPlexMod_SteamMultiplayer.Network;
using ChatPlexMod_SteamMultiplayer.UI.Toolkit;
using HarmonyLib;
using HMUI;
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer
{
    /// <summary>
    /// Standalone Steam Lobbies & P2P Multiplayer controller for Beat Saber 1.47.0 (BSML + SongCore).
    /// </summary>
    internal sealed class SteamMultiplayer
    {
        internal static SteamMultiplayer Instance { get; private set; }

        internal bool IsEnabled => SMConfig.Instance.Enabled;

        internal SteamLobbyManager LobbyManager { get; private set; }
        internal SteamP2PTransport Transport { get; private set; }
        internal GameplaySync GameplaySync { get; private set; }
        internal AvatarSyncManager AvatarSync { get; private set; }

        internal enum ELeftPanelMode
        {
            Modifiers,
            QuickSongs,
            Settings
        }

        internal static bool IsSelectingSongInSolo { get; set; }
        internal static bool IsEditingAvatarFromLobby { get; set; }

        private static MethodInfo s_Camera2NotifyStateChanged;
        private static int s_Camera2LastAsmCount = -1;

        public static bool IsInSteamLobby
            => Instance?.LobbyManager != null && Instance.LobbyManager.IsInLobby;

        public static bool IsSteamSpectating
            => Instance?.GameplaySync != null && Instance.GameplaySync.IsSpectating;

        public static Vector3 SpectatorOriginPos
            => Instance?.GameplaySync != null ? Instance.GameplaySync.CurrentSpectatorOriginPos : Vector3.zero;

        public static Quaternion SpectatorOriginRot
            => Instance?.GameplaySync != null ? Instance.GameplaySync.CurrentSpectatorOriginRot : Quaternion.identity;

        internal static void EnsureStarted()
        {
            if (Instance != null)
                return;

            Instance = new SteamMultiplayer();
            Instance.OnEnable();
        }

        internal static void EnsureStopped()
        {
            if (Instance == null)
                return;

            try { Instance.OnDisable(); }
            catch (Exception l_Ex) { Logger.Instance?.Error(l_Ex); }
            finally { Instance = null; }
        }

        public static void NotifyCamera2StateChanged()
        {
            try
            {
                if (s_Camera2NotifyStateChanged == null)
                {
                    var l_Assemblies = AppDomain.CurrentDomain.GetAssemblies();
                    if (l_Assemblies.Length != s_Camera2LastAsmCount)
                    {
                        s_Camera2LastAsmCount = l_Assemblies.Length;
                        var l_Type = Type.GetType("Camera2.SDK.MultiplayerSources, Camera2");
                        if (l_Type == null)
                        {
                            for (int l_I = 0; l_I < l_Assemblies.Length; ++l_I)
                            {
                                l_Type = l_Assemblies[l_I].GetType("Camera2.SDK.MultiplayerSources", false);
                                if (l_Type != null)
                                    break;
                            }
                        }

                        s_Camera2NotifyStateChanged = l_Type?.GetMethod("NotifyStateChanged", BindingFlags.Public | BindingFlags.Static);
                    }
                }

                s_Camera2NotifyStateChanged?.Invoke(null, null);
            }
            catch
            {
            }
        }

        internal static void OnNativeAvatarEditorFinished(MainFlowCoordinator p_MainFC = null, FlowCoordinator p_ChildFC = null)
        {
            IsEditingAvatarFromLobby = false;
            var l_Inst = Instance;
            var l_GameMFC = p_MainFC ?? Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
            var l_Child = p_ChildFC ?? l_GameMFC?._childFlowCoordinator;
            if (l_GameMFC != null && l_Child != null)
            {
                l_GameMFC.DismissFlowCoordinator(
                    l_Child,
                    ViewController.AnimationDirection.Horizontal,
                    () =>
                    {
                        l_Inst?.AvatarSync?.ForceRepublishLocalSkin();
                        l_Inst?.PresentLobby();
                    },
                    true
                );
            }
            else
            {
                MainThreadDispatcher.Enqueue(() =>
                {
                    l_Inst?.AvatarSync?.ForceRepublishLocalSkin();
                    l_Inst?.PresentLobby();
                });
            }
        }

        internal string MenuBadgeText
        {
            get
            {
                if (LobbyManager != null && LobbyManager.IsInLobby)
                {
                    int l_Count = LobbyManager.GetMembersSnapshot().Count;
                    return $"Steam Co-op ({l_Count}p)";
                }
                return "Steam Co-op";
            }
        }

        internal ELeftPanelMode LeftPanelMode => m_LeftPanelMode;

        private Harmony m_Harmony;
        private MenuButton m_MenuButton;
        private bool m_MenuButtonRegistered;
        private UI.SteamMPFlowCoordinator m_FlowCoordinator;
        private UI.LobbyView m_LobbyView;
        private UI.LobbyModifiersView m_ModifiersView;
        private UI.SongListView m_SongListView;
        private UI.LobbySettingsView m_SettingsView;
        private UI.PlayersResultsView m_PlayersResultsView;
        private ELeftPanelMode m_LeftPanelMode = ELeftPanelMode.Modifiers;

        private Transform m_HudRoot;
        private FloatingPanelWrapper m_HudPanel;
        private UI.ScoreboardHUDView m_HudView;
        private Vector3 m_HudPanelBaseScale = Vector3.one;

        private Transform m_RankRoot;
        private FloatingPanelWrapper m_RankPanel;
        private RankHUDView m_RankView;

        private Transform m_BannerRoot;
        private FloatingPanelWrapper m_BannerPanel;
        private TopBannerView m_BannerView;

        private float m_LastMenuScoreRefreshTime;
        private float m_LastRankRefreshTime;
        private string m_SpectateTargetName;
        private int m_SpectateIndex;
        private int m_SpectateTotal;
        private Coroutine m_PendingPresentCoroutine;

        private sealed class RankHUDView : SteamMPViewController
        {
            private UIText m_Text;
            private string m_SpectatingName;
            private string m_LastRenderedText;

            protected override void OnViewCreation()
            {
                UITemplates.FullRectLayout(
                    UIText.Make("1/1")
                        .SetAlign(TextAlignmentOptions.Center)
                        .SetFontSize(8.5f)
                        .Bind(ref m_Text)
                )
                .SetPadding(0)
                .BuildUI(transform);
            }

            public void SetSpectating(
                string p_TargetName,
                int p_Index,
                int p_Total,
                string p_LiveStats = null,
                string p_PresetName = null,
                string p_DiffBadge = null,
                bool p_IsLateJoin = false)
            {
                m_SpectatingName = p_TargetName;
                if (!string.IsNullOrEmpty(p_TargetName))
                {
                    string l_SafeName = UI.ScoreFormatHelper.EscapeTMP(p_TargetName);
                    string l_ModePrefix = p_IsLateJoin
                        ? "<color=#55CCFF>[SPEC]</color>"
                        : "<color=#FF5555>FAILED</color>";
                    string l_DiffPart = string.IsNullOrEmpty(p_DiffBadge) ? string.Empty : $" {p_DiffBadge}";
                    string l_StatsBlock = string.IsNullOrEmpty(p_LiveStats)
                        ? string.Empty
                        : $"\n<size=38%>{p_LiveStats}</size>";
                    string l_CamLabel = UI.SMLoc.Pick("Cam", "Камера");
                    string l_AngleHint = UI.SMLoc.Pick("[Stick L/R or C] Angle", "[Стик L/R или C] Ракурс");
                    string l_SwitchLoc = p_Total > 1 ? UI.SMLoc.Pick("[R-Trigger / Tab] Player  |  ", "[R-Trigger / Tab] Игрок  |  ") : string.Empty;
                    string l_ExitHint = UI.SMLoc.Pick("[Hold L-Trigger / Pause] Exit", "[Удерж. L-Trigger / Пауза] Выход");
                    string l_SpecTitle = UI.SMLoc.Pick("SPECTATING", "НАБЛЮДЕНИЕ");
                    string l_PresetFmt = string.IsNullOrEmpty(p_PresetName)
                        ? string.Empty
                        : $"<color=#FFD54F>{l_CamLabel}: {UI.ScoreFormatHelper.EscapeTMP(p_PresetName)}</color>  |  ";
                    string l_Formatted = $"<size=42%>{l_ModePrefix}  <color=#55CCFF>{l_SpecTitle}: <b>{l_SafeName}</b></color>{l_DiffPart} <color=#AAAAAA>({p_Index}/{p_Total})</color></size>{l_StatsBlock}\n<size=26%><color=#CCCCCC>{l_PresetFmt}{l_AngleHint}  |  {l_SwitchLoc}{l_ExitHint}</color></size>";

                    if (string.Equals(m_LastRenderedText, l_Formatted, StringComparison.Ordinal))
                        return;
                    m_LastRenderedText = l_Formatted;

                    MainThreadDispatcher.Enqueue(() =>
                    {
                        if (m_Text != null && m_Text.Element != null)
                            m_Text.SetText(l_Formatted);
                    });
                }
            }

            public void SetRank(int p_Rank, int p_Total, int p_Delta, bool p_HasDelta, bool p_FullCombo)
            {
                if (!string.IsNullOrEmpty(m_SpectatingName))
                    return;

                string l_RankColor = p_Rank == 1 ? "#FFD700" : "#55CCFF";
                string l_DeltaStr = "";
                if (p_HasDelta)
                {
                    string l_Sign = p_Delta >= 0 ? "+" : "";
                    string l_DeltaColor = p_Delta >= 0 ? "#55FF55" : "#FF9966";
                    l_DeltaStr = $"  <size=70%><color={l_DeltaColor}>{l_Sign}{p_Delta:N0}</color></size>";
                }
                string l_FcStr = p_FullCombo ? " <size=65%><color=#55FF55>FC</color></size>" : "";
                string l_Formatted = $"<b><color={l_RankColor}>{p_Rank}</color><color=#AAAAAA>/{p_Total}</color></b>{l_DeltaStr}{l_FcStr}";

                if (string.Equals(m_LastRenderedText, l_Formatted, StringComparison.Ordinal))
                    return;
                m_LastRenderedText = l_Formatted;

                MainThreadDispatcher.Enqueue(() =>
                {
                    if (m_Text != null && m_Text.Element != null)
                        m_Text.SetText(l_Formatted);
                });
            }
        }

        private sealed class TopBannerView : SteamMPViewController
        {
            private UIText m_Text;

            protected override void OnViewCreation()
            {
                UITemplates.FullRectLayout(
                    UIText.Make("Steam Multiplayer")
                        .SetAlign(TextAlignmentOptions.Center)
                        .SetFontSize(3.6f)
                        .Bind(ref m_Text)
                )
                .SetPadding(2)
                .SetBackground(true, new Color(0.12f, 0.14f, 0.22f, 0.85f), true)
                .BuildUI(transform);
            }

            public void SetStatus(string p_Text)
            {
                MainThreadDispatcher.Enqueue(() =>
                {
                    if (m_Text != null && m_Text.Element != null)
                        m_Text.SetText(p_Text);
                });
            }
        }

        private void OnEnable()
        {
            LobbyManager = new SteamLobbyManager();
            Transport = new SteamP2PTransport(LobbyManager);
            LobbyManager.Transport = Transport;
            GameplaySync = new GameplaySync(LobbyManager);
            AvatarSync = new AvatarSyncManager(LobbyManager);

            Transport.OnPacketReceived += LobbyManager.HandlePacket;
            LobbyManager.OnStateChanged += OnLobbyStateChanged;
            LobbyManager.OnScoreChanged += OnLobbyScoreChanged;
            LobbyManager.OnStartRequested += OnStartRequested;
            GameplaySync.OnLaunchError += OnLaunchError;
            GameplaySync.OnSpectatorStateChanged += OnSpectatorStateChanged;
            GameLifecycle.OnSceneChanged += OnSceneChanged;
            GameLifecycle.OnMenuSceneLoaded += OnMenuSceneLoaded;

            m_Harmony = new Harmony("com.github.expiuwu.steammp.multiplayer");
            m_Harmony.PatchAll(Assembly.GetExecutingAssembly());

            Transport.Initialize();
            LobbyManager.Initialize();
            GameplaySync.Initialize();
            AvatarSync.Initialize();
        }

        private void OnDisable()
        {
            CancelPendingPresent();
            IsSelectingSongInSolo = false;
            IsEditingAvatarFromLobby = false;

            UnregisterMenuButton();

            MainThreadDispatcher.Enqueue(() => Patches.MainMenuIntegrationHelper.RefreshOnlineButtonLabel());

            m_Harmony?.UnpatchSelf();
            m_Harmony = null;

            GameLifecycle.OnMenuSceneLoaded -= OnMenuSceneLoaded;
            GameLifecycle.OnSceneChanged -= OnSceneChanged;

            if (AvatarSync != null)
            {
                AvatarSync.Shutdown();
                AvatarSync = null;
            }

            if (GameplaySync != null)
            {
                GameplaySync.OnLaunchError -= OnLaunchError;
                GameplaySync.OnSpectatorStateChanged -= OnSpectatorStateChanged;
                GameplaySync.Shutdown();
                GameplaySync = null;
            }

            if (Transport != null && LobbyManager != null)
                Transport.OnPacketReceived -= LobbyManager.HandlePacket;

            if (LobbyManager != null)
            {
                LobbyManager.OnStateChanged -= OnLobbyStateChanged;
                LobbyManager.OnScoreChanged -= OnLobbyScoreChanged;
                LobbyManager.OnStartRequested -= OnStartRequested;
                LobbyManager.Shutdown();
                LobbyManager = null;
            }

            if (Transport != null)
            {
                Transport.Shutdown();
                Transport = null;
            }

            UI.SteamAvatarCache.Shutdown();
            Audio.LobbySoundPlayer.Shutdown();
            GitHubUpdateChecker.Shutdown();

            DestroyHUD();
            DestroyBanner();
            DestroyViewController(ref m_PlayersResultsView);
            DestroyViewController(ref m_SettingsView);
            DestroyViewController(ref m_SongListView);
            DestroyViewController(ref m_ModifiersView);
            DestroyViewController(ref m_LobbyView);

            if (m_FlowCoordinator != null && m_FlowCoordinator)
                UnityEngine.Object.Destroy(m_FlowCoordinator.gameObject);
            m_FlowCoordinator = null;
        }

        private static void DestroyViewController<T>(ref T p_VC) where T : ViewController
        {
            if (p_VC != null && p_VC)
                UnityEngine.Object.Destroy(p_VC.gameObject);
            p_VC = null;
        }

        internal void EnsureMenuButtonRegistered() => TryRegisterMenuButton();

        internal void OnMainMenuActivated()
        {
            TryRegisterMenuButton();
            if (m_HudPanel == null)
                CreateHUD();
            if (m_BannerPanel == null)
                CreateBanner();
            UpdateBanner();
        }

        private void TryRegisterMenuButton()
        {
            if (m_MenuButtonRegistered)
                return;

            try
            {
                if (MenuButtons.Instance == null)
                    return;

                m_MenuButton = new MenuButton(
                    MenuBadgeText,
                    "Play Beat Saber with Steam friends via Steam Lobbies & P2P!",
                    () => PresentLobby()
                );
                MenuButtons.Instance.RegisterButton(m_MenuButton);
                m_MenuButtonRegistered = true;
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Debug($"[SteamMultiplayer.TryRegisterMenuButton] Deferred: {l_Ex.Message}");
            }
        }

        private void UnregisterMenuButton()
        {
            if (!m_MenuButtonRegistered || m_MenuButton == null)
                return;

            try
            {
                MenuButtons.Instance?.UnregisterButton(m_MenuButton);
            }
            catch
            {
            }
            m_MenuButtonRegistered = false;
            m_MenuButton = null;
        }

        private void EnsureViewControllersCreated()
        {
            if (m_LobbyView == null || !m_LobbyView)
                m_LobbyView = BeatSaberUI.CreateViewController<UI.LobbyView>();
            if (m_ModifiersView == null || !m_ModifiersView)
                m_ModifiersView = BeatSaberUI.CreateViewController<UI.LobbyModifiersView>();
            if (m_SongListView == null || !m_SongListView)
                m_SongListView = BeatSaberUI.CreateViewController<UI.SongListView>();
            if (m_SettingsView == null || !m_SettingsView)
                m_SettingsView = BeatSaberUI.CreateViewController<UI.LobbySettingsView>();
            if (m_PlayersResultsView == null || !m_PlayersResultsView)
                m_PlayersResultsView = BeatSaberUI.CreateViewController<UI.PlayersResultsView>();
            if (m_FlowCoordinator == null || !m_FlowCoordinator)
                m_FlowCoordinator = BeatSaberUI.CreateFlowCoordinator<UI.SteamMPFlowCoordinator>();
        }

        private ViewController GetLeftViewControllerForMode(ELeftPanelMode p_Mode)
        {
            EnsureViewControllersCreated();
            switch (p_Mode)
            {
                case ELeftPanelMode.QuickSongs: return m_SongListView;
                case ELeftPanelMode.Settings:   return m_SettingsView;
                default:                        return m_ModifiersView;
            }
        }

        internal void SetLeftPanelMode(ELeftPanelMode p_Mode)
        {
            m_LeftPanelMode = p_Mode;
            MainThreadDispatcher.Enqueue(() =>
            {
                EnsureViewControllersCreated();
                var l_LeftView = GetLeftViewControllerForMode(m_LeftPanelMode);
                m_FlowCoordinator?.SwitchLeftViewController(l_LeftView);

                m_LobbyView?.RefreshUI();
                if (m_LeftPanelMode == ELeftPanelMode.QuickSongs)
                    m_SongListView?.RenderPage();
                else if (m_LeftPanelMode == ELeftPanelMode.Settings)
                    m_SettingsView?.RefreshUI();
                else
                    m_ModifiersView?.RefreshUI();
            });
        }

        internal void DismissLobby(bool p_Immediately = true, Action p_Finished = null)
        {
            if (m_FlowCoordinator != null && m_FlowCoordinator.IsPresented)
                m_FlowCoordinator.Dismiss(p_Immediately, p_Finished);
            else
                p_Finished?.Invoke();
        }

        internal void ApplyHUDSettings()
        {
            MainThreadDispatcher.Enqueue(() =>
            {
                float l_Scale = Mathf.Clamp(SMConfig.Instance.HUDScale, 0.5f, 1.5f);
                float l_Opacity = Mathf.Clamp01(SMConfig.Instance.HUDOpacity);

                if (m_HudRoot != null)
                {
                    m_HudRoot.localScale = Vector3.one;
                    if (GameLifecycle.ActiveScene == GameScene.Playing)
                    {
                        bool l_ShowHud = SMConfig.Instance.ShowInGameHUD && LobbyManager != null && LobbyManager.IsInLobby;
                        m_HudRoot.gameObject.SetActive(l_ShowHud);
                    }
                }

                if (m_HudPanel != null)
                {
                    m_HudPanel.SetBackgroundColor(new Color(0f, 0f, 0f, l_Opacity));
                    if (m_HudPanel.RTransform != null)
                        m_HudPanel.RTransform.localScale = m_HudPanelBaseScale * l_Scale;
                }

                if (m_RankRoot != null && GameLifecycle.ActiveScene == GameScene.Playing)
                {
                    bool l_ShowRank = (GameplaySync != null && GameplaySync.IsSpectating)
                        || (SMConfig.Instance.ShowInGameHUD && LobbyManager != null && LobbyManager.IsInLobby);
                    m_RankRoot.gameObject.SetActive(l_ShowRank);
                }

                m_HudView?.RefreshScores(true);
                AvatarSync?.RefreshFromConfig();
                m_LobbyView?.RefreshUI();
                m_SongListView?.RenderPage();
            });
        }

        private void OnMenuSceneLoaded()
        {
            TryRegisterMenuButton();
            Transport?.EnsureInitialized();
            LobbyManager?.EnsureInitialized();
            if (m_HudRoot == null)
                CreateHUD();
            if (m_BannerRoot == null)
                CreateBanner();
            UpdateBanner();
            m_LobbyView?.RefreshUI();
            m_ModifiersView?.RefreshUI();
            m_SongListView?.RenderPage();
            m_SettingsView?.RefreshUI();
            m_PlayersResultsView?.RefreshUI();
        }

        private void OnLobbyStateChanged()
        {
            UpdateBanner();
            m_LobbyView?.RefreshUI();
            m_ModifiersView?.RefreshUI();
            m_SongListView?.RenderPage();
            m_SettingsView?.RefreshUI();
            m_PlayersResultsView?.RefreshUI();
            m_HudView?.RefreshScores();
            RefreshUnderTrackRank(true);
            MainThreadDispatcher.Enqueue(() =>
            {
                RefreshAvatarMenuVisibility();
                if (m_MenuButton != null)
                    m_MenuButton.Text = MenuBadgeText;
                Patches.MainMenuIntegrationHelper.RefreshOnlineButtonLabel();
            });
        }

        private void OnLobbyScoreChanged()
        {
            m_HudView?.RefreshScores();
            RefreshUnderTrackRank(false);

            if (GameLifecycle.ActiveScene == GameScene.Menu
                && Time.realtimeSinceStartup - m_LastMenuScoreRefreshTime >= 0.5f)
            {
                m_LastMenuScoreRefreshTime = Time.realtimeSinceStartup;
                m_PlayersResultsView?.RefreshUI();
            }
        }

        private void OnLaunchError(string p_Message)
        {
            MainThreadDispatcher.Enqueue(() =>
            {
                if (m_LobbyView != null && m_LobbyView)
                    m_LobbyView.ShowMessageModal(p_Message);
            });
        }

        private void OnSpectatorStateChanged(bool p_IsSpectating, ESpectatorViewPreset p_Preset)
        {
            m_HudView?.RefreshScores(true);
            RefreshUnderTrackRank();
        }

        private void OnStartRequested(string p_SenderName, string p_SongName)
        {
            MainThreadDispatcher.Enqueue(() =>
            {
                if (GameLifecycle.ActiveScene != GameScene.Menu)
                    return;

                bool l_LobbyAlreadyVisible = !IsSelectingSongInSolo
                    && m_LobbyView != null
                    && m_LobbyView
                    && m_LobbyView.isActiveAndEnabled;

                if (l_LobbyAlreadyVisible)
                {
                    m_LobbyView.ShowStartRequestModal(p_SenderName, p_SongName);
                    return;
                }

                bool l_WasSelectingSolo = IsSelectingSongInSolo;
                IsSelectingSongInSolo = false;

                var l_GameMFC = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
                if (l_GameMFC != null
                    && l_GameMFC._soloFreePlayFlowCoordinator != null
                    && l_GameMFC._childFlowCoordinator == l_GameMFC._soloFreePlayFlowCoordinator)
                {
                    Patches.SoloPickerHelper.StopSongPreview();
                    Patches.SoloPickerHelper.RestoreDetailViewActionButton();
                    l_GameMFC.DismissFlowCoordinator(
                        l_GameMFC._soloFreePlayFlowCoordinator,
                        ViewController.AnimationDirection.Horizontal,
                        () => PresentLobby(() => m_LobbyView?.ShowStartRequestModal(p_SenderName, p_SongName)),
                        true
                    );
                    return;
                }

                if (l_WasSelectingSolo)
                {
                    Patches.SoloPickerHelper.StopSongPreview();
                    Patches.SoloPickerHelper.RestoreDetailViewActionButton();
                }

                PresentLobby(() => m_LobbyView?.ShowStartRequestModal(p_SenderName, p_SongName));
            });
        }

        internal void RefreshAvatarMenuVisibility()
        {
            bool l_Show = GameLifecycle.ActiveScene == GameScene.Menu
                && !IsSelectingSongInSolo
                && !IsEditingAvatarFromLobby
                && LobbyManager != null
                && LobbyManager.IsInLobby
                && m_LobbyView != null
                && m_LobbyView
                && m_LobbyView.isActiveAndEnabled;

            AvatarSync?.SetMenuLobbyVisible(l_Show);
        }

        internal void SetSpectatingState(bool p_Spectating, string p_TargetName, int p_Index, int p_Total, Vector3 p_SpecOrigin, Quaternion p_SpecRot)
        {
            string l_TargetName = p_Spectating ? p_TargetName : null;
            m_SpectateTargetName = l_TargetName;
            m_SpectateIndex = p_Index;
            m_SpectateTotal = p_Total;
            MainThreadDispatcher.Enqueue(() =>
            {
                if (m_HudRoot != null)
                {
                    m_HudRoot.position = p_Spectating ? p_SpecOrigin : Vector3.zero;
                    m_HudRoot.rotation = p_Spectating ? p_SpecRot : Quaternion.identity;
                }

                if (m_RankRoot != null)
                {
                    m_RankRoot.position = p_Spectating ? p_SpecOrigin : Vector3.zero;
                    m_RankRoot.rotation = p_Spectating ? p_SpecRot : Quaternion.identity;

                    bool l_ShowRank = p_Spectating
                        || (GameLifecycle.ActiveScene == GameScene.Playing
                            && SMConfig.Instance.ShowInGameHUD
                            && LobbyManager != null
                            && LobbyManager.IsInLobby);
                    m_RankRoot.gameObject.SetActive(l_ShowRank);
                }

                if (m_RankView != null)
                {
                    string l_PresetName = p_Spectating && GameplaySync != null
                        ? GameplaySync.GetSpectatorPresetName(GameplaySync.CurrentSpectatorPreset)
                        : null;
                    bool l_LateJoin = p_Spectating && GameplaySync != null && GameplaySync.IsLateJoinSpectator;
                    m_RankView.SetSpectating(l_TargetName, p_Index, p_Total, null, l_PresetName, null, l_LateJoin);
                }
                RefreshUnderTrackRank();
            });
        }

        private void OnSceneChanged(GameScene p_Scene)
        {
            if (p_Scene != GameScene.Menu)
            {
                CancelPendingPresent();
                IsEditingAvatarFromLobby = false;
                IsSelectingSongInSolo = false;
            }

            RefreshAvatarMenuVisibility();
            AvatarSync?.OnSceneChanged(p_Scene);
            UpdateBanner();

            if (p_Scene == GameScene.Menu
                && LobbyManager != null
                && LobbyManager.IsInLobby
                && GameplaySync != null
                && GameplaySync.ConsumeReturnedFromCoopMatch())
            {
                MainThreadDispatcher.Enqueue(() => PresentLobby());
            }

            if (m_HudRoot == null)
                return;

            bool l_Show = p_Scene == GameScene.Playing
                && SMConfig.Instance.ShowInGameHUD
                && LobbyManager != null
                && LobbyManager.IsInLobby;

            m_HudRoot.gameObject.SetActive(l_Show);
            if (m_RankRoot != null)
                m_RankRoot.gameObject.SetActive(l_Show);
            if (l_Show)
            {
                m_HudView?.RefreshScores();
                RefreshUnderTrackRank();
            }
        }

        private void RefreshUnderTrackRank(bool p_Force = true)
        {
            if (m_RankView == null || LobbyManager == null || !LobbyManager.IsInLobby)
                return;

            float l_Now = Time.realtimeSinceStartup;
            if (!p_Force && l_Now - m_LastRankRefreshTime < 0.10f)
                return;
            m_LastRankRefreshTime = l_Now;

            var l_Snapshot = LobbyManager.GetMembersSnapshot();

            if (GameplaySync != null && GameplaySync.IsSpectating)
            {
                ulong l_TargetId = GameplaySync.SpectateTargetSteamId;
                var l_Target = l_Snapshot.FirstOrDefault(x => x.SteamId.m_SteamID == l_TargetId);
                string l_TargetName = l_Target?.Name ?? m_SpectateTargetName ?? "Player";
                string l_StatsLine = null;
                string l_DiffBadge = null;
                if (l_Target != null)
                {
                    string l_Grade = UI.ScoreFormatHelper.GetRankLabel(l_Target.LiveAccuracy);
                    string l_ComboTag = l_Target.Failed
                        ? "<color=#FF5555>FAIL</color>"
                        : (l_Target.FullCombo ? "<color=#55FF55>FC</color>" : $"<color=#FFAA55>{l_Target.LiveMisses}m</color>");
                    string l_PauseTag = l_Target.IsPaused ? " <color=#FFCC33>[PAUSED]</color>" : string.Empty;
                    l_StatsLine = $"<b>[{l_Grade}]</b> {l_Target.LiveAccuracy:F1}%  |  {l_Target.LiveScore:N0}  |  {l_Target.LiveCombo}x ({l_ComboTag}){l_PauseTag}";

                    if (LobbyManager.FreeDifficulty)
                    {
                        int l_EffDiff = l_Target.SelectedDifficulty >= 0
                            ? l_Target.SelectedDifficulty
                            : (LobbyManager.SelectedSong?.Difficulty ?? (int)BeatmapDifficulty.Normal);
                        l_DiffBadge = UI.ScoreFormatHelper.FormatDiffBadge(l_EffDiff);
                    }
                }

                string l_PresetName = GameplaySync.GetSpectatorPresetName(GameplaySync.CurrentSpectatorPreset);
                m_RankView.SetSpectating(
                    l_TargetName,
                    Mathf.Max(1, m_SpectateIndex),
                    Mathf.Max(1, m_SpectateTotal),
                    l_StatsLine,
                    l_PresetName,
                    l_DiffBadge,
                    GameplaySync.IsLateJoinSpectator
                );
                return;
            }

            var l_Members = l_Snapshot
                .Where(x => x.InGame || x.Finished || x.Failed)
                .OrderByDescending(x => x.LiveScore)
                .ToList();
            if (l_Members.Count == 0)
                return;

            ulong l_LocalId = Steamworks.SteamAPI.IsSteamRunning() ? Steamworks.SteamUser.GetSteamID().m_SteamID : 0;
            int l_Rank = 1;
            int l_Delta = 0;
            bool l_HasDelta = false;
            bool l_FullCombo = true;
            if (l_LocalId != 0)
            {
                int l_Idx = l_Members.FindIndex(x => x.SteamId.m_SteamID == l_LocalId);
                if (l_Idx >= 0)
                {
                    l_Rank = l_Idx + 1;
                    l_FullCombo = l_Members[l_Idx].FullCombo && !l_Members[l_Idx].Failed;
                    if (l_Members.Count >= 2)
                    {
                        l_HasDelta = true;
                        int l_CompareIdx = l_Idx == 0 ? 1 : 0;
                        l_Delta = l_Members[l_Idx].LiveScore - l_Members[l_CompareIdx].LiveScore;
                    }
                }
            }
            m_RankView.SetRank(l_Rank, l_Members.Count, l_Delta, l_HasDelta, l_FullCombo);
        }

        private void CreateHUD()
        {
            try
            {
                m_HudRoot = new GameObject("SteamMP_ScoreboardHUD").transform;
                UnityEngine.Object.DontDestroyOnLoad(m_HudRoot);

                m_HudPanel = FloatingPanelWrapper.Create(
                    "SteamMPScoreboard",
                    m_HudRoot,
                    new Vector2(100f, 44f),
                    new Vector3(-2.35f, 2.25f, 3.4f),
                    new Vector3(-8f, -30f, 0f),
                    140f,
                    true
                );
                m_HudPanel.SetBackgroundColor(new Color(0f, 0f, 0f, Mathf.Clamp01(SMConfig.Instance.HUDOpacity)));
                m_HudRoot.localScale = Vector3.one;
                if (m_HudPanel.RTransform != null)
                {
                    m_HudPanelBaseScale = m_HudPanel.RTransform.localScale;
                    m_HudPanel.RTransform.localScale = m_HudPanelBaseScale * Mathf.Clamp(SMConfig.Instance.HUDScale, 0.5f, 1.5f);
                }

                m_HudView = BeatSaberUI.CreateViewController<UI.ScoreboardHUDView>();
                m_HudPanel.SetViewController(m_HudView);
                m_HudRoot.gameObject.SetActive(false);

                m_RankRoot = new GameObject("SteamMP_RankHUD").transform;
                UnityEngine.Object.DontDestroyOnLoad(m_RankRoot);

                m_RankPanel = FloatingPanelWrapper.Create(
                    "SteamMPRankHUD",
                    m_RankRoot,
                    new Vector2(114f, 20f),
                    new Vector3(0f, 2.85f, 4.8f),
                    new Vector3(-16f, 0f, 0f),
                    140f,
                    false
                );

                m_RankView = BeatSaberUI.CreateViewController<RankHUDView>();
                m_RankPanel.SetViewController(m_RankView);
                m_RankRoot.gameObject.SetActive(false);
            }
            catch (Exception l_Ex)
            {
                DestroyHUD();
                Logger.Instance?.Error("[SteamMultiplayer.CreateHUD] Error:");
                Logger.Instance?.Error(l_Ex);
            }
        }

        private void DestroyHUD()
        {
            if (m_HudRoot == null)
                return;

            m_HudPanel?.Destroy();
            m_HudPanel = null;
            m_HudView = null;
            UnityEngine.Object.Destroy(m_HudRoot.gameObject);
            m_HudRoot = null;

            if (m_RankRoot != null)
            {
                m_RankPanel?.Destroy();
                m_RankPanel = null;
                m_RankView = null;
                UnityEngine.Object.Destroy(m_RankRoot.gameObject);
                m_RankRoot = null;
            }
        }

        private static void EnsureInputModuleEnabled()
        {
            var l_Input = Resources.FindObjectsOfTypeAll<UnityEngine.EventSystems.BaseInputModule>()
                .FirstOrDefault(m => m != null && m.gameObject.activeInHierarchy);
            if (l_Input != null && !l_Input.enabled)
                l_Input.enabled = true;
        }

        private void CancelPendingPresent()
        {
            if (m_PendingPresentCoroutine != null)
            {
                MainThreadDispatcher.StopCoroutineSafe(m_PendingPresentCoroutine);
                m_PendingPresentCoroutine = null;
            }
        }

        private IEnumerator Coroutine_RunAfterMainFlowTransition(
            Action p_Action,
            bool p_RequireNoChildFlowCoordinator,
            Action p_OnAborted = null)
        {
            var l_GameMFC = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
            float l_Deadline = Time.realtimeSinceStartup + 2.0f;
            while (l_GameMFC != null && l_GameMFC.isInTransition && Time.realtimeSinceStartup < l_Deadline)
                yield return null;

            m_PendingPresentCoroutine = null;

            if (GameLifecycle.ActiveScene != GameScene.Menu)
            {
                p_OnAborted?.Invoke();
                yield break;
            }

            l_GameMFC = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
            if (l_GameMFC != null && l_GameMFC.isInTransition)
            {
                p_OnAborted?.Invoke();
                yield break;
            }

            if (p_RequireNoChildFlowCoordinator && l_GameMFC != null && l_GameMFC._childFlowCoordinator != null)
            {
                p_OnAborted?.Invoke();
                yield break;
            }

            EnsureInputModuleEnabled();
            p_Action?.Invoke();
            EnsureInputModuleEnabled();
        }

        internal void PresentLobby(Action p_AfterPresented = null)
        {
            CancelPendingPresent();
            IsSelectingSongInSolo = false;
            IsEditingAvatarFromLobby = false;

            if (GameLifecycle.ActiveScene != GameScene.Menu)
                return;

            void ShowNow()
            {
                if (GameLifecycle.ActiveScene != GameScene.Menu)
                    return;

                var l_CurMFC = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
                if (l_CurMFC != null && l_CurMFC.isInTransition)
                    return;

                EnsureInputModuleEnabled();
                EnsureViewControllersCreated();

                if (l_CurMFC != null && l_CurMFC._childFlowCoordinator != null && l_CurMFC._childFlowCoordinator != m_FlowCoordinator)
                    return;

                var l_Left = GetLeftViewControllerForMode(m_LeftPanelMode);
                m_FlowCoordinator.Present(m_LobbyView, l_Left, m_PlayersResultsView, false, () =>
                {
                    UpdateBanner();
                    RefreshAvatarMenuVisibility();
                    EnsureInputModuleEnabled();
                    p_AfterPresented?.Invoke();
                });
            }

            var l_GameMFC = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
            if (l_GameMFC == null)
            {
                ShowNow();
                return;
            }

            if (l_GameMFC.isInTransition)
            {
                m_PendingPresentCoroutine = MainThreadDispatcher.StartCoroutineSafe(
                    Coroutine_RunAfterMainFlowTransition(ShowNow, true)
                );
                return;
            }

            if (l_GameMFC._childFlowCoordinator != null && l_GameMFC._childFlowCoordinator != m_FlowCoordinator)
                return;

            ShowNow();
        }

        public void OpenNativeAvatarEditor()
        {
            CancelPendingPresent();
            IsSelectingSongInSolo = false;
            IsEditingAvatarFromLobby = true;
            RefreshAvatarMenuVisibility();
            UpdateBanner();

            void OpenEditorNow()
            {
                try
                {
                    if (!IsEditingAvatarFromLobby)
                        return;

                    var l_GameMFC = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
                    if (l_GameMFC == null
                        || l_GameMFC._editAvatarFlowCoordinatorHelper == null
                        || l_GameMFC._childFlowCoordinator != null)
                    {
                        IsEditingAvatarFromLobby = false;
                        Logger.Instance?.Warning("[SteamMultiplayer.OpenNativeAvatarEditor] MainFlowCoordinator or _editAvatarFlowCoordinatorHelper unavailable.");
                        PresentLobby();
                        return;
                    }

                    l_GameMFC._goToMultiplayerAfterAvatarCreation = false;
                    l_GameMFC._editAvatarFlowCoordinatorHelper.Show(
                        l_GameMFC,
                        backButtonVisible: true,
                        immediately: false,
                        replaceTopViewController: false
                    );
                    EnsureInputModuleEnabled();
                }
                catch (Exception l_Ex)
                {
                    IsEditingAvatarFromLobby = false;
                    Logger.Instance?.Error("[SteamMultiplayer.OpenNativeAvatarEditor] Error:");
                    Logger.Instance?.Error(l_Ex);
                    PresentLobby();
                }
            }

            DismissLobby(true, () =>
            {
                var l_Main = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
                if (l_Main != null && l_Main.isInTransition)
                {
                    m_PendingPresentCoroutine = MainThreadDispatcher.StartCoroutineSafe(
                        Coroutine_RunAfterMainFlowTransition(
                            OpenEditorNow,
                            true,
                            () =>
                            {
                                IsEditingAvatarFromLobby = false;
                                RefreshAvatarMenuVisibility();
                                UpdateBanner();
                            })
                    );
                    return;
                }

                OpenEditorNow();
            });
        }

        internal void OpenNativeSoloSongPicker()
        {
            CancelPendingPresent();
            IsEditingAvatarFromLobby = false;
            IsSelectingSongInSolo = true;
            RefreshAvatarMenuVisibility();
            UpdateBanner();

            void OpenSoloNow()
            {
                try
                {
                    var l_GameMFC = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
                    if (l_GameMFC != null
                        && l_GameMFC._soloFreePlayFlowCoordinator != null
                        && l_GameMFC._childFlowCoordinator != l_GameMFC._soloFreePlayFlowCoordinator)
                    {
                        l_GameMFC.PresentFlowCoordinator(
                            l_GameMFC._soloFreePlayFlowCoordinator,
                            null,
                            ViewController.AnimationDirection.Horizontal,
                            true,
                            false
                        );
                    }

                    Patches.SoloPickerHelper.RestoreDetailViewActionButton();
                    EnsureInputModuleEnabled();
                }
                catch (Exception l_Ex)
                {
                    Logger.Instance?.Error("[SteamMultiplayer.OpenNativeSoloSongPicker] Error:");
                    Logger.Instance?.Error(l_Ex);
                }
            }

            DismissLobby(true, OpenSoloNow);
        }

        private void CreateBanner()
        {
            try
            {
                m_BannerRoot = new GameObject("SteamMP_TopBanner").transform;
                UnityEngine.Object.DontDestroyOnLoad(m_BannerRoot);

                m_BannerPanel = FloatingPanelWrapper.Create(
                    "SteamMPTopBanner",
                    m_BannerRoot,
                    new Vector2(120f, 12f),
                    new Vector3(0f, 2.75f, 3.2f),
                    new Vector3(-12f, 0f, 0f),
                    140f,
                    false
                );

                m_BannerView = BeatSaberUI.CreateViewController<TopBannerView>();
                m_BannerPanel.SetViewController(m_BannerView);
                m_BannerRoot.gameObject.SetActive(false);
            }
            catch (Exception l_Ex)
            {
                DestroyBanner();
                Logger.Instance?.Error("[SteamMultiplayer.CreateBanner] Error:");
                Logger.Instance?.Error(l_Ex);
            }
        }

        private void UpdateBanner()
        {
            bool l_Show = GameLifecycle.ActiveScene == GameScene.Menu
                && LobbyManager != null
                && LobbyManager.IsInLobby;

            MainThreadDispatcher.Enqueue(() =>
            {
                if (l_Show && m_BannerPanel == null && BeatSaberUI.MainFlowCoordinator != null)
                    CreateBanner();

                if (m_BannerRoot == null || m_BannerPanel == null)
                    return;

                m_BannerRoot.gameObject.SetActive(l_Show);

                if (!l_Show)
                    return;

                if (LobbyManager.IsCountingDown)
                {
                    string l_SafeSong = UI.ScoreFormatHelper.EscapeTMP(LobbyManager.SelectedSong.SongName);
                    m_BannerView?.SetStatus($"<b><color=#FFCC33>STARTING IN {LobbyManager.CountdownSecondsLeft}...</color></b>  |  {l_SafeSong}");
                    return;
                }

                var l_Members = LobbyManager.GetMembersSnapshot();
                var l_Host = UI.ScoreFormatHelper.EscapeTMP(l_Members.FirstOrDefault(m => m.IsHost)?.Name ?? "Host");
                var l_SongTitle = UI.ScoreFormatHelper.EscapeTMP(LobbyManager.SelectedSong.SongName);
                var l_Text = LobbyManager.IsHost
                    ? $"Now hosting {l_Host} ({l_Members.Count}p)  |  {(IsSelectingSongInSolo ? "Pick a song & press SELECT" : $"Song: {l_SongTitle}")}"
                    : $"Connected to {l_Host} ({l_Members.Count}p)  |  Song: {l_SongTitle}";

                m_BannerView?.SetStatus(l_Text);
            });
        }

        private void DestroyBanner()
        {
            if (m_BannerRoot == null)
                return;

            m_BannerPanel?.Destroy();
            m_BannerPanel = null;
            m_BannerView = null;
            UnityEngine.Object.Destroy(m_BannerRoot.gameObject);
            m_BannerRoot = null;
        }
    }
}
