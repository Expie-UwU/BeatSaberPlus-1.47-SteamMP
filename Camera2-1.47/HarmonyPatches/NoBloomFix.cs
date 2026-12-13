namespace Camera2.HarmonyPatches {
	/*
	 * Beat Saber 1.47.0 uses Unity 6 URP RenderGraph (MainEffectPostRenderPass) instead of
	 * Built-in RP OnRenderImage. Patching MainEffectSO.Render with Graphics.Blit(RenderTexture, RenderTexture)
	 * is invalid in 1.47.0 and broke camera rendering.
	 */
}
