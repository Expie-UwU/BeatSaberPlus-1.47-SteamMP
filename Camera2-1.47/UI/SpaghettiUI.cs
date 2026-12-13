namespace Camera2.UI {
	internal class CustomScenesSwitchUI {
		public void Update(int idx = 0, bool show = true) { }
	}

	internal static class SettingsView {
		internal static Camera2.Behaviours.Cam2 cam = null;
	}

	internal static class SpaghettiUI {
		internal static CustomScenesSwitchUI scenesSwitchUI = new CustomScenesSwitchUI();
		internal static void Init() { }
	}
}
