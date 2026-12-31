using CP_SDK.Extensions;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using static PlayerSaveData;

namespace CP_SDK_BS.Game
{
    /// <summary>
    /// Level helper
    /// </summary>
    public class Levels
    {
        private static readonly object                                                      m_ReloadLock = new object();
        private static List<Action>                                                         m_ReloadSongsCallbacks = new List<Action>(10);
        private static bool                                                                 m_SongCoreHooked;
        private static bool                                                                 m_PendingSongCoreRefresh;
        private static bool                                                                 m_PendingSongCoreFullRefresh;

        private static readonly ConcurrentDictionary<string, (long LastWriteTicks, Dictionary<string, List<string>> ReqsByDiff)> m_InfoDatRequirementsCache
            = new ConcurrentDictionary<string, (long, Dictionary<string, List<string>>)>(StringComparer.OrdinalIgnoreCase);

        private static BeatmapCharacteristicCollection      m_BeatmapCharacteristicCollection;
        private static BeatmapLevelsModel                   m_BeatmapLevelsModel;
        private static CancellationTokenSource              m_GetLevelCancellationTokenSource;
        private static MenuTransitionsHelper                m_MenuTransitionsHelper;
        private static SimpleLevelStarter                   m_SimpleLevelStarter;
        private static PlayerDataModel                      m_PlayerDataModel;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Invoked on the Unity main thread when SongCore.Loader.SongsLoadedEvent fires OR when Levels.ReloadSongs completes
        /// </summary>
        public static event Action OnSongsLoaded;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Initialize SongCore song-loaded event forwarding
        /// </summary>
        internal static void Init()
        {
            SongCoreBridge.Init();
            EnsureSongCoreHooked();
        }

        private static void EnsureSongCoreHooked()
        {
            if (m_SongCoreHooked)
                return;

            lock (m_ReloadLock)
            {
                if (m_SongCoreHooked)
                    return;

                SongCoreBridge.OnSongsLoaded += OnSongCoreSongsLoaded;
                m_SongCoreHooked = true;
            }
        }

        private static void OnSongCoreSongsLoaded()
        {
            bool l_NeedsFollowUp = false;
            bool l_FollowUpFull  = false;

            lock (m_ReloadLock)
            {
                if (m_PendingSongCoreRefresh)
                {
                    l_NeedsFollowUp              = true;
                    l_FollowUpFull               = m_PendingSongCoreFullRefresh;
                    m_PendingSongCoreRefresh     = false;
                    m_PendingSongCoreFullRefresh = false;
                }
            }

            if (l_NeedsFollowUp && SongCoreBridge.RefreshSongs(l_FollowUpFull))
            {
                FireOnSongsLoaded();
                return;
            }

            DrainReloadSongsCallbacks();
            FireOnSongsLoaded();
        }

        private static void DrainReloadSongsCallbacks()
        {
            List<Action> l_Callbacks;
            lock (m_ReloadLock)
            {
                if (m_ReloadSongsCallbacks.Count == 0)
                    return;

                l_Callbacks = new List<Action>(m_ReloadSongsCallbacks);
                m_ReloadSongsCallbacks.Clear();
            }

            for (int l_I = 0; l_I < l_Callbacks.Count; ++l_I)
            {
                try
                {
                    l_Callbacks[l_I]?.Invoke();
                }
                catch (Exception l_Ex)
                {
                    CP_SDK.ChatPlexSDK.Logger.Error("[CP_SDK_BS.Game][Levels.ReloadSongs] Callback error:");
                    CP_SDK.ChatPlexSDK.Logger.Error(l_Ex);
                }
            }
        }

        private static void FireOnSongsLoaded()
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
                    CP_SDK.ChatPlexSDK.Logger.Error("[CP_SDK_BS.Game][Levels.OnSongsLoaded] Handler error:");
                    CP_SDK.ChatPlexSDK.Logger.Error(l_Ex);
                }
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Get default pack cover
        /// </summary>
        /// <returns></returns>
        public static Sprite GetDefaultPackCover()
            => null;

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Reload songs
        /// </summary>
        /// <param name="p_Full">Full reload?</param>
        /// <param name="p_Callback">On finish callback</param>
        public static void ReloadSongs(bool p_Full, Action p_Callback = null)
        {
            EnsureSongCoreHooked();

            if (p_Callback != null)
            {
                lock (m_ReloadLock)
                    m_ReloadSongsCallbacks.Add(p_Callback);
            }

            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(async () =>
            {
                if (SongCoreBridge.IsAvailable)
                {
                    /// If SongCore is already scanning, queue a follow-up scan so newly extracted maps are not missed
                    if (SongCoreBridge.AreSongsLoading)
                    {
                        lock (m_ReloadLock)
                        {
                            m_PendingSongCoreRefresh     = true;
                            m_PendingSongCoreFullRefresh |= p_Full;
                        }
                        return;
                    }

                    if (SongCoreBridge.RefreshSongs(p_Full))
                        return;

                    /// Loader not constructed yet before initial menu load; callbacks will drain when initial SongsLoadedEvent fires
                    if (!SongCoreBridge.IsLoaderReady && !SongCoreBridge.AreSongsLoaded)
                        return;

                    CP_SDK.ChatPlexSDK.Logger.Warning("[CP_SDK_BS.Game][Levels.ReloadSongs] SongCore RefreshSongs could not start in current scene; draining callbacks.");
                    DrainReloadSongsCallbacks();
                    return;
                }

                if (m_BeatmapLevelsModel == null)
                    m_BeatmapLevelsModel = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault(x => x._beatmapLevelsModel != null)?._beatmapLevelsModel;

                if (m_BeatmapLevelsModel != null)
                {
                    try
                    {
                        await m_BeatmapLevelsModel.ReloadCustomLevelPackCollectionAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch { }
                }

                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
                {
                    DrainReloadSongsCallbacks();
                    FireOnSongsLoaded();
                });
            });
        }
        /// <summary>
        /// Check for mapping capability
        /// </summary>
        /// <param name="p_Capability">Capability name</param>
        /// <returns>True or false</returns>
        public static bool HasMappingCapability(string p_Capability)
        {
            if (string.IsNullOrWhiteSpace(p_Capability))
                return false;

            if (SongCoreBridge.IsAvailable && SongCoreBridge.TryGetCapabilities(out var l_Caps) && l_Caps != null)
            {
                for (int l_I = 0; l_I < l_Caps.Count; ++l_I)
                {
                    if (string.Equals(l_Caps[l_I], p_Capability, StringComparison.OrdinalIgnoreCase))
                        return true;
                }

                return false;
            }

            return HasMappingCapabilityFallback(p_Capability);
        }

        private static bool HasMappingCapabilityFallback(string p_Capability)
        {
            try
            {
                var l_Trimmed = p_Capability.Trim();
                var l_Enabled = IPA.Loader.PluginManager.EnabledPlugins;
                if (l_Enabled == null)
                    return false;

                string[] l_KnownPluginIds = null;
                if (l_Trimmed.Equals("Noodle Extensions", StringComparison.OrdinalIgnoreCase))
                    l_KnownPluginIds = new[] { "NoodleExtensions", "Noodle Extensions" };
                else if (l_Trimmed.Equals("Chroma", StringComparison.OrdinalIgnoreCase)
                      || l_Trimmed.Equals("Chroma Lighting Events", StringComparison.OrdinalIgnoreCase))
                    l_KnownPluginIds = new[] { "Chroma" };
                else if (l_Trimmed.StartsWith("Mapping Extensions", StringComparison.OrdinalIgnoreCase))
                    l_KnownPluginIds = new[] { "MappingExtensions", "Mapping Extensions" };
                else if (l_Trimmed.Equals("Cinema", StringComparison.OrdinalIgnoreCase))
                    l_KnownPluginIds = new[] { "Cinema", "BeatSaberCinema" };
                else if (l_Trimmed.Equals("Vivify", StringComparison.OrdinalIgnoreCase))
                    l_KnownPluginIds = new[] { "Vivify" };
                else if (l_Trimmed.Equals("Heck", StringComparison.OrdinalIgnoreCase))
                    l_KnownPluginIds = new[] { "Heck" };

                string l_NormalizedCap = NormalizeToken(l_Trimmed);

                foreach (var l_Plugin in l_Enabled)
                {
                    if (l_Plugin == null)
                        continue;

                    if (l_KnownPluginIds != null)
                    {
                        for (int l_I = 0; l_I < l_KnownPluginIds.Length; ++l_I)
                        {
                            if (string.Equals(l_Plugin.Id, l_KnownPluginIds[l_I], StringComparison.OrdinalIgnoreCase)
                                || string.Equals(l_Plugin.Name, l_KnownPluginIds[l_I], StringComparison.OrdinalIgnoreCase))
                                return true;
                        }
                    }

                    if (!string.IsNullOrEmpty(l_NormalizedCap))
                    {
                        if (string.Equals(NormalizeToken(l_Plugin.Id), l_NormalizedCap, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(NormalizeToken(l_Plugin.Name), l_NormalizedCap, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }
            catch { }

            return false;
        }

        private static string NormalizeToken(string p_Value)
        {
            if (string.IsNullOrEmpty(p_Value))
                return string.Empty;

            var l_Chars = new char[p_Value.Length];
            int l_Len = 0;
            for (int l_I = 0; l_I < p_Value.Length; ++l_I)
            {
                char l_C = p_Value[l_I];
                if (char.IsLetterOrDigit(l_C))
                    l_Chars[l_Len++] = char.ToLowerInvariant(l_C);
            }

            return new string(l_Chars, 0, l_Len);
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Sanitize a level ID for case matching
        /// </summary>
        /// <param name="p_LevelID">Input level ID</param>
        /// <returns>Sanitized level ID</returns>
        public static string SanitizeLevelID(string p_LevelID)
        {
            if (TryGetHashFromLevelID(p_LevelID, out var l_LevelHash))
            {
                /// Level hash is sanitized by TryGetHashFromLevelID
                return $"custom_level_{l_LevelHash}";
            }

            return p_LevelID;
        }
        /// <summary>
        /// Try get hash from level ID
        /// </summary>
        /// <param name="p_LevelID">Input level ID</param>
        /// <param name="p_Hash">OUT hash</param>
        /// <returns>true or false</returns>
        public static bool TryGetHashFromLevelID(string p_LevelID, out string p_Hash)
        {
            p_Hash = string.Empty;
            if (!LevelID_IsCustom(p_LevelID))
                return false;

            p_Hash = p_LevelID.Substring(13);
            if (p_Hash.Length >= 40 && p_Hash.Substring(0, 40).IsOnlyHexSymbols())
                p_Hash = p_Hash.Substring(0, 40).ToUpper();

            return true;
        }
        /// <summary>
        /// Try get level ID from hash
        /// </summary>
        /// <param name="p_Hash">Input hash</param>
        /// <param name="p_LevelID">OUT level ID</param>
        /// <returns>true or false</returns>
        public static bool TryGetLevelIDFromHash(string p_Hash, out string p_LevelID)
        {
            p_LevelID = string.Empty;
            if (string.IsNullOrEmpty(p_Hash) || p_Hash.Length != 40 /* TODO check for only hex*/)
                return false;

            p_LevelID = "custom_level_" + p_Hash.ToUpper();
            return true;
        }
        /// <summary>
        /// Is level ID a custom level ID
        /// </summary>
        /// <param name="p_LevelID">Input level ID</param>
        /// <returns>true or false</returns>
        public static bool LevelID_IsCustom(string p_LevelID)
        {
            if (p_LevelID == null || p_LevelID.Length < 13)
                return false;

            return p_LevelID.StartsWith("custom_level_", StringComparison.OrdinalIgnoreCase);
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Try get BeatmapCharacteristicSO by serialized name
        /// </summary>
        /// <param name="p_SerializedName">Characteristic serialized name</param>
        /// <param name="p_BeatmapCharacteristicSO">OUT BeatmapCharacteristicSO</param>
        /// <returns>true or false</returns>
        public static bool TryGetBeatmapCharacteristicSOBySerializedName(string p_SerializedName, out BeatmapCharacteristicSO p_BeatmapCharacteristicSO)
        {
            p_BeatmapCharacteristicSO = null;

            var l_SanatizedSerializedName = SanitizeBeatmapCharacteristicSOSerializedName(p_SerializedName);
            var l_Result                  = null as BeatmapCharacteristicSO;

            if (m_BeatmapCharacteristicCollection == null)
            {
                var l_SegmentedCtrl = Resources.FindObjectsOfTypeAll<BeatmapCharacteristicSegmentedControlController>().FirstOrDefault(x => x._beatmapCharacteristicCollection != null);
                m_BeatmapCharacteristicCollection = l_SegmentedCtrl?._beatmapCharacteristicCollection;
            }

            if (m_BeatmapCharacteristicCollection == null)
            {
                CP_SDK.ChatPlexSDK.Logger.Error("[CP_SDK_BS.Game][Levels.TryGetBeatmapCharacteristicSOBySerializedName] Invalid BeatmapCharacteristicCollection");
                return false;
            }

            l_Result = m_BeatmapCharacteristicCollection.GetBeatmapCharacteristicBySerializedName(l_SanatizedSerializedName);

            if (l_Result != null)
                p_BeatmapCharacteristicSO = l_Result;

            return l_Result != null;
        }
        /// <summary>
        /// Sanitize BeatmapCharacteristicSO serialized name
        /// </summary>
        /// <param name="p_SerializedName">Input serialized name</param>
        /// <returns>Sanatized BeatmapCharacteristicSO serialized name or input</returns>
        public static string SanitizeBeatmapCharacteristicSOSerializedName(string p_SerializedName)
        {
            if (        p_SerializedName.Equals("Standard",     StringComparison.OrdinalIgnoreCase))
                return "Standard";
            else if (   p_SerializedName.Equals("One Saber",    StringComparison.OrdinalIgnoreCase)
                     || p_SerializedName.Equals("OneSaber",     StringComparison.OrdinalIgnoreCase))
                return "OneSaber";
            else if (   p_SerializedName.Equals("No Arrows",    StringComparison.OrdinalIgnoreCase)
                     || p_SerializedName.Equals("NoArrows",     StringComparison.OrdinalIgnoreCase))
                return "NoArrows";
            else if (   p_SerializedName.Equals("360Degree",    StringComparison.OrdinalIgnoreCase))
                return "360Degree";
            else if (   p_SerializedName.Equals("Lawless",      StringComparison.OrdinalIgnoreCase))
                return "Lawless";
            else if (   p_SerializedName.Equals("90Degree",     StringComparison.OrdinalIgnoreCase))
                return "90Degree";
            else if (   p_SerializedName.Equals("LightShow",    StringComparison.OrdinalIgnoreCase)
                     || p_SerializedName.Equals("Lightshow",    StringComparison.OrdinalIgnoreCase))
                return "Lightshow";

            return p_SerializedName;
        }
        /// <summary>
        /// Get ordering value for a BeatmapCharacteristicSO
        /// </summary>
        /// <param name="p_CharacteristicName">Characteristic serialized name</param>
        /// <returns>Sorting order or 1000</returns>
        public static int GetBeatmapCharacteristicSOOrdering(string p_CharacteristicName)
        {
            var l_SerializedName = SanitizeBeatmapCharacteristicSOSerializedName(p_CharacteristicName);
            if (TryGetBeatmapCharacteristicSOBySerializedName(l_SerializedName, out var l_CharacteristicSO))
                return l_CharacteristicSO.sortingOrder;

            return 1000;
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// BeatmapDifficulty serialized name to difficulty name
        /// </summary>
        /// <param name="p_BeatmapDifficultySerializedName">BeatmapDifficulty serialized name</param>
        /// <returns>Difficulty name</returns>
        public static string BeatmapDifficultySerializedNameToDifficultyName(string p_BeatmapDifficultySerializedName)
        {
            if (p_BeatmapDifficultySerializedName.Equals("easy", StringComparison.OrdinalIgnoreCase))
                return "Easy";
            else if (p_BeatmapDifficultySerializedName.Equals("normal", StringComparison.OrdinalIgnoreCase))
                return "Normal";
            else if (p_BeatmapDifficultySerializedName.Equals("hard", StringComparison.OrdinalIgnoreCase))
                return "Hard";
            else if (p_BeatmapDifficultySerializedName.Equals("expert", StringComparison.OrdinalIgnoreCase))
                return "Expert";
            else if (p_BeatmapDifficultySerializedName.Equals("expertplus", StringComparison.OrdinalIgnoreCase))
                return "Expert+";

            CP_SDK.ChatPlexSDK.Logger.Error($"[CP_SDK_BS.Game][Level.BeatmapDifficultySerializedNameToDifficultyName] Unknown serialized difficulty \"{p_BeatmapDifficultySerializedName}\", fall back to \"? Expert+ ?\"");

            return "? Expert+ ?";
        }
        /// <summary>
        /// BeatmapDifficulty serialized name to difficulty name short
        /// </summary>
        /// <param name="p_BeatmapDifficultySerializedName">BeatmapDifficulty serialized name</param>
        /// <returns>Difficulty name short</returns>
        public static string BeatmapDifficultySerializedNameToDifficultyNameShort(string p_BeatmapDifficultySerializedName)
        {
            if (p_BeatmapDifficultySerializedName.Equals("easy", StringComparison.OrdinalIgnoreCase))
                return "E";
            else if (p_BeatmapDifficultySerializedName.Equals("normal", StringComparison.OrdinalIgnoreCase))
                return "N";
            else if (p_BeatmapDifficultySerializedName.Equals("hard", StringComparison.OrdinalIgnoreCase))
                return "H";
            else if (p_BeatmapDifficultySerializedName.Equals("expert", StringComparison.OrdinalIgnoreCase))
                return "Ex";
            else if (p_BeatmapDifficultySerializedName.Equals("expertplus", StringComparison.OrdinalIgnoreCase))
                return "Ex+";

            CP_SDK.ChatPlexSDK.Logger.Error($"[CP_SDK_BS.Game][Level.BeatmapDifficultySerializedNameToDifficultyNameShort] Unknown serialized difficulty \"{p_BeatmapDifficultySerializedName}\", fall back to ExpertPlus");

            return "E+";
        }
        /// <summary>
        /// BeatmapDifficulty serialized name to BeatmapDifficulty
        /// </summary>
        /// <param name="p_BeatmapDifficultySerializedName">BeatmapDifficulty serialized name</param>
        /// <returns>BeatmapDifficulty</returns>
        public static BeatmapDifficulty BeatmapDifficultySerializedNameToBeatmapDifficulty(string p_BeatmapDifficultySerializedName)
        {
            if (p_BeatmapDifficultySerializedName.Equals("easy", StringComparison.OrdinalIgnoreCase))
                return BeatmapDifficulty.Easy;
            else if (p_BeatmapDifficultySerializedName.Equals("normal", StringComparison.OrdinalIgnoreCase))
                return BeatmapDifficulty.Normal;
            else if (p_BeatmapDifficultySerializedName.Equals("hard", StringComparison.OrdinalIgnoreCase))
                return BeatmapDifficulty.Hard;
            else if (p_BeatmapDifficultySerializedName.Equals("expert", StringComparison.OrdinalIgnoreCase))
                return BeatmapDifficulty.Expert;
            else if (p_BeatmapDifficultySerializedName.Equals("expertplus", StringComparison.OrdinalIgnoreCase))
                return BeatmapDifficulty.ExpertPlus;

            CP_SDK.ChatPlexSDK.Logger.Error($"[CP_SDK_BS.Game][Level.BeatmapDifficultySerializedNameToBeatmapDifficulty] Unknown serialized difficulty \"{p_BeatmapDifficultySerializedName}\", fall back to ExpertPlus");

            return BeatmapDifficulty.ExpertPlus;
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Own a DLC level by level ID
        /// </summary>
        /// <param name="p_LevelID">Level ID</param>
        /// <returns></returns>
        public static async Task<bool> OwnDLCLevelByLevelID(string p_LevelID)
        {
            if (LevelID_IsCustom(p_LevelID))
                return true;

            if (m_BeatmapLevelsModel == null)
                m_BeatmapLevelsModel = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault(x => x._beatmapLevelsModel != null)?._beatmapLevelsModel;

            if (m_BeatmapLevelsModel != null && m_BeatmapLevelsModel._entitlements != null)
            {
                try
                {
                    return await m_BeatmapLevelsModel._entitlements.GetLevelEntitlementStatusAsync(p_LevelID, CancellationToken.None).ConfigureAwait(false) == EntitlementStatus.Owned;
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
                catch (Exception l_Ex)
                {
                    CP_SDK.ChatPlexSDK.Logger.Error("[CP_SDK_BS.Game][Level.OwnDLCLevelByLevelID] Error:");
                    CP_SDK.ChatPlexSDK.Logger.Error(l_Ex);
                    return false;
                }
            }
            else
                CP_SDK.ChatPlexSDK.Logger.Error("[CP_SDK_BS.Game][Level.OwnDLCLevelByLevelID] Invalid AdditionalContentModel");

            return false;
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Try to get BeatmapLevel by level ID
        /// </summary>
        /// <param name="p_LevelID">ID of the level</param>
        /// <param name="p_BeatmapLevel">OUT Found BeatmapLevel or null</param>
        /// <param name="silentFail">Should not log map not found error?</param>
        /// <returns>true or false </returns>
        public static bool TryGetBeatmapLevelForLevelID(string p_LevelID, out BeatmapLevel p_BeatmapLevel, bool silentFail = false)
        {
            p_BeatmapLevel = null;

            var l_LevelID = SanitizeLevelID(p_LevelID);

            if (m_BeatmapLevelsModel == null)
                m_BeatmapLevelsModel = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault(x => x._beatmapLevelsModel != null)?._beatmapLevelsModel;

            if (m_BeatmapLevelsModel != null)
            {
                var l_Result = m_BeatmapLevelsModel.GetBeatmapLevel(l_LevelID);
                if (l_Result != null)
                {
                    p_BeatmapLevel = l_Result;
                    return true;
                }

                if (!silentFail)
                    CP_SDK.ChatPlexSDK.Logger.Error("[CP_SDK_BS.Game][Level.TryGetBeatmapLevelForLevelID] GetBeatmapLevel failed");
            }
            else
                CP_SDK.ChatPlexSDK.Logger.Error("[CP_SDK_BS.Game][Level.TryGetBeatmapLevelForLevelID] Invalid BeatmapLevelsModel");

            return false;
        }
        /// <summary>
        /// Try to get BeatmapLevel by Hash
        /// </summary>
        /// <param name="p_Hash">Hash of the level</param>
        /// <param name="p_BeatmapLevel">OUT Found BeatmapLevel or null</param>
        /// <param name="silentFail">Should not log map not found error?</param>
        /// <returns>true or false </returns>
        public static bool TryGetBeatmapLevelForHash(string p_Hash, out BeatmapLevel p_BeatmapLevel, bool silentFail = false)
        {
            p_BeatmapLevel = null;
            if (!TryGetLevelIDFromHash(p_Hash, out var l_LevelID))
                return false;

            return TryGetBeatmapLevelForLevelID(l_LevelID, out p_BeatmapLevel, silentFail);
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Check if a difficulty is present in a BeatmapLevel
        /// </summary>
        /// <param name="p_BeatmapLevel">Input beatmap level</param>
        /// <param name="p_BeatmapCharacteristicSO">Desired BeatmapCharacteristicSO</param>
        /// <param name="p_BeatmapDifficulty">Desired BeatmapDifficulty</param>
        /// <returns>True or false</returns>
        public static bool BeatmapLevel_HasDifficulty(BeatmapLevel p_BeatmapLevel, BeatmapCharacteristicSO p_BeatmapCharacteristicSO, BeatmapDifficulty p_BeatmapDifficulty)
        {
            if (p_BeatmapLevel == null || p_BeatmapCharacteristicSO == null)
                return false;

            if (!BeatmapCharacteristicExtensions.BeatmapCharacteristicFromSerializedName(p_BeatmapCharacteristicSO.serializedName, out var l_Char))
                return false;

            return p_BeatmapLevel.GetDifficultyBeatmapData(GameplayType.BeatSaber, l_Char, p_BeatmapDifficulty) != null;
        }
        /// <summary>
        /// Try get a beatmap key from a BeatmapLevel
        /// </summary>
        /// <param name="p_BeatmapLevel">Input beatmap level</param>
        /// <param name="p_BeatmapCharacteristicSO">Desired BeatmapCharacteristicSO</param>
        /// <param name="p_BeatmapDifficulty">Desired BeatmapDifficulty</param>
        /// <param name="p_BeatmapKey">Out beatmap key</param>
        /// <returns>True or false</returns>
        public static bool BeatmapLevel_TryGetBeatmapKey(BeatmapLevel p_BeatmapLevel, BeatmapCharacteristicSO p_BeatmapCharacteristicSO, BeatmapDifficulty p_BeatmapDifficulty, out BeatmapKey p_BeatmapKey)
        {
            p_BeatmapKey = default;
            if (p_BeatmapLevel == null || p_BeatmapCharacteristicSO == null)
                return false;

            foreach (var l_BeatmapKey in p_BeatmapLevel.GetBeatmapKeys())
            {
                if (l_BeatmapKey.gameplayType                    != GameplayType.BeatSaber ||
                    l_BeatmapKey.characteristic.SerializedName() != p_BeatmapCharacteristicSO.serializedName)
                    continue;
                if (l_BeatmapKey.difficulty != p_BeatmapDifficulty)
                    continue;

                p_BeatmapKey = l_BeatmapKey;
                return true;
            }

            return false;
        }
        /// <summary>
        /// Try get custom requirements for a BeatmapLevel->BeatmapCharacteristicSO->BeatmapDifficulty
        /// </summary>
        /// <param name="p_BeatmapLevel">Input beatmap level</param>
        /// <param name="p_BeatmapCharacteristicSO">Desired BeatmapCharacteristicSO</param>
        /// <param name="p_BeatmapDifficulty">Desired BeatmapDifficulty</param>
        /// <param name="p_CustomRequirements">OUT custom requirements (always non-null; non-empty when returning true)</param>
        /// <returns>True when one or more custom requirements are declared for this difficulty</returns>
        public static bool TryGetCustomRequirementsFor( BeatmapLevel            p_BeatmapLevel,
                                                        BeatmapCharacteristicSO p_BeatmapCharacteristicSO,
                                                        BeatmapDifficulty       p_BeatmapDifficulty,
                                                        out List<string>        p_CustomRequirements)
        {
            p_CustomRequirements = new List<string>();
            if (p_BeatmapLevel == null || p_BeatmapCharacteristicSO == null || !LevelID_IsCustom(p_BeatmapLevel.levelID))
                return false;

            if (SongCoreBridge.IsAvailable
                && BeatmapLevel_TryGetBeatmapKey(p_BeatmapLevel, p_BeatmapCharacteristicSO, p_BeatmapDifficulty, out var l_BeatmapKey)
                && SongCoreBridge.TryGetDifficultyRequirements(l_BeatmapKey, out var l_SongCoreReqs)
                && l_SongCoreReqs != null)
            {
                if (l_SongCoreReqs.Count > 0)
                {
                    p_CustomRequirements = l_SongCoreReqs;
                    return true;
                }

                return false;
            }

            if (TryGetCustomRequirementsFromInfoDat(p_BeatmapLevel, p_BeatmapCharacteristicSO.serializedName, p_BeatmapDifficulty, out var l_DiskReqs)
                && l_DiskReqs != null && l_DiskReqs.Count > 0)
            {
                p_CustomRequirements = l_DiskReqs;
                return true;
            }

            return false;
        }

        private static bool TryGetCustomRequirementsFromInfoDat(BeatmapLevel p_Level, string p_CharacteristicSerializedName, BeatmapDifficulty p_Difficulty, out List<string> p_Requirements)
        {
            p_Requirements = null;

            try
            {
                if (!(p_Level.previewMediaData is FileSystemPreviewMediaData l_FSP))
                    return false;

                var l_MediaPath = !string.IsNullOrEmpty(l_FSP._previewAudioClipPath)
                    ? l_FSP._previewAudioClipPath
                    : l_FSP._coverSpritePath;

                if (string.IsNullOrEmpty(l_MediaPath))
                    return false;

                var l_Folder = Path.GetDirectoryName(l_MediaPath);
                if (string.IsNullOrEmpty(l_Folder) || !Directory.Exists(l_Folder))
                    return false;

                string l_InfoPath = Path.Combine(l_Folder, CustomLevelPathHelper.kStandardLevelInfoFilename);
                if (!File.Exists(l_InfoPath))
                {
                    l_InfoPath = Path.Combine(l_Folder, "Info.dat");
                    if (!File.Exists(l_InfoPath))
                    {
                        l_InfoPath = Path.Combine(l_Folder, "info.dat");
                        if (!File.Exists(l_InfoPath))
                            return false;
                    }
                }

                long l_LastWrite = File.GetLastWriteTimeUtc(l_InfoPath).Ticks;
                Dictionary<string, List<string>> l_Map;

                if (m_InfoDatRequirementsCache.TryGetValue(l_InfoPath, out var l_Cached) && l_Cached.LastWriteTicks == l_LastWrite)
                {
                    l_Map = l_Cached.ReqsByDiff;
                }
                else
                {
                    l_Map = ParseInfoDatRequirements(l_InfoPath);
                    m_InfoDatRequirementsCache[l_InfoPath] = (l_LastWrite, l_Map);
                }

                if (l_Map == null || l_Map.Count == 0)
                    return false;

                string l_Key = BuildDiffReqCacheKey(p_CharacteristicSerializedName, p_Difficulty.ToString());
                if (l_Map.TryGetValue(l_Key, out var l_Found) && l_Found != null && l_Found.Count > 0)
                {
                    p_Requirements = new List<string>(l_Found);
                    return true;
                }
            }
            catch { }

            return false;
        }

        private static string BuildDiffReqCacheKey(string p_Characteristic, string p_Difficulty)
            => $"{SanitizeBeatmapCharacteristicSOSerializedName(p_Characteristic ?? string.Empty).ToLowerInvariant()}|{(p_Difficulty ?? string.Empty).Trim().ToLowerInvariant()}";

        private static Dictionary<string, List<string>> ParseInfoDatRequirements(string p_InfoPath)
        {
            var l_Result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            try
            {
                var l_Root = JObject.Parse(File.ReadAllText(p_InfoPath));

                /// Beat Saber v2 Info.dat (_difficultyBeatmapSets)
                if (l_Root["_difficultyBeatmapSets"] is JArray l_Sets)
                {
                    foreach (var l_SetTok in l_Sets)
                    {
                        if (!(l_SetTok is JObject l_Set))
                            continue;

                        string l_CharName = l_Set["_beatmapCharacteristicName"]?.Value<string>();
                        if (string.IsNullOrEmpty(l_CharName) || !(l_Set["_difficultyBeatmaps"] is JArray l_Diffs))
                            continue;

                        foreach (var l_DiffTok in l_Diffs)
                        {
                            if (!(l_DiffTok is JObject l_Diff))
                                continue;

                            string l_DiffName = l_Diff["_difficulty"]?.Value<string>();
                            var l_ReqsArr = (l_Diff["_customData"] as JObject)?["_requirements"] as JArray;
                            AddRequirementsToMap(l_Result, l_CharName, l_DiffName, l_ReqsArr);
                        }
                    }
                }

                /// Beat Saber v4 Info.dat (difficultyBeatmaps)
                if (l_Root["difficultyBeatmaps"] is JArray l_V4Diffs)
                {
                    foreach (var l_DiffTok in l_V4Diffs)
                    {
                        if (!(l_DiffTok is JObject l_Diff))
                            continue;

                        string l_CharName = l_Diff["characteristic"]?.Value<string>();
                        string l_DiffName = l_Diff["difficulty"]?.Value<string>();
                        var l_Custom = l_Diff["customData"] as JObject;
                        var l_ReqsArr = (l_Custom?["_requirements"] ?? l_Custom?["requirements"]) as JArray;
                        AddRequirementsToMap(l_Result, l_CharName, l_DiffName, l_ReqsArr);
                    }
                }
            }
            catch { }

            return l_Result;
        }

        private static void AddRequirementsToMap(Dictionary<string, List<string>> p_Map, string p_CharName, string p_DiffName, JArray p_ReqsArr)
        {
            if (string.IsNullOrEmpty(p_CharName) || string.IsNullOrEmpty(p_DiffName) || p_ReqsArr == null || p_ReqsArr.Count == 0)
                return;

            var l_List = new List<string>(p_ReqsArr.Count);
            var l_Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var l_Tok in p_ReqsArr)
            {
                var l_Val = l_Tok?.Value<string>();
                if (string.IsNullOrWhiteSpace(l_Val))
                    continue;

                var l_Trimmed = l_Val.Trim();
                if (l_Seen.Add(l_Trimmed))
                    l_List.Add(l_Trimmed);
            }

            if (l_List.Count > 0)
                p_Map[BuildDiffReqCacheKey(p_CharName, p_DiffName)] = l_List;
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Try to load BeatmapLevel cover image async
        /// </summary>
        /// <param name="p_BeatmapLevel">Input BeatmapLevel</param>
        /// <param name="p_Callback">Callback</param>
        public static void TryLoadBeatmapLevelCoverAsync(BeatmapLevel p_BeatmapLevel, Action<bool, Sprite> p_Callback)
        {
            if (p_BeatmapLevel == null || p_BeatmapLevel.previewMediaData == null)
            {
                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() => p_Callback?.Invoke(false, GetDefaultPackCover()));
                return;
            }

            var l_CoverTask = null as Task<Sprite>;
            try
            {
                l_CoverTask = p_BeatmapLevel.previewMediaData.GetCoverSpriteAsync();
                l_CoverTask.ContinueWith((x) =>
                {
                    if (x != null && x.IsCompleted && x.Result)
                        CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() => p_Callback?.Invoke(x.Result, x.Result));
                    else
                        CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() => p_Callback?.Invoke(false, GetDefaultPackCover()));
                });
            }
            catch (Exception l_Exception)
            {
                CP_SDK.ChatPlexSDK.Logger.Error($"[CP_SDK_BS.Game][Level.TryLoadBeatmapLevelCoverAsync] Error:");
                CP_SDK.ChatPlexSDK.Logger.Error(l_Exception);

                CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() => p_Callback?.Invoke(false, GetDefaultPackCover()));
                return;
            }
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Load a BeatmapLevelData by level ID
        /// </summary>
        /// <param name="p_LevelID">ID of the level</param>
        /// <param name="p_LoadCallback">Load callback</param>
        public static async Task LoadBeatmapLevelDataByLevelID(string p_LevelID, Action<BeatmapLevel, IBeatmapLevelData> p_LoadCallback)
        {
            await Task.Yield();

            var l_LevelID = SanitizeLevelID(p_LevelID);
            if (!TryGetBeatmapLevelForLevelID(l_LevelID, out var l_BeatmapLevel))
            {
                p_LoadCallback(null, null);
                return;
            }

            if (!LevelID_IsCustom(p_LevelID))
            {
                if (!await OwnDLCLevelByLevelID(p_LevelID).ConfigureAwait(false))
                {
                    p_LoadCallback(null, null);
                    return; /// In the case of unowned DLC, just bail out and do nothing
                }
            }

            var l_Result = await LoadIBeatmapLevelDataAsync(p_LevelID).ConfigureAwait(false);
            if (l_Result != null && !(l_Result?.isError == true))
                p_LoadCallback(l_BeatmapLevel, l_Result.Value.beatmapLevelData);
            else
                p_LoadCallback(null, null);
        }
        /// <summary>
        /// Start a BeatmapLevel
        /// </summary>
        /// <param name="level">Loaded level</param>
        /// <param name="characteristic">Beatmap game mode</param>
        /// <param name="difficulty">Beatmap difficulty</param>
        /// <param name="beatmapLevelData">Beatmap level data</param>
        /// <param name="overrideEnvironmentSettings">Environment settings</param>
        /// <param name="colorScheme">Color scheme</param>
        /// <param name="colorOverrideType">Color scheme override type</param>
        /// <param name="gameplayModifiers">Modifiers</param>
        /// <param name="playerSettings">Player settings</param>
        /// <param name="songFinishedCallback">Callback when the song is finished</param>
        /// <param name="menuButtonText">Menu button text</param>
        public static void StartBeatmapLevel(BeatmapLevel                            level,
                                             BeatmapCharacteristicSO                 characteristic,
                                             BeatmapDifficulty                       difficulty,
                                             IBeatmapLevelData                       beatmapLevelData,
                                             OverrideEnvironmentSettings             overrideEnvironmentSettings                                   = null,
                                             ColorScheme                             colorScheme                                                   = null,
                                             ColorOverrideType?                      colorOverrideType                                             = null,
                                             GameplayModifiers                       gameplayModifiers                                             = null,
                                             PlayerSpecificSettings                  playerSettings                                                = null,
                                             Action<StandardLevelScenesTransitionSetupData, LevelCompletionResults>   songFinishedCallback = null,
                                             string                                  menuButtonText                                                = "Menu")
        {
            if (level == null)
                return;

            // Get the menu-scoped Zenject services from the active solo coordinator (1.47.0 upstream pattern).
            var l_Solo = Resources.FindObjectsOfTypeAll<SoloFreePlayFlowCoordinator>()
                .FirstOrDefault(x => x._menuTransitionsHelper != null && x._environmentsListModel != null);

            MenuTransitionsHelper l_Transitions = l_Solo?._menuTransitionsHelper;
            EnvironmentsListModel l_Environments = l_Solo?._environmentsListModel;

            if (l_Transitions == null || l_Environments == null)
            {
                if (m_MenuTransitionsHelper == null)
                    m_MenuTransitionsHelper = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault(x => x._menuTransitionsHelper != null)?._menuTransitionsHelper
                                           ?? Resources.FindObjectsOfTypeAll<SimpleLevelStarter>().FirstOrDefault(x => x._menuTransitionsHelper != null)?._menuTransitionsHelper;

                if (!m_SimpleLevelStarter)
                    m_SimpleLevelStarter = Resources.FindObjectsOfTypeAll<SimpleLevelStarter>().FirstOrDefault();

                l_Transitions = l_Transitions ?? m_MenuTransitionsHelper;
                l_Environments = l_Environments ?? m_SimpleLevelStarter?._environmentsListModel;
            }

            if (l_Transitions != null && l_Environments != null)
            {
                try
                {
                    if (!BeatmapLevel_TryGetBeatmapKey(level, characteristic, difficulty, out BeatmapKey l_BeatmapKey))
                    {
                        CP_SDK.ChatPlexSDK.Logger.Error(
                            $"[CP_SDK_BS.Game][Level.StartBeatmapLevel] Missing beatmap key for '{level.levelID}', '{characteristic?.serializedName}'/'{difficulty}'");
                        return;
                    }

                    Scoring.BeatLeader_ManualWarmUpSubmission();

                    var gameplayAdditionInfo = new GameplayAdditionalInformation(
                        backButtonText: menuButtonText
                    );

                    l_Transitions.StartStandardLevel(
                        gameMode:                               GameMode.Solo,
                        beatmapKey:                             in l_BeatmapKey,
                        beatmapLevel:                           level,
                        overrideEnvironmentSettings:            overrideEnvironmentSettings,
                        playerOverrideColorScheme:              colorScheme,
                        playerOverrideLightshowColors:          colorScheme != null && colorOverrideType == ColorOverrideType.All,
                        gameplayModifiers:                      gameplayModifiers ?? new GameplayModifiers(),
                        playerSpecificSettings:                 playerSettings ?? new PlayerSpecificSettings(),
                        practiceSettings:                       null,
                        environmentsListModel:                  l_Environments,
                        gameplayAdditionalInformation:          gameplayAdditionInfo,
                        beforeSceneSwitchToGameplayCallback:    null,
                        afterSceneSwitchToGameplayCallback:     null,
                        levelFinishedCallback:                  songFinishedCallback,
                        levelRestartedCallback:                 null,
                        // 1.47 accepts either the injected model or explicit data, never both.
                        beatmapLevelData:                       l_Transitions._beatmapLevelsModel == null ? beatmapLevelData : null
                    );
                }
                catch (Exception l_Exception)
                {
                    CP_SDK.ChatPlexSDK.Logger.Error($"[CP_SDK_BS.Game][Level.StartBeatmapLevel] Error:");
                    CP_SDK.ChatPlexSDK.Logger.Error(l_Exception);
                }
            }
            else
                CP_SDK.ChatPlexSDK.Logger.Error("[CP_SDK_BS.Game][Level.StartBeatmapLevel] Invalid MenuTransitionsHelper");
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Load IBeatmapLevelData from a level ID
        /// </summary>
        /// <param name="p_LevelID">Level ID</param>
        /// <returns>LoadBeatmapLevelDataResult?</returns>
        private static async Task<LoadBeatmapLevelDataResult?> LoadIBeatmapLevelDataAsync(string p_LevelID)
        {
            if (m_BeatmapLevelsModel == null)
                m_BeatmapLevelsModel = Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault(x => x._beatmapLevelsModel != null)?._beatmapLevelsModel;

            if (m_BeatmapLevelsModel?._entitlements != null)
            {
                m_GetLevelCancellationTokenSource?.Cancel();
                m_GetLevelCancellationTokenSource = new CancellationTokenSource();

                var l_Token = m_GetLevelCancellationTokenSource.Token;

                LoadBeatmapLevelDataResult? l_Result = null;
                try
                {
                    var l_BeatmapLevelDataVersion = await m_BeatmapLevelsModel._entitlements.GetLevelDataVersionAsync(p_LevelID, l_Token);
                    l_Token.ThrowIfCancellationRequested();
                    l_Result = await m_BeatmapLevelsModel.LoadBeatmapLevelDataAsync(p_LevelID, l_BeatmapLevelDataVersion, l_Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (l_Token.IsCancellationRequested)
                {
                    return null;
                }

                if (l_Result?.isError == true || l_Result?.beatmapLevelData == null)
                    return null; /// Null out entirely in case of error

                return l_Result;
            }
            else
                CP_SDK.ChatPlexSDK.Logger.Error("[CP_SDK_BS.Game][Level.LoadIBeatmapLevelDataAsync] Invalid BeatmapLevelsModel");

            return null;
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Get accuracy
        /// </summary>
        /// <param name="p_MaxScore">Max score</param>
        /// <param name="p_Score">Result score</param>
        /// <returns></returns>
        public static float GetAccuracy(int p_MaxScore, int p_Score)
        {
            return (float)Math.Round(1.0 / (double)p_MaxScore * (double)p_Score, 4);
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Get scores from local cache for a level id
        /// </summary>
        /// <param name="p_LevelID">Level ID</param>
        /// <param name="p_HaveAnyScore">Have any score set</param>
        /// <param name="p_HaveAllScores">Have all scores set</param>
        /// <returns>Scores</returns>
        public static Dictionary<BeatmapCharacteristicSO, List<(BeatmapDifficulty, int)>> GetScoresByLevelID(string p_LevelID, out bool p_HaveAnyScore, out bool p_HaveAllScores)
        {
            p_HaveAnyScore  = false;
            p_HaveAllScores = true;

            var l_Results = new Dictionary<BeatmapCharacteristicSO, List<(BeatmapDifficulty, int)>>();
            if (m_PlayerDataModel == null || !m_PlayerDataModel)
            {
                m_PlayerDataModel = Resources.FindObjectsOfTypeAll<PlayerDataModel>().FirstOrDefault();

                if (!m_PlayerDataModel)
                {
                    p_HaveAllScores = false;
                    return l_Results;
                }
            }

            var l_LevelID = SanitizeLevelID(p_LevelID);
            if (!TryGetBeatmapLevelForLevelID(l_LevelID, out var l_BeatmapLevel))
            {
                p_HaveAllScores = false;
                return l_Results;
            }

            var l_PlayerData        = m_PlayerDataModel?._playerData;
            var l_LevelStatsData    = l_PlayerData?.levelsStatsData;
            if (l_LevelStatsData == null)
            {
                p_HaveAllScores = false;
                return l_Results;
            }

            bool l_HasAnyKey = false;
            foreach (var l_BeatmapKey in l_BeatmapLevel.GetBeatmapKeys())
            {
                if (!TryGetBeatmapCharacteristicSOBySerializedName(l_BeatmapKey.characteristic.SerializedName(), out var l_CharSO))
                    continue;

                l_HasAnyKey = true;

                if (!l_Results.ContainsKey(l_CharSO))
                    l_Results.Add(l_CharSO, new List<(BeatmapDifficulty, int)>());

                if (l_LevelStatsData.TryGetValue(l_BeatmapKey, out var l_PlayerLevelStatsData) && l_PlayerLevelStatsData.playCount > 0)
                {
                    p_HaveAnyScore = true;
                    l_Results[l_CharSO].Add((l_BeatmapKey.difficulty, l_PlayerLevelStatsData.highScore));
                }
                else
                {
                    p_HaveAllScores = false;
                    l_Results[l_CharSO].Add((l_BeatmapKey.difficulty, -1));
                }
            }

            if (!l_HasAnyKey)
                p_HaveAllScores = false;

            return l_Results;
        }
    }
}
