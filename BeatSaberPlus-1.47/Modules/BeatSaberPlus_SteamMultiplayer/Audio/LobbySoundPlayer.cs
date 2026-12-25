using System;
using System.Collections.Generic;
using System.Linq;
using ChatPlexMod_SteamMultiplayer.Network;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.Audio
{
    /// <summary>
    /// Synthesizes and plays BeatSaberPlus-style 2D UI & match-countdown sound cues.
    /// Zero external audio asset dependencies; all clips are lazily cached and destroyed on shutdown.
    /// </summary>
    internal static class LobbySoundPlayer
    {
        internal const int SampleRate = 44100;

        private static GameObject s_AudioHost;
        private static AudioSource s_AudioSource;
        private static BasicUIAudioManager s_UIAudioManager;
        private static readonly Dictionary<string, AudioClip> s_ClipCache = new Dictionary<string, AudioClip>();

        /// <summary>
        /// Play a lobby sound cue on the Unity main thread.
        /// </summary>
        internal static void Play(ESoundCue p_Cue, int p_CountdownSecond = 0)
        {
            CP_SDK.Unity.MTMainThreadInvoker.Enqueue(() => PlayOnMainThread(p_Cue, p_CountdownSecond));
        }

        /// <summary>
        /// Destroy all cached AudioClips and the persistent AudioSource host GameObject.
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

            if (s_AudioHost != null)
            {
                try { UnityEngine.Object.Destroy(s_AudioHost); } catch { }
            }

            s_AudioHost = null;
            s_AudioSource = null;
            s_UIAudioManager = null;
        }

        /// <summary>
        /// Pure C# PCM sample generator exposed for headless unit testing.
        /// Generates mono float samples in [-1, 1] with cosine attack, soft harmonics, and exponential release.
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

                // Smooth cosine attack + exponential release + tiny tail fade to eliminate clicks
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

        /// <summary>
        /// Concatenate multiple tone segments sequentially into a single normalized clip buffer.
        /// </summary>
        internal static float[] ConcatSamples(params float[][] p_Segments)
        {
            int l_Total = 0;
            for (int l_I = 0; l_I < p_Segments.Length; ++l_I)
            {
                if (p_Segments[l_I] != null)
                    l_Total += p_Segments[l_I].Length;
            }

            float[] l_Result = new float[Math.Max(1, l_Total)];
            int l_Offset = 0;
            for (int l_I = 0; l_I < p_Segments.Length; ++l_I)
            {
                var l_Seg = p_Segments[l_I];
                if (l_Seg == null || l_Seg.Length == 0)
                    continue;
                Array.Copy(l_Seg, 0, l_Result, l_Offset, l_Seg.Length);
                l_Offset += l_Seg.Length;
            }
            return l_Result;
        }

        /// <summary>
        /// Mix multiple equal-or-different-length buffers additively with peak limiting (<= 0.85f).
        /// </summary>
        internal static float[] MixSamples(float p_PeakGain, params float[][] p_Layers)
        {
            int l_MaxLen = 1;
            for (int l_I = 0; l_I < p_Layers.Length; ++l_I)
            {
                if (p_Layers[l_I] != null && p_Layers[l_I].Length > l_MaxLen)
                    l_MaxLen = p_Layers[l_I].Length;
            }

            float[] l_Out = new float[l_MaxLen];
            float l_MaxAbs = 0f;
            for (int l_I = 0; l_I < p_Layers.Length; ++l_I)
            {
                var l_Layer = p_Layers[l_I];
                if (l_Layer == null)
                    continue;
                for (int l_S = 0; l_S < l_Layer.Length; ++l_S)
                    l_Out[l_S] += l_Layer[l_S];
            }

            for (int l_S = 0; l_S < l_MaxLen; ++l_S)
            {
                float l_Abs = Math.Abs(l_Out[l_S]);
                if (l_Abs > l_MaxAbs)
                    l_MaxAbs = l_Abs;
            }

            float l_TargetPeak = Math.Min(0.85f, Math.Max(0.05f, p_PeakGain));
            if (l_MaxAbs > 1e-6f)
            {
                float l_Scale = l_TargetPeak / l_MaxAbs;
                for (int l_S = 0; l_S < l_MaxLen; ++l_S)
                    l_Out[l_S] *= l_Scale;
            }

            return l_Out;
        }

        /// <summary>
        /// Build PCM samples for any supported sound cue. Useful for both Unity AudioClip creation and unit tests.
        /// </summary>
        internal static float[] BuildCueSamples(ESoundCue p_Cue, int p_CountdownSecond, out string p_Key, out float p_Volume)
        {
            switch (p_Cue)
            {
                case ESoundCue.CountdownTick:
                    if (p_CountdownSecond <= 1)
                    {
                        p_Key = "countdown_1";
                        p_Volume = 0.72f;
                        return GenerateToneSamples(783.99f, 783.99f, 195, p_SubRatio: 0.25f, p_Harmonic2Ratio: 0.20f, p_AttackMs: 5f, p_DecayRate: 4.8f, p_PeakGain: 0.85f);
                    }
                    if (p_CountdownSecond == 2)
                    {
                        p_Key = "countdown_2";
                        p_Volume = 0.68f;
                        return GenerateToneSamples(659.25f, 659.25f, 175, p_SubRatio: 0.25f, p_Harmonic2Ratio: 0.18f, p_AttackMs: 5f, p_DecayRate: 5.2f, p_PeakGain: 0.82f);
                    }
                    if (p_CountdownSecond == 3)
                    {
                        p_Key = "countdown_3";
                        p_Volume = 0.65f;
                        return GenerateToneSamples(587.33f, 587.33f, 175, p_SubRatio: 0.25f, p_Harmonic2Ratio: 0.18f, p_AttackMs: 5f, p_DecayRate: 5.2f, p_PeakGain: 0.80f);
                    }
                    p_Key = "countdown_high";
                    p_Volume = 0.55f;
                    return GenerateToneSamples(440.00f, 440.00f, 145, p_SubRatio: 0.20f, p_Harmonic2Ratio: 0.14f, p_AttackMs: 6f, p_DecayRate: 5.8f, p_PeakGain: 0.75f);

                case ESoundCue.CountdownGo:
                    {
                        p_Key = "countdown_go";
                        p_Volume = 0.78f;
                        var l_D5 = GenerateToneSamples(560.00f, 587.33f, 380, p_SubRatio: 0.18f, p_Harmonic2Ratio: 0.12f, p_AttackMs: 6f, p_DecayRate: 4.2f, p_PeakGain: 0.80f);
                        var l_A5 = GenerateToneSamples(850.00f, 880.00f, 380, p_SubRatio: 0f, p_Harmonic2Ratio: 0.10f, p_AttackMs: 8f, p_DecayRate: 4.5f, p_PeakGain: 0.65f);
                        var l_D6 = GenerateToneSamples(1140.00f, 1174.66f, 380, p_SubRatio: 0f, p_Harmonic2Ratio: 0.08f, p_AttackMs: 10f, p_DecayRate: 5.2f, p_PeakGain: 0.45f);
                        return MixSamples(0.85f, l_D5, l_A5, l_D6);
                    }

                case ESoundCue.CountdownCancel:
                    {
                        p_Key = "countdown_cancel";
                        p_Volume = 0.55f;
                        var l_A = GenerateToneSamples(523.25f, 523.25f, 85, p_SubRatio: 0.15f, p_Harmonic2Ratio: 0.12f, p_AttackMs: 5f, p_DecayRate: 6.0f, p_PeakGain: 0.75f);
                        var l_B = GenerateToneSamples(349.23f, 330.00f, 95, p_SubRatio: 0.15f, p_Harmonic2Ratio: 0.10f, p_AttackMs: 5f, p_DecayRate: 5.5f, p_PeakGain: 0.70f);
                        return ConcatSamples(l_A, l_B);
                    }

                case ESoundCue.StartRequest:
                    {
                        p_Key = "start_request";
                        p_Volume = 0.60f;
                        var l_A = GenerateToneSamples(783.99f, 783.99f, 90, p_SubRatio: 0f, p_Harmonic2Ratio: 0.16f, p_AttackMs: 5f, p_DecayRate: 6.0f, p_PeakGain: 0.75f);
                        var l_B = GenerateToneSamples(1046.50f, 1046.50f, 120, p_SubRatio: 0f, p_Harmonic2Ratio: 0.16f, p_AttackMs: 5f, p_DecayRate: 5.0f, p_PeakGain: 0.80f);
                        return ConcatSamples(l_A, l_B);
                    }

                case ESoundCue.PlayerJoined:
                    {
                        p_Key = "player_joined";
                        p_Volume = 0.48f;
                        var l_A = GenerateToneSamples(523.25f, 523.25f, 75, p_SubRatio: 0f, p_Harmonic2Ratio: 0.14f, p_AttackMs: 6f, p_DecayRate: 6.0f, p_PeakGain: 0.70f);
                        var l_B = GenerateToneSamples(659.25f, 659.25f, 95, p_SubRatio: 0f, p_Harmonic2Ratio: 0.14f, p_AttackMs: 6f, p_DecayRate: 5.2f, p_PeakGain: 0.75f);
                        return ConcatSamples(l_A, l_B);
                    }

                case ESoundCue.PlayerLeft:
                    {
                        p_Key = "player_left";
                        p_Volume = 0.45f;
                        var l_A = GenerateToneSamples(523.25f, 523.25f, 75, p_SubRatio: 0f, p_Harmonic2Ratio: 0.12f, p_AttackMs: 6f, p_DecayRate: 6.0f, p_PeakGain: 0.70f);
                        var l_B = GenerateToneSamples(392.00f, 392.00f, 95, p_SubRatio: 0f, p_Harmonic2Ratio: 0.10f, p_AttackMs: 6f, p_DecayRate: 5.5f, p_PeakGain: 0.68f);
                        return ConcatSamples(l_A, l_B);
                    }

                case ESoundCue.ChatMessage:
                    p_Key = "chat_message";
                    p_Volume = 0.38f;
                    return GenerateToneSamples(880.00f, 920.00f, 70, p_SubRatio: 0f, p_Harmonic2Ratio: 0.10f, p_AttackMs: 4f, p_DecayRate: 7.5f, p_PeakGain: 0.65f);

                case ESoundCue.ReadyChanged:
                default:
                    p_Key = "ready_changed";
                    p_Volume = 0.45f;
                    return GenerateToneSamples(660.00f, 880.00f, 85, p_SubRatio: 0f, p_Harmonic2Ratio: 0.12f, p_AttackMs: 4f, p_DecayRate: 7.0f, p_PeakGain: 0.70f);
            }
        }

        private static void EnsureAudioSource()
        {
            if (s_AudioSource != null && s_AudioSource)
                return;

            s_AudioHost = new GameObject("BeatSaberPlus_SteamMP_Audio");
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
            var l_Samples = BuildCueSamples(p_Cue, p_CountdownSecond, out p_Key, out p_Volume);
            if (s_ClipCache.TryGetValue(p_Key, out var l_Existing) && l_Existing != null)
                return l_Existing;

            var l_Clip = AudioClip.Create($"SteamMP_{p_Key}", l_Samples.Length, 1, SampleRate, false);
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
