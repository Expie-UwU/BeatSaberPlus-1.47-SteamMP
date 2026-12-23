using BeatSaberPlus_MenuMusic;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace ChatPlexMod_MenuMusic.Data
{
    /// <summary>
    /// Game music provider
    /// </summary>
    public class GameMusicProvider : IMusicProvider
    {
        private List<Music> m_Musics    = new List<Music>();
        private bool        m_IsLoading = false;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        public override MusicProviderType.E Type                => MusicProviderType.E.GameMusic;
        public override bool                IsReady             => !m_IsLoading;
#if BEATSABER
        public override bool                SupportPlayIt       => true;
        public override bool                SupportAddToQueue   => true;
#else
#error Missing game implementation
#endif
        public override List<Music>         Musics              => m_Musics;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Constructor
        /// </summary>
        public GameMusicProvider()
        {
            m_IsLoading = true;
            CP_SDK.Unity.MTCoroutineStarter.Start(Coroutine_LoadGameSongs());
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Per game implementation of the Play It button
        /// </summary>
        /// <param name="music">Target music</param>
        /// <param name="viewController">Source view controller</param>
        public override void StartGameSpecificGamePlay(Music music, CP_SDK.UI.IViewController viewController)
        {
#if BEATSABER
            var l_BeatmapLevel = music?.GetBeatmapLevel();
            try
            {
                if (l_BeatmapLevel == null && music != null)
                {
                    var l_FullPath = music.GetSongPath();
                    if (l_FullPath.Contains("Beat Saber_Data/CustomLevels/"))
                    {
                        var l_RelativeFolder = l_FullPath.Substring(l_FullPath.IndexOf("Beat Saber_Data/CustomLevels/") + "Beat Saber_Data/CustomLevels/".Length);
                        if (l_RelativeFolder.Contains("/"))
                            l_RelativeFolder = l_RelativeFolder.Substring(0, l_RelativeFolder.LastIndexOf("/"));

                        var l_LevelsModel = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault(x => x._beatmapLevelsModel != null)?._beatmapLevelsModel;
                        l_BeatmapLevel = l_LevelsModel?._customLevelsRepository?._idToBeatmapLevel?.Values.FirstOrDefault(x =>
                            x.previewMediaData is FileSystemPreviewMediaData l_FSP && l_FSP._previewAudioClipPath.Replace('\\', '/').Contains(l_RelativeFolder));
                    }
                }
            }
            catch (System.Exception)
            {

            }

            if (l_BeatmapLevel == null)
            {
                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
                {
                    if (viewController)
                        viewController.ShowMessageModal("Song not found!");
                });

                return;
            }

            CP_SDK_BS.Game.LevelSelection.FilterToSpecificSong(l_BeatmapLevel);

            return;
#else
#error Missing game implementation
#endif
        }
        /// <summary>
        /// Per game implementation of the Add to queue button
        /// </summary>
        /// <param name="music">Target music</param>
        /// <param name="viewController">Source view controller</param>
        public override void AddToQueue(Music music, CP_SDK.UI.IViewController viewController)
        {
#if BEATSABER
            if (!ModulePresence.ChatRequest)
            {
                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
                {
                    if (viewController)
                        viewController.ShowMessageModal("Chat request is not installed or enabled!");
                });
                return;
            }

            var l_BeatmapLevel = music?.GetBeatmapLevel();
            try
            {
                if (l_BeatmapLevel == null && music != null)
                {
                    var l_FullPath = music.GetSongPath();
                    if (l_FullPath.Contains("Beat Saber_Data/CustomLevels/"))
                    {
                        var l_RelativeFolder = l_FullPath.Substring(l_FullPath.IndexOf("Beat Saber_Data/CustomLevels/") + "Beat Saber_Data/CustomLevels/".Length);
                        if (l_RelativeFolder.Contains("/"))
                            l_RelativeFolder = l_RelativeFolder.Substring(0, l_RelativeFolder.LastIndexOf("/"));

                        var l_LevelsModel = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault(x => x._beatmapLevelsModel != null)?._beatmapLevelsModel;
                        l_BeatmapLevel = l_LevelsModel?._customLevelsRepository?._idToBeatmapLevel?.Values.FirstOrDefault(x =>
                            x.previewMediaData is FileSystemPreviewMediaData l_FSP && l_FSP._previewAudioClipPath.Replace('\\', '/').Contains(l_RelativeFolder));
                    }
                }
            }
            catch (System.Exception)
            {

            }

            if (l_BeatmapLevel == null)
            {
                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
                {
                    if (viewController)
                        viewController.ShowMessageModal("Song not found!");
                });

                return;
            }

            AddToChatRequestQueue(l_BeatmapLevel, viewController);
#else
#error Missing game implementation
#endif
        }
#if BEATSABER
        private bool AddToChatRequestQueue(BeatmapLevel beatmapLevel, CP_SDK.UI.IViewController viewController)
        {
            var l_ChatReqType = System.Type.GetType("BeatSaberPlus_ChatRequest.ChatRequest, BeatSaberPlus_ChatRequest");
            var l_Instance = l_ChatReqType?.GetProperty("Instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.FlattenHierarchy)?.GetValue(null);
            if (l_Instance == null)
            {
                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
                {
                    if (viewController)
                        viewController.ShowMessageModal("Chat request is not installed or enabled!");
                });
                return false;
            }

            var l_Method = l_ChatReqType.GetMethod("AddToQueueFromBeatmapLevel");
            if (l_Method == null)
                return false;

            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                if (viewController)
                    viewController.ShowLoadingModal();
            });

            var l_CallbackParam = l_Method.GetParameters().LastOrDefault();
            System.Delegate l_Callback = null;
            if (l_CallbackParam != null && l_CallbackParam.ParameterType.IsGenericType)
            {
                var l_ArgType = l_CallbackParam.ParameterType.GetGenericArguments()[0];
                var l_Action = new System.Action<object>(p_Result =>
                {
                    var l_ResObj = p_Result?.GetType().GetField("Result")?.GetValue(p_Result)
                                ?? p_Result?.GetType().GetProperty("Result")?.GetValue(p_Result);
                    var l_ResStr = l_ResObj?.ToString() ?? "Unknown";

                    CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
                    {
                        if (!viewController)
                            return;

                        viewController.CloseLoadingModal();

                        if (l_ResStr == "OK")
                            viewController.ShowMessageModal("Song added to the queue!");
                        else if (l_ResStr == "NotFound")
                            viewController.ShowMessageModal("Song not found on BeatSaver!");
                        else if (l_ResStr == "AlreadyInQueue")
                            viewController.ShowMessageModal("Song is already in queue!");
                        else
                            viewController.ShowMessageModal($"Error: {l_ResStr}");
                    });
                });

                var l_MethodInfo = typeof(GameMusicProvider).GetMethod(nameof(WrapTypedCallback), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                    ?.MakeGenericMethod(l_ArgType);
                l_Callback = l_MethodInfo?.Invoke(null, new object[] { l_Action }) as System.Delegate;
            }

            l_Method.Invoke(l_Instance, new object[]
            {
                beatmapLevel,
                null,
                "$MenuMusic",
                "🎵",
                true,
                false,
                l_Callback
            });

            return true;
        }

        private static System.Action<T> WrapTypedCallback<T>(System.Action<object> p_Target)
            => p_Val => p_Target?.Invoke(p_Val);
#endif
        /// <summary>
        /// Shuffle music collection
        /// </summary>
        public override void Shuffle()
        {
            for (var l_I = 0; l_I < m_Musics.Count; ++l_I)
            {
                var l_Swapped = m_Musics[l_I];
                var l_NewIndex = Random.Range(l_I, m_Musics.Count);

                m_Musics[l_I] = m_Musics[l_NewIndex];
                m_Musics[l_NewIndex] = l_Swapped;
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Load game songs
        /// </summary>
        /// <returns></returns>
        private IEnumerator Coroutine_LoadGameSongs()
        {
#if BEATSABER
            var l_LevelsModel   = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault(x => x._beatmapLevelsModel != null)?._beatmapLevelsModel;
            var l_AddedLevelIDs = new HashSet<string>();

            if (l_LevelsModel?._customLevelsRepository?._idToBeatmapLevel != null)
            {
                foreach (var l_Current in l_LevelsModel._customLevelsRepository._idToBeatmapLevel)
                {
                    if (!(l_Current.Value.previewMediaData is FileSystemPreviewMediaData l_FileSystemPreviewMediaData))
                        continue;

                    var l_Extension = Path.GetExtension(l_FileSystemPreviewMediaData._previewAudioClipPath).ToLower();
                    if (l_Extension != ".egg" && l_Extension != ".ogg")
                        continue;

                    l_AddedLevelIDs.Add(l_Current.Value.levelID);
                    m_Musics.Add(new Music(
                        this,
                        l_FileSystemPreviewMediaData._previewAudioClipPath,
                        l_FileSystemPreviewMediaData._coverSpritePath,
                        l_Current.Value.songName,
                        l_Current.Value.songAuthorName
                    ));
                }
            }

            /// Also include OST & Extras built-in packs (always owned, with previewMediaData AudioClip support)
            if (l_LevelsModel != null)
            {
                try
                {
                    var l_AllPacks = l_LevelsModel.GetAllPacks();
                    if (l_AllPacks != null)
                    {
                        foreach (var l_Pack in l_AllPacks)
                        {
                            if (l_Pack == null || l_Pack.canBuyPack)
                                continue;

                            var l_Levels = l_Pack.AllBeatmapLevels();
                            if (l_Levels == null)
                                continue;

                            foreach (var l_Level in l_Levels)
                            {
                                if (l_Level == null || l_Level.previewMediaData == null || !l_AddedLevelIDs.Add(l_Level.levelID))
                                    continue;

                                if (l_Level.previewMediaData is FileSystemPreviewMediaData l_FSP)
                                {
                                    var l_Extension = Path.GetExtension(l_FSP._previewAudioClipPath)?.ToLower();
                                    if (l_Extension == ".egg" || l_Extension == ".ogg")
                                    {
                                        m_Musics.Add(new Music(
                                            this,
                                            l_FSP._previewAudioClipPath,
                                            l_FSP._coverSpritePath,
                                            l_Level.songName,
                                            l_Level.songAuthorName
                                        ));
                                    }
                                }
                                else
                                {
                                    m_Musics.Add(new Music(this, l_Level));
                                }
                            }
                        }
                    }
                }
                catch (System.Exception l_Exception)
                {
                    Logger.Instance.Error("[ChatPlexMod_MenuMusic.Data][GameMusicProvider.Coroutine_LoadGameSongs] Failed to load OST/Extras packs:");
                    Logger.Instance.Error(l_Exception);
                }

                /// Fallback to all loaded repository if still empty
                if (m_Musics.Count == 0 && l_LevelsModel._allLoadedBeatmapLevelsRepository?._idToBeatmapLevel != null)
                {
                    foreach (var l_Current in l_LevelsModel._allLoadedBeatmapLevelsRepository._idToBeatmapLevel)
                    {
                        var l_Level = l_Current.Value;
                        if (l_Level == null || l_Level.previewMediaData == null || !l_AddedLevelIDs.Add(l_Level.levelID))
                            continue;

                        m_Musics.Add(new Music(this, l_Level));
                    }
                }
            }

            yield return null;

            Shuffle();
#else
#error Missing game implementation
#endif

            m_IsLoading = false;
        }
    }
}
