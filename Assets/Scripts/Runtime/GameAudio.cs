using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TowerDefense.Runtime
{
    /// <summary>
    /// Lightweight procedural audio manager with Duolingo-style pitch progression and osu!lazer-style
    /// crisp UI feedback. Uses synthesized clips by default (with optional Resources/Audio overrides)
    /// and rate-limits combat sounds so huge hordes stay clean and punchy.
    /// </summary>
    public sealed class GameAudio : MonoBehaviour
    {
        private const int SampleRate = 22050;
        private const string MutePrefKey = "game_audio_muted";
        private const string MasterVolumePrefKey = "game_audio_master_volume";
        private const string MutedKeyPrefPrefix = "game_audio_muted_key_";
        private static bool masterVolumeLoaded;
        private static float masterVolume = 1f;
        private static readonly Dictionary<string, bool> mutedKeyCache = new();

        public readonly struct AudioGroupSpec
        {
            public readonly string Label;
            public readonly string[] Keys;

            public AudioGroupSpec(string label, params string[] keys)
            {
                Label = label;
                Keys = keys;
            }
        }

        public static readonly AudioGroupSpec[] DevAudioGroups =
        {
            new AudioGroupSpec("SLING HIT", "sling_hit"),
            new AudioGroupSpec("SPEAR THROW", "spear_throw"),
            new AudioGroupSpec("SPEAR HIT", "spear_hit", "spear_special"),
            new AudioGroupSpec("CAVEMAN HIT", "caveman_hit"),
            new AudioGroupSpec("MAMMOTH", "mammoth_charge"),
            new AudioGroupSpec("ROCK QUAKE", "rock_quake"),
            new AudioGroupSpec("SHAMAN HEAL", "shaman_heal"),
            new AudioGroupSpec("LIFE LOST", "life_lost"),
            new AudioGroupSpec("UI CLICKS", "hover", "click", "panel_open", "panel_close", "error"),
            new AudioGroupSpec("UPGRADES", "upgrade_step", "upgrade_max", "upgrade_refund", "branch_unlock", "branch_max"),
            new AudioGroupSpec("BATTLE / WIN", "battle_start", "victory", "defeat")
        };

        private static GameAudio instance;
        private static bool mutedLoaded;
        private static bool muted;

        private AudioSource uiSource;
        private AudioSource combatSource;
        private readonly Dictionary<string, AudioClip> clips = new();
        private readonly Dictionary<string, float[]> clipSamples = new();
        private readonly Dictionary<string, float> lastPlayedAt = new();

        private struct RecordedEvent
        {
            public float Time;
            public string Key;
            public float Volume;
            public float Pitch;
        }

        private static bool recording;
        private static float recordingTime;
        private static readonly List<RecordedEvent> recordedEvents = new();
        private static float[] lastCreatedSamples;

        // Pentatonic scale semitone offsets for pleasant escalating pitch progression.
        private static readonly int[] PentatonicSemitones = { 0, 2, 4, 7, 9, 12, 14, 16, 19 };

        public static bool Muted
        {
            get
            {
                if (!mutedLoaded)
                {
                    mutedLoaded = true;
                    try
                    {
                        muted = PlayerPrefs.GetInt(MutePrefKey, 0) != 0;
                    }
                    catch (Exception)
                    {
                        muted = false;
                    }
                }

                return muted;
            }
            set
            {
                mutedLoaded = true;
                muted = value;
                try
                {
                    PlayerPrefs.SetInt(MutePrefKey, value ? 1 : 0);
                    PlayerPrefs.Save();
                }
                catch (Exception)
                {
                }
            }
        }

        public static float MasterVolume
        {
            get
            {
                if (!masterVolumeLoaded)
                {
                    masterVolumeLoaded = true;
                    try
                    {
                        masterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(MasterVolumePrefKey, 1f));
                    }
                    catch (Exception)
                    {
                        masterVolume = 1f;
                    }
                }

                return masterVolume;
            }
            set
            {
                masterVolumeLoaded = true;
                masterVolume = Mathf.Clamp01(value);
                try
                {
                    PlayerPrefs.SetFloat(MasterVolumePrefKey, masterVolume);
                    PlayerPrefs.Save();
                }
                catch (Exception)
                {
                }
            }
        }

        public static bool IsKeyMuted(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            if (mutedKeyCache.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var isMuted = false;
            try
            {
                isMuted = PlayerPrefs.GetInt(MutedKeyPrefPrefix + key, 0) != 0;
            }
            catch (Exception)
            {
            }

            mutedKeyCache[key] = isMuted;
            return isMuted;
        }

        public static void SetKeyMuted(string key, bool isMuted)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            mutedKeyCache[key] = isMuted;
            try
            {
                PlayerPrefs.SetInt(MutedKeyPrefPrefix + key, isMuted ? 1 : 0);
                PlayerPrefs.Save();
            }
            catch (Exception)
            {
            }
        }

        public static bool IsGroupMuted(AudioGroupSpec group)
        {
            if (group.Keys == null || group.Keys.Length == 0)
            {
                return false;
            }

            for (var i = 0; i < group.Keys.Length; i++)
            {
                if (!IsKeyMuted(group.Keys[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public static void ToggleGroupMuted(AudioGroupSpec group)
        {
            if (group.Keys == null || group.Keys.Length == 0)
            {
                return;
            }

            var targetMuted = !IsGroupMuted(group);
            for (var i = 0; i < group.Keys.Length; i++)
            {
                SetKeyMuted(group.Keys[i], targetMuted);
            }
        }

        private static bool CanPlay()
        {
            if (Muted || MasterVolume <= 0.0001f || EffectsQuality.SkipAnimations)
            {
                return false;
            }

            if (Application.isBatchMode && !recording)
            {
                return false;
            }

            EnsureInstance();
            return instance != null && instance.uiSource != null;
        }

        private static void EnsureInstance()
        {
            if (instance != null)
            {
                return;
            }

            if (Application.isBatchMode && !recording)
            {
                return;
            }

            var go = new GameObject("GameAudio");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<GameAudio>();
            instance.Initialize();
        }

        public static void StartRecording()
        {
            recording = true;
            recordingTime = 0f;
            recordedEvents.Clear();
            EnsureInstance();
            instance?.lastPlayedAt.Clear();
        }

        public static void SetRecordingTime(float seconds)
        {
            recordingTime = Mathf.Max(0f, seconds);
        }

        public static void StopAndWriteWav(string wavPath, float durationSeconds)
        {
            recording = false;
            var totalSamples = Mathf.Max(SampleRate / 2, Mathf.CeilToInt(durationSeconds * SampleRate));
            var mix = new float[totalSamples];

            if (instance != null)
            {
                for (var e = 0; e < recordedEvents.Count; e++)
                {
                    var ev = recordedEvents[e];
                    if (!instance.clipSamples.TryGetValue(ev.Key, out var src) || src == null || src.Length == 0)
                    {
                        continue;
                    }

                    var startIdx = Mathf.Max(0, Mathf.RoundToInt(ev.Time * SampleRate));
                    var step = Mathf.Clamp(ev.Pitch, 0.5f, 2.2f);
                    var pos = 0f;
                    var outIdx = startIdx;
                    while (outIdx < totalSamples && pos < src.Length - 1)
                    {
                        var i0 = (int)pos;
                        var frac = pos - i0;
                        var sample = src[i0] + (src[i0 + 1] - src[i0]) * frac;
                        mix[outIdx] += sample * ev.Volume;
                        pos += step;
                        outIdx++;
                    }
                }
            }

            WriteWav16(wavPath, mix, SampleRate);
            recordedEvents.Clear();
        }

        private static void WriteWav16(string path, float[] samples, int sampleRate)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var bw = new BinaryWriter(fs);
            var dataBytes = samples.Length * 2;
            bw.Write(new[] { 'R', 'I', 'F', 'F' });
            bw.Write(36 + dataBytes);
            bw.Write(new[] { 'W', 'A', 'V', 'E' });
            bw.Write(new[] { 'f', 'm', 't', ' ' });
            bw.Write(16);
            bw.Write((short)1); // PCM
            bw.Write((short)1); // mono
            bw.Write(sampleRate);
            bw.Write(sampleRate * 2);
            bw.Write((short)2);
            bw.Write((short)16);
            bw.Write(new[] { 'd', 'a', 't', 'a' });
            bw.Write(dataBytes);
            for (var i = 0; i < samples.Length; i++)
            {
                // Soft limiter so overlapping bursts stay clean and punchy.
                var v = (float)Math.Tanh(samples[i] * 0.95);
                bw.Write((short)Mathf.Clamp(Mathf.RoundToInt(v * 32767f), -32768, 32767));
            }
        }

        private void Initialize()
        {
            EnsureListener();

            uiSource = gameObject.AddComponent<AudioSource>();
            uiSource.playOnAwake = false;
            uiSource.spatialBlend = 0f;
            uiSource.volume = 0.72f;

            combatSource = gameObject.AddComponent<AudioSource>();
            combatSource.playOnAwake = false;
            combatSource.spatialBlend = 0f;
            combatSource.volume = 0.58f;

            BuildClips();
        }

        private static void EnsureListener()
        {
            if (FindFirstObjectByType<AudioListener>() != null)
            {
                return;
            }

            var cam = Camera.main;
            if (cam != null)
            {
                cam.gameObject.AddComponent<AudioListener>();
            }
        }

        private void BuildClips()
        {
            // UI sounds (osu!lazer crispness + organic prehistoric wood/bone warmth)
            Register("hover", CreateSoftTick(0.026f, 920f, 1280f, 0.22f));
            Register("click", CreateWoodClick(0.048f, 440f, 180f, 0.42f));
            Register("panel_open", CreateWhoosh(0.13f, 260f, 760f, 0.24f));
            Register("panel_close", CreateWhoosh(0.11f, 640f, 220f, 0.20f));
            Register("error", CreateDoubleKnock(0.12f, 155f, 0.45f));

            // Progression sounds (Duolingo marimba-bell + chord resolutions)
            Register("upgrade_step", CreateMarimbaNote(0.22f, 523.25f, 0.48f));
            Register("upgrade_refund", CreateMarimbaNote(0.15f, 349.23f, 0.34f));
            Register("upgrade_max", CreateChordArpeggio(0.48f, new[] { 523.25f, 659.25f, 783.99f, 1046.50f }, 0.042f, 0.46f));
            Register("branch_unlock", CreateBranchUnlockClip());
            Register("branch_max", CreateBranchMaxClip());

            // Battle lifecycle
            Register("battle_start", CreateWarDrumAndHorn(0.55f, 110f, 220f, 0.55f));
            Register("victory", CreateVictoryFanfare());
            Register("defeat", CreateDefeatCrunch());
            Register("life_lost", CreateDoubleKnock(0.18f, 120f, 0.52f));

            // Combat sounds
            Register("spear_throw", CreateWhoosh(0.11f, 520f, 210f, 0.26f));
            Register("spear_hit", CreateImpact(0.09f, 210f, 75f, 0.42f, 0.35f));
            Register("spear_special", CreateImpact(0.15f, 340f, 95f, 0.52f, 0.55f));
            Register("sling_hit", CreateSoftTick(0.032f, 620f, 320f, 0.20f));
            Register("caveman_hit", CreateImpact(0.075f, 165f, 70f, 0.30f, 0.25f));
            Register("mammoth_charge", CreateWarDrumAndHorn(0.42f, 82f, 148f, 0.48f));
            Register("rock_quake", CreateImpact(0.32f, 95f, 36f, 0.58f, 0.65f));
            Register("shaman_heal", CreateChordArpeggio(0.28f, new[] { 440f, 554.37f, 659.25f }, 0.03f, 0.26f));
        }

        private void Register(string key, AudioClip fallback)
        {
            var custom = Resources.Load<AudioClip>("Audio/" + key);
            clips[key] = custom != null ? custom : fallback;
            if (lastCreatedSamples != null)
            {
                clipSamples[key] = lastCreatedSamples;
                lastCreatedSamples = null;
            }
        }

        private bool CheckCooldown(string key, float minInterval)
        {
            var now = recording ? recordingTime : Time.unscaledTime;
            if (lastPlayedAt.TryGetValue(key, out var prev) && now - prev < minInterval)
            {
                return false;
            }

            lastPlayedAt[key] = now;
            return true;
        }

        private void PlayInternal(AudioSource source, string key, float volume, float pitch, float minInterval)
        {
            if (source == null || IsKeyMuted(key) || !clips.TryGetValue(key, out var clip) || clip == null)
            {
                return;
            }

            if (minInterval > 0f && !CheckCooldown(key, minInterval))
            {
                return;
            }

            var clampedPitch = Mathf.Clamp(pitch, 0.5f, 2.2f);
            var clampedVol = Mathf.Clamp01(volume * MasterVolume);
            if (clampedVol <= 0.0001f)
            {
                return;
            }
            if (recording)
            {
                recordedEvents.Add(new RecordedEvent
                {
                    Time = recordingTime,
                    Key = key,
                    Volume = clampedVol * (source == combatSource ? 0.80f : 0.95f),
                    Pitch = clampedPitch
                });
            }

            if (!Application.isBatchMode)
            {
                source.pitch = clampedPitch;
                source.PlayOneShot(clip, clampedVol);
            }
        }

        // ---- Public UI API ----

        public static void PlayHover()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "hover", 0.36f, 0.96f + UnityEngine.Random.value * 0.08f, 0.035f);
        }

        public static void PlayClick()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "click", 0.55f, 0.97f + UnityEngine.Random.value * 0.06f, 0.025f);
        }

        public static void PlayPanelOpen()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "panel_open", 0.45f, 1.0f, 0.08f);
        }

        public static void PlayPanelClose()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "panel_close", 0.40f, 1.0f, 0.08f);
        }

        public static void PlayError()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "error", 0.62f, 1.0f, 0.09f);
        }

        /// <summary>Plays a Duolingo-style ascending pitch note based on the newly purchased rank.</summary>
        public static void PlayUpgradePurchase(int newRank, int maxRank)
        {
            if (!CanPlay()) return;
            if (maxRank > 0 && newRank >= maxRank)
            {
                instance.PlayInternal(instance.uiSource, "upgrade_max", 0.80f, 1.0f, 0.04f);
                return;
            }

            var step = Mathf.Clamp(newRank - 1, 0, PentatonicSemitones.Length - 1);
            var pitch = Mathf.Pow(2f, PentatonicSemitones[step] / 12f);
            instance.PlayInternal(instance.uiSource, "upgrade_step", 0.72f, pitch, 0.03f);
        }

        public static void PlayUpgradeRefund(int remainingRank)
        {
            if (!CanPlay()) return;
            var step = Mathf.Clamp(remainingRank, 0, PentatonicSemitones.Length - 1);
            var pitch = Mathf.Pow(2f, PentatonicSemitones[step] / 12f) * 0.92f;
            instance.PlayInternal(instance.uiSource, "upgrade_refund", 0.52f, pitch, 0.03f);
        }

        public static void PlayBranchUnlocked()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "branch_unlock", 0.88f, 1.0f, 0.12f);
        }

        public static void PlayBranchMaxed()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "branch_max", 0.92f, 1.0f, 0.25f);
        }

        public static void PlayBattleStart()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "battle_start", 0.78f, 1.0f, 0.3f);
        }

        public static void PlayVictory()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "victory", 0.88f, 1.0f, 0.4f);
        }

        public static void PlayDefeat()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "defeat", 0.80f, 1.0f, 0.4f);
        }

        public static void PlayLifeLost()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "life_lost", 0.72f, 0.95f + UnityEngine.Random.value * 0.1f, 0.18f);
        }

        // ---- Public Combat API (rate-limited for large hordes) ----

        public static void PlaySpearThrow()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.combatSource, "spear_throw", 0.48f, 0.95f + UnityEngine.Random.value * 0.10f, 0.07f);
        }

        public static void PlaySpearHit(bool special = false)
        {
            if (!CanPlay()) return;
            var key = special ? "spear_special" : "spear_hit";
            instance.PlayInternal(instance.combatSource, key, special ? 0.72f : 0.56f, 0.94f + UnityEngine.Random.value * 0.12f, 0.055f);
        }

        public static void PlaySlingHit()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.combatSource, "sling_hit", 0.26f, 0.88f + UnityEngine.Random.value * 0.24f, 0.09f);
        }

        public static void PlayCavemanHit()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.combatSource, "caveman_hit", 0.38f, 0.90f + UnityEngine.Random.value * 0.20f, 0.11f);
        }

        public static void PlayMammothCharge()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.combatSource, "mammoth_charge", 0.68f, 0.94f + UnityEngine.Random.value * 0.12f, 0.45f);
        }

        public static void PlayRockQuake()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.combatSource, "rock_quake", 0.78f, 0.92f + UnityEngine.Random.value * 0.12f, 0.25f);
        }

        public static void PlayShamanHeal()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.combatSource, "shaman_heal", 0.38f, 0.96f + UnityEngine.Random.value * 0.08f, 0.40f);
        }

        // ---- Procedural Clip Generators ----

        private static AudioClip MakeClip(string name, float duration, Func<float, float, float> sampleAt)
        {
            var count = Mathf.Max(1, Mathf.RoundToInt(duration * SampleRate));
            var data = new float[count];
            for (var i = 0; i < count; i++)
            {
                var t = i / (float)SampleRate;
                var u = i / (float)count;
                data[i] = Mathf.Clamp(sampleAt(t, u), -0.95f, 0.95f);
            }

            lastCreatedSamples = data;
            var clip = AudioClip.Create(name, count, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateSoftTick(float duration, float fStart, float fEnd, float amp)
        {
            var phase = 0f;
            return MakeClip("tick", duration, (t, u) =>
            {
                var freq = Mathf.Lerp(fStart, fEnd, u);
                phase += 2f * Mathf.PI * freq / SampleRate;
                var env = Mathf.Sin(Mathf.Min(1f, u * 6f) * Mathf.PI * 0.5f) * Mathf.Exp(-u * 6.5f);
                return Mathf.Sin(phase) * env * amp;
            });
        }

        private static AudioClip CreateWoodClick(float duration, float fStart, float fEnd, float amp)
        {
            var phase = 0f;
            return MakeClip("click", duration, (t, u) =>
            {
                var freq = Mathf.Lerp(fStart, fEnd, Mathf.Pow(u, 0.55f));
                phase += 2f * Mathf.PI * freq / SampleRate;
                var env = Mathf.Exp(-u * 8.5f);
                var body = Mathf.Sin(phase) * 0.75f + Mathf.Sin(phase * 2.4f) * 0.25f;
                return body * env * amp;
            });
        }

        private static AudioClip CreateWhoosh(float duration, float fStart, float fEnd, float amp)
        {
            var phase = 0f;
            var seed = 19381u;
            var lp = 0f;
            return MakeClip("whoosh", duration, (t, u) =>
            {
                seed = seed * 1664525u + 1013904223u;
                var white = ((seed >> 8) / (float)(1 << 24)) * 2f - 1f;
                var freq = Mathf.Lerp(fStart, fEnd, u);
                var alpha = Mathf.Clamp01(freq / (SampleRate * 0.4f));
                lp += (white - lp) * alpha;
                phase += 2f * Mathf.PI * freq / SampleRate;
                var env = Mathf.Sin(u * Mathf.PI);
                return (lp * 0.65f + Mathf.Sin(phase) * 0.35f) * env * amp;
            });
        }

        private static AudioClip CreateDoubleKnock(float duration, float baseFreq, float amp)
        {
            return MakeClip("knock", duration, (t, u) =>
            {
                var hit1 = u < 0.45f ? Mathf.Exp(-u * 18f) * Mathf.Sin(2f * Mathf.PI * baseFreq * t) : 0f;
                var u2 = u - 0.45f;
                var hit2 = u2 >= 0f ? Mathf.Exp(-u2 * 16f) * Mathf.Sin(2f * Mathf.PI * (baseFreq * 0.84f) * (t - duration * 0.45f)) : 0f;
                return (hit1 + hit2) * amp;
            });
        }

        private static AudioClip CreateMarimbaNote(float duration, float freq, float amp)
        {
            return MakeClip("marimba", duration, (t, u) =>
            {
                var attack = Mathf.Clamp01(t / 0.005f);
                var env = attack * Mathf.Exp(-u * 5.2f);
                var tone = Mathf.Sin(2f * Mathf.PI * freq * t) * 0.72f
                           + Mathf.Sin(2f * Mathf.PI * freq * 2.0f * t) * 0.18f * Mathf.Exp(-u * 9f)
                           + Mathf.Sin(2f * Mathf.PI * freq * 3.98f * t) * 0.10f * Mathf.Exp(-u * 14f);
                return tone * env * amp;
            });
        }

        private static AudioClip CreateChordArpeggio(float duration, float[] freqs, float stagger, float amp)
        {
            return MakeClip("chord", duration, (t, u) =>
            {
                var sum = 0f;
                for (var i = 0; i < freqs.Length; i++)
                {
                    var local = t - i * stagger;
                    if (local < 0f) continue;
                    var attack = Mathf.Clamp01(local / 0.006f);
                    var env = attack * Mathf.Exp(-local * 5.5f);
                    var f = freqs[i];
                    sum += (Mathf.Sin(2f * Mathf.PI * f * local) * 0.75f + Mathf.Sin(2f * Mathf.PI * f * 2f * local) * 0.25f) * env;
                }

                return sum * (amp / Mathf.Max(1f, freqs.Length * 0.55f));
            });
        }

        private static AudioClip CreateImpact(float duration, float fStart, float fEnd, float amp, float noiseMix)
        {
            var phase = 0f;
            var seed = 88421u;
            return MakeClip("impact", duration, (t, u) =>
            {
                seed = seed * 1664525u + 1013904223u;
                var white = ((seed >> 8) / (float)(1 << 24)) * 2f - 1f;
                var freq = Mathf.Lerp(fStart, fEnd, Mathf.Pow(u, 0.45f));
                phase += 2f * Mathf.PI * freq / SampleRate;
                var thump = Mathf.Sin(phase) * Mathf.Exp(-u * 7.0f);
                var crack = white * Mathf.Exp(-u * 14.0f) * noiseMix;
                return (thump + crack) * amp;
            });
        }

        private static AudioClip CreateWarDrumAndHorn(float duration, float drumFreq, float hornFreq, float amp)
        {
            var drumPhase = 0f;
            var hornPhase = 0f;
            return MakeClip("drum_horn", duration, (t, u) =>
            {
                var df = Mathf.Lerp(drumFreq * 1.4f, drumFreq * 0.75f, Mathf.Pow(u, 0.35f));
                drumPhase += 2f * Mathf.PI * df / SampleRate;
                var drum = Mathf.Sin(drumPhase) * Mathf.Exp(-u * 6.5f) * 0.75f;

                var hLocal = Mathf.Max(0f, t - 0.04f);
                var hf = hornFreq * (1f + 0.03f * Mathf.Sin(2f * Mathf.PI * 5f * hLocal));
                hornPhase += 2f * Mathf.PI * hf / SampleRate;
                var hEnv = hLocal > 0f ? Mathf.Clamp01(hLocal / 0.05f) * Mathf.Exp(-hLocal * 3.4f) : 0f;
                var horn = (Mathf.Sin(hornPhase) * 0.65f + Mathf.Sin(hornPhase * 2f) * 0.25f + Mathf.Sin(hornPhase * 3f) * 0.10f) * hEnv * 0.55f;
                return (drum + horn) * amp;
            });
        }

        private static AudioClip CreateBranchUnlockClip()
        {
            var notes = new[] { 392.0f, 523.25f, 659.25f, 783.99f };
            var drumPhase = 0f;
            return MakeClip("branch_unlock", 0.56f, (t, u) =>
            {
                var df = Mathf.Lerp(135f, 65f, Mathf.Pow(u, 0.4f));
                drumPhase += 2f * Mathf.PI * df / SampleRate;
                var drum = Mathf.Sin(drumPhase) * Mathf.Exp(-u * 8f) * 0.55f;

                var chime = 0f;
                for (var i = 0; i < notes.Length; i++)
                {
                    var local = t - 0.03f - i * 0.055f;
                    if (local < 0f) continue;
                    var env = Mathf.Clamp01(local / 0.006f) * Mathf.Exp(-local * 5.2f);
                    chime += (Mathf.Sin(2f * Mathf.PI * notes[i] * local) * 0.75f + Mathf.Sin(2f * Mathf.PI * notes[i] * 2f * local) * 0.25f) * env * 0.30f;
                }

                return (drum + chime) * 0.85f;
            });
        }

        private static AudioClip CreateBranchMaxClip()
        {
            var notes = new[] { 261.63f, 329.63f, 392.00f, 523.25f, 659.25f, 783.99f, 1046.50f };
            var drumPhase = 0f;
            return MakeClip("branch_max", 0.95f, (t, u) =>
            {
                var df = Mathf.Lerp(120f, 58f, Mathf.Pow(u, 0.35f));
                drumPhase += 2f * Mathf.PI * df / SampleRate;
                var drum = Mathf.Sin(drumPhase) * Mathf.Exp(-u * 6f) * 0.55f;

                var fanfare = 0f;
                for (var i = 0; i < notes.Length; i++)
                {
                    var local = t - i * 0.055f;
                    if (local < 0f) continue;
                    var env = Mathf.Clamp01(local / 0.01f) * Mathf.Exp(-local * 3.0f);
                    fanfare += (Mathf.Sin(2f * Mathf.PI * notes[i] * local) * 0.70f + Mathf.Sin(2f * Mathf.PI * notes[i] * 2f * local) * 0.20f) * env * 0.20f;
                }

                return (drum + fanfare) * 0.85f;
            });
        }

        private static AudioClip CreateVictoryFanfare()
        {
            // Warm ascending tribal-heroic fanfare: G4 -> C5 -> E5 -> G5 + C6 shimmer.
            var freqs = new[] { 392.00f, 523.25f, 659.25f, 783.99f, 1046.50f };
            var starts = new[] { 0.00f, 0.10f, 0.20f, 0.30f, 0.36f };
            var drumPhase = 0f;
            return MakeClip("victory", 1.15f, (t, u) =>
            {
                var df = Mathf.Lerp(115f, 62f, Mathf.Pow(u, 0.4f));
                drumPhase += 2f * Mathf.PI * df / SampleRate;
                var drum = Mathf.Sin(drumPhase) * Mathf.Exp(-u * 6.5f) * 0.45f;

                var sum = 0f;
                for (var i = 0; i < freqs.Length; i++)
                {
                    var local = t - starts[i];
                    if (local < 0f) continue;
                    var env = Mathf.Clamp01(local / 0.012f) * Mathf.Exp(-local * 2.6f);
                    var f = freqs[i];
                    sum += (Mathf.Sin(2f * Mathf.PI * f * local) * 0.68f
                            + Mathf.Sin(2f * Mathf.PI * f * 2f * local) * 0.22f
                            + Mathf.Sin(2f * Mathf.PI * f * 3f * local) * 0.10f) * env * 0.26f;
                }

                return (drum + sum) * 0.88f;
            });
        }

        private static AudioClip CreateDefeatCrunch()
        {
            var phase = 0f;
            var seed = 51923u;
            return MakeClip("defeat", 0.52f, (t, u) =>
            {
                seed = seed * 1664525u + 1013904223u;
                var white = ((seed >> 8) / (float)(1 << 24)) * 2f - 1f;
                var freq = Mathf.Lerp(185f, 64f, Mathf.Pow(u, 0.65f));
                phase += 2f * Mathf.PI * freq / SampleRate;
                var drop = (Mathf.Sin(phase) * 0.7f + Mathf.Sin(phase * 1.498f) * 0.3f) * Mathf.Exp(-u * 3.8f);
                var wood = white * Mathf.Exp(-u * 12f) * 0.40f;
                return (drop + wood) * 0.72f;
            });
        }
    }
}
