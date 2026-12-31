using System;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ChatPlexMod_SteamMultiplayer.Game
{
    /// <summary>
    /// Clones Beat Saber's native BasicSaberModel once from GameCore + StandardGameplay
    /// for remote multiplayer avatars, with safe Beat Saber 1.47.0 color application and fallback.
    /// </summary>
    internal static class SaberModelProvider
    {
        private const string GameCoreSceneName = "GameCore";
        private const string StandardGameplaySceneName = "StandardGameplay";

        private static bool s_InitStarted;
        private static bool s_LoadInFlight;
        private static SaberModelController s_Template;

        internal static bool IsReady => s_Template != null;
        internal static event Action OnTemplateReady;

        internal static void Init()
        {
            if (s_Template != null)
                return;

            // Fast path: if BasicSaberModel is already resident in memory, clone it immediately.
            if (TryCaptureFromLoadedObjects())
                return;

            if (s_InitStarted || s_LoadInFlight)
                return;

            // Only perform additive scene load while safely in the Menu scene and gameplay scenes are not already active.
            if (CP_SDK.ChatPlexSDK.ActiveGenericScene != CP_SDK.EGenericScene.Menu)
                return;

            if (IsSceneLoaded(GameCoreSceneName) || IsSceneLoaded(StandardGameplaySceneName))
                return;

            s_InitStarted = true;
            s_LoadInFlight = true;

            try
            {
                bool l_LoadedGameCore = false;
                bool l_LoadedStandard = false;

                var l_GameCoreOp = SceneManager.LoadSceneAsync(GameCoreSceneName, LoadSceneMode.Additive);
                if (l_GameCoreOp == null)
                {
                    s_LoadInFlight = false;
                    return;
                }

                l_GameCoreOp.completed += _ =>
                {
                    l_LoadedGameCore = true;
                    try
                    {
                        if (TryCaptureFromLoadedObjects())
                        {
                            UnloadIfSafe(l_LoadedStandard, l_LoadedGameCore);
                            return;
                        }

                        var l_StdOp = SceneManager.LoadSceneAsync(StandardGameplaySceneName, LoadSceneMode.Additive);
                        if (l_StdOp == null)
                        {
                            UnloadIfSafe(false, l_LoadedGameCore);
                            return;
                        }

                        l_StdOp.completed += __ =>
                        {
                            l_LoadedStandard = true;
                            try
                            {
                                TryCaptureFromLoadedObjects();
                            }
                            catch (Exception l_Ex)
                            {
                                Logger.Instance?.Warning($"[SaberModelProvider] Capture failed: {l_Ex.Message}");
                            }
                            finally
                            {
                                UnloadIfSafe(l_LoadedStandard, l_LoadedGameCore);
                            }
                        };
                    }
                    catch (Exception l_Ex)
                    {
                        Logger.Instance?.Warning($"[SaberModelProvider] StandardGameplay load failed: {l_Ex.Message}");
                        UnloadIfSafe(l_LoadedStandard, l_LoadedGameCore);
                    }
                };
            }
            catch (Exception l_Ex)
            {
                s_LoadInFlight = false;
                Logger.Instance?.Warning($"[SaberModelProvider.Init] {l_Ex.Message}");
            }
        }

        internal static bool TryCaptureFromLoadedObjects()
        {
            if (s_Template != null)
                return true;

            try
            {
                var l_Source = Resources.FindObjectsOfTypeAll<SaberModelController>()
                    .FirstOrDefault(x => x != null && x.name == "BasicSaberModel");

                if (l_Source == null)
                    return false;

                var l_Clone = UnityEngine.Object.Instantiate(l_Source);
                l_Clone.name = "BSPlus_SteamMP_BasicSaberTemplate";
                l_Clone.gameObject.SetActive(false);

                // Strip trail & disable Zenject-dependent glow scripts so Start() never dereferences null _colorManager.
                var l_Trails = l_Clone.GetComponentsInChildren<SaberTrail>(true);
                for (int l_I = 0; l_I < l_Trails.Length; ++l_I)
                {
                    if (l_Trails[l_I] != null)
                        UnityEngine.Object.Destroy(l_Trails[l_I]);
                }

                if (l_Clone._setSaberGlowColors != null)
                {
                    for (int l_I = 0; l_I < l_Clone._setSaberGlowColors.Length; ++l_I)
                    {
                        if (l_Clone._setSaberGlowColors[l_I] != null)
                            l_Clone._setSaberGlowColors[l_I].enabled = false;
                    }
                }

                if (l_Clone._setSaberFakeGlowColors != null)
                {
                    for (int l_I = 0; l_I < l_Clone._setSaberFakeGlowColors.Length; ++l_I)
                    {
                        if (l_Clone._setSaberFakeGlowColors[l_I] != null)
                            l_Clone._setSaberFakeGlowColors[l_I].enabled = false;
                    }
                }

                UnityEngine.Object.DontDestroyOnLoad(l_Clone.gameObject);
                s_Template = l_Clone;
                Logger.Instance?.Info("[SaberModelProvider] Captured native BasicSaberModel template");
                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() => OnTemplateReady?.Invoke());
                return true;
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[SaberModelProvider.TryCaptureFromLoadedObjects] {l_Ex.Message}");
                return false;
            }
        }

        internal static SaberModelController CreateSaber(Transform p_Parent, Color p_Color)
        {
            if (s_Template == null)
            {
                TryCaptureFromLoadedObjects();
                if (s_Template == null)
                    return null;
            }

            try
            {
                var l_Saber = UnityEngine.Object.Instantiate(s_Template, p_Parent, false);
                l_Saber.name = "BasicSaberModel";
                l_Saber.transform.localPosition = Vector3.zero;
                l_Saber.transform.localRotation = Quaternion.identity;
                l_Saber.transform.localScale = Vector3.one;

                ApplyColor(l_Saber, p_Color);
                l_Saber.gameObject.SetActive(true);
                return l_Saber;
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[SaberModelProvider.CreateSaber] {l_Ex.Message}");
                return null;
            }
        }

        internal static void ApplyColor(SaberModelController p_Saber, Color p_Color)
        {
            if (p_Saber == null)
                return;

            try
            {
                var l_Glows = p_Saber._setSaberGlowColors;
                if (l_Glows != null)
                {
                    for (int l_I = 0; l_I < l_Glows.Length; ++l_I)
                    {
                        var l_Glow = l_Glows[l_I];
                        if (l_Glow == null)
                            continue;

                        l_Glow.enabled = false;
                        if (l_Glow._meshRenderer == null || l_Glow._propertyTintColorPairs == null)
                            continue;

                        var l_Block = new MaterialPropertyBlock();
                        var l_Pairs = l_Glow._propertyTintColorPairs;
                        for (int l_J = 0; l_J < l_Pairs.Length; ++l_J)
                        {
                            var l_Pair = l_Pairs[l_J];
                            if (l_Pair != null && !string.IsNullOrEmpty(l_Pair.property))
                                l_Block.SetColor(l_Pair.property, p_Color * l_Pair.tintColor);
                        }
                        l_Glow._meshRenderer.SetPropertyBlock(l_Block);
                    }
                }

                var l_FakeGlows = p_Saber._setSaberFakeGlowColors;
                if (l_FakeGlows != null)
                {
                    for (int l_I = 0; l_I < l_FakeGlows.Length; ++l_I)
                    {
                        var l_Fake = l_FakeGlows[l_I];
                        if (l_Fake == null)
                            continue;

                        l_Fake.enabled = false;
                        var l_Sprite = l_Fake._parametric3SliceSprite;
                        if (l_Sprite == null)
                            continue;

                        l_Sprite.InitIfNeeded();
                        l_Sprite.color = p_Color * l_Fake._tintColor;
                        l_Sprite.Refresh();
                    }
                }

                if (p_Saber._saberLight != null)
                    p_Saber._saberLight.color = p_Color;
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[SaberModelProvider.ApplyColor] {l_Ex.Message}");
            }
        }

        internal static void Shutdown()
        {
            if (s_Template != null)
            {
                UnityEngine.Object.Destroy(s_Template.gameObject);
                s_Template = null;
            }

            s_InitStarted = false;
            s_LoadInFlight = false;
        }

        private static bool IsSceneLoaded(string p_Name)
        {
            var l_Scene = SceneManager.GetSceneByName(p_Name);
            return l_Scene.IsValid() && l_Scene.isLoaded;
        }

        private static void UnloadIfSafe(bool p_UnloadStandard, bool p_UnloadGameCore)
        {
            s_LoadInFlight = false;

            // Never unload gameplay scenes if the user transitioned into gameplay while loading.
            if (CP_SDK.ChatPlexSDK.ActiveGenericScene != CP_SDK.EGenericScene.Menu)
                return;

            try
            {
                if (p_UnloadStandard && IsSceneLoaded(StandardGameplaySceneName))
                    SceneManager.UnloadSceneAsync(StandardGameplaySceneName);
            }
            catch { }

            try
            {
                if (p_UnloadGameCore && IsSceneLoaded(GameCoreSceneName))
                    SceneManager.UnloadSceneAsync(GameCoreSceneName);
            }
            catch { }
        }
    }
}
