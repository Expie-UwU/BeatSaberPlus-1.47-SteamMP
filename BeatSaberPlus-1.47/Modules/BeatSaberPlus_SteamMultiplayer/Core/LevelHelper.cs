using IPA.Loader;
using SongCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.Core
{
    /// <summary>
    /// Standalone Beat Saber 1.47.0 + SongCore level lookup, entitlement, cover art, and capability helper.
    /// </summary>
    internal static class LevelHelper
    {
        private static readonly object s_ReloadLock = new object();
        private static readonly List<Action> s_ReloadCallbacks = new List<Action>(8);
        private static bool s_SongsLoadedHooked;

        private static BeatmapLevelsModel s_CachedLevelsModel;
        private static BeatmapLevelsEntitlementModel s_CachedEntitlementModel;
        private static BeatmapCharacteristicCollection s_CachedCharacteristics;
        private static Sprite s_DefaultCover;

        internal static BeatmapLevelsModel GetLevelsModel()
        {
            if (s_CachedLevelsModel != null)
                return s_CachedLevelsModel;

            s_CachedLevelsModel = Loader.BeatmapLevelsModelSO
                ?? Resources.FindObjectsOfTypeAll<MainFlowCoordinator>()
                    .FirstOrDefault(x => x != null && x._beatmapLevelsModel != null)?._beatmapLevelsModel;
            return s_CachedLevelsModel;
        }

        internal static BeatmapLevelsEntitlementModel GetEntitlementModel()
        {
            if (s_CachedEntitlementModel != null)
                return s_CachedEntitlementModel;

            var l_Model = GetLevelsModel();
            if (l_Model?.entitlements is BeatmapLevelsEntitlementModel l_Ent)
                s_CachedEntitlementModel = l_Ent;

            return s_CachedEntitlementModel;
        }

        internal static BeatmapCharacteristicCollection GetCharacteristicCollection()
        {
            if (s_CachedCharacteristics != null)
                return s_CachedCharacteristics;

            s_CachedCharacteristics = Loader.beatmapCharacteristicCollection;
            return s_CachedCharacteristics;
        }

        internal static Sprite GetDefaultPackCover()
        {
            if (s_DefaultCover != null && s_DefaultCover)
                return s_DefaultCover;

            var l_Tex = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            var l_Pixels = new Color[64 * 64];
            for (int l_Y = 0; l_Y < 64; ++l_Y)
            {
                float l_T = l_Y / 63f;
                var l_Col = Color.Lerp(new Color(0.08f, 0.12f, 0.22f, 1f), new Color(0.14f, 0.24f, 0.42f, 1f), l_T);
                for (int l_X = 0; l_X < 64; ++l_X)
                    l_Pixels[l_Y * 64 + l_X] = l_Col;
            }
            l_Tex.SetPixels(l_Pixels);
            l_Tex.Apply(false, true);

            s_DefaultCover = Sprite.Create(l_Tex, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100f);
            return s_DefaultCover;
        }

        internal static bool IsCustomLevelId(string p_LevelId)
            => !string.IsNullOrEmpty(p_LevelId)
                && p_LevelId.StartsWith("custom_level_", StringComparison.OrdinalIgnoreCase);

        internal static string SanitizeCharacteristicName(string p_Raw)
        {
            if (string.IsNullOrWhiteSpace(p_Raw))
                return "Standard";

            switch (p_Raw.Trim().ToLowerInvariant())
            {
                case "standard":   return "Standard";
                case "onesaber":   return "OneSaber";
                case "noarrows":   return "NoArrows";
                case "90degree":
                case "degree90":   return "90Degree";
                case "360degree":
                case "degree360":  return "360Degree";
                case "lightshow":  return "Lightshow";
                case "lawless":    return "Lawless";
                case "legacy":     return "Legacy";
                default:           return p_Raw.Trim();
            }
        }

        internal static BeatmapDifficulty ParseDifficulty(string p_Raw)
        {
            if (string.IsNullOrWhiteSpace(p_Raw))
                return BeatmapDifficulty.Normal;

            switch (p_Raw.Trim().ToLowerInvariant())
            {
                case "easy":       return BeatmapDifficulty.Easy;
                case "normal":     return BeatmapDifficulty.Normal;
                case "hard":       return BeatmapDifficulty.Hard;
                case "expert":     return BeatmapDifficulty.Expert;
                case "expertplus":
                case "expert+":    return BeatmapDifficulty.ExpertPlus;
                default:           return BeatmapDifficulty.Normal;
            }
        }

        internal static bool TryGetBeatmapLevel(string p_LevelId, out BeatmapLevel p_Level)
        {
            p_Level = null;
            if (string.IsNullOrEmpty(p_LevelId))
                return false;

            try
            {
                if (IsCustomLevelId(p_LevelId))
                {
                    p_Level = Loader.GetLevelById(p_LevelId);
                    if (p_Level != null)
                        return true;

                    string l_Hash = p_LevelId.Substring("custom_level_".Length);
                    if (l_Hash.Length >= 40)
                        l_Hash = l_Hash.Substring(0, 40);

                    p_Level = Loader.GetLevelByHash(l_Hash);
                    if (p_Level != null)
                        return true;
                }

                var l_Model = GetLevelsModel();
                if (l_Model != null)
                {
                    p_Level = l_Model.GetBeatmapLevel(p_LevelId, true);
                    if (p_Level != null)
                        return true;
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[LevelHelper.TryGetBeatmapLevel] {l_Ex.Message}");
            }

            return false;
        }

        internal static bool TryGetCharacteristic(string p_SerializedName, out BeatmapCharacteristicSO p_CharSO)
        {
            p_CharSO = null;
            string l_Sanitized = SanitizeCharacteristicName(p_SerializedName);

            try
            {
                var l_Col = GetCharacteristicCollection();
                if (l_Col != null)
                {
                    p_CharSO = l_Col.GetBeatmapCharacteristicBySerializedName(l_Sanitized);
                    if (p_CharSO != null)
                        return true;
                }

                p_CharSO = Resources.FindObjectsOfTypeAll<BeatmapCharacteristicSO>()
                    .FirstOrDefault(c => c != null && string.Equals(c.serializedName, l_Sanitized, StringComparison.OrdinalIgnoreCase));
                return p_CharSO != null;
            }
            catch
            {
                return false;
            }
        }

        internal static bool HasDifficulty(BeatmapLevel p_Level, BeatmapCharacteristicSO p_CharSO, BeatmapDifficulty p_Difficulty)
        {
            if (p_Level == null || p_CharSO == null)
                return false;

            try
            {
                foreach (var l_Key in p_Level.GetBeatmapKeys())
                {
                    if (l_Key.gameplayType != GameplayType.BeatSaber)
                        continue;
                    if (l_Key.difficulty != p_Difficulty)
                        continue;
                    if (string.Equals(l_Key.characteristic.SerializedName(), p_CharSO.serializedName, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch
            {
            }

            return false;
        }

        internal static async Task<bool> OwnsDlcLevelAsync(string p_LevelId)
        {
            if (string.IsNullOrEmpty(p_LevelId))
                return false;

            if (IsCustomLevelId(p_LevelId))
                return TryGetBeatmapLevel(p_LevelId, out _);

            try
            {
                var l_Ent = GetEntitlementModel();
                if (l_Ent == null)
                    return false;

                var l_Status = await l_Ent.GetLevelEntitlementStatusAsync(p_LevelId, CancellationToken.None).ConfigureAwait(false);
                return l_Status == EntitlementStatus.Owned;
            }
            catch
            {
                return false;
            }
        }

        internal static async Task LoadBeatmapLevelDataAsync(
            string p_LevelId,
            Action<BeatmapLevel, IBeatmapLevelData> p_Callback)
        {
            try
            {
                if (!TryGetBeatmapLevel(p_LevelId, out var l_Level))
                {
                    MainThreadDispatcher.Enqueue(() => p_Callback?.Invoke(null, null));
                    return;
                }

                if (!IsCustomLevelId(p_LevelId))
                {
                    bool l_Owned = await OwnsDlcLevelAsync(p_LevelId).ConfigureAwait(false);
                    if (!l_Owned)
                    {
                        MainThreadDispatcher.Enqueue(() => p_Callback?.Invoke(l_Level, null));
                        return;
                    }
                }

                var l_Model = GetLevelsModel();
                if (l_Model == null)
                {
                    MainThreadDispatcher.Enqueue(() => p_Callback?.Invoke(l_Level, null));
                    return;
                }

                var l_DataVersion = BeatmapLevelDataVersion.Original;
                try
                {
                    var l_Ent = GetEntitlementModel();
                    if (l_Ent != null)
                        l_DataVersion = await l_Ent.GetLevelDataVersionAsync(l_Level.levelID, CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                }

                var l_Result = await l_Model.LoadBeatmapLevelDataAsync(l_Level.levelID, l_DataVersion, CancellationToken.None).ConfigureAwait(false);
                var l_LevelData = !l_Result.isError ? l_Result.beatmapLevelData : null;
                MainThreadDispatcher.Enqueue(() => p_Callback?.Invoke(l_Level, l_LevelData));
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error("[LevelHelper.LoadBeatmapLevelDataAsync] Error:");
                Logger.Instance?.Error(l_Ex);
                MainThreadDispatcher.Enqueue(() => p_Callback?.Invoke(null, null));
            }
        }

        internal static void TryLoadCoverAsync(BeatmapLevel p_Level, Action<bool, Sprite> p_Callback)
        {
            if (p_Callback == null)
                return;

            if (p_Level?.previewMediaData == null)
            {
                MainThreadDispatcher.Enqueue(() => p_Callback(false, GetDefaultPackCover()));
                return;
            }

            _ = LoadCoverInternalAsync(p_Level, p_Callback);
        }

        private static async Task LoadCoverInternalAsync(BeatmapLevel p_Level, Action<bool, Sprite> p_Callback)
        {
            try
            {
                var l_Sprite = await p_Level.previewMediaData.GetCoverSpriteAsync().ConfigureAwait(false);
                if (l_Sprite != null)
                    MainThreadDispatcher.Enqueue(() => p_Callback(true, l_Sprite));
                else
                    MainThreadDispatcher.Enqueue(() => p_Callback(false, GetDefaultPackCover()));
            }
            catch
            {
                MainThreadDispatcher.Enqueue(() => p_Callback(false, GetDefaultPackCover()));
            }
        }

        internal static void ReloadSongs(bool p_FullRefresh, Action p_OnComplete = null)
        {
            if (p_OnComplete != null)
            {
                lock (s_ReloadLock)
                    s_ReloadCallbacks.Add(p_OnComplete);
            }

            EnsureSongsLoadedHook();

            MainThreadDispatcher.Enqueue(() =>
            {
                try
                {
                    if (Loader.Instance == null)
                    {
                        DrainReloadCallbacks();
                        return;
                    }

                    if (!Loader.AreSongsLoading)
                        Loader.Instance.RefreshSongs(p_FullRefresh);
                }
                catch (Exception l_Ex)
                {
                    Logger.Instance?.Warning($"[LevelHelper.ReloadSongs] {l_Ex.Message}");
                    DrainReloadCallbacks();
                }
            });
        }

        private static void EnsureSongsLoadedHook()
        {
            if (s_SongsLoadedHooked)
                return;

            s_SongsLoadedHooked = true;
            Loader.SongsLoadedEvent += (_, __) => DrainReloadCallbacks();
        }

        private static void DrainReloadCallbacks()
        {
            List<Action> l_Copy;
            lock (s_ReloadLock)
            {
                if (s_ReloadCallbacks.Count == 0)
                    return;
                l_Copy = new List<Action>(s_ReloadCallbacks);
                s_ReloadCallbacks.Clear();
            }

            MainThreadDispatcher.Enqueue(() =>
            {
                for (int l_I = 0; l_I < l_Copy.Count; ++l_I)
                {
                    try { l_Copy[l_I]?.Invoke(); }
                    catch (Exception l_Ex) { Logger.Instance?.Error(l_Ex); }
                }
            });
        }

        internal static bool TryGetCustomRequirements(
            BeatmapLevel p_Level,
            BeatmapCharacteristicSO p_CharSO,
            BeatmapDifficulty p_Difficulty,
            out List<string> p_Requirements)
        {
            p_Requirements = null;
            if (p_Level == null || p_CharSO == null || !IsCustomLevelId(p_Level.levelID))
                return false;

            try
            {
                foreach (var l_Key in p_Level.GetBeatmapKeys())
                {
                    if (l_Key.gameplayType != GameplayType.BeatSaber)
                        continue;
                    if (l_Key.difficulty != p_Difficulty)
                        continue;
                    if (!string.Equals(l_Key.characteristic.SerializedName(), p_CharSO.serializedName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var l_DiffData = Collections.GetCustomLevelSongDifficultyData(l_Key);
                    var l_Reqs = l_DiffData?.additionalDifficultyData?._requirements;
                    if (l_Reqs != null && l_Reqs.Length > 0)
                    {
                        p_Requirements = new List<string>(l_Reqs);
                        return true;
                    }
                    return false;
                }
            }
            catch
            {
            }

            return false;
        }

        internal static bool HasMappingCapability(string p_Capability)
        {
            if (string.IsNullOrWhiteSpace(p_Capability))
                return true;

            string l_Target = p_Capability.Trim();

            try
            {
                var l_Caps = Collections.capabilities;
                if (l_Caps != null)
                {
                    for (int l_I = 0; l_I < l_Caps.Count; ++l_I)
                    {
                        if (string.Equals(l_Caps[l_I], l_Target, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }
            catch
            {
            }

            string l_Lower = l_Target.ToLowerInvariant();
            if (l_Lower == "noodle extensions")  return PluginManager.GetPluginFromId("NoodleExtensions") != null;
            if (l_Lower == "mapping extensions") return PluginManager.GetPluginFromId("MappingExtensions") != null;
            if (l_Lower == "chroma")             return PluginManager.GetPluginFromId("Chroma") != null;
            if (l_Lower == "cinema")             return PluginManager.GetPluginFromId("BeatSaberCinema") != null || PluginManager.GetPluginFromId("Cinema") != null;
            if (l_Lower == "vivify")             return PluginManager.GetPluginFromId("Vivify") != null;

            return false;
        }

        internal static float ComputeAccuracy(int p_MaxScore, int p_Score)
        {
            if (p_MaxScore <= 0)
                return 0f;

            return Mathf.Clamp01(p_Score / (float)p_MaxScore);
        }
    }
}
