using Camera2.Behaviours;
using Camera2.Configuration;
using Camera2.Managers;
using CP_SDK.XUI;
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using CamType = Camera2.Configuration.CameraType;

namespace Camera2.UI {
	internal class CustomScenesSwitchUI {
		public void Update(int idx = 0, bool show = true) {
			Camera2Module.Instance?.RefreshRightView();
		}
	}

	internal static class SettingsView {
		internal static Cam2 cam = null;
		internal static bool isActive = false;

		private const float SaveDebounceSeconds = 0.4f;
		private static readonly HashSet<Cam2> s_DirtyCams = new HashSet<Cam2>();
		private static bool s_ScenesDirty = false;
		private static float s_SaveDueTime = -1f;

		internal static void MarkCameraDirty(Cam2 target = null) {
			var c = target ?? cam;
			if(c == null)
				return;

			s_DirtyCams.Add(c);
			s_SaveDueTime = Time.unscaledTime + SaveDebounceSeconds;
		}

		internal static void MarkScenesDirty() {
			s_ScenesDirty = true;
			s_SaveDueTime = Time.unscaledTime + SaveDebounceSeconds;
		}

		internal static void TickDebouncedSave() {
			if(s_SaveDueTime < 0f || Time.unscaledTime < s_SaveDueTime)
				return;

			FlushPendingSaves();
		}

		internal static void FlushPendingSaves() {
			s_SaveDueTime = -1f;

			if(s_DirtyCams.Count > 0) {
				foreach(var dirtyCam in s_DirtyCams) {
					if(dirtyCam != null && !dirtyCam.destroying)
						dirtyCam.settings.Save();
				}
				s_DirtyCams.Clear();
			}

			if(s_ScenesDirty) {
				s_ScenesDirty = false;
				ScenesManager.settings.Save();
			}
		}

		internal static void DiscardPendingSaves() {
			s_DirtyCams.Clear();
			s_ScenesDirty = false;
			s_SaveDueTime = -1f;
		}

		internal static void SelectCamera(Cam2 newCam, bool savePrevious = true) {
			if(savePrevious)
				FlushPendingSaves();
			else if(cam != null)
				s_DirtyCams.Remove(cam);

			cam = newCam;
			if(!ScenesManager.isOnCustomScene)
				ScenesManager.LoadGameScene(forceReload: true);
			CamManager.ApplyCameraValues(worldCam: true, viewLayer: true);

			if(cam != null)
				cam.gameObject.SetActive(true);

			Camera2Module.Instance?.RefreshAllViews();
		}

		internal static void SaveAll() {
			FlushPendingSaves();
		}
	}

	internal static class SpaghettiUI {
		internal static CustomScenesSwitchUI scenesSwitchUI = new CustomScenesSwitchUI();
		internal static void Init() { }
	}

	/// <summary>
	/// Registers Camera2 inside BeatSaber+ Mod Menu with full 3-panel Camera2 settings UI.
	/// </summary>
	internal sealed class Camera2Module : CP_SDK.ModuleBase<Camera2Module> {
		public override CP_SDK.EIModuleBaseType Type => CP_SDK.EIModuleBaseType.Integrated;
		public override string Name => "Camera2";
		public override string Description => "Multi-camera desktop & stream system (FOV, smoothing, visibility, scenes & templates)";
		public override bool UseChatFeatures => false;
		public override bool IsEnabled { get => true; set { } }
		public override CP_SDK.EIModuleBaseActivationType ActivationType => CP_SDK.EIModuleBaseActivationType.OnMenuSceneLoaded;

		private CamSettingsMainView m_MainView;
		private CamListLeftView m_LeftView;
		private CamPreviewRightView m_RightView;

		protected override void OnEnable() { }

		protected override void OnDisable() {
			CP_SDK.UI.UISystem.DestroyUI(ref m_RightView);
			CP_SDK.UI.UISystem.DestroyUI(ref m_LeftView);
			CP_SDK.UI.UISystem.DestroyUI(ref m_MainView);
		}

		protected override (CP_SDK.UI.IViewController, CP_SDK.UI.IViewController, CP_SDK.UI.IViewController) GetSettingsViewControllersImplementation() {
			if(m_MainView == null)
				m_MainView = CP_SDK.UI.UISystem.CreateViewController<CamSettingsMainView>();
			if(m_LeftView == null)
				m_LeftView = CP_SDK.UI.UISystem.CreateViewController<CamListLeftView>();
			if(m_RightView == null)
				m_RightView = CP_SDK.UI.UISystem.CreateViewController<CamPreviewRightView>();

			return (m_MainView, m_LeftView, m_RightView);
		}

		internal void RefreshAllViews() {
			m_LeftView?.RefreshUI();
			m_MainView?.RefreshUI();
			m_RightView?.RefreshUI();
		}

		internal void RefreshLeftView() {
			m_LeftView?.RefreshUI();
		}

		internal void RefreshRightView() {
			m_RightView?.RefreshUI();
		}
	}

	/// <summary>
	/// Left panel: Camera list, Add Camera templates (all 5 original presets), Delete, Layer +/-, Reload.
	/// </summary>
	internal sealed class CamListLeftView : CP_SDK.UI.ViewController<CamListLeftView> {
		private XUIVLayout m_ListContainer;
		private XUISecondaryButton m_DeleteBtn;
		private XUIText m_InfoText;

		protected override void OnViewCreation() {
			Templates.FullRectLayout(
				Templates.TitleBar("Camera2 | Cameras"),

				Templates.ScrollableInfos(41f,
					XUIVLayout.Make(
						XUIText.Make("Loading cameras...")
							.SetAlign(TextAlignmentOptions.Center)
					)
					.SetPadding(1)
					.SetSpacing(1f)
					.Bind(ref m_ListContainer)
				),

				XUIHLayout.Make(
					XUIPrimaryButton.Make("+ Add Camera", OnAddCameraClicked),
					XUISecondaryButton.Make("Delete", OnDeleteCameraClicked).Bind(ref m_DeleteBtn)
				).SetPadding(0).SetSpacing(2f),

				XUIHLayout.Make(
					XUISecondaryButton.Make("Layer +", () => ChangeLayer(1)),
					XUISecondaryButton.Make("Layer -", () => ChangeLayer(-1)),
					XUISecondaryButton.Make("Reload", OnReloadClicked)
				).SetPadding(0).SetSpacing(2f),

				XUIText.Make("Selected: -")
					.SetAlign(TextAlignmentOptions.Center)
					.SetFontSize(2.7f)
					.SetColor(new Color(0.85f, 0.92f, 1f, 0.95f))
					.Bind(ref m_InfoText),

				XUIText.Make("Tip: Drag camera corners on desktop window to resize/move.")
					.SetAlign(TextAlignmentOptions.Center)
					.SetFontSize(2.4f)
					.SetColor(new Color(0.75f, 0.8f, 0.9f, 0.85f))
			)
			.SetSpacing(1.5f)
			.SetPadding(2)
			.SetBackground(true, null, true)
			.BuildUI(transform);

			RefreshUI();
		}

		protected override void OnViewActivation() {
			CloseAllModals();
			if(CGroup != null)
				CGroup.blocksRaycasts = true;
			RefreshUI();
		}

		protected override void OnViewDeactivation() {
			CloseAllModals();
			if(CGroup != null)
				CGroup.blocksRaycasts = true;
		}

		public void RefreshUI() {
			if(m_ListContainer == null || m_ListContainer.Element == null)
				return;

			var container = m_ListContainer.Element.transform;
			for(int i = container.childCount - 1; i >= 0; --i)
				GameObject.Destroy(container.GetChild(i).gameObject);

			if(CamManager.cams == null || CamManager.cams.Count == 0) {
				XUIText.Make("Camera2 not initialized yet.").SetAlign(TextAlignmentOptions.Center).BuildUI(container);
				m_DeleteBtn?.SetInteractable(false);
				return;
			}

			if(SettingsView.cam == null || !CamManager.cams.ContainsValue(SettingsView.cam))
				SettingsView.cam = CamManager.cams.Values.OrderByDescending(c => c.settings.layer).First();

			var ordered = CamManager.cams.Values.OrderByDescending(c => c.settings.layer).ToList();
			foreach(var c in ordered) {
				var targetCam = c;
				bool isSelected = SettingsView.cam == targetCam;
				int sceneCount = ScenesManager.settings.scenes.Values.Count(s => s.Contains(targetCam.name))
					+ ScenesManager.settings.customScenes.Values.Count(s => s.Contains(targetCam.name));
				string shortType = targetCam.settings.type == CamType.Positionable ? "TP" : "FP";
				string label = isSelected
					? $"<color=#55FF55>></color> <b>{targetCam.name}</b>  <size=80%>[L{targetCam.settings.layer} | {shortType} | {targetCam.settings.FOV:0}° | {sceneCount} sc]</size>"
					: $"   {targetCam.name}  <size=80%>[L{targetCam.settings.layer} | {shortType} | {targetCam.settings.FOV:0}° | {sceneCount} sc]</size>";

				if(isSelected) {
					XUIPrimaryButton.Make(label, () => SettingsView.SelectCamera(targetCam))
						.SetHeight(7.0f)
						.OnReady(btn => btn.CSizeFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained)
						.BuildUI(container);
				} else {
					XUISecondaryButton.Make(label, () => SettingsView.SelectCamera(targetCam))
						.SetHeight(7.0f)
						.OnReady(btn => btn.CSizeFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained)
						.BuildUI(container);
				}
			}

			m_DeleteBtn?.SetInteractable(CamManager.cams.Count > 1 && SettingsView.cam != null);
			if(SettingsView.cam != null)
				m_InfoText?.SetText($"Selected: <b>{SettingsView.cam.name}</b> (Layer {SettingsView.cam.settings.layer})");
		}

		private void ChangeLayer(int diff) {
			if(SettingsView.cam == null)
				return;

			SettingsView.cam.settings.layer += diff;
			SettingsView.cam.settings.Save();
			Camera2Module.Instance?.RefreshAllViews();
		}

		private void OnReloadClicked() {
			SettingsView.DiscardPendingSaves();
			CamManager.Reload();
			SettingsView.cam = CamManager.cams.Values.OrderByDescending(c => c.settings.layer).FirstOrDefault();
			Camera2Module.Instance?.RefreshAllViews();
		}

		private void OnDeleteCameraClicked() {
			var target = SettingsView.cam;
			if(target == null || CamManager.cams.Count <= 1)
				return;

			ShowConfirmationModal($"Delete camera '<b>{target.name}</b>'?", confirmed => {
				try {
					if(!confirmed)
						return;

					CamManager.DeleteCamera(target);
					var next = CamManager.cams.Values.OrderByDescending(c => c.settings.layer).FirstOrDefault();
					SettingsView.SelectCamera(next, savePrevious: false);
				} finally {
					CloseAllModals();
					if(CGroup != null)
						CGroup.blocksRaycasts = true;
				}
			});
		}

		private void OnAddCameraClicked() {
			if(CamManager.cams == null || CamManager.cams.Count == 0)
				return;

			const string tDefault = "Default / Unconfigured (FirstPerson)";
			const string tSide = "Side view / Swing cam";
			const string tBack = "Back view / \"Cut cam\"";
			const string tThird = "Static Thirdperson";
			const string tFace = "\"Facecam\" (For Avatars)";

			var options = new List<string> { tDefault, tSide, tBack, tThird, tFace };
			ShowDropdownModal(options, null, selected => {
				try {
					if(string.IsNullOrEmpty(selected))
						return;

					Cam2 created = null;
					if(selected == tDefault) {
						created = CreateRandomPipCam("Unnamed Camera");
					} else if(selected == tSide) {
						created = CamManager.AddNewCamera("Side View");
						created.settings.type = CamType.Positionable;
						created.settings.FOV = 75f;
						created.settings.SetViewRect(0f, 0f, 0.195f, 0.395f);
						created.settings.targetPos = new Vector3(3f, 1.2f, 0f);
						created.settings.targetRot = new Vector3(0f, -90f, 0f);
						created.settings.visibleObjects.Walls = WallVisiblity.Hidden;
						created.settings.visibleObjects.Debris = false;
						created.settings.visibleObjects.UI = false;
						created.settings.visibleObjects.Floor = false;
						created.settings.visibleObjects.CutParticles = false;
						created.settings.farZ = 10f;
					} else if(selected == tBack) {
						created = CamManager.AddNewCamera("Back View");
						created.settings.type = CamType.Positionable;
						created.settings.FOV = 42f;
						created.settings.SetViewRect(0.8f, 0f, 0.2f, 0.3f);
						created.settings.targetPos = new Vector3(0f, 1.5f, -1.3f);
						created.settings.visibleObjects.Walls = WallVisiblity.Hidden;
						created.settings.visibleObjects.Debris = false;
						created.settings.visibleObjects.UI = false;
						created.settings.visibleObjects.Floor = false;
						created.settings.visibleObjects.CutParticles = false;
						created.settings.farZ = 6f;
						created.settings.orthographic = true;
					} else if(selected == tThird) {
						created = CreateRandomPipCam("Static Thirdperson");
						created.settings.type = CamType.Positionable;
						created.settings.FOV = 75f;
						created.settings.targetPos = new Vector3(1.93f, 2.32f, -2.45f);
						created.settings.targetRot = new Vector3(16.48f, 335.78f, 0.81f);
					} else if(selected == tFace) {
						created = CreateRandomPipCam("Facecam");
						created.settings.type = CamType.FirstPerson;
						created.settings.FOV = 75f;
						created.settings.targetPos = new Vector3(0f, -0.1f, 0.5f);
						created.settings.targetRot = new Vector3(0f, 180f, 0f);
						created.settings.Smoothfollow.followReplayPosition = false;
						created.settings.Smoothfollow.limits.rot_z = "0:0";
						created.settings.Smoothfollow.position = 8f;
						created.settings.Smoothfollow.rotation = 3f;
						created.settings.visibleObjects.Avatar = AvatarVisibility.ForceVisibleInFP;
						created.settings.visibleObjects.UI = false;
					}

					if(created != null) {
						created.settings.ApplyPositionAndRotation();
						created.settings.ApplyLayerBitmask();
						created.UpdateRenderTextureAndView();
						created.settings.Save();
						SettingsView.SelectCamera(created);
					}
				} finally {
					CloseAllModals();
					if(CGroup != null)
						CGroup.blocksRaycasts = true;
				}
			});
		}

		private static Cam2 CreateRandomPipCam(string prefix) {
			var cam = CamManager.AddNewCamera(prefix);
			cam.settings.SetViewRect(
				UnityEngine.Random.Range(0f, 0.2f),
				UnityEngine.Random.Range(0f, 0.2f),
				1f / 3f,
				1f / 3f
			);
			return cam;
		}
	}

	/// <summary>
	/// Center panel: All original Camera2 tabs (General, Visibility, Smoothing, Modmaps, Scenes, Effects/Misc, Display).
	/// </summary>
	internal sealed class CamSettingsMainView : CP_SDK.UI.ViewController<CamSettingsMainView> {
		private bool m_UpdatingUI;

		private XUIText m_HeaderText;

		// General
		private XUITextInput m_NameInput;
		private XUIDropdown m_TypeDrop;
		private XUISlider m_FovSlider;
		private XUISlider m_RenderScaleSlider;
		private XUIDropdown m_AaDrop;
		private XUISlider m_ZOffsetSlider;
		private XUISlider m_XRotSlider;
		private XUIToggle m_PivotingToggle;
		private XUIDropdown m_WorldVisDrop;
		private XUISlider m_PreviewSizeSlider;
		private XUIToggle m_LockScreenToggle;

		// Visibility
		private XUIDropdown m_WallsDrop;
		private XUIDropdown m_NotesDrop;
		private XUIDropdown m_AvatarDrop;
		private XUIToggle m_DebrisToggle;
		private XUIToggle m_CutParticlesToggle;
		private XUIToggle m_UiToggle;
		private XUIToggle m_FloorToggle;
		private XUIToggle m_SabersToggle;
		private XUIToggle m_EverythingElseToggle;

		// Smoothing & 360
		private XUIToggle m_ForceUprightToggle;
		private XUIToggle m_FollowReplayToggle;
		private XUISlider m_PosSmoothSlider;
		private XUISlider m_RotSmoothSlider;
		private XUIToggle m_Follow360Toggle;
		private XUISlider m_Follow360SmoothSlider;

		// Modmaps
		private XUIToggle m_MoveWithMapToggle;
		private XUIToggle m_AutoOpaqueWallsToggle;
		private XUIToggle m_AutoHideHudToggle;

		// Scenes
		private readonly Dictionary<SceneTypes, XUIToggle> m_SceneToggles = new Dictionary<SceneTypes, XUIToggle>();
		private XUITextInput m_NewCustomSceneInput;
		private XUISecondaryButton m_ToggleCustomSceneBtn;
		private XUISecondaryButton m_DeleteCustomSceneBtn;
		private XUIText m_CustomScenesSummaryText;

		// Effects & Misc
		private XUIToggle m_BloomToggle;
		private XUIToggle m_ForceDepthToggle;
		private XUISlider m_TransparencySlider;
		private XUIToggle m_OrthoToggle;
		private XUIToggle m_FollowSpectatorToggle;
		private XUIToggle m_MoveScriptMenuToggle;
		private XUIToggle m_MoveScriptOriginToggle;
		private XUIPrimaryButton m_MoveScriptSelectBtn;
		private XUISecondaryButton m_MoveScriptClearBtn;
		private XUIText m_MoveScriptStatusText;
		private XUIToggle m_VmcEnabledToggle;
		private XUITextInput m_VmcDestInput;
		private XUIPrimaryButton m_VmcApplyBtn;
		private XUIText m_VmcStatusText;
		private XUISlider m_FpsLimitSlider;

		// Display
		private XUISlider m_RectXSlider;
		private XUISlider m_RectYSlider;
		private XUISlider m_RectWSlider;
		private XUISlider m_RectHSlider;
		private XUISlider m_TpPosXSlider;
		private XUISlider m_TpPosYSlider;
		private XUISlider m_TpPosZSlider;
		private XUISlider m_TpRotXSlider;
		private XUISlider m_TpRotYSlider;
		private XUISlider m_TpRotZSlider;
		private XUISlider m_NearZSlider;
		private XUISlider m_FarZSlider;
		private XUIToggle m_WorldCamUnderScreenToggle;

		protected override void OnViewCreation() {
			Templates.FullRectLayoutMainView(
				Templates.TitleBar("Camera2 | Settings"),

				XUIText.Make("Selected Camera: Main")
					.SetAlign(TextAlignmentOptions.Center)
					.SetFontSize(3.2f)
					.SetColor(new Color(0.65f, 0.9f, 1f, 1f))
					.Bind(ref m_HeaderText),

				XUITabControl.Make(
					("General", BuildGeneralTab()),
					("Visibility", BuildVisibilityTab()),
					("Smoothing", BuildSmoothingTab()),
					("Modmaps", BuildModmapsTab()),
					("Scenes", BuildScenesTab()),
					("Effects/Misc", BuildEffectsMiscTab()),
					("Display/Pos", BuildDisplayTab())
				)
			)
			.SetBackground(true, null, true)
			.BuildUI(transform);
		}

		protected override void OnViewActivation() {
			SettingsView.isActive = true;
			if(CamManager.cams != null && CamManager.cams.Count > 0) {
				var target = (SettingsView.cam != null && CamManager.cams.ContainsValue(SettingsView.cam))
					? SettingsView.cam
					: CamManager.cams.Values.OrderByDescending(c => c.settings.layer).First();
				SettingsView.SelectCamera(target, savePrevious: false);
			} else {
				RefreshUI();
			}
		}

		protected override void OnViewDeactivation() {
			CloseAllModals();
			if(CGroup != null)
				CGroup.blocksRaycasts = true;
			SettingsView.SaveAll();
			SettingsView.isActive = false;
			if(!ScenesManager.isOnCustomScene)
				ScenesManager.LoadGameScene(forceReload: true);
			CamManager.ApplyCameraValues(worldCam: true, viewLayer: true);
		}

		private void Update() {
			SettingsView.TickDebouncedSave();
		}

		private static IXUIElement Field(string label, IXUIElement control, float width = 0f) {
			var col = XUIVLayout.Make(
				XUIText.Make(label).SetFontSize(2.9f),
				control
			).SetPadding(0).SetSpacing(0.4f);
			if(width > 0f)
				col.SetWidth(width);
			return col;
		}

		private IXUIElement BuildGeneralTab() {
			return Templates.ScrollableInfos(52f,
				XUIVLayout.Make(
					XUIHLayout.Make(
						Field("Camera Name", XUITextInput.Make("Camera Name").Bind(ref m_NameInput), 86f),
						Field("Apply", XUIPrimaryButton.Make("Rename", OnRenameClicked).SetWidth(28f), 30f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						Field("Camera Type",
							XUIDropdown.Make(new List<string> { nameof(CamType.FirstPerson), nameof(CamType.Positionable) })
								.OnValueChanged((_, val) => OnGeneralChanged(typeChanged: val))
								.Bind(ref m_TypeDrop), 58f),
						Field("Anti Aliasing (MSAA)",
							XUIDropdown.Make(new List<string> { "1", "2", "4", "8" })
								.OnValueChanged((_, __) => OnGeneralChanged())
								.Bind(ref m_AaDrop), 58f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						Field("Field of View",
							XUISlider.Make().SetMinValue(3f).SetMaxValue(140f).SetIncrements(0.5f)
								.SetFormatter(v => $"{v:F1}°")
								.OnValueChanged(_ => OnGeneralChanged())
								.Bind(ref m_FovSlider), 58f),
						Field("Render Scale",
							XUISlider.Make().SetMinValue(0.2f).SetMaxValue(3.0f).SetIncrements(0.1f)
								.SetFormatter(v => $"{v:F1}x")
								.OnValueChanged(_ => OnGeneralChanged())
								.Bind(ref m_RenderScaleSlider), 58f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						Field("Z Offset (FirstPerson)",
							XUISlider.Make().SetMinValue(-2.0f).SetMaxValue(0.5f).SetIncrements(0.05f)
								.SetFormatter(v => $"{v:F2}m")
								.OnValueChanged(_ => OnGeneralChanged())
								.Bind(ref m_ZOffsetSlider), 58f),
						Field("X Pitch Offset (FirstPerson)",
							XUISlider.Make().SetMinValue(-45f).SetMaxValue(45f).SetIncrements(0.5f)
								.SetFormatter(v => $"{v:F1}°")
								.OnValueChanged(_ => OnGeneralChanged())
								.Bind(ref m_XRotSlider), 58f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						Field("Ingame Cam Visibility (Positionable)",
							XUIDropdown.Make(Enum.GetNames(typeof(WorldCamVisibility)).ToList())
								.OnValueChanged((_, __) => OnGeneralChanged())
								.Bind(ref m_WorldVisDrop), 58f),
						Field("Ingame Preview Size (Positionable)",
							XUISlider.Make().SetMinValue(0.3f).SetMaxValue(3.0f).SetIncrements(0.1f)
								.OnValueChanged(_ => OnGeneralChanged())
								.Bind(ref m_PreviewSizeSlider), 58f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						Field("Pivoting Firstperson Offset",
							XUIToggle.Make().OnValueChanged(_ => OnGeneralChanged()).Bind(ref m_PivotingToggle), 58f),
						Field("Lock Desktop Screen Pos/Size",
							XUIToggle.Make().OnValueChanged(_ => OnGeneralChanged()).Bind(ref m_LockScreenToggle), 58f)
					).SetPadding(0).SetSpacing(2f)
				).SetPadding(1).SetSpacing(1.2f)
			);
		}

		private IXUIElement BuildVisibilityTab() {
			return Templates.ScrollableInfos(52f,
				XUIVLayout.Make(
					XUIHLayout.Make(
						Field("Walls",
							XUIDropdown.Make(Enum.GetNames(typeof(WallVisiblity)).ToList())
								.OnValueChanged((_, __) => OnVisibilityChanged()).Bind(ref m_WallsDrop), 38f),
						Field("Notes",
							XUIDropdown.Make(Enum.GetNames(typeof(NoteVisibility)).ToList())
								.OnValueChanged((_, __) => OnVisibilityChanged()).Bind(ref m_NotesDrop), 38f),
						Field("Avatar",
							XUIDropdown.Make(Enum.GetNames(typeof(AvatarVisibility)).ToList())
								.OnValueChanged((_, __) => OnVisibilityChanged()).Bind(ref m_AvatarDrop), 38f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						XUIVLayout.Make(
							XUIText.Make("Debris"),
							XUIToggle.Make().OnValueChanged(_ => OnVisibilityChanged()).Bind(ref m_DebrisToggle),
							XUIText.Make("Floor"),
							XUIToggle.Make().OnValueChanged(_ => OnVisibilityChanged()).Bind(ref m_FloorToggle)
						).SetPadding(0).SetWidth(38f),

						XUIVLayout.Make(
							XUIText.Make("Cut Particles"),
							XUIToggle.Make().OnValueChanged(_ => OnVisibilityChanged()).Bind(ref m_CutParticlesToggle),
							XUIText.Make("Sabers"),
							XUIToggle.Make().OnValueChanged(_ => OnVisibilityChanged()).Bind(ref m_SabersToggle)
						).SetPadding(0).SetWidth(38f),

						XUIVLayout.Make(
							XUIText.Make("UI / HUD"),
							XUIToggle.Make().OnValueChanged(_ => OnVisibilityChanged()).Bind(ref m_UiToggle),
							XUIText.Make("Everything Else"),
							XUIToggle.Make().OnValueChanged(_ => OnVisibilityChanged()).Bind(ref m_EverythingElseToggle)
						).SetPadding(0).SetWidth(38f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						XUIText.Make("Render Distance:"),
						XUISecondaryButton.Make("Near (6m)", () => SetRenderDistance(6f)),
						XUISecondaryButton.Make("Short (10m)", () => SetRenderDistance(10f)),
						XUISecondaryButton.Make("Unlimited", () => SetRenderDistance(5000f))
					).SetPadding(0).SetSpacing(2f)
				).SetPadding(1).SetSpacing(1.5f)
			);
		}

		private IXUIElement BuildSmoothingTab() {
			return Templates.ScrollableInfos(52f,
				XUIVLayout.Make(
					XUIHLayout.Make(
						Field("Force Upright (Prevent Roll)",
							XUIToggle.Make().OnValueChanged(_ => OnSmoothingChanged()).Bind(ref m_ForceUprightToggle), 58f),
						Field("Follow Replay Head Position",
							XUIToggle.Make().OnValueChanged(_ => OnSmoothingChanged()).Bind(ref m_FollowReplayToggle), 58f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						Field("Position Smoothing *",
							XUISlider.Make().SetMinValue(0.1f).SetMaxValue(50f).SetIncrements(0.1f)
								.OnValueChanged(_ => OnSmoothingChanged()).Bind(ref m_PosSmoothSlider), 58f),
						Field("Rotation Smoothing *",
							XUISlider.Make().SetMinValue(0.1f).SetMaxValue(50f).SetIncrements(0.1f)
								.OnValueChanged(_ => OnSmoothingChanged()).Bind(ref m_RotSmoothSlider), 58f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						Field("360/90 Follow Map Rotation",
							XUIToggle.Make().OnValueChanged(_ => OnSmoothingChanged()).Bind(ref m_Follow360Toggle), 58f),
						Field("360/90 Rotation Smoothing *",
							XUISlider.Make().SetMinValue(0.1f).SetMaxValue(50f).SetIncrements(0.1f)
								.OnValueChanged(_ => OnSmoothingChanged()).Bind(ref m_Follow360SmoothSlider), 58f)
					).SetPadding(0).SetSpacing(2f),

					XUIText.Make("* Lower value = smoother camera movement")
						.SetAlign(TextAlignmentOptions.Center)
						.SetFontSize(2.8f)
						.SetColor(new Color(0.8f, 0.8f, 0.8f, 0.9f))
				).SetPadding(1).SetSpacing(1.4f)
			);
		}

		private IXUIElement BuildModmapsTab() {
			return Templates.ScrollableInfos(52f,
				XUIVLayout.Make(
					Field("Follow Map Movement (Positionable Cameras)",
						XUIToggle.Make().OnValueChanged(_ => OnModmapsChanged()).Bind(ref m_MoveWithMapToggle), 116f),
					Field("Auto-Visible Walls on Wallmaps",
						XUIToggle.Make().OnValueChanged(_ => OnModmapsChanged()).Bind(ref m_AutoOpaqueWallsToggle), 116f),
					Field("Auto-Hide HUD on Wallmaps",
						XUIToggle.Make().OnValueChanged(_ => OnModmapsChanged()).Bind(ref m_AutoHideHudToggle), 116f)
				).SetPadding(2).SetSpacing(2f)
			);
		}

		private IXUIElement BuildScenesTab() {
			m_SceneToggles.Clear();
			var allTypes = Enum.GetValues(typeof(SceneTypes)).Cast<SceneTypes>().ToList();
			var rows = new List<IXUIElement> {
				XUIText.Make("Assign this camera to Beat Saber scenes (empty Menu = all cameras active):")
					.SetAlign(TextAlignmentOptions.Center)
					.SetFontSize(2.9f)
					.SetColor(new Color(0.8f, 0.88f, 1f, 0.95f))
			};

			for(int i = 0; i < allTypes.Count; i += 3) {
				var rowItems = new List<IXUIElement>();
				for(int j = i; j < Math.Min(i + 3, allTypes.Count); ++j) {
					var st = allTypes[j];
					XUIToggle toggle = null;
					var cell = XUIVLayout.Make(
						XUIText.Make(st.ToString()).SetFontSize(3.0f),
						XUIToggle.Make().OnValueChanged(val => OnSceneToggleChanged(st, val)).Bind(ref toggle)
					).SetPadding(0).SetWidth(38f);
					m_SceneToggles[st] = toggle;
					rowItems.Add(cell);
				}
				rows.Add(XUIHLayout.Make(rowItems.ToArray()).SetPadding(0).SetSpacing(2f));
			}

			rows.Add(XUIText.Make("Custom Scenes (Create / Assign Camera / Delete)")
				.SetFontSize(3.0f)
				.SetColor(Color.yellow));

			rows.Add(XUIHLayout.Make(
				Field("New Custom Scene Name", XUITextInput.Make("CustomScene").Bind(ref m_NewCustomSceneInput), 84f),
				Field("Create", XUIPrimaryButton.Make("+ Create", OnCreateCustomSceneClicked).SetWidth(30f), 32f)
			).SetPadding(0).SetSpacing(2f));

			rows.Add(XUIHLayout.Make(
				XUISecondaryButton.Make("Toggle Cam in Custom Scene", OnToggleCamInCustomSceneClicked).Bind(ref m_ToggleCustomSceneBtn),
				XUISecondaryButton.Make("Delete Custom Scene", OnDeleteCustomSceneClicked).Bind(ref m_DeleteCustomSceneBtn)
			).SetPadding(0).SetSpacing(2f));

			rows.Add(XUIText.Make("Custom Scenes: None")
				.SetAlign(TextAlignmentOptions.Center)
				.SetFontSize(2.6f)
				.SetColor(new Color(0.75f, 0.88f, 1f, 0.9f))
				.Bind(ref m_CustomScenesSummaryText));

			return Templates.ScrollableInfos(52f,
				XUIVLayout.Make(rows.ToArray()).SetPadding(1).SetSpacing(1.5f)
			);
		}

		private IXUIElement BuildEffectsMiscTab() {
			return Templates.ScrollableInfos(52f,
				XUIVLayout.Make(
					XUIHLayout.Make(
						Field("URP Bloom",
							XUIToggle.Make().OnValueChanged(_ => OnEffectsMiscChanged()).Bind(ref m_BloomToggle), 38f),
						Field("Force Depth Texture",
							XUIToggle.Make().OnValueChanged(_ => OnEffectsMiscChanged()).Bind(ref m_ForceDepthToggle), 38f),
						Field("Orthographic",
							XUIToggle.Make().OnValueChanged(_ => OnEffectsMiscChanged()).Bind(ref m_OrthoToggle), 38f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						Field("Transparency Threshold (0 = Off)",
							XUISlider.Make().SetMinValue(0f).SetMaxValue(79.5f).SetIncrements(0.5f)
								.OnValueChanged(_ => OnEffectsMiscChanged()).Bind(ref m_TransparencySlider), 58f),
						Field("FPS Limit (0 = Uncapped)",
							XUISlider.Make().SetMinValue(0f).SetMaxValue(240f).SetIncrements(1f).SetInteger(true)
								.OnValueChanged(_ => OnEffectsMiscChanged()).Bind(ref m_FpsLimitSlider), 58f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						Field("Attach to Spectating Platform (MP)",
							XUIToggle.Make().OnValueChanged(_ => OnEffectsMiscChanged()).Bind(ref m_FollowSpectatorToggle), 58f),
						Field("Enable MovementScript in Menu",
							XUIToggle.Make().OnValueChanged(_ => OnEffectsMiscChanged()).Bind(ref m_MoveScriptMenuToggle), 58f)
					).SetPadding(0).SetSpacing(2f),

					XUIText.Make("MovementScript (Positionable Cameras)").SetFontSize(3.0f).SetColor(Color.yellow),
					XUIHLayout.Make(
						Field("From Origin (Ignore Cam Pos)",
							XUIToggle.Make().OnValueChanged(_ => OnEffectsMiscChanged()).Bind(ref m_MoveScriptOriginToggle), 58f),
						Field("Active Script",
							XUIHLayout.Make(
								XUIPrimaryButton.Make("Select Script", OnSelectMovementScriptClicked).Bind(ref m_MoveScriptSelectBtn),
								XUISecondaryButton.Make("Clear", OnClearMovementScriptClicked).Bind(ref m_MoveScriptClearBtn)
							).SetPadding(0).SetSpacing(1.5f), 58f)
					).SetPadding(0).SetSpacing(2f),

					XUIText.Make("MovementScript: None")
						.SetAlign(TextAlignmentOptions.Center)
						.SetFontSize(2.6f)
						.SetColor(new Color(0.75f, 0.88f, 1f, 0.9f))
						.Bind(ref m_MoveScriptStatusText),

					XUIText.Make("VMC Protocol (OSC Output - Positionable)").SetFontSize(3.0f).SetColor(Color.yellow),
					XUIHLayout.Make(
						Field("Enable VMC Sender",
							XUIToggle.Make().OnValueChanged(_ => OnEffectsMiscChanged()).Bind(ref m_VmcEnabledToggle), 36f),
						Field("Destination (IP:Port)",
							XUITextInput.Make("127.0.0.1:39540").Bind(ref m_VmcDestInput), 54f),
						Field("Apply",
							XUIPrimaryButton.Make("Set", OnVmcDestinationApplyClicked).SetWidth(22f).Bind(ref m_VmcApplyBtn), 24f)
					).SetPadding(0).SetSpacing(2f),

					XUIText.Make("VMC: Disabled (127.0.0.1:39540)")
						.SetAlign(TextAlignmentOptions.Center)
						.SetFontSize(2.6f)
						.SetColor(new Color(0.75f, 0.88f, 1f, 0.9f))
						.Bind(ref m_VmcStatusText)
				).SetPadding(1).SetSpacing(1.3f)
			);
		}

		private IXUIElement BuildDisplayTab() {
			return Templates.ScrollableInfos(52f,
				XUIVLayout.Make(
					XUIText.Make("Desktop Viewport Rectangle (0..1)").SetFontSize(3.0f).SetColor(Color.yellow),
					XUIHLayout.Make(
						Field("Screen X",
							XUISlider.Make().SetMinValue(0f).SetMaxValue(1f).SetIncrements(0.02f).OnValueChanged(_ => OnDisplayChanged()).Bind(ref m_RectXSlider), 58f),
						Field("Screen Y",
							XUISlider.Make().SetMinValue(0f).SetMaxValue(1f).SetIncrements(0.02f).OnValueChanged(_ => OnDisplayChanged()).Bind(ref m_RectYSlider), 58f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						Field("Width",
							XUISlider.Make().SetMinValue(0.04f).SetMaxValue(1f).SetIncrements(0.02f).OnValueChanged(_ => OnDisplayChanged()).Bind(ref m_RectWSlider), 58f),
						Field("Height",
							XUISlider.Make().SetMinValue(0.04f).SetMaxValue(1f).SetIncrements(0.02f).OnValueChanged(_ => OnDisplayChanged()).Bind(ref m_RectHSlider), 58f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						XUISecondaryButton.Make("Fullscreen (100%)", () => SetRectPreset(0f, 0f, 1f, 1f)),
						XUISecondaryButton.Make("Bottom-Left PiP", () => SetRectPreset(0f, 0f, 0.33f, 0.33f)),
						XUISecondaryButton.Make("Bottom-Right PiP", () => SetRectPreset(0.67f, 0f, 0.33f, 0.33f))
					).SetPadding(0).SetSpacing(2f),

					XUIText.Make("3D World Position & Rotation (Positionable Cameras)").SetFontSize(3.0f).SetColor(Color.yellow),
					XUIHLayout.Make(
						Field("Pos X (m)",
							XUISlider.Make().SetMinValue(-6f).SetMaxValue(6f).SetIncrements(0.05f).OnValueChanged(_ => OnWorldTransformChanged()).Bind(ref m_TpPosXSlider), 38f),
						Field("Pos Y (m)",
							XUISlider.Make().SetMinValue(0f).SetMaxValue(5f).SetIncrements(0.05f).OnValueChanged(_ => OnWorldTransformChanged()).Bind(ref m_TpPosYSlider), 38f),
						Field("Pos Z (m)",
							XUISlider.Make().SetMinValue(-6f).SetMaxValue(6f).SetIncrements(0.05f).OnValueChanged(_ => OnWorldTransformChanged()).Bind(ref m_TpPosZSlider), 38f)
					).SetPadding(0).SetSpacing(2f),

					XUIHLayout.Make(
						Field("Pitch X (°)",
							XUISlider.Make().SetMinValue(-80f).SetMaxValue(80f).SetIncrements(1f).OnValueChanged(_ => OnWorldTransformChanged()).Bind(ref m_TpRotXSlider), 38f),
						Field("Yaw Y (°)",
							XUISlider.Make().SetMinValue(-180f).SetMaxValue(180f).SetIncrements(1f).OnValueChanged(_ => OnWorldTransformChanged()).Bind(ref m_TpRotYSlider), 38f),
						Field("Roll Z (°)",
							XUISlider.Make().SetMinValue(-180f).SetMaxValue(180f).SetIncrements(1f).OnValueChanged(_ => OnWorldTransformChanged()).Bind(ref m_TpRotZSlider), 38f)
					).SetPadding(0).SetSpacing(2f),

					XUIText.Make("Clipping Planes & World Camera Preview").SetFontSize(3.0f).SetColor(Color.yellow),
					XUIHLayout.Make(
						Field("NearZ Clip (m)",
							XUISlider.Make().SetMinValue(0.01f).SetMaxValue(5.0f).SetIncrements(0.01f)
								.SetFormatter(v => $"{v:F2}m")
								.OnValueChanged(_ => OnClippingAndPreviewChanged(nearChanged: true)).Bind(ref m_NearZSlider), 58f),
						Field("FarZ Clip (m)",
							XUISlider.Make().SetMinValue(1f).SetMaxValue(1000f).SetIncrements(1f)
								.SetFormatter(v => v >= 999.5f ? "5000m (Max)" : $"{v:F0}m")
								.OnValueChanged(_ => OnClippingAndPreviewChanged(farChanged: true)).Bind(ref m_FarZSlider), 58f)
					).SetPadding(0).SetSpacing(2f),

					Field("World Cam Under Preview Screen (Positionable)",
						XUIToggle.Make().OnValueChanged(_ => OnClippingAndPreviewChanged(underScreenChanged: true)).Bind(ref m_WorldCamUnderScreenToggle), 116f)
				).SetPadding(1).SetSpacing(1.1f)
			);
		}

		public void RefreshUI() {
			var cam = SettingsView.cam;
			if(cam == null || m_HeaderText == null || m_HeaderText.Element == null)
				return;

			m_UpdatingUI = true;
			try {
				var s = cam.settings;
				bool isFP = s.type == CamType.FirstPerson;
				bool isTP = s.type == CamType.Positionable;

				m_HeaderText.SetText($"Editing Camera: <b>{cam.name}</b>  |  Type: {s.type}  |  Layer: {s.layer}");

				m_NameInput?.SetValue(cam.name, false);
				m_TypeDrop?.SetValue(s.type.ToString(), false);
				m_FovSlider?.SetValue(s.FOV, false);
				m_RenderScaleSlider?.SetValue(s.renderScale, false);
				int aa = s.antiAliasing >= 8 ? 8 : s.antiAliasing >= 4 ? 4 : s.antiAliasing >= 2 ? 2 : 1;
				m_AaDrop?.SetValue(aa.ToString(), false);

				Vector3 rawPos = Vector3.zero;
				Vector3 rawRot = Vector3.zero;
				s.Unoverriden(() => {
					rawPos = s.targetPos;
					rawRot = s.targetRot;
				});

				m_ZOffsetSlider?.SetValue(rawPos.z, false);
				m_ZOffsetSlider?.SetInteractable(isFP);
				m_XRotSlider?.SetValue(NormalizeAngle(rawRot.x), false);
				m_XRotSlider?.SetInteractable(isFP);
				m_PivotingToggle?.SetValue(s.Smoothfollow.pivotingOffset, false);
				m_PivotingToggle?.SetInteractable(isFP);

				m_WorldVisDrop?.SetValue(s.worldCamVisibility.ToString(), false);
				m_WorldVisDrop?.SetInteractable(isTP);
				m_PreviewSizeSlider?.SetValue(s.previewScreenSize, false);
				m_PreviewSizeSlider?.SetInteractable(isTP);
				m_LockScreenToggle?.SetValue(s.isScreenLocked, false);

				// Visibility
				m_WallsDrop?.SetValue(s.visibleObjects.Walls.ToString(), false);
				m_NotesDrop?.SetValue(s.visibleObjects.Notes.ToString(), false);
				m_AvatarDrop?.SetValue(s.visibleObjects.Avatar.ToString(), false);
				m_DebrisToggle?.SetValue(s.visibleObjects.Debris, false);
				m_CutParticlesToggle?.SetValue(s.visibleObjects.CutParticles, false);
				m_UiToggle?.SetValue(s.visibleObjects.UI, false);
				m_FloorToggle?.SetValue(s.visibleObjects.Floor, false);
				m_SabersToggle?.SetValue(s.visibleObjects.Sabers, false);
				m_EverythingElseToggle?.SetValue(s.visibleObjects.EverythingElse, false);

				// Smoothing
				m_ForceUprightToggle?.SetValue(s.Smoothfollow.limits.rot_z == "0:0", false);
				m_FollowReplayToggle?.SetValue(s.Smoothfollow.followReplayPosition, false);
				m_PosSmoothSlider?.SetValue(s.Smoothfollow.position, false);
				m_RotSmoothSlider?.SetValue(s.Smoothfollow.rotation, false);
				m_Follow360Toggle?.SetValue(s.Follow360.enabled, false);
				m_Follow360SmoothSlider?.SetValue(s.Follow360.smoothing, false);

				// Modmaps
				m_MoveWithMapToggle?.SetValue(s.ModmapExtensions.moveWithMap, false);
				m_MoveWithMapToggle?.SetInteractable(isTP);
				m_AutoOpaqueWallsToggle?.SetValue(s.ModmapExtensions.autoOpaqueWalls, false);
				m_AutoHideHudToggle?.SetValue(s.ModmapExtensions.autoHideHUD, false);

				// Scenes
				foreach(var kv in m_SceneToggles) {
					bool assigned = ScenesManager.settings.scenes.TryGetValue(kv.Key, out var list) && list.Contains(cam.name);
					kv.Value?.SetValue(assigned, false);
				}

				var customScenes = ScenesManager.settings.customScenes;
				bool hasCustomScenes = customScenes != null && customScenes.Count > 0;
				m_ToggleCustomSceneBtn?.SetInteractable(hasCustomScenes);
				m_DeleteCustomSceneBtn?.SetInteractable(hasCustomScenes);
				if(m_CustomScenesSummaryText != null && m_CustomScenesSummaryText.Element != null) {
					if(!hasCustomScenes) {
						m_CustomScenesSummaryText.SetText("Custom Scenes: None defined");
					} else {
						var items = customScenes.Select(kv => {
							bool hasCam = kv.Value != null && kv.Value.Contains(cam.name);
							return hasCam ? $"<color=#55FF55><b>{kv.Key}</b></color> ({kv.Value.Count})" : $"{kv.Key} ({kv.Value?.Count ?? 0})";
						});
						m_CustomScenesSummaryText.SetText($"Custom Scenes: {string.Join(", ", items)}");
					}
				}

				// Effects & Misc
				m_BloomToggle?.SetValue(s.PostProcessing.bloom, false);
				m_ForceDepthToggle?.SetValue(s.PostProcessing.forceDepthTexture, false);
				m_TransparencySlider?.SetValue(s.PostProcessing.transparencyThreshold, false);
				m_OrthoToggle?.SetValue(s.orthographic, false);
				m_FollowSpectatorToggle?.SetValue(s.Multiplayer.followSpectatorPlattform, false);
				m_MoveScriptMenuToggle?.SetValue(s.MovementScript.enableInMenu, false);
				m_MoveScriptMenuToggle?.SetInteractable(isTP);
				m_MoveScriptOriginToggle?.SetValue(s.MovementScript.fromOrigin, false);
				m_MoveScriptOriginToggle?.SetInteractable(isTP);
				m_MoveScriptSelectBtn?.SetInteractable(isTP);
				m_MoveScriptClearBtn?.SetInteractable(isTP && s.MovementScript.scriptList != null && s.MovementScript.scriptList.Length > 0);
				if(m_MoveScriptStatusText != null && m_MoveScriptStatusText.Element != null) {
					int availCount = MovementScriptManager.movementScripts?.Count ?? 0;
					string activeScripts = (s.MovementScript.scriptList != null && s.MovementScript.scriptList.Length > 0)
						? string.Join(", ", s.MovementScript.scriptList)
						: "None";
					m_MoveScriptStatusText.SetText($"Active Script(s): <b>{activeScripts}</b>  |  Available in folder: {availCount}");
				}

				bool vmcOn = s.VMCProtocol.mode != VMCMode.Disabled;
				m_VmcEnabledToggle?.SetValue(vmcOn, false);
				m_VmcEnabledToggle?.SetInteractable(isTP);
				m_VmcDestInput?.SetValue(s.VMCProtocol.destination, false);
				m_VmcApplyBtn?.SetInteractable(isTP);
				if(m_VmcStatusText != null && m_VmcStatusText.Element != null) {
					string vmcState = vmcOn ? $"<color=#55FF55>{s.VMCProtocol.mode}</color>" : "Disabled";
					m_VmcStatusText.SetText($"VMC Protocol: <b>{vmcState}</b>  |  Target: {s.VMCProtocol.destination}");
				}
				m_FpsLimitSlider?.SetValue(s.FPSLimiter.fpsLimit, false);

				// Display & World Pos
				m_RectXSlider?.SetValue(s.viewRect.x, false);
				m_RectYSlider?.SetValue(s.viewRect.y, false);
				m_RectWSlider?.SetValue(s.viewRect.width, false);
				m_RectHSlider?.SetValue(s.viewRect.height, false);

				m_TpPosXSlider?.SetValue(rawPos.x, false);
				m_TpPosYSlider?.SetValue(rawPos.y, false);
				m_TpPosZSlider?.SetValue(rawPos.z, false);
				m_TpRotXSlider?.SetValue(NormalizeAngle(rawRot.x), false);
				m_TpRotYSlider?.SetValue(NormalizeAngle(rawRot.y), false);
				m_TpRotZSlider?.SetValue(NormalizeAngle(rawRot.z), false);
				m_TpPosXSlider?.SetInteractable(isTP);
				m_TpPosYSlider?.SetInteractable(isTP);
				m_TpPosZSlider?.SetInteractable(isTP);
				m_TpRotXSlider?.SetInteractable(isTP);
				m_TpRotYSlider?.SetInteractable(isTP);
				m_TpRotZSlider?.SetInteractable(isTP);
				m_NearZSlider?.SetValue(Mathf.Clamp(s.nearZ, 0.01f, 5.0f), false);
				m_FarZSlider?.SetValue(Mathf.Clamp(s.farZ, 1f, 1000f), false);
				m_WorldCamUnderScreenToggle?.SetValue(s.worldCamUnderScreen, false);
				m_WorldCamUnderScreenToggle?.SetInteractable(isTP);
			} finally {
				m_UpdatingUI = false;
			}
		}

		private static float NormalizeAngle(float deg) {
			while(deg > 180f) deg -= 360f;
			while(deg < -180f) deg += 360f;
			return deg;
		}

		private void OnRenameClicked() {
			var cam = SettingsView.cam;
			if(cam == null || m_NameInput?.Element == null)
				return;

			var desired = m_NameInput.Element.GetValue()?.Trim();
			if(string.IsNullOrEmpty(desired) || desired == cam.name)
				return;

			if(CamManager.RenameCamera(cam, desired)) {
				SettingsView.FlushPendingSaves();
				Camera2Module.Instance?.RefreshAllViews();
			} else
				m_NameInput.SetValue(cam.name, false);
		}

		private void OnGeneralChanged(string typeChanged = null) {
			if(m_UpdatingUI || SettingsView.cam == null)
				return;

			var cam = SettingsView.cam;
			var s = cam.settings;

			if(typeChanged != null && Enum.TryParse<CamType>(typeChanged, out var parsedType) && parsedType != s.type) {
				if(parsedType == CamType.FirstPerson)
					s.targetPos = Vector3.zero;
				else if(parsedType == CamType.Positionable)
					s.targetPos = new Vector3(0f, 1.5f, -1.5f);
				s.targetRot = Vector3.zero;
				s.type = parsedType;
				s.Save();
				Camera2Module.Instance?.RefreshAllViews();
				return;
			}

			if(m_FovSlider?.Element != null)
				s.FOV = m_FovSlider.Element.GetValue();
			if(m_RenderScaleSlider?.Element != null)
				s.renderScale = m_RenderScaleSlider.Element.GetValue();
			if(m_AaDrop?.Element != null && int.TryParse(m_AaDrop.Element.GetValue(), out int aa))
				s.antiAliasing = aa;

			if(s.type == CamType.FirstPerson) {
				s.Unoverriden(() => {
					if(m_ZOffsetSlider?.Element != null) {
						var p = s.targetPos;
						p.z = m_ZOffsetSlider.Element.GetValue();
						s.targetPos = p;
					}
					if(m_XRotSlider?.Element != null) {
						var r = s.targetRot;
						r.x = m_XRotSlider.Element.GetValue();
						s.targetRot = r;
					}
				});
				if(m_PivotingToggle?.Element != null)
					s.Smoothfollow.pivotingOffset = m_PivotingToggle.Element.GetValue();
				s.ApplyPositionAndRotation();
			} else if(s.type == CamType.Positionable) {
				if(m_WorldVisDrop?.Element != null && Enum.TryParse<WorldCamVisibility>(m_WorldVisDrop.Element.GetValue(), out var wv))
					s.worldCamVisibility = wv;
				if(m_PreviewSizeSlider?.Element != null)
					s.previewScreenSize = m_PreviewSizeSlider.Element.GetValue();
			}

			if(m_LockScreenToggle?.Element != null)
				s.isScreenLocked = m_LockScreenToggle.Element.GetValue();

			SettingsView.MarkCameraDirty(cam);
			Camera2Module.Instance?.RefreshRightView();
		}

		private void OnVisibilityChanged() {
			if(m_UpdatingUI || SettingsView.cam == null)
				return;

			var s = SettingsView.cam.settings;
			if(m_WallsDrop?.Element != null && Enum.TryParse<WallVisiblity>(m_WallsDrop.Element.GetValue(), out var w))
				s.visibleObjects.Walls = w;
			if(m_NotesDrop?.Element != null && Enum.TryParse<NoteVisibility>(m_NotesDrop.Element.GetValue(), out var n))
				s.visibleObjects.Notes = n;
			if(m_AvatarDrop?.Element != null && Enum.TryParse<AvatarVisibility>(m_AvatarDrop.Element.GetValue(), out var a))
				s.visibleObjects.Avatar = a;
			if(m_DebrisToggle?.Element != null)
				s.visibleObjects.Debris = m_DebrisToggle.Element.GetValue();
			if(m_CutParticlesToggle?.Element != null)
				s.visibleObjects.CutParticles = m_CutParticlesToggle.Element.GetValue();
			if(m_UiToggle?.Element != null)
				s.visibleObjects.UI = m_UiToggle.Element.GetValue();
			if(m_FloorToggle?.Element != null)
				s.visibleObjects.Floor = m_FloorToggle.Element.GetValue();
			if(m_SabersToggle?.Element != null)
				s.visibleObjects.Sabers = m_SabersToggle.Element.GetValue();
			if(m_EverythingElseToggle?.Element != null)
				s.visibleObjects.EverythingElse = m_EverythingElseToggle.Element.GetValue();

			SettingsView.MarkCameraDirty(SettingsView.cam);
		}

		private void SetRenderDistance(float dist) {
			if(SettingsView.cam == null)
				return;

			SettingsView.cam.settings.farZ = dist;
			SettingsView.MarkCameraDirty(SettingsView.cam);
			RefreshUI();
			Camera2Module.Instance?.RefreshRightView();
		}

		private void OnSmoothingChanged() {
			if(m_UpdatingUI || SettingsView.cam == null)
				return;

			var s = SettingsView.cam.settings;
			if(m_ForceUprightToggle?.Element != null) {
				if(m_ForceUprightToggle.Element.GetValue()) {
					s.Smoothfollow.limits.rot_z = "0:0";
				} else {
					s.Smoothfollow.limits.rot_z_min = float.NegativeInfinity;
					s.Smoothfollow.limits.rot_z_max = float.PositiveInfinity;
				}
			}
			if(m_FollowReplayToggle?.Element != null)
				s.Smoothfollow.followReplayPosition = m_FollowReplayToggle.Element.GetValue();
			if(m_PosSmoothSlider?.Element != null)
				s.Smoothfollow.position = m_PosSmoothSlider.Element.GetValue();
			if(m_RotSmoothSlider?.Element != null)
				s.Smoothfollow.rotation = m_RotSmoothSlider.Element.GetValue();
			if(m_Follow360Toggle?.Element != null)
				s.Follow360.enabled = m_Follow360Toggle.Element.GetValue();
			if(m_Follow360SmoothSlider?.Element != null)
				s.Follow360.smoothing = m_Follow360SmoothSlider.Element.GetValue();

			SettingsView.MarkCameraDirty(SettingsView.cam);
		}

		private void OnModmapsChanged() {
			if(m_UpdatingUI || SettingsView.cam == null)
				return;

			var s = SettingsView.cam.settings;
			if(m_MoveWithMapToggle?.Element != null)
				s.ModmapExtensions.moveWithMap = m_MoveWithMapToggle.Element.GetValue();
			if(m_AutoOpaqueWallsToggle?.Element != null)
				s.ModmapExtensions.autoOpaqueWalls = m_AutoOpaqueWallsToggle.Element.GetValue();
			if(m_AutoHideHudToggle?.Element != null)
				s.ModmapExtensions.autoHideHUD = m_AutoHideHudToggle.Element.GetValue();

			s.ApplyLayerBitmask();
			SettingsView.MarkCameraDirty(SettingsView.cam);
		}

		private void OnSceneToggleChanged(SceneTypes sceneType, bool assigned) {
			if(m_UpdatingUI || SettingsView.cam == null)
				return;

			if(!ScenesManager.settings.scenes.TryGetValue(sceneType, out var list)) {
				list = new List<string>();
				ScenesManager.settings.scenes[sceneType] = list;
			}

			var camName = SettingsView.cam.name;
			if(!assigned)
				list.RemoveAll(c => c == camName);
			else if(!list.Contains(camName))
				list.Add(camName);

			SettingsView.MarkScenesDirty();
			Camera2Module.Instance?.RefreshLeftView();
			Camera2Module.Instance?.RefreshRightView();
		}

		private static bool IsBuiltInSceneName(string name) {
			if(string.IsNullOrWhiteSpace(name))
				return true;
			if(string.Equals(name, "[Default Auto Scene]", StringComparison.OrdinalIgnoreCase))
				return true;
			foreach(var builtIn in Enum.GetNames(typeof(SceneTypes))) {
				if(string.Equals(builtIn, name, StringComparison.OrdinalIgnoreCase))
					return true;
			}
			return false;
		}

		private void OnCreateCustomSceneClicked() {
			if(m_NewCustomSceneInput?.Element == null)
				return;

			var sceneName = m_NewCustomSceneInput.Element.GetValue()?.Trim();
			if(string.IsNullOrEmpty(sceneName) || IsBuiltInSceneName(sceneName))
				return;

			if(ScenesManager.settings.customScenes == null)
				ScenesManager.settings.customScenes = new Dictionary<string, List<string>>();

			if(ScenesManager.settings.customScenes.ContainsKey(sceneName))
				return;

			var initialCams = new List<string>();
			if(SettingsView.cam != null)
				initialCams.Add(SettingsView.cam.name);

			ScenesManager.settings.customScenes[sceneName] = initialCams;
			ScenesManager.settings.Save();
			m_NewCustomSceneInput.SetValue("", false);
			Camera2Module.Instance?.RefreshAllViews();
		}

		private void OnToggleCamInCustomSceneClicked() {
			var cam = SettingsView.cam;
			var customScenes = ScenesManager.settings.customScenes;
			if(cam == null || customScenes == null || customScenes.Count == 0)
				return;

			var keys = customScenes.Keys.ToList();
			var labelToKey = new Dictionary<string, string>();
			var options = new List<string>();
			foreach(var key in keys) {
				bool assigned = customScenes[key] != null && customScenes[key].Contains(cam.name);
				string label = assigned ? $"[ON] {key}" : $"[OFF] {key}";
				labelToKey[label] = key;
				options.Add(label);
			}

			ShowDropdownModal(options, null, selected => {
				try {
					if(string.IsNullOrEmpty(selected) || !labelToKey.TryGetValue(selected, out var key))
						return;

					if(!customScenes.TryGetValue(key, out var list) || list == null) {
						list = new List<string>();
						customScenes[key] = list;
					}

					if(list.Contains(cam.name))
						list.RemoveAll(c => c == cam.name);
					else
						list.Add(cam.name);

					ScenesManager.settings.Save();
					Camera2Module.Instance?.RefreshAllViews();
				} finally {
					CloseAllModals();
					if(CGroup != null)
						CGroup.blocksRaycasts = true;
				}
			});
		}

		private void OnDeleteCustomSceneClicked() {
			var customScenes = ScenesManager.settings.customScenes;
			if(customScenes == null || customScenes.Count == 0)
				return;

			var deletableKeys = customScenes.Keys.Where(k => !IsBuiltInSceneName(k)).ToList();
			if(deletableKeys.Count == 0)
				return;

			ShowDropdownModal(deletableKeys, null, selected => {
				CloseAllModals();
				if(CGroup != null)
					CGroup.blocksRaycasts = true;

				if(string.IsNullOrEmpty(selected) || IsBuiltInSceneName(selected) || !customScenes.ContainsKey(selected))
					return;

				ShowConfirmationModal($"Delete custom scene '<b>{selected}</b>'?", confirmed => {
					try {
						if(!confirmed || IsBuiltInSceneName(selected))
							return;

						customScenes.Remove(selected);
						if(ScenesManager.settings.customSceneBindings != null) {
							var boundKeys = ScenesManager.settings.customSceneBindings
								.Where(kv => kv.Value == selected)
								.Select(kv => kv.Key)
								.ToList();
							foreach(var k in boundKeys)
								ScenesManager.settings.customSceneBindings.Remove(k);
						}

						ScenesManager.settings.Save();
						if(ScenesManager.isOnCustomScene)
							ScenesManager.LoadGameScene(forceReload: true);

						Camera2Module.Instance?.RefreshAllViews();
					} finally {
						CloseAllModals();
						if(CGroup != null)
							CGroup.blocksRaycasts = true;
					}
				});
			});
		}

		private static void ResetMovementScriptMiddleware(Cam2 cam) {
			if(cam?.middlewares == null)
				return;
			foreach(var m in cam.middlewares) {
				if(m is Camera2.Middlewares.MovementScriptProcessor)
					m.CamConfigReloaded();
			}
		}

		private void OnSelectMovementScriptClicked() {
			var cam = SettingsView.cam;
			if(cam == null || cam.settings.type == CamType.FirstPerson)
				return;

			MovementScriptManager.LoadMovementScripts(reload: false);

			const string noneLabel = "[None / Disabled]";
			var options = new List<string> { noneLabel };
			if(MovementScriptManager.movementScripts != null) {
				foreach(var key in MovementScriptManager.movementScripts.Keys.OrderBy(k => k))
					options.Add(key);
			}

			string current = (cam.settings.MovementScript.scriptList != null && cam.settings.MovementScript.scriptList.Length > 0)
				? cam.settings.MovementScript.scriptList[0]
				: noneLabel;

			ShowDropdownModal(options, current, selected => {
				try {
					if(string.IsNullOrEmpty(selected))
						return;

					cam.settings.MovementScript.scriptList = selected == noneLabel
						? new string[0]
						: new[] { selected };
					ResetMovementScriptMiddleware(cam);
					cam.settings.Save();
					RefreshUI();
				} finally {
					CloseAllModals();
					if(CGroup != null)
						CGroup.blocksRaycasts = true;
				}
			});
		}

		private void OnClearMovementScriptClicked() {
			var cam = SettingsView.cam;
			if(cam == null)
				return;

			cam.settings.MovementScript.scriptList = new string[0];
			ResetMovementScriptMiddleware(cam);
			cam.settings.Save();
			RefreshUI();
		}

		private void OnVmcDestinationApplyClicked() {
			var cam = SettingsView.cam;
			if(cam == null || m_VmcDestInput?.Element == null)
				return;

			var raw = m_VmcDestInput.Element.GetValue()?.Trim();
			if(string.IsNullOrEmpty(raw)) {
				m_VmcDestInput.SetValue(cam.settings.VMCProtocol.destination, false);
				return;
			}

			try {
				cam.settings.VMCProtocol.destination = raw;
				cam.settings.Save();
			} catch(Exception ex) {
				Plugin.Log?.Warn($"Invalid VMC destination '{raw}': {ex.Message}");
			}
			RefreshUI();
		}

		private void UpdateVmcStatusText(CameraSettings s) {
			if(m_VmcStatusText == null || m_VmcStatusText.Element == null)
				return;

			bool vmcOn = s.VMCProtocol.mode != VMCMode.Disabled;
			string vmcState = vmcOn ? $"<color=#55FF55>{s.VMCProtocol.mode}</color>" : "Disabled";
			m_VmcStatusText.SetText($"VMC Protocol: <b>{vmcState}</b>  |  Target: {s.VMCProtocol.destination}");
		}

		private void OnEffectsMiscChanged() {
			if(m_UpdatingUI || SettingsView.cam == null)
				return;

			var cam = SettingsView.cam;
			var s = cam.settings;
			if(m_BloomToggle?.Element != null)
				s.PostProcessing.bloom = m_BloomToggle.Element.GetValue();
			if(m_ForceDepthToggle?.Element != null) {
				s.PostProcessing.forceDepthTexture = m_ForceDepthToggle.Element.GetValue();
				cam.UpdateDepthTextureActive();
			}
			if(m_TransparencySlider?.Element != null)
				s.PostProcessing.transparencyThreshold = m_TransparencySlider.Element.GetValue();
			if(m_OrthoToggle?.Element != null)
				s.orthographic = m_OrthoToggle.Element.GetValue();
			if(m_FollowSpectatorToggle?.Element != null)
				s.Multiplayer.followSpectatorPlattform = m_FollowSpectatorToggle.Element.GetValue();
			if(m_MoveScriptMenuToggle?.Element != null)
				s.MovementScript.enableInMenu = m_MoveScriptMenuToggle.Element.GetValue();
			if(m_MoveScriptOriginToggle?.Element != null) {
				s.MovementScript.fromOrigin = m_MoveScriptOriginToggle.Element.GetValue();
				ResetMovementScriptMiddleware(cam);
			}
			if(m_VmcEnabledToggle?.Element != null && s.type == CamType.Positionable)
				s.VMCProtocol.mode = m_VmcEnabledToggle.Element.GetValue() ? VMCMode.Sender : VMCMode.Disabled;
			if(m_FpsLimitSlider?.Element != null)
				s.FPSLimiter.fpsLimit = Mathf.RoundToInt(m_FpsLimitSlider.Element.GetValue());

			SettingsView.MarkCameraDirty(cam);
			UpdateVmcStatusText(s);
			Camera2Module.Instance?.RefreshRightView();
		}

		private void OnDisplayChanged() {
			if(m_UpdatingUI || SettingsView.cam == null)
				return;

			var s = SettingsView.cam.settings;
			float? x = m_RectXSlider?.Element?.GetValue();
			float? y = m_RectYSlider?.Element?.GetValue();
			float? w = m_RectWSlider?.Element?.GetValue();
			float? h = m_RectHSlider?.Element?.GetValue();
			s.SetViewRect(x, y, w, h);
			SettingsView.MarkCameraDirty(SettingsView.cam);
			Camera2Module.Instance?.RefreshRightView();
		}

		private void SetRectPreset(float x, float y, float w, float h) {
			if(SettingsView.cam == null)
				return;

			SettingsView.cam.settings.SetViewRect(x, y, w, h);
			SettingsView.MarkCameraDirty(SettingsView.cam);
			RefreshUI();
			Camera2Module.Instance?.RefreshRightView();
		}

		private void OnWorldTransformChanged() {
			if(m_UpdatingUI || SettingsView.cam == null)
				return;

			var s = SettingsView.cam.settings;
			if(s.type != CamType.Positionable)
				return;

			s.Unoverriden(() => {
				var p = s.targetPos;
				if(m_TpPosXSlider?.Element != null) p.x = m_TpPosXSlider.Element.GetValue();
				if(m_TpPosYSlider?.Element != null) p.y = m_TpPosYSlider.Element.GetValue();
				if(m_TpPosZSlider?.Element != null) p.z = m_TpPosZSlider.Element.GetValue();
				s.targetPos = p;

				var r = s.targetRot;
				if(m_TpRotXSlider?.Element != null) r.x = m_TpRotXSlider.Element.GetValue();
				if(m_TpRotYSlider?.Element != null) r.y = m_TpRotYSlider.Element.GetValue();
				if(m_TpRotZSlider?.Element != null) r.z = m_TpRotZSlider.Element.GetValue();
				s.targetRot = r;
			});
			s.ApplyPositionAndRotation();
			SettingsView.MarkCameraDirty(SettingsView.cam);
		}

		private void OnClippingAndPreviewChanged(bool nearChanged = false, bool farChanged = false, bool underScreenChanged = false) {
			if(m_UpdatingUI || SettingsView.cam == null)
				return;

			var s = SettingsView.cam.settings;
			if(farChanged && m_FarZSlider?.Element != null) {
				float farVal = m_FarZSlider.Element.GetValue();
				s.farZ = farVal >= 999.5f ? 5000f : farVal;
				if(s.nearZ >= s.farZ) {
					s.nearZ = Mathf.Max(0.01f, s.farZ - 0.1f);
					m_UpdatingUI = true;
					try {
						m_NearZSlider?.SetValue(Mathf.Clamp(s.nearZ, 0.01f, 5.0f), false);
					} finally {
						m_UpdatingUI = false;
					}
				}
			}
			if(nearChanged && m_NearZSlider?.Element != null)
				s.nearZ = Mathf.Min(m_NearZSlider.Element.GetValue(), Mathf.Max(0.01f, s.farZ - 0.1f));
			if(underScreenChanged && m_WorldCamUnderScreenToggle?.Element != null && s.type == CamType.Positionable)
				s.worldCamUnderScreen = m_WorldCamUnderScreenToggle.Element.GetValue();

			SettingsView.MarkCameraDirty(SettingsView.cam);
			Camera2Module.Instance?.RefreshRightView();
		}
	}

	/// <summary>
	/// Right panel: Live real-time Camera2 RenderTexture preview + camera stats + Custom Scenes switcher.
	/// </summary>
	internal sealed class CamPreviewRightView : CP_SDK.UI.ViewController<CamPreviewRightView> {
		private XUIVLayout m_PreviewHost;
		private RawImage m_PreviewRawImage;
		private XUIText m_StatsText;
		private XUIText m_CustomSceneText;

		protected override void OnViewCreation() {
			Templates.FullRectLayout(
				Templates.TitleBar("Live Preview & Custom Scenes"),

				XUIVLayout.Make()
					.SetWidth(88f)
					.SetHeight(48f)
					.SetPadding(1)
					.SetBackground(true, new Color(0.04f, 0.05f, 0.08f, 0.9f), true)
					.OnReady(box => {
						var go = new GameObject("Cam2LivePreviewRawImage", typeof(RectTransform));
						go.layer = CP_SDK.UI.UISystem.UILayer;
						var rt = go.GetComponent<RectTransform>();
						rt.SetParent(box.transform, false);
						rt.anchorMin = Vector2.zero;
						rt.anchorMax = Vector2.one;
						rt.offsetMin = new Vector2(1.5f, 1.5f);
						rt.offsetMax = new Vector2(-1.5f, -1.5f);

						var le = go.AddComponent<LayoutElement>();
						le.ignoreLayout = true;

						m_PreviewRawImage = go.AddComponent<RawImage>();
						m_PreviewRawImage.raycastTarget = false;
						m_PreviewRawImage.color = Color.white;
						var uiMat = CP_SDK.UI.UISystem.Override_GetUIMaterial();
						if(uiMat != null)
							m_PreviewRawImage.material = uiMat;
					})
					.Bind(ref m_PreviewHost),

				XUIText.Make("Resolution: -")
					.SetAlign(TextAlignmentOptions.Center)
					.SetFontSize(2.9f)
					.Bind(ref m_StatsText),

				XUIHLayout.Make(
					XUIPrimaryButton.Make("Switch Custom Scene", OnSwitchCustomSceneClicked),
					XUISecondaryButton.Make("Default Scene", () => {
						ScenesManager.LoadGameScene(forceReload: true);
						RefreshUI();
					})
				).SetPadding(0).SetSpacing(2f),

				XUIText.Make("Active Scene: Default")
					.SetAlign(TextAlignmentOptions.Center)
					.SetFontSize(2.7f)
					.SetColor(new Color(0.75f, 0.88f, 1f, 0.9f))
					.Bind(ref m_CustomSceneText)
			)
			.SetSpacing(1.5f)
			.SetPadding(2)
			.SetBackground(true, null, true)
			.BuildUI(transform);

			RefreshUI();
		}

		protected override void OnViewActivation() {
			CloseAllModals();
			if(CGroup != null)
				CGroup.blocksRaycasts = true;
			RefreshUI();
		}

		protected override void OnViewDeactivation() {
			CloseAllModals();
			if(CGroup != null)
				CGroup.blocksRaycasts = true;
			if(m_PreviewRawImage != null)
				m_PreviewRawImage.texture = null;
		}

		private void Update() {
			if(m_PreviewRawImage != null && SettingsView.cam != null) {
				if(m_PreviewRawImage.texture != SettingsView.cam.renderTexture)
					m_PreviewRawImage.texture = SettingsView.cam.renderTexture;
			}
		}

		public void RefreshUI() {
			var cam = SettingsView.cam;
			if(m_PreviewRawImage != null)
				m_PreviewRawImage.texture = cam?.renderTexture;

			if(cam != null && m_StatsText != null && m_StatsText.Element != null) {
				var rt = cam.renderTexture;
				string res = rt != null ? $"{rt.width}x{rt.height}" : "-";
				string fps = cam.settings.FPSLimiter.fpsLimit > 0 ? $"{cam.settings.FPSLimiter.fpsLimit} FPS" : "Uncapped";
				m_StatsText.SetText($"<b>{cam.name}</b>: {res} ({cam.settings.renderScale:F1}x, {cam.settings.antiAliasing}x MSAA)  |  FarZ: {cam.settings.farZ:0}m  |  {fps}");
			}

			if(m_CustomSceneText != null && m_CustomSceneText.Element != null) {
				int customCount = ScenesManager.settings.customScenes?.Count ?? 0;
				string mode = ScenesManager.isOnCustomScene ? "Custom Scene Active" : $"Auto ({ScenesManager.loadedScene?.ToString() ?? "Menu"})";
				m_CustomSceneText.SetText($"Scene Mode: <b>{mode}</b>  |  Custom Scenes defined: {customCount}");
			}
		}

		private void OnSwitchCustomSceneClicked() {
			var options = new List<string> { "[Default Auto Scene]" };
			if(ScenesManager.settings.customScenes != null) {
				foreach(var key in ScenesManager.settings.customScenes.Keys)
					options.Add(key);
			}

			ShowDropdownModal(options, null, selected => {
				try {
					if(string.IsNullOrEmpty(selected))
						return;

					if(selected == "[Default Auto Scene]")
						ScenesManager.LoadGameScene(forceReload: true);
					else
						ScenesManager.SwitchToCustomScene(selected);

					RefreshUI();
				} finally {
					CloseAllModals();
					if(CGroup != null)
						CGroup.blocksRaycasts = true;
				}
			});
		}
	}
}
