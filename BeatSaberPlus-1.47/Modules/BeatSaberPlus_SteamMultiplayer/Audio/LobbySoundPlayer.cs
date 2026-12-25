using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ChatPlexMod_SteamMultiplayer.Network;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.Audio
{
    /// <summary>
    /// Plays hybrid lobby & match-countdown audio cues:
    /// - Countdown ticks (3 -> 2 -> 1): embedded CC0 Chime kalimba note resampled to rising pitches.
    /// - Match launch (GO!): native Beat Saber runtime MultiplayerLobbyGong clip (never bundled), falling back to CC0 Chime.
    /// - Ready click: native Beat Saber BasicUIAudioManager click, falling back to CC0 Chime.
    /// - Cancel / StartRequest / Join / Leave / Chat: embedded CC0 Chime WAV clips (DAJabonite/click-and-chime-free).
    /// </summary>
    internal static class LobbySoundPlayer
    {
        internal const int SampleRate = 44100;

        private const string ResourcePrefix = "BeatSaberPlus_SteamMultiplayer.Resources.Audio.";

        private static GameObject s_AudioHost;
        private static AudioSource s_AudioSource;
        private static BasicUIAudioManager s_UIAudioManager;
        private static AudioClip s_NativeLobbyGongClip;
        private static readonly Dictionary<string, AudioClip> s_ClipCache = new Dictionary<string, AudioClip>();
        private static readonly Dictionary<string, CachedWav> s_WavCache = new Dictionary<string, CachedWav>(StringComparer.OrdinalIgnoreCase);

        private sealed class CachedWav
        {
            public float[] Samples;
            public int SampleRate;
        }

        /// <summary>
        /// Play a lobby sound cue on the Unity main thread.
        /// </summary>
        internal static void Play(ESoundCue p_Cue, int p_CountdownSecond = 0)
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() => PlayOnMainThread(p_Cue, p_CountdownSecond));
        }

        /// <summary>
        /// Destroy all mod-created AudioClips, clear caches, and destroy the persistent AudioSource host GameObject.
        /// Never destroys Beat Saber-owned native clips (e.g., s_NativeLobbyGongClip).
        /// </summary>
        internal static void Shutdown()
        {
            foreach (var l_Kv in s_ClipCache)
            {
                if (l_Kv.Value != null)
                {
                    try { UnityEngine.Object.Destroy(l_Kv.Value); } catch { }
                }
            }
            s_ClipCache.Clear();
            s_WavCache.Clear();

            if (s_AudioHost != null)
            {
                try { UnityEngine.Object.Destroy(s_AudioHost); } catch { }
            }

            s_AudioHost = null;
            s_AudioSource = null;
            s_UIAudioManager = null;
            s_NativeLobbyGongClip = null;
        }

        /// <summary>
        /// Decode a standard RIFF 16-bit PCM WAV byte buffer into normalized mono float samples [-1, 1].
        /// Walks chunks with word-aligned padding so metadata chunks before "data" are skipped safely.
        /// </summary>
        internal static float[] DecodeWav16Mono(byte[] p_Bytes, out int p_SampleRate)
        {
            p_SampleRate = SampleRate;
            if (p_Bytes == null || p_Bytes.Length < 44)
                return null;

            if (p_Bytes[0] != (byte)'R' || p_Bytes[1] != (byte)'I' || p_Bytes[2] != (byte)'F' || p_Bytes[3] != (byte)'F' ||
                p_Bytes[8] != (byte)'W' || p_Bytes[9] != (byte)'A' || p_Bytes[10] != (byte)'V' || p_Bytes[11] != (byte)'E')
                return null;

            short l_AudioFormat = 0;
            short l_Channels = 0;
            short l_BitsPerSample = 0;
            int l_SampleRate = SampleRate;
            int l_DataOffset = -1;
            int l_DataSize = 0;

            int l_Pos = 12;
            while (l_Pos + 8 <= p_Bytes.Length)
            {
                uint l_ChunkSizeU = BitConverter.ToUInt32(p_Bytes, l_Pos + 4);
                if (l_ChunkSizeU > (uint)(p_Bytes.Length - (l_Pos + 8)))
                    break;
                int l_ChunkSize = (int)l_ChunkSizeU;

                bool l_IsFmt = p_Bytes[l_Pos] == (byte)'f' && p_Bytes[l_Pos + 1] == (byte)'m' &&
                               p_Bytes[l_Pos + 2] == (byte)'t' && p_Bytes[l_Pos + 3] == (byte)' ';
                bool l_IsData = p_Bytes[l_Pos] == (byte)'d' && p_Bytes[l_Pos + 1] == (byte)'a' &&
                                p_Bytes[l_Pos + 2] == (byte)'t' && p_Bytes[l_Pos + 3] == (byte)'a';

                if (l_IsFmt && l_ChunkSize >= 16)
                {
                    l_AudioFormat = BitConverter.ToInt16(p_Bytes, l_Pos + 8);
                    l_Channels = BitConverter.ToInt16(p_Bytes, l_Pos + 10);
                    l_SampleRate = BitConverter.ToInt32(p_Bytes, l_Pos + 12);
                    l_BitsPerSample = BitConverter.ToInt16(p_Bytes, l_Pos + 22);
                }
                else if (l_IsData)
                {
                    l_DataOffset = l_Pos + 8;
                    l_DataSize = l_ChunkSize;
                }

                l_Pos += 8 + l_ChunkSize + (l_ChunkSize & 1);
            }

            if (l_AudioFormat != 1 || l_BitsPerSample != 16 || l_Channels <= 0 || l_SampleRate <= 0 || l_DataOffset < 0 || l_DataSize <= 0)
                return null;

            int l_BytesPerFrame = l_Channels * 2;
            int l_Frames = l_DataSize / l_BytesPerFrame;
            if (l_Frames <= 0)
                return null;

            float[] l_Samples = new float[l_Frames];
            if (l_Channels == 1)
            {
                for (int l_I = 0; l_I < l_Frames; ++l_I)
                {
                    short l_Pcm = BitConverter.ToInt16(p_Bytes, l_DataOffset + l_I * 2);
                    l_Samples[l_I] = l_Pcm / 32768f;
                }
            }
            else
            {
                float l_InvCh = 1f / (32768f * l_Channels);
                for (int l_I = 0; l_I < l_Frames; ++l_I)
                {
                    int l_Sum = 0;
                    int l_Base = l_DataOffset + l_I * l_BytesPerFrame;
                    for (int l_C = 0; l_C < l_Channels; ++l_C)
                        l_Sum += BitConverter.ToInt16(p_Bytes, l_Base + l_C * 2);
                    l_Samples[l_I] = l_Sum * l_InvCh;
                }
            }

            p_SampleRate = l_SampleRate;
            return l_Samples;
        }

        /// <summary>
        /// Linear-interpolation pitch resampler so overlapping countdown ticks can play at AudioSource.pitch == 1.0f.
        /// </summary>
        internal static float[] ResamplePcm(float[] p_Source, float p_PitchRatio)
        {
            if (p_Source == null || p_Source.Length <= 1 || p_PitchRatio <= 0f || Math.Abs(p_PitchRatio - 1f) < 1e-4f)
                return p_Source;

            int l_OutLen = Math.Max(1, (int)Math.Floor((p_Source.Length - 1) / p_PitchRatio));
            float[] l_Out = new float[l_OutLen];
            for (int l_I = 0; l_I < l_OutLen; ++l_I)
            {
                double l_SrcPos = l_I * p_PitchRatio;
                int l_Idx0 = (int)Math.Floor(l_SrcPos);
                if (l_Idx0 >= p_Source.Length - 1)
                {
                    l_Out[l_I] = p_Source[p_Source.Length - 1];
                }
                else
                {
                    float l_Frac = (float)(l_SrcPos - l_Idx0);
                    l_Out[l_I] = p_Source[l_Idx0] + (p_Source[l_Idx0 + 1] - p_Source[l_Idx0]) * l_Frac;
                }
            }

            return l_Out;
        }

        /// <summary>
        /// Pure C# fallback PCM tone generator used only if an embedded WAV resource cannot be loaded.
        /// </summary>
        internal static float[] GenerateToneSamples(
            float p_StartFreqHz,
            float p_EndFreqHz,
            int p_DurationMs,
            float p_SubRatio = 0f,
            float p_Harmonic2Ratio = 0.18f,
            float p_Harmonic3Ratio = 0f,
            float p_AttackMs = 6f,
            float p_DecayRate = 5.5f,
            float p_PeakGain = 0.80f,
            int p_SampleRate = SampleRate)
        {
            int l_Rate = Math.Max(8000, p_SampleRate);
            int l_Count = Math.Max(1, (int)Math.Round(l_Rate * (Math.Max(1, p_DurationMs) / 1000.0)));
            float[] l_Samples = new float[l_Count];

            int l_AttackSamples = Math.Max(1, Math.Min(l_Count / 2, (int)Math.Round(l_Rate * (p_AttackMs / 1000.0))));
            int l_FadeOutSamples = Math.Max(1, Math.Min(l_Count / 4, (int)Math.Round(l_Rate * 0.008)));
            double l_Phase = 0.0;
            float l_MaxAbs = 0f;

            for (int l_I = 0; l_I < l_Count; ++l_I)
            {
                float l_TNorm = (float)l_I / (float)Math.Max(1, l_Count - 1);
                float l_Freq = p_StartFreqHz + (p_EndFreqHz - p_StartFreqHz) * l_TNorm;
                l_Phase += (2.0 * Math.PI * l_Freq) / l_Rate;

                double l_Val = Math.Sin(l_Phase);
                if (p_SubRatio > 0f)
                    l_Val += p_SubRatio * Math.Sin(l_Phase * 0.5);
                if (p_Harmonic2Ratio > 0f)
                    l_Val += p_Harmonic2Ratio * Math.Sin(l_Phase * 2.0);
                if (p_Harmonic3Ratio > 0f)
                    l_Val += p_Harmonic3Ratio * Math.Sin(l_Phase * 3.0);

                float l_Env;
                if (l_I < l_AttackSamples)
                    l_Env = 0.5f * (1f - (float)Math.Cos(Math.PI * l_I / l_AttackSamples));
                else
                    l_Env = (float)Math.Exp(-p_DecayRate * (l_I - l_AttackSamples) / (float)Math.Max(1, l_Count - l_AttackSamples));

                int l_TailRemaining = l_Count - 1 - l_I;
                if (l_TailRemaining < l_FadeOutSamples)
                    l_Env *= (float)l_TailRemaining / (float)l_FadeOutSamples;

                float l_Out = (float)(l_Val * l_Env);
                l_Samples[l_I] = l_Out;
                float l_Abs = Math.Abs(l_Out);
                if (l_Abs > l_MaxAbs)
                    l_MaxAbs = l_Abs;
            }

            float l_TargetPeak = Math.Min(0.85f, Math.Max(0.05f, p_PeakGain));
            if (l_MaxAbs > 1e-6f)
            {
                float l_Scale = l_TargetPeak / l_MaxAbs;
                for (int l_I = 0; l_I < l_Count; ++l_I)
                    l_Samples[l_I] *= l_Scale;
            }

            return l_Samples;
        }

        private static float[] LoadEmbeddedWav(string p_FileName, out int p_SampleRate)
        {
            p_SampleRate = SampleRate;
            if (s_WavCache.TryGetValue(p_FileName, out var l_Cached))
            {
                p_SampleRate = l_Cached.SampleRate;
                return l_Cached.Samples;
            }

            try
            {
                var l_Asm = typeof(LobbySoundPlayer).Assembly;
                var l_FullName = ResourcePrefix + p_FileName;
                Stream l_Stream = l_Asm.GetManifestResourceStream(l_FullName);
                if (l_Stream == null)
                {
                    var l_FallbackName = l_Asm.GetManifestResourceNames()
                        .FirstOrDefault(n => n.EndsWith("." + p_FileName, StringComparison.OrdinalIgnoreCase));
                    if (l_FallbackName != null)
                        l_Stream = l_Asm.GetManifestResourceStream(l_FallbackName);
                }

                if (l_Stream == null)
                    return null;

                byte[] l_Bytes;
                using (l_Stream)
                using (var l_Ms = new MemoryStream())
                {
                    l_Stream.CopyTo(l_Ms);
                    l_Bytes = l_Ms.ToArray();
                }

                var l_Samples = DecodeWav16Mono(l_Bytes, out var l_Rate);
                if (l_Samples != null && l_Samples.Length > 0)
                {
                    s_WavCache[p_FileName] = new CachedWav { Samples = l_Samples, SampleRate = l_Rate };
                    p_SampleRate = l_Rate;
                    return l_Samples;
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[LobbySoundPlayer] Failed to decode embedded WAV '{p_FileName}': {l_Ex.Message}");
            }

            return null;
        }

        /// <summary>
        /// Build PCM samples for any supported sound cue (signature preserved for unit tests).
        /// </summary>
        internal static float[] BuildCueSamples(ESoundCue p_Cue, int p_CountdownSecond, out string p_Key, out float p_Volume)
        {
            return BuildCueSamples(p_Cue, p_CountdownSecond, out p_Key, out p_Volume, out _);
        }

        /// <summary>
        /// Build PCM samples and sample rate for any supported sound cue using embedded CC0 Chime WAVs (with synth fallback).
        /// </summary>
        internal static float[] BuildCueSamples(ESoundCue p_Cue, int p_CountdownSecond, out string p_Key, out float p_Volume, out int p_SampleRate)
        {
            p_SampleRate = SampleRate;
            switch (p_Cue)
            {
                case ESoundCue.CountdownTick:
                    {
                        float l_Pitch;
                        float l_FallbackFreq;
                        int l_FallbackDur;
                        if (p_CountdownSecond <= 1)
                        {
                            p_Key = "countdown_1";
                            p_Volume = 0.86f;
                            l_Pitch = 1.12f;
                            l_FallbackFreq = 783.99f;
                            l_FallbackDur = 195;
                        }
                        else if (p_CountdownSecond == 2)
                        {
                            p_Key = "countdown_2";
                            p_Volume = 0.78f;
                            l_Pitch = 1.00f;
                            l_FallbackFreq = 659.25f;
                            l_FallbackDur = 175;
                        }
                        else if (p_CountdownSecond == 3)
                        {
                            p_Key = "countdown_3";
                            p_Volume = 0.72f;
                            l_Pitch = 0.89f;
                            l_FallbackFreq = 587.33f;
                            l_FallbackDur = 175;
                        }
                        else
                        {
                            p_Key = "countdown_high";
                            p_Volume = 0.58f;
                            l_Pitch = 0.80f;
                            l_FallbackFreq = 440.00f;
                            l_FallbackDur = 145;
                        }

                        var l_TickWav = LoadEmbeddedWav("chime_tick.wav", out p_SampleRate);
                        if (l_TickWav != null)
                            return ResamplePcm(l_TickWav, l_Pitch);

                        return GenerateToneSamples(l_FallbackFreq, l_FallbackFreq, l_FallbackDur, p_SubRatio: 0.20f, p_Harmonic2Ratio: 0.16f, p_AttackMs: 5f, p_DecayRate: 5.2f, p_PeakGain: 0.80f);
                    }

                case ESoundCue.CountdownGo:
                    {
                        p_Key = "countdown_go";
                        p_Volume = 0.88f;
                        var l_GoWav = LoadEmbeddedWav("chime_go.wav", out p_SampleRate);
                        if (l_GoWav != null)
                            return l_GoWav;
                        return GenerateToneSamples(587.33f, 880.00f, 380, p_SubRatio: 0.15f, p_Harmonic2Ratio: 0.12f, p_AttackMs: 6f, p_DecayRate: 4.2f, p_PeakGain: 0.82f);
                    }

                case ESoundCue.CountdownCancel:
                    {
                        p_Key = "countdown_cancel";
                        p_Volume = 0.70f;
                        var l_CancelWav = LoadEmbeddedWav("chime_cancel.wav", out p_SampleRate);
                        if (l_CancelWav != null)
                            return l_CancelWav;
                        return GenerateToneSamples(523.25f, 330.00f, 180, p_SubRatio: 0.15f, p_Harmonic2Ratio: 0.10f, p_AttackMs: 5f, p_DecayRate: 5.5f, p_PeakGain: 0.75f);
                    }

                case ESoundCue.StartRequest:
                    {
                        p_Key = "start_request";
                        p_Volume = 0.78f;
                        var l_ReqWav = LoadEmbeddedWav("chime_start_req.wav", out p_SampleRate);
                        if (l_ReqWav != null)
                            return l_ReqWav;
                        return GenerateToneSamples(783.99f, 1046.50f, 210, p_SubRatio: 0f, p_Harmonic2Ratio: 0.16f, p_AttackMs: 5f, p_DecayRate: 5.0f, p_PeakGain: 0.80f);
                    }

                case ESoundCue.PlayerJoined:
                    {
                        p_Key = "player_joined";
                        p_Volume = 0.65f;
                        var l_JoinWav = LoadEmbeddedWav("chime_join.wav", out p_SampleRate);
                        if (l_JoinWav != null)
                            return l_JoinWav;
                        return GenerateToneSamples(523.25f, 659.25f, 170, p_SubRatio: 0f, p_Harmonic2Ratio: 0.14f, p_AttackMs: 6f, p_DecayRate: 5.2f, p_PeakGain: 0.75f);
                    }

                case ESoundCue.PlayerLeft:
                    {
                        p_Key = "player_left";
                        p_Volume = 0.62f;
                        var l_LeaveWav = LoadEmbeddedWav("chime_leave.wav", out p_SampleRate);
                        if (l_LeaveWav != null)
                            return l_LeaveWav;
                        return GenerateToneSamples(523.25f, 392.00f, 170, p_SubRatio: 0f, p_Harmonic2Ratio: 0.12f, p_AttackMs: 6f, p_DecayRate: 5.5f, p_PeakGain: 0.70f);
                    }

                case ESoundCue.ChatMessage:
                    {
                        p_Key = "chat_message";
                        p_Volume = 0.56f;
                        var l_ChatWav = LoadEmbeddedWav("chime_chat.wav", out p_SampleRate);
                        if (l_ChatWav != null)
                            return l_ChatWav;
                        return GenerateToneSamples(880.00f, 920.00f, 70, p_SubRatio: 0f, p_Harmonic2Ratio: 0.10f, p_AttackMs: 4f, p_DecayRate: 7.5f, p_PeakGain: 0.65f);
                    }

                case ESoundCue.ReadyChanged:
                default:
                    {
                        p_Key = "ready_changed";
                        p_Volume = 0.62f;
                        var l_ReadyWav = LoadEmbeddedWav("chime_ready.wav", out p_SampleRate);
                        if (l_ReadyWav != null)
                            return l_ReadyWav;
                        return GenerateToneSamples(660.00f, 880.00f, 85, p_SubRatio: 0f, p_Harmonic2Ratio: 0.12f, p_AttackMs: 4f, p_DecayRate: 7.0f, p_PeakGain: 0.70f);
                    }
            }
        }

        private static AudioClip TryFindNativeLobbyGong()
        {
            if (s_NativeLobbyGongClip != null && s_NativeLobbyGongClip)
                return s_NativeLobbyGongClip;

            try
            {
                var l_Controllers = Resources.FindObjectsOfTypeAll<CountdownController>();
                if (l_Controllers != null && l_Controllers.Length > 0)
                {
                    var l_Field = typeof(CountdownController).GetField("_audioSource", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    if (l_Field != null)
                    {
                        for (int l_I = 0; l_I < l_Controllers.Length; ++l_I)
                        {
                            var l_Ctrl = l_Controllers[l_I];
                            if (l_Ctrl == null)
                                continue;
                            var l_Src = l_Field.GetValue(l_Ctrl) as AudioSource;
                            if (l_Src != null && l_Src.clip != null)
                            {
                                s_NativeLobbyGongClip = l_Src.clip;
                                return s_NativeLobbyGongClip;
                            }
                        }
                    }
                }

                var l_Clips = Resources.FindObjectsOfTypeAll<AudioClip>();
                if (l_Clips != null)
                {
                    for (int l_I = 0; l_I < l_Clips.Length; ++l_I)
                    {
                        var l_C = l_Clips[l_I];
                        if (l_C != null && string.Equals(l_C.name, "MultiplayerLobbyGong", StringComparison.OrdinalIgnoreCase))
                        {
                            s_NativeLobbyGongClip = l_C;
                            return s_NativeLobbyGongClip;
                        }
                    }
                }
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[LobbySoundPlayer] Failed to resolve native MultiplayerLobbyGong: {l_Ex.Message}");
            }

            return null;
        }

        private static void EnsureAudioSource()
        {
            if (s_AudioSource != null && s_AudioSource)
                return;

            s_AudioHost = new GameObject("SteamMP_Audio");
            UnityEngine.Object.DontDestroyOnLoad(s_AudioHost);

            s_AudioSource = s_AudioHost.AddComponent<AudioSource>();
            s_AudioSource.playOnAwake = false;
            s_AudioSource.spatialBlend = 0f;
            s_AudioSource.bypassEffects = true;
            s_AudioSource.bypassListenerEffects = true;
            s_AudioSource.bypassReverbZones = true;
            s_AudioSource.ignoreListenerPause = true;
            s_AudioSource.volume = 1f;
        }

        private static AudioClip GetOrCreateClip(ESoundCue p_Cue, int p_CountdownSecond, out string p_Key, out float p_Volume)
        {
            var l_Samples = BuildCueSamples(p_Cue, p_CountdownSecond, out p_Key, out p_Volume, out var l_SampleRate);
            if (s_ClipCache.TryGetValue(p_Key, out var l_Existing) && l_Existing != null)
                return l_Existing;

            var l_Clip = AudioClip.Create($"SteamMP_{p_Key}", l_Samples.Length, 1, l_SampleRate > 0 ? l_SampleRate : SampleRate, false);
            l_Clip.SetData(l_Samples, 0);
            s_ClipCache[p_Key] = l_Clip;
            return l_Clip;
        }

        private static void PlayOnMainThread(ESoundCue p_Cue, int p_CountdownSecond)
        {
            try
            {
                if (p_Cue == ESoundCue.ReadyChanged)
                {
                    if (s_UIAudioManager == null || !s_UIAudioManager)
                        s_UIAudioManager = Resources.FindObjectsOfTypeAll<BasicUIAudioManager>().FirstOrDefault();

                    if (s_UIAudioManager != null && s_UIAudioManager)
                    {
                        s_UIAudioManager.HandleButtonClickEvent();
                        return;
                    }
                }

                EnsureAudioSource();

                if (p_Cue == ESoundCue.CountdownGo)
                {
                    var l_Gong = TryFindNativeLobbyGong();
                    if (l_Gong != null && s_AudioSource != null)
                    {
                        s_AudioSource.PlayOneShot(l_Gong, 0.85f);
                        return;
                    }
                }

                var l_Clip = GetOrCreateClip(p_Cue, p_CountdownSecond, out _, out var l_Volume);
                if (l_Clip != null && s_AudioSource != null)
                    s_AudioSource.PlayOneShot(l_Clip, l_Volume);
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Warning($"[LobbySoundPlayer] Failed to play cue {p_Cue} ({p_CountdownSecond}): {l_Ex.Message}");
            }
        }
    }
}
