using Camera2.SDK;
using System;
using System.Reflection;
using UnityEngine;

namespace Camera2.Utils {
	public static class SteamMultiplayerUtil {
		private const string TargetTypeName = "ChatPlexMod_SteamMultiplayer.SteamMultiplayer";

		private static readonly object _reflectLock = new object();
		private static volatile bool _resolved = false;
		private static bool _assemblyHooked = false;

		private static Func<bool> _getIsInSteamLobby;
		private static Func<bool> _getIsSteamSpectating;
		private static Func<Vector3> _getSpectatorOriginPos;
		private static Func<Quaternion> _getSpectatorOriginRot;

		public static bool IsAvailable => _resolved && (_getIsInSteamLobby != null || _getIsSteamSpectating != null);

		public static bool Reflect() {
			if(_resolved)
				return IsAvailable;

			lock(_reflectLock) {
				if(_resolved)
					return IsAvailable;

				EnsureAssemblyLoadHook();

				var pluginAsm = (IPA.Loader.PluginManager.GetPluginFromId("SteamMP_Multiplayer")
					?? IPA.Loader.PluginManager.GetPluginFromId("BeatSaberPlus_SteamMultiplayer"))?.Assembly;
				if(pluginAsm != null && TryBindAssemblyLocked(pluginAsm))
					return IsAvailable;

				foreach(var asm in AppDomain.CurrentDomain.GetAssemblies()) {
					if(TryBindAssemblyLocked(asm))
						return IsAvailable;
				}
			}

			return false;
		}

		internal static void EnsureReflected() {
			if(!_resolved)
				Reflect();
		}

		internal static void Shutdown() {
			lock(_reflectLock) {
				if(_assemblyHooked) {
					AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
					_assemblyHooked = false;
				}
			}
		}

		private static void EnsureAssemblyLoadHook() {
			if(_assemblyHooked)
				return;

			AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
			_assemblyHooked = true;
		}

		private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args) {
			if(_resolved || args?.LoadedAssembly == null)
				return;

			lock(_reflectLock) {
				if(_resolved)
					return;

				TryBindAssemblyLocked(args.LoadedAssembly);
			}
		}

		private static bool TryBindAssemblyLocked(Assembly asm) {
			if(asm == null)
				return false;

			Type targetType;
			try {
				targetType = asm.GetType(TargetTypeName, false);
			} catch {
				return false;
			}

			if(targetType == null)
				return false;

			_getIsInSteamLobby = CreateStaticGetter<bool>(targetType, "IsInSteamLobby");
			_getIsSteamSpectating = CreateStaticGetter<bool>(targetType, "IsSteamSpectating");
			_getSpectatorOriginPos = CreateStaticGetter<Vector3>(targetType, "SpectatorOriginPos");
			_getSpectatorOriginRot = CreateStaticGetter<Quaternion>(targetType, "SpectatorOriginRot");

			_resolved = true;

			if(_assemblyHooked) {
				AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
				_assemblyHooked = false;
			}

			if(IsAvailable)
				Plugin.Log?.Info($"Connected optional SteamMultiplayer bridge ({targetType.FullName})");
			else
				Plugin.Log?.Debug($"Found {targetType.FullName}, but bridge properties were not present");

			return true;
		}

		private static Func<T> CreateStaticGetter<T>(Type type, string name) {
			const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

			var prop = type.GetProperty(name, flags);
			var getter = prop?.GetGetMethod(true);
			if(getter != null && getter.ReturnType == typeof(T) && getter.GetParameters().Length == 0) {
				try {
					return (Func<T>)Delegate.CreateDelegate(typeof(Func<T>), getter);
				} catch {
					return () => (T)getter.Invoke(null, null);
				}
			}

			var field = type.GetField(name, flags);
			if(field != null && field.FieldType == typeof(T))
				return () => (T)field.GetValue(null);

			return null;
		}

		public static bool IsInSteamLobby() {
			if(!_resolved)
				return false;

			var getter = _getIsInSteamLobby;
			if(getter == null)
				return false;

			try {
				return getter();
			} catch {
				return false;
			}
		}

		public static bool IsSteamSpectating() {
			if(!_resolved)
				return false;

			var getter = _getIsSteamSpectating;
			if(getter == null)
				return false;

			try {
				return getter();
			} catch {
				return false;
			}
		}

		public static bool TryGetSpectatorOrigin(out Vector3 pos, out Quaternion rot) {
			if(_resolved) {
				var posGetter = _getSpectatorOriginPos;
				var rotGetter = _getSpectatorOriginRot;
				if(posGetter != null && rotGetter != null) {
					try {
						pos = posGetter();
						rot = rotGetter();

						if(float.IsNaN(pos.x) || float.IsNaN(pos.y) || float.IsNaN(pos.z) ||
							float.IsInfinity(pos.x) || float.IsInfinity(pos.y) || float.IsInfinity(pos.z)) {
							pos = Vector3.zero;
							rot = Quaternion.identity;
							return false;
						}

						if((rot.x == 0f && rot.y == 0f && rot.z == 0f && rot.w == 0f) ||
							float.IsNaN(rot.x) || float.IsNaN(rot.y) || float.IsNaN(rot.z) || float.IsNaN(rot.w)) {
							rot = Quaternion.identity;
						}

						return true;
					} catch { }
				}
			}

			pos = Vector3.zero;
			rot = Quaternion.identity;
			return false;
		}

		public class SteamMultiplayerSource : IMultiplayerSource {
			public bool isInMultiplayer => IsInSteamLobby();

			public bool isSpectating => IsSteamSpectating();

			public bool TryGetSpectatorPose(out Vector3 pos, out Quaternion rot) {
				if(isSpectating && TryGetSpectatorOrigin(out pos, out rot))
					return true;

				pos = Vector3.zero;
				rot = Quaternion.identity;
				return false;
			}
		}
	}
}
