using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using UnityEngine.SceneManagement;

namespace CP_SDK_BS.Game
{
    /// <summary>
    /// Reflection bridge to SongCore (no compile-time SongCore assembly dependency)
    /// </summary>
    public static class SongCoreBridge
    {
        private static readonly object  m_InitLock = new object();
        private static bool             m_Initialized;
        private static bool             m_Available;

        private static Type             m_LoaderType;
        private static FieldInfo        m_LoaderInstanceField;
        private static PropertyInfo     m_LoaderInstanceProp;
        private static MethodInfo       m_RefreshSongsMethod;
        private static MethodInfo       m_DeleteSongMethod2;
        private static MethodInfo       m_DeleteSongMethod1;
        private static PropertyInfo     m_AreSongsLoadedProp;
        private static PropertyInfo     m_AreSongsLoadingProp;
        private static EventInfo        m_SongsLoadedEvent;
        private static Delegate         m_SongsLoadedDelegate;
        private static bool             m_SubscribedSongsLoaded;

        private static Type             m_CollectionsType;
        private static PropertyInfo     m_CapabilitiesProp;
        private static MethodInfo       m_GetDiffDataMethod;
        private static FieldInfo        m_AddDiffDataField;
        private static PropertyInfo     m_AddDiffDataProp;
        private static FieldInfo        m_RequirementsField;
        private static PropertyInfo     m_RequirementsProp;
        private static FieldInfo        m_SuggestionsField;
        private static PropertyInfo     m_SuggestionsProp;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Invoked on the Unity main thread whenever SongCore.Loader.SongsLoadedEvent fires
        /// </summary>
        public static event Action OnSongsLoaded;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// True when SongCore is installed and SongCore.Loader was resolved
        /// </summary>
        public static bool IsAvailable
        {
            get
            {
                EnsureInitialized();
                return m_Available;
            }
        }
        /// <summary>
        /// True when SongCore.Loader.Instance is currently non-null
        /// </summary>
        public static bool IsLoaderReady
        {
            get
            {
                EnsureInitialized();
                return GetLoaderInstance() != null;
            }
        }
        /// <summary>
        /// Reflects SongCore.Loader.AreSongsLoaded (false if SongCore is unavailable)
        /// </summary>
        public static bool AreSongsLoaded
        {
            get
            {
                EnsureInitialized();
                if (!m_Available || m_AreSongsLoadedProp == null)
                    return false;

                try
                {
                    return m_AreSongsLoadedProp.GetValue(null) is bool l_Val && l_Val;
                }
                catch
                {
                    return false;
                }
            }
        }
        /// <summary>
        /// Reflects SongCore.Loader.AreSongsLoading (false if SongCore is unavailable)
        /// </summary>
        public static bool AreSongsLoading
        {
            get
            {
                EnsureInitialized();
                if (!m_Available || m_AreSongsLoadingProp == null)
                    return false;

                try
                {
                    return m_AreSongsLoadingProp.GetValue(null) is bool l_Val && l_Val;
                }
                catch
                {
                    return false;
                }
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Initialize SongCore reflection bindings and subscribe to SongsLoadedEvent
        /// </summary>
        public static void Init()
            => EnsureInitialized();

        /// <summary>
        /// Ensure SongCore reflection bindings are resolved
        /// </summary>
        internal static void EnsureInitialized()
        {
            if (m_Initialized)
                return;

            lock (m_InitLock)
            {
                if (m_Initialized)
                    return;

                try
                {
                    bool l_PluginPresent = IPA.Loader.PluginManager.GetPluginFromId("SongCore") != null;

                    m_LoaderType = Type.GetType("SongCore.Loader, SongCore", false);
                    m_CollectionsType = Type.GetType("SongCore.Collections, SongCore", false);

                    if (m_LoaderType == null || m_CollectionsType == null)
                    {
                        foreach (var l_Asm in AppDomain.CurrentDomain.GetAssemblies())
                        {
                            if (m_LoaderType == null)
                                m_LoaderType = l_Asm.GetType("SongCore.Loader", false);
                            if (m_CollectionsType == null)
                                m_CollectionsType = l_Asm.GetType("SongCore.Collections", false);
                            if (m_LoaderType != null && m_CollectionsType != null)
                                break;
                        }
                    }

                    if (m_LoaderType == null)
                    {
                        /// Only lock in negative initialization if SongCore plugin isn't installed
                        if (!l_PluginPresent)
                            m_Initialized = true;

                        m_Available = false;
                        return;
                    }

                    const BindingFlags k_PubStatic = BindingFlags.Public | BindingFlags.Static;
                    const BindingFlags k_PubInstance = BindingFlags.Public | BindingFlags.Instance;

                    /// SongCore.Loader.Instance is a public static FIELD in SongCore 3.x (keep property fallback)
                    m_LoaderInstanceField   = m_LoaderType.GetField("Instance", k_PubStatic);
                    m_LoaderInstanceProp    = m_LoaderType.GetProperty("Instance", k_PubStatic);
                    m_RefreshSongsMethod    = m_LoaderType.GetMethod("RefreshSongs", k_PubInstance, null, new[] { typeof(bool) }, null);
                    m_DeleteSongMethod2     = m_LoaderType.GetMethod("DeleteSong", k_PubInstance, null, new[] { typeof(string), typeof(bool) }, null);
                    m_DeleteSongMethod1     = m_LoaderType.GetMethod("DeleteSong", k_PubInstance, null, new[] { typeof(string) }, null);
                    m_AreSongsLoadedProp    = m_LoaderType.GetProperty("AreSongsLoaded", k_PubStatic);
                    m_AreSongsLoadingProp   = m_LoaderType.GetProperty("AreSongsLoading", k_PubStatic);
                    m_SongsLoadedEvent      = m_LoaderType.GetEvent("SongsLoadedEvent", k_PubStatic);

                    if (m_CollectionsType != null)
                    {
                        m_CapabilitiesProp  = m_CollectionsType.GetProperty("capabilities", k_PubStatic);
                        m_GetDiffDataMethod = m_CollectionsType.GetMethod(
                            "GetCustomLevelSongDifficultyData",
                            k_PubStatic,
                            null,
                            new[] { typeof(BeatmapKey) },
                            null
                        );

                        if (m_GetDiffDataMethod != null)
                        {
                            var l_DiffDataType = m_GetDiffDataMethod.ReturnType;
                            if (l_DiffDataType != null && l_DiffDataType != typeof(void))
                            {
                                m_AddDiffDataField = l_DiffDataType.GetField("additionalDifficultyData", k_PubInstance);
                                m_AddDiffDataProp  = l_DiffDataType.GetProperty("additionalDifficultyData", k_PubInstance);

                                var l_ReqDataType = m_AddDiffDataField?.FieldType ?? m_AddDiffDataProp?.PropertyType;
                                if (l_ReqDataType != null)
                                {
                                    m_RequirementsField = l_ReqDataType.GetField("_requirements", k_PubInstance);
                                    m_RequirementsProp  = l_ReqDataType.GetProperty("_requirements", k_PubInstance);
                                    m_SuggestionsField  = l_ReqDataType.GetField("_suggestions", k_PubInstance);
                                    m_SuggestionsProp   = l_ReqDataType.GetProperty("_suggestions", k_PubInstance);
                                }
                            }
                        }
                    }

                    SubscribeSongsLoadedEvent();

                    m_Available   = true;
                    m_Initialized = true;

                    CP_SDK.ChatPlexSDK.Logger.Info("[CP_SDK_BS.Game][SongCoreBridge] Initialized SongCore reflection bridge.");
                }
                catch (Exception l_Ex)
                {
                    CP_SDK.ChatPlexSDK.Logger.Warning($"[CP_SDK_BS.Game][SongCoreBridge.EnsureInitialized] {l_Ex.InnerException?.Message ?? l_Ex.Message}");
                    m_Available   = false;
                    m_Initialized = true;
                }
            }
        }

        /// <summary>
        /// Unsubscribe from SongCore events cleanly on application quit
        /// </summary>
        internal static void Shutdown()
        {
            lock (m_InitLock)
            {
                if (m_SubscribedSongsLoaded && m_SongsLoadedEvent != null && m_SongsLoadedDelegate != null)
                {
                    try
                    {
                        m_SongsLoadedEvent.RemoveEventHandler(null, m_SongsLoadedDelegate);
                    }
                    catch { }
                }

                m_SubscribedSongsLoaded = false;
                m_SongsLoadedDelegate   = null;
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Trigger SongCore.Loader.Instance.RefreshSongs(bool)
        /// </summary>
        /// <param name="p_FullRefresh">Full disk reload?</param>
        /// <returns>True if RefreshSongs was invoked on SongCore</returns>
        public static bool RefreshSongs(bool p_FullRefresh = false)
        {
            EnsureInitialized();
            if (!m_Available || m_RefreshSongsMethod == null)
                return false;

            /// SongCore.Loader.RefreshSongs silently returns without firing SongsLoadedEvent inside GameCore
            if (SceneManager.GetActiveScene().name == "GameCore")
                return false;

            var l_Instance = GetLoaderInstance();
            if (l_Instance == null)
                return false;

            try
            {
                m_RefreshSongsMethod.Invoke(l_Instance, new object[] { p_FullRefresh });
                return true;
            }
            catch (Exception l_Ex)
            {
                CP_SDK.ChatPlexSDK.Logger.Warning($"[CP_SDK_BS.Game][SongCoreBridge.RefreshSongs] {l_Ex.InnerException?.Message ?? l_Ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Delete a custom song folder through SongCore.Loader.Instance.DeleteSong
        /// </summary>
        /// <param name="p_FolderPath">Full folder path</param>
        /// <param name="p_DeleteFolder">Delete folder on disk</param>
        /// <returns>True if invoked on SongCore</returns>
        public static bool DeleteSong(string p_FolderPath, bool p_DeleteFolder = true)
        {
            EnsureInitialized();
            if (!m_Available || string.IsNullOrEmpty(p_FolderPath))
                return false;

            var l_Instance = GetLoaderInstance();
            if (l_Instance == null)
                return false;

            try
            {
                if (m_DeleteSongMethod2 != null)
                {
                    m_DeleteSongMethod2.Invoke(l_Instance, new object[] { p_FolderPath, p_DeleteFolder });
                    return true;
                }

                if (m_DeleteSongMethod1 != null)
                {
                    m_DeleteSongMethod1.Invoke(l_Instance, new object[] { p_FolderPath });
                    return true;
                }
            }
            catch (Exception l_Ex)
            {
                CP_SDK.ChatPlexSDK.Logger.Warning($"[CP_SDK_BS.Game][SongCoreBridge.DeleteSong] {l_Ex.InnerException?.Message ?? l_Ex.Message}");
            }

            return false;
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Try get registered SongCore mapping capabilities
        /// </summary>
        /// <param name="p_Capabilities">OUT read-only capability list</param>
        /// <returns>True if SongCore capabilities were retrieved</returns>
        public static bool TryGetCapabilities(out IReadOnlyList<string> p_Capabilities)
        {
            p_Capabilities = null;
            EnsureInitialized();

            if (!m_Available || m_CapabilitiesProp == null)
                return false;

            try
            {
                var l_Raw = m_CapabilitiesProp.GetValue(null);
                if (l_Raw is IReadOnlyList<string> l_ReadOnly)
                {
                    p_Capabilities = l_ReadOnly;
                    return true;
                }

                if (l_Raw is IEnumerable<string> l_Enumerable)
                {
                    p_Capabilities = l_Enumerable.ToList();
                    return true;
                }
            }
            catch (Exception l_Ex)
            {
                CP_SDK.ChatPlexSDK.Logger.Warning($"[CP_SDK_BS.Game][SongCoreBridge.TryGetCapabilities] {l_Ex.InnerException?.Message ?? l_Ex.Message}");
            }

            return false;
        }

        /// <summary>
        /// Check whether a mapping capability is registered in SongCore.Collections.capabilities
        /// </summary>
        /// <param name="p_Capability">Capability name</param>
        /// <returns>True if present</returns>
        public static bool HasCapability(string p_Capability)
        {
            if (string.IsNullOrWhiteSpace(p_Capability))
                return false;

            if (!TryGetCapabilities(out var l_Capabilities) || l_Capabilities == null)
                return false;

            for (int l_I = 0; l_I < l_Capabilities.Count; ++l_I)
            {
                if (string.Equals(l_Capabilities[l_I], p_Capability, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Try get custom difficulty requirements from SongCore.Collections.GetCustomLevelSongDifficultyData(BeatmapKey)
        /// </summary>
        /// <param name="p_BeatmapKey">Beatmap key</param>
        /// <param name="p_Requirements">OUT non-null list when SongCore had metadata for this difficulty</param>
        /// <returns>True if SongCore returned difficulty metadata (list may be empty if map has no requirements)</returns>
        public static bool TryGetDifficultyRequirements(BeatmapKey p_BeatmapKey, out List<string> p_Requirements)
            => TryGetDifficultyStringArray(p_BeatmapKey, true, out p_Requirements);

        /// <summary>
        /// Try get custom difficulty suggestions from SongCore.Collections.GetCustomLevelSongDifficultyData(BeatmapKey)
        /// </summary>
        /// <param name="p_BeatmapKey">Beatmap key</param>
        /// <param name="p_Suggestions">OUT non-null list when SongCore had metadata for this difficulty</param>
        /// <returns>True if SongCore returned difficulty metadata</returns>
        public static bool TryGetDifficultySuggestions(BeatmapKey p_BeatmapKey, out List<string> p_Suggestions)
            => TryGetDifficultyStringArray(p_BeatmapKey, false, out p_Suggestions);

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        private static object GetLoaderInstance()
        {
            if (!m_Available)
                return null;

            try
            {
                if (m_LoaderInstanceField != null)
                    return m_LoaderInstanceField.GetValue(null);

                if (m_LoaderInstanceProp != null)
                    return m_LoaderInstanceProp.GetValue(null);
            }
            catch { }

            return null;
        }

        private static bool TryGetDifficultyStringArray(BeatmapKey p_BeatmapKey, bool p_Requirements, out List<string> p_Result)
        {
            p_Result = null;
            EnsureInitialized();

            if (!m_Available || m_GetDiffDataMethod == null)
                return false;

            try
            {
                var l_DiffData = m_GetDiffDataMethod.Invoke(null, new object[] { p_BeatmapKey });
                if (l_DiffData == null)
                    return false;

                var l_AddData = m_AddDiffDataField != null
                    ? m_AddDiffDataField.GetValue(l_DiffData)
                    : m_AddDiffDataProp?.GetValue(l_DiffData);

                p_Result = new List<string>();
                if (l_AddData == null)
                    return true;

                object l_Raw;
                if (p_Requirements)
                {
                    l_Raw = m_RequirementsField != null
                        ? m_RequirementsField.GetValue(l_AddData)
                        : m_RequirementsProp?.GetValue(l_AddData);
                }
                else
                {
                    l_Raw = m_SuggestionsField != null
                        ? m_SuggestionsField.GetValue(l_AddData)
                        : m_SuggestionsProp?.GetValue(l_AddData);
                }

                if (l_Raw is IEnumerable<string> l_Items)
                {
                    var l_Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var l_Item in l_Items)
                    {
                        if (string.IsNullOrWhiteSpace(l_Item))
                            continue;

                        var l_Trimmed = l_Item.Trim();
                        if (l_Seen.Add(l_Trimmed))
                            p_Result.Add(l_Trimmed);
                    }
                }

                return true;
            }
            catch (Exception l_Ex)
            {
                CP_SDK.ChatPlexSDK.Logger.Warning($"[CP_SDK_BS.Game][SongCoreBridge.TryGetDifficultyData] {l_Ex.InnerException?.Message ?? l_Ex.Message}");
                p_Result = null;
                return false;
            }
        }

        private static void SubscribeSongsLoadedEvent()
        {
            if (m_SubscribedSongsLoaded || m_SongsLoadedEvent == null)
                return;

            try
            {
                var l_HandlerType = m_SongsLoadedEvent.EventHandlerType;
                if (l_HandlerType == null)
                    return;

                Delegate l_Delegate = null;

                var l_TypedMethod = typeof(SongCoreBridge).GetMethod(
                    nameof(HandleSongCoreSongsLoaded),
                    BindingFlags.Static | BindingFlags.NonPublic
                );

                if (l_TypedMethod != null)
                {
                    try
                    {
                        l_Delegate = Delegate.CreateDelegate(l_HandlerType, l_TypedMethod, false);
                    }
                    catch
                    {
                        l_Delegate = null;
                    }
                }

                if (l_Delegate == null)
                {
                    var l_InvokeMethod = l_HandlerType.GetMethod("Invoke");
                    var l_NoArgsMethod = typeof(SongCoreBridge).GetMethod(
                        nameof(HandleSongCoreSongsLoadedNoArgs),
                        BindingFlags.Static | BindingFlags.NonPublic
                    );

                    if (l_InvokeMethod != null && l_NoArgsMethod != null)
                    {
                        var l_Params = l_InvokeMethod.GetParameters()
                            .Select(p => Expression.Parameter(p.ParameterType, p.Name))
                            .ToArray();

                        l_Delegate = Expression.Lambda(
                            l_HandlerType,
                            Expression.Call(l_NoArgsMethod),
                            l_Params
                        ).Compile();
                    }
                }

                if (l_Delegate != null)
                {
                    m_SongsLoadedEvent.AddEventHandler(null, l_Delegate);
                    m_SongsLoadedDelegate   = l_Delegate;
                    m_SubscribedSongsLoaded = true;
                }
            }
            catch (Exception l_Ex)
            {
                CP_SDK.ChatPlexSDK.Logger.Warning($"[CP_SDK_BS.Game][SongCoreBridge.SubscribeSongsLoadedEvent] {l_Ex.InnerException?.Message ?? l_Ex.Message}");
            }
        }

        private static void HandleSongCoreSongsLoaded(object p_Loader, ConcurrentDictionary<string, BeatmapLevel> p_Songs)
            => HandleSongCoreSongsLoadedNoArgs();

        private static void HandleSongCoreSongsLoadedNoArgs()
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                var l_Handlers = OnSongsLoaded;
                if (l_Handlers == null)
                    return;

                foreach (var l_Handler in l_Handlers.GetInvocationList())
                {
                    try
                    {
                        ((Action)l_Handler).Invoke();
                    }
                    catch (Exception l_Ex)
                    {
                        CP_SDK.ChatPlexSDK.Logger.Error("[CP_SDK_BS.Game][SongCoreBridge.OnSongsLoaded] Handler error:");
                        CP_SDK.ChatPlexSDK.Logger.Error(l_Ex);
                    }
                }
            });
        }
    }
}
