using Camera2.Managers;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Camera2.SDK {
	public interface IMultiplayerSource {
		bool isInMultiplayer { get; }
		bool isSpectating { get; }
		bool TryGetSpectatorPose(out Vector3 pos, out Quaternion rot);
	}

	public static class MultiplayerSources {
		private static readonly object _lock = new object();
		private static readonly HashSet<IMultiplayerSource> _sources = new HashSet<IMultiplayerSource>();
		private static volatile IMultiplayerSource[] _snapshot = Array.Empty<IMultiplayerSource>();

		public static void Register(IMultiplayerSource source) {
			if(source == null)
				return;

			lock(_lock) {
				if(_sources.Add(source))
					RebuildSnapshot();
			}
		}

		public static void Unregister(IMultiplayerSource source) {
			if(source == null)
				return;

			lock(_lock) {
				if(_sources.Remove(source))
					RebuildSnapshot();
			}
		}

		private static void RebuildSnapshot() {
			var arr = new IMultiplayerSource[_sources.Count];
			_sources.CopyTo(arr);
			_snapshot = arr;
		}

		public static bool IsInMultiplayer {
			get {
				var list = _snapshot;
				for(int i = 0; i < list.Length; i++) {
					try {
						if(list[i].isInMultiplayer)
							return true;
					} catch { }
				}
				return false;
			}
		}

		public static bool IsSpectating {
			get {
				var list = _snapshot;
				for(int i = 0; i < list.Length; i++) {
					try {
						if(list[i].isSpectating)
							return true;
					} catch { }
				}
				return false;
			}
		}

		public static bool TryGetSpectatorPose(out Vector3 pos, out Quaternion rot) {
			var list = _snapshot;
			for(int i = 0; i < list.Length; i++) {
				try {
					if(list[i].TryGetSpectatorPose(out pos, out rot))
						return true;
				} catch { }
			}

			pos = Vector3.zero;
			rot = Quaternion.identity;
			return false;
		}

		public static void NotifyStateChanged() {
			try {
				Utils.SteamMultiplayerUtil.EnsureReflected();
				ScenesManager.ActiveSceneChanged();
			} catch(Exception ex) {
				Plugin.Log?.Warn($"MultiplayerSources.NotifyStateChanged failed: {ex.Message}");
			}
		}
	}
}
