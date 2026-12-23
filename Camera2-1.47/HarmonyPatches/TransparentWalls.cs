using Camera2.Utils;
using HarmonyLib;
using UnityEngine;

namespace Camera2.HarmonyPatches {
	[HarmonyPatch(typeof(StretchableObstacle), nameof(StretchableObstacle.SetAllProperties))]
	static class TransparentWalls {
		static void Postfix(Transform ____obstacleCore, ParametricBoxFakeGlowController ____obstacleFakeGlow, MaterialPropertyBlockController[] ____materialPropertyBlockControllers) {
			if(____obstacleFakeGlow != null && ____obstacleFakeGlow.enabled)
				____obstacleFakeGlow.gameObject.layer = (int)VisibilityLayers.Walls;

			if(____materialPropertyBlockControllers != null && ____materialPropertyBlockControllers.Length > 1 && ____materialPropertyBlockControllers[1] != null && ____materialPropertyBlockControllers[1].gameObject.layer != (int)VisibilityLayers.ScreenDisplacement)
				____materialPropertyBlockControllers[1].gameObject.layer = (int)VisibilityLayers.WallTextures;

			// In Beat Saber 1.47.0 URP, distortion walls (_obstacleCore on Layer 17 ScreenDisplacement)
			// MUST stay on Layer 17 so ScreenDisplacementEffectGrabPass + ScreenDisplacementEffectDrawPass
			// render transparent refracting glass instead of solid opaque meshes in the Forward pass.
			// Only move non-distortion (Low/Textured quality) walls onto the dedicated WallTextures layer.
			if(____obstacleCore != null && ____obstacleCore.gameObject.layer != (int)VisibilityLayers.ScreenDisplacement)
				____obstacleCore.gameObject.layer = (int)VisibilityLayers.WallTextures;
		}

		public static void MakeWallsOpaqueForMainCam() {
			var a = Camera.main;
			if(a != null) {
				a.cullingMask |= (1 << (int)VisibilityLayers.WallTextures);
			}
		}
	}
}
