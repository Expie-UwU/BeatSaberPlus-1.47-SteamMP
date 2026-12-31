using System;
using System.Reflection;

namespace ChatPlexMod_SteamMultiplayer.Game
{
    /// <summary>
    /// Standalone SongCore SongsLoadedEvent bridge so SteamMP_Multiplayer does not depend
    /// on custom events added to forked ChatPlexSDK_BS builds and works with official BeatSaberPlus 6.5.1+.
    /// </summary>
    internal static class SongsLoadedBridge
    {
        private static readonly object s_Lock = new object();
        private static bool s_Hooked;
        private static event Action s_OnSongsLoaded;

        internal static event Action OnSongsLoaded
        {
            add
            {
                EnsureHooked();
                s_OnSongsLoaded += value;
            }
            remove
            {
                s_OnSongsLoaded -= value;
            }
        }

        internal static void EnsureHooked()
        {
            lock (s_Lock)
            {
                if (s_Hooked)
                    return;

                s_Hooked = true;
            }

            try
            {
                Type l_LoaderType = Type.GetType("SongCore.Loader, SongCore", false);
                if (l_LoaderType == null)
                {
                    foreach (var l_Asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (string.Equals(l_Asm.GetName().Name, "SongCore", StringComparison.OrdinalIgnoreCase))
                        {
                            l_LoaderType = l_Asm.GetType("SongCore.Loader", false);
                            break;
                        }
                    }
                }

                if (l_LoaderType == null)
                    return;

                var l_Event = l_LoaderType.GetEvent("SongsLoadedEvent", BindingFlags.Static | BindingFlags.Public);
                if (l_Event?.EventHandlerType == null)
                    return;

                var l_Invoke = l_Event.EventHandlerType.GetMethod("Invoke");
                var l_Params = l_Invoke?.GetParameters();
                if (l_Params == null || l_Params.Length != 2)
                    return;

                var l_HandlerMethod = typeof(SongsLoadedBridge).GetMethod(
                    nameof(HandleSongCoreLoaded),
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (l_HandlerMethod == null)
                    return;

                var l_ClosedMethod = l_HandlerMethod.MakeGenericMethod(l_Params[0].ParameterType, l_Params[1].ParameterType);
                var l_Delegate = Delegate.CreateDelegate(l_Event.EventHandlerType, l_ClosedMethod);
                l_Event.AddEventHandler(null, l_Delegate);
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[SongsLoadedBridge.EnsureHooked] {l_Ex.Message}");
            }
        }

        private static void HandleSongCoreLoaded<T1, T2>(T1 p_Arg1, T2 p_Arg2)
        {
            NotifySongsLoaded();
        }

        internal static void NotifySongsLoaded()
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                var l_Handlers = s_OnSongsLoaded;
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
                        Logger.Instance?.Warning($"[SongsLoadedBridge.NotifySongsLoaded] {l_Ex.Message}");
                    }
                }
            });
        }
    }
}
