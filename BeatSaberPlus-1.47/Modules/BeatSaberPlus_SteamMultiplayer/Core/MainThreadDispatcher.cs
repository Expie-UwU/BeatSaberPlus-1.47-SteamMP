using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.Core
{
    /// <summary>
    /// Thread-safe Unity main-thread action dispatcher and coroutine host.
    /// </summary>
    internal sealed class MainThreadDispatcher : MonoBehaviour
    {
        private static readonly object s_Lock = new object();
        private static readonly Queue<Action> s_Queue = new Queue<Action>(64);
        private static MainThreadDispatcher s_Instance;
        private static int s_MainThreadId = -1;

        internal static bool IsMainThread
            => s_MainThreadId != -1 && Thread.CurrentThread.ManagedThreadId == s_MainThreadId;

        internal static void EnsureInitialized()
        {
            if (s_Instance != null && s_Instance)
                return;

            s_MainThreadId = Thread.CurrentThread.ManagedThreadId;

            var l_Go = new GameObject("SteamMP_MainThreadDispatcher");
            DontDestroyOnLoad(l_Go);
            s_Instance = l_Go.AddComponent<MainThreadDispatcher>();
        }

        internal static void Shutdown()
        {
            lock (s_Lock)
                s_Queue.Clear();

            if (s_Instance != null)
            {
                try { s_Instance.StopAllCoroutines(); } catch { }
                if (s_Instance.gameObject != null)
                    Destroy(s_Instance.gameObject);
                s_Instance = null;
            }
        }

        internal static void Enqueue(Action p_Action)
        {
            if (p_Action == null)
                return;

            lock (s_Lock)
                s_Queue.Enqueue(p_Action);
        }

        internal static Coroutine StartCoroutineSafe(IEnumerator p_Routine)
        {
            if (p_Routine == null)
                return null;

            if (s_Instance == null || !s_Instance)
            {
                if (IsMainThread)
                    EnsureInitialized();
                else
                {
                    Enqueue(() => StartCoroutineSafe(p_Routine));
                    return null;
                }
            }

            return s_Instance != null && s_Instance ? s_Instance.StartCoroutine(p_Routine) : null;
        }

        internal static void StopCoroutineSafe(Coroutine p_Coroutine)
        {
            if (p_Coroutine == null || s_Instance == null || !s_Instance)
                return;

            if (IsMainThread)
            {
                try { s_Instance.StopCoroutine(p_Coroutine); } catch { }
            }
            else
            {
                Enqueue(() =>
                {
                    if (s_Instance != null && s_Instance)
                    {
                        try { s_Instance.StopCoroutine(p_Coroutine); } catch { }
                    }
                });
            }
        }

        private void Awake()
        {
            s_MainThreadId = Thread.CurrentThread.ManagedThreadId;
        }

        private void Update()
        {
            int l_Budget = 128;
            while (l_Budget-- > 0)
            {
                Action l_Action;
                lock (s_Lock)
                {
                    if (s_Queue.Count == 0)
                        break;
                    l_Action = s_Queue.Dequeue();
                }

                try
                {
                    l_Action();
                }
                catch (Exception l_Ex)
                {
                    Logger.Instance?.Error("[MainThreadDispatcher] Dispatched action threw exception:");
                    Logger.Instance?.Error(l_Ex);
                }
            }
        }
    }
}
