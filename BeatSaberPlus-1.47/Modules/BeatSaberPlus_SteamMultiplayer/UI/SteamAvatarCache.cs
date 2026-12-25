using Steamworks;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Caches Steam friend avatar sprites with vertical flip fix, async load notification, and safe default fallback.
    /// </summary>
    internal static class SteamAvatarCache
    {
        private sealed class Entry
        {
            public Texture2D Texture;
            public Sprite Sprite;
            public int Handle;
        }

        private static readonly Dictionary<ulong, Entry> s_Cache = new Dictionary<ulong, Entry>();
        private static readonly HashSet<ulong> s_Pending = new HashSet<ulong>();
        private static Callback<AvatarImageLoaded_t> s_AvatarLoadedCallback;
        private static bool s_CallbackRegistered;

        private static Texture2D s_FallbackTex;
        private static Sprite s_FallbackSprite;

        internal static event Action<ulong> OnAvatarLoaded;

        internal static Sprite GetFallbackSprite()
        {
            if (s_FallbackSprite != null)
                return s_FallbackSprite;

            const int l_Size = 64;
            var l_Tex = new Texture2D(l_Size, l_Size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            var l_Pixels = new Color32[l_Size * l_Size];
            var l_Bg = new Color32(22, 34, 58, 255);
            var l_Ring = new Color32(56, 189, 248, 235);
            var l_Core = new Color32(115, 165, 225, 255);
            float l_Half = (l_Size - 1) * 0.5f;

            for (int l_Y = 0; l_Y < l_Size; ++l_Y)
            {
                for (int l_X = 0; l_X < l_Size; ++l_X)
                {
                    float l_Dx = l_X - l_Half;
                    float l_Dy = l_Y - l_Half;
                    float l_Dist = Mathf.Sqrt(l_Dx * l_Dx + l_Dy * l_Dy);

                    Color32 l_Col = l_Bg;
                    if (l_Dist >= 27.5f && l_Dist <= 30.5f)
                        l_Col = l_Ring;
                    else if (Mathf.Sqrt(l_Dx * l_Dx + (l_Y - 39f) * (l_Y - 39f)) <= 9.5f)
                        l_Col = l_Core;
                    else if (l_Y >= 10 && l_Y <= 27 && Mathf.Sqrt(l_Dx * l_Dx + (l_Y - 11f) * (l_Y - 11f)) <= 16f)
                        l_Col = l_Core;

                    l_Pixels[l_Y * l_Size + l_X] = l_Col;
                }
            }

            l_Tex.SetPixels32(l_Pixels);
            l_Tex.Apply(false, true);
            s_FallbackTex = l_Tex;
            s_FallbackSprite = Sprite.Create(l_Tex, new Rect(0, 0, l_Size, l_Size), new Vector2(0.5f, 0.5f), 100f);
            return s_FallbackSprite;
        }

        private static void EnsureCallback()
        {
            if (s_CallbackRegistered || !SteamAPI.IsSteamRunning())
                return;

            try
            {
                s_AvatarLoadedCallback = Callback<AvatarImageLoaded_t>.Create(OnSteamAvatarLoaded);
                s_CallbackRegistered = true;
            }
            catch
            {
            }
        }

        private static void OnSteamAvatarLoaded(AvatarImageLoaded_t p_Callback)
        {
            ulong l_Id = p_Callback.m_steamID.m_SteamID;
            int l_Handle = p_Callback.m_iImage;
            if (l_Id == 0 || l_Handle <= 0)
                return;

            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() =>
            {
                s_Pending.Remove(l_Id);
                if (TryBuildFromHandle(l_Id, l_Handle, out _))
                    OnAvatarLoaded?.Invoke(l_Id);
            });
        }

        internal static Sprite GetAvatarSprite(CSteamID p_SteamId)
            => GetAvatarSprite(p_SteamId.m_SteamID);

        internal static Sprite GetAvatarSprite(ulong p_SteamId)
        {
            if (p_SteamId == 0 || !SteamAPI.IsSteamRunning())
                return GetFallbackSprite();

            if (s_Cache.TryGetValue(p_SteamId, out var l_Cached) && l_Cached.Sprite != null)
                return l_Cached.Sprite;

            EnsureCallback();

            try
            {
                int l_Handle = SteamFriends.GetMediumFriendAvatar(new CSteamID(p_SteamId));
                if (l_Handle == -1)
                {
                    s_Pending.Add(p_SteamId);
                    return GetFallbackSprite();
                }

                if (l_Handle > 0 && TryBuildFromHandle(p_SteamId, l_Handle, out var l_Sprite))
                    return l_Sprite;
            }
            catch
            {
            }

            return GetFallbackSprite();
        }

        private static bool TryBuildFromHandle(ulong p_SteamId, int p_Handle, out Sprite p_Sprite)
        {
            p_Sprite = null;
            if (p_Handle <= 0)
                return false;

            if (!SteamUtils.GetImageSize(p_Handle, out uint l_W, out uint l_H) || l_W == 0 || l_H == 0 || l_W > 512 || l_H > 512)
                return false;

            int l_ByteCount = (int)(l_W * l_H * 4);
            var l_Raw = new byte[l_ByteCount];
            if (!SteamUtils.GetImageRGBA(p_Handle, l_Raw, l_ByteCount))
                return false;

            // Flip rows vertically: Steam RGBA buffer is top-down, Unity Texture2D is bottom-up
            int l_RowBytes = (int)(l_W * 4);
            var l_Flipped = new byte[l_ByteCount];
            for (int l_Y = 0; l_Y < (int)l_H; ++l_Y)
            {
                Buffer.BlockCopy(l_Raw, l_Y * l_RowBytes, l_Flipped, ((int)l_H - 1 - l_Y) * l_RowBytes, l_RowBytes);
            }

            if (s_Cache.TryGetValue(p_SteamId, out var l_Old))
            {
                if (l_Old.Sprite != null) UnityEngine.Object.Destroy(l_Old.Sprite);
                if (l_Old.Texture != null) UnityEngine.Object.Destroy(l_Old.Texture);
            }

            var l_Tex = new Texture2D((int)l_W, (int)l_H, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            l_Tex.LoadRawTextureData(l_Flipped);
            l_Tex.Apply(false, true);

            p_Sprite = Sprite.Create(l_Tex, new Rect(0, 0, l_W, l_H), new Vector2(0.5f, 0.5f), 100f);
            s_Cache[p_SteamId] = new Entry
            {
                Texture = l_Tex,
                Sprite = p_Sprite,
                Handle = p_Handle
            };
            return true;
        }

        internal static void Shutdown()
        {
            s_Pending.Clear();
            foreach (var l_Kv in s_Cache)
            {
                if (l_Kv.Value.Sprite != null) UnityEngine.Object.Destroy(l_Kv.Value.Sprite);
                if (l_Kv.Value.Texture != null) UnityEngine.Object.Destroy(l_Kv.Value.Texture);
            }
            s_Cache.Clear();

            if (s_FallbackSprite != null)
            {
                UnityEngine.Object.Destroy(s_FallbackSprite);
                s_FallbackSprite = null;
            }
            if (s_FallbackTex != null)
            {
                UnityEngine.Object.Destroy(s_FallbackTex);
                s_FallbackTex = null;
            }

            s_AvatarLoadedCallback?.Dispose();
            s_AvatarLoadedCallback = null;
            s_CallbackRegistered = false;
        }
    }
}
