using HarmonyLib;
using IPA.Loader;
using System;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zenject;

namespace ChatPlexMod_SteamMultiplayer.Core
{
    internal enum GameScene
    {
        None,
        Menu,
        Playing
    }

    internal sealed class LevelStartInfo
    {
        internal GameplayCoreSceneSetupData Data;
    }

    internal sealed class LevelEndInfo
    {
        internal GameplayCoreSceneSetupData Data;
        internal LevelCompletionResults Results;

        internal int MaxMultipliedScore
        {
            get
            {
                try
                {
                    if (Data?.transformedBeatmapData != null)
                        return ScoreModel.ComputeMaxMultipliedScoreForBeatmap(Data.transformedBeatmapData);
                }
                catch
                {
                }
                return 0;
            }
        }
    }

    /// <summary>
    /// Tracks Beat Saber scene transitions and standard level start/finish lifecycle without ChatPlexSDK.
    /// </summary>
    internal static class GameLifecycle
    {
        internal static GameScene ActiveScene { get; private set; } = GameScene.None;

        internal static event Action<GameScene> OnSceneChanged;
        internal static event Action OnMenuSceneLoaded;
        internal static event Action<LevelStartInfo> OnLevelStarted;
        internal static event Action<LevelEndInfo> OnLevelEnded;

        private static bool s_Initialized;
        private static bool s_LastMainSceneWasNotMenu;
        private static LevelStartInfo s_ActiveLevelStart;
        private static LevelEndInfo s_PendingCompletion;

        private static bool s_BeatLeaderChecked;
        private static MethodInfo s_BeatLeaderWarmup;

        internal static void Initialize()
        {
            if (s_Initialized)
                return;

            s_Initialized = true;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;

            var l_Cur = SceneManager.GetActiveScene();
            if (l_Cur.IsValid())
            {
                if (l_Cur.name == "MainMenu")
                    ActiveScene = GameScene.Menu;
                else if (l_Cur.name == "GameCore")
                    ActiveScene = GameScene.Playing;
            }
        }

        internal static void Shutdown()
        {
            if (!s_Initialized)
                return;

            s_Initialized = false;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;

            var l_GSM = Resources.FindObjectsOfTypeAll<GameScenesManager>().FirstOrDefault();
            if (l_GSM != null)
                l_GSM.transitionDidFinishEvent -= OnMenuTransitionFinished;

            s_ActiveLevelStart = null;
            s_PendingCompletion = null;
        }

        internal static void WarmUpBeatLeaderSubmission()
        {
            try
            {
                if (!s_BeatLeaderChecked)
                {
                    s_BeatLeaderChecked = true;
                    var l_Plugin = PluginManager.GetPluginFromId("BeatLeader");
                    if (l_Plugin?.Assembly != null)
                    {
                        s_BeatLeaderWarmup = l_Plugin.Assembly
                            .GetType("BeatLeader.Utils.RecorderUtils")?
                            .GetMethod("OnActionButtonWasPressed", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                    }
                }

                s_BeatLeaderWarmup?.Invoke(null, null);
            }
            catch
            {
            }
        }

        internal static void NotifyStandardLevelStarting(StandardLevelScenesTransitionSetupData p_Transition)
        {
            if (p_Transition == null)
                return;

            s_ActiveLevelStart = new LevelStartInfo
            {
                Data = p_Transition.gameplayCoreSceneSetupData
            };
            s_PendingCompletion = null;

            p_Transition.didFinishEvent -= OnStandardLevelDidFinish;
            p_Transition.didFinishEvent += OnStandardLevelDidFinish;

            try
            {
                OnLevelStarted?.Invoke(s_ActiveLevelStart);
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error("[GameLifecycle] OnLevelStarted error:");
                Logger.Instance?.Error(l_Ex);
            }
        }

        private static void OnStandardLevelDidFinish(
            StandardLevelScenesTransitionSetupData p_Transition,
            LevelCompletionResults p_Results)
        {
            var l_Start = s_ActiveLevelStart;
            s_ActiveLevelStart = null;

            var l_End = new LevelEndInfo
            {
                Data = l_Start?.Data ?? p_Transition?.gameplayCoreSceneSetupData,
                Results = p_Results
            };
            s_PendingCompletion = l_End;

            try
            {
                OnLevelEnded?.Invoke(l_End);
                s_PendingCompletion = null;
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error("[GameLifecycle] OnLevelEnded error:");
                Logger.Instance?.Error(l_Ex);
            }
        }

        private static void OnActiveSceneChanged(Scene p_Current, Scene p_Next)
        {
            try
            {
                if (p_Next.name == "GameCore")
                {
                    if (ActiveScene == GameScene.Playing && s_PendingCompletion != null)
                    {
                        var l_End = s_PendingCompletion;
                        s_PendingCompletion = null;
                        OnLevelEnded?.Invoke(l_End);
                    }

                    ActiveScene = GameScene.Playing;
                    s_LastMainSceneWasNotMenu = true;
                    OnSceneChanged?.Invoke(GameScene.Playing);
                }
                else if (p_Next.name == "MainMenu")
                {
                    bool l_WasNotMenu = ActiveScene != GameScene.Menu;
                    ActiveScene = GameScene.Menu;

                    var l_GSM = Resources.FindObjectsOfTypeAll<GameScenesManager>().FirstOrDefault();
                    if (l_GSM != null && p_Current.name == "EmptyTransition" && !s_LastMainSceneWasNotMenu)
                    {
                        l_GSM.transitionDidFinishEvent -= OnMenuTransitionFinished;
                        l_GSM.transitionDidFinishEvent += OnMenuTransitionFinished;
                    }

                    s_LastMainSceneWasNotMenu = false;

                    if (l_WasNotMenu)
                        OnSceneChanged?.Invoke(GameScene.Menu);

                    if (s_PendingCompletion != null)
                    {
                        var l_End = s_PendingCompletion;
                        s_PendingCompletion = null;
                        OnLevelEnded?.Invoke(l_End);
                    }
                }
                else if (p_Next.name == "Credits" || p_Next.name == "BeatmapEditor")
                {
                    s_LastMainSceneWasNotMenu = true;
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error("[GameLifecycle.OnActiveSceneChanged] Error:");
                Logger.Instance?.Error(l_Ex);
            }
        }

        private static void OnMenuTransitionFinished(
            GameScenesManager.SceneTransitionType p_TransitionType,
            ScenesTransitionSetupData p_SetupData,
            DiContainer p_Container)
        {
            try
            {
                var l_GSM = Resources.FindObjectsOfTypeAll<GameScenesManager>().FirstOrDefault();
                if (l_GSM != null)
                    l_GSM.transitionDidFinishEvent -= OnMenuTransitionFinished;

                ActiveScene = GameScene.Menu;
                s_ActiveLevelStart = null;
                s_PendingCompletion = null;

                OnMenuSceneLoaded?.Invoke();
                OnSceneChanged?.Invoke(GameScene.Menu);
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error("[GameLifecycle.OnMenuTransitionFinished] Error:");
                Logger.Instance?.Error(l_Ex);
            }
        }
    }

    [HarmonyPatch(typeof(MenuTransitionsHelper), nameof(MenuTransitionsHelper.StartStandardLevel))]
    internal static class PMenuTransitionsHelper_StartStandardLevel
    {
        private static void Postfix(MenuTransitionsHelper __instance, bool __runOriginal)
        {
            if (!__runOriginal || __instance == null)
                return;

            GameLifecycle.NotifyStandardLevelStarting(__instance._standardLevelScenesTransitionSetupData);
        }
    }
}
