using IPA.Loader;
using System;
using System.Collections;
using System.Linq;
using System.Reflection;

namespace Camera2.Utils {
	static class ModMapUtil {
		private static readonly bool isModCapable =
			PluginManager.EnabledPlugins.Any(x => x.Name == "MappingExtensions" || x.Name == "NoodleExtensions");

		private static readonly bool hasSongCore =
			PluginManager.EnabledPlugins.Any(x => x.Name == "SongCore");

		private static bool s_Reflected;
		private static MethodInfo s_GetDiffData;

		public static bool IsProbablyWallmap(BeatmapKey beatmapKey) {
			if(!isModCapable)
				return false;

			return IsModdedMap(beatmapKey);
		}

		public static bool IsModdedMap(BeatmapKey beatmapKey) {
			if(!hasSongCore || !isModCapable)
				return false;

			return _IsModdedMap(beatmapKey);
		}

		static bool _IsModdedMap(BeatmapKey beatmapKey) {
			try {
				if(!s_Reflected) {
					s_Reflected = true;
					var scAsm = PluginManager.GetPluginFromId("SongCore")?.Assembly;
					var collectionsType = scAsm?.GetType("SongCore.Collections");
					s_GetDiffData = collectionsType?.GetMethod(
						"GetCustomLevelSongDifficultyData",
						BindingFlags.Public | BindingFlags.Static,
						null,
						new[] { typeof(BeatmapKey) },
						null
					);
				}

				if(s_GetDiffData == null)
					return false;

				var diffData = s_GetDiffData.Invoke(null, new object[] { beatmapKey });
				if(diffData == null)
					return false;

				var addData = diffData.GetType().GetField("additionalDifficultyData")?.GetValue(diffData)
					?? diffData.GetType().GetProperty("additionalDifficultyData")?.GetValue(diffData);
				if(addData == null)
					return false;

				var reqs = addData.GetType().GetField("_requirements")?.GetValue(addData) as IEnumerable
					?? addData.GetType().GetProperty("_requirements")?.GetValue(addData) as IEnumerable;
				if(reqs == null)
					return false;

				foreach(var item in reqs) {
					if(item is string s && (s == "Mapping Extensions" || s == "Noodle Extensions"))
						return true;
				}
				return false;
			} catch {
				return false;
			}
		}
	}
}
