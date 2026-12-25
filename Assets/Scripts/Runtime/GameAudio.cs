using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TowerDefense.Runtime
{
    /// <summary>
    /// Prehistoric audio manager with multi-variant no-repeat round-robin playback, bus separation,
    /// 4-tier priority with transient ducking, 32-voice combat pool with micro-fade voice stealing,
    /// looping ambient/horde beds, and 44.1 kHz offline WAV recording.
    /// </summary>
    public sealed class GameAudio : MonoBehaviour
    {
        private const int SampleRate = 22050;
        private const int RecorderSampleRate = 44100;
        private const string MutePrefKey = "game_audio_muted";
        private const string MasterVolumePrefKey = "game_audio_master_volume";
        private const string MutedKeyPrefPrefix = "game_audio_muted_key_";
        private static bool masterVolumeLoaded;
        private static float masterVolume = 1f;
        private static readonly Dictionary<string, bool> mutedKeyCache = new();

        public enum AudioBus
        {
            UI,
            CombatPriority,
            CombatHorde,
            Ambient,
            Music
        }

        public enum AudioPriority
        {
            Tier1Critical = 1,
            Tier2Heavy = 2,
            Tier3Standard = 3,
            Tier4Ambient = 4
        }

        private readonly struct CueConfig
        {
            public readonly AudioBus Bus;
            public readonly AudioPriority Priority;
            public readonly int MaxVoices;
            public readonly float MinInterval;

            public CueConfig(AudioBus bus, AudioPriority priority, int maxVoices, float minInterval)
            {
                Bus = bus;
                Priority = priority;
                MaxVoices = maxVoices;
                MinInterval = minInterval;
            }
        }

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
            new AudioGroupSpec("SLING", "sling_throw", "sling_hit", "sling_stun"),
            new AudioGroupSpec("SPEAR THROW", "spear_throw", "spear_whoosh"),
            new AudioGroupSpec("SPEAR HIT", "spear_hit", "spear_special", "armor_crack"),
            new AudioGroupSpec("CAVEMAN HIT", "caveman_hit", "unit_death", "unit_death_heavy"),
            new AudioGroupSpec("MAMMOTH", "mammoth_windup", "mammoth_charge", "mammoth_step", "mammoth_slam", "mammoth_roar", "mammoth_death"),
            new AudioGroupSpec("ROCK / BOULDER", "boulder_launch", "falling_whistle", "rock_impact", "rock_quake", "rock_shatter"),
            new AudioGroupSpec("SHAMAN", "shaman_heal", "shaman_zap"),
            new AudioGroupSpec("WALL / TOWER", "wall_hit", "wall_break", "tower_place", "tower_remove", "tower_select"),
            new AudioGroupSpec("WAVES", "wave_start", "wave_clear"),
            new AudioGroupSpec("BOSS", "boss_spawn", "boss_slam", "boss_death"),
            new AudioGroupSpec("LIFE LOST", "life_lost"),
            new AudioGroupSpec("UI CLICKS", "hover", "click", "panel_open", "panel_close", "error"),
            new AudioGroupSpec("CAMERA ZOOM", "camera_zoom_in", "camera_zoom_out"),
            new AudioGroupSpec("UPGRADES", "upgrade_step", "upgrade_max", "upgrade_refund", "branch_unlock", "branch_max"),
            new AudioGroupSpec("BATTLE / WIN", "battle_start", "victory", "defeat"),
            new AudioGroupSpec("AMBIENT", "ambient_wind")
        };

        private const int CombatVoiceCount = 32;
        private const int MaxVariantsPerCue = 5;
        private const float KeyWindowSeconds = 0.14f;
        private const float CombatGain = 0.60f;
        private const float VoiceStealFadeSeconds = 0.036f;
        private const float DuckTargetDb = -3.0f;
        private const float DuckAttackSeconds = 0.015f;
        private const float DuckHoldSeconds = 0.14f;
        private const float DuckReleaseSeconds = 0.24f;
        private const float AmbientWindMaxVolume = 0.13f;

        private static GameAudio instance;
        private static bool mutedLoaded;
        private static bool muted;
        private static bool upgradeMenuOpen;

        private AudioSource uiSource;
        private AudioSource stingerSource;
        private AudioSource ambientWindSource;
        private VoiceState[] combatVoices;
        private int nextCombatVoice;

        private readonly Dictionary<string, AudioClip[]> clipVariants = new();
        private readonly Dictionary<string, float[][]> clipSamples = new();
        private readonly Dictionary<string, VariantBag> variantBags = new();
        private readonly Dictionary<string, CueConfig> cueConfigs = new();
        private readonly Dictionary<string, float> lastPlayedAt = new();

        private float duckCurrentDb;
        private float duckHoldRemaining;
        private float currentWindGain;

        private sealed class VariantBag
        {
            public int[] Order;
            public int Cursor;
            public int LastPlayed = -1;
        }

        private struct VoiceState
        {
            public AudioSource Source;
            public string Key;
            public AudioBus Bus;
            public AudioPriority Priority;
            public float StartTime;
            public float Atten;
            public float BaseVolume;
            public float UnattenuatedVolume;
            public Vector3? WorldPos;
            public bool FadingOut;
            public float FadeOutRemaining;
            public float FadeStartVolume;
        }

        private struct RecordedEvent
        {
            public float Time;
            public string Key;
            public int VariantIndex;
            public float Volume;
            public float Pitch;
        }

        private static bool recording;
        private static float recordingTime;
        private static readonly List<RecordedEvent> recordedEvents = new();
        private static float[] lastCreatedSamples;

        // Pentatonic scale semitone offsets for pleasant escalating pitch progression.
        private static readonly int[] PentatonicSemitones = { 0, 2, 4, 7, 9, 12, 14, 16, 19 };

        public static bool UpgradeMenuOpen
        {
            get => upgradeMenuOpen;
            set
            {
                if (upgradeMenuOpen == value)
                {
                    return;
                }

                upgradeMenuOpen = value;
                if (value && instance != null)
                {
                    instance.SilenceGameplayAudioImmediate();
                }
            }
        }

        private static bool IsUpgradeMenuAllowedKey(string key)
        {
            return key == "hover" ||
                   key == "click" ||
                   key == "panel_open" ||
                   key == "panel_close" ||
                   key == "error" ||
                   key == "upgrade_step" ||
                   key == "upgrade_refund" ||
                   key == "upgrade_max" ||
                   key == "branch_unlock" ||
                   key == "branch_max";
        }

        private void SilenceGameplayAudioImmediate()
        {
            if (combatVoices != null)
            {
                for (var i = 0; i < combatVoices.Length; i++)
                {
                    ref var v = ref combatVoices[i];
                    if (v.Source != null && v.Source.isPlaying)
                    {
                        v.Source.Stop();
                        v.Source.volume = 0f;
                    }
                    v.FadingOut = false;
                    v.FadeOutRemaining = 0f;
                }
            }

            if (ambientWindSource != null)
            {
                ambientWindSource.volume = 0f;
                if (ambientWindSource.isPlaying)
                {
                    ambientWindSource.Stop();
                }
            }
            currentWindGain = 0f;
        }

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
            var totalSamples = Mathf.Max(RecorderSampleRate / 2, Mathf.CeilToInt(durationSeconds * RecorderSampleRate));
            var mix = new float[totalSamples];

            if (instance != null)
            {
                for (var e = 0; e < recordedEvents.Count; e++)
                {
                    var ev = recordedEvents[e];
                    if (!instance.clipSamples.TryGetValue(ev.Key, out var variants) || variants == null || variants.Length == 0)
                    {
                        continue;
                    }

                    var vIdx = Mathf.Clamp(ev.VariantIndex, 0, variants.Length - 1);
                    var src = variants[vIdx];
                    if (src == null || src.Length == 0)
                    {
                        continue;
                    }

                    var startIdx = Mathf.Max(0, Mathf.RoundToInt(ev.Time * RecorderSampleRate));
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

            WriteWav16(wavPath, mix, RecorderSampleRate);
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
            uiSource.volume = 0.78f;

            stingerSource = gameObject.AddComponent<AudioSource>();
            stingerSource.playOnAwake = false;
            stingerSource.spatialBlend = 0f;
            stingerSource.volume = 0.84f;
            stingerSource.pitch = 1f;

            combatVoices = new VoiceState[CombatVoiceCount];
            for (var i = 0; i < CombatVoiceCount; i++)
            {
                var src = gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.spatialBlend = 0f;
                src.volume = CombatGain;
                combatVoices[i] = new VoiceState
                {
                    Source = src,
                    Priority = AudioPriority.Tier3Standard,
                    StartTime = -100f
                };
            }

            ambientWindSource = gameObject.AddComponent<AudioSource>();
            ambientWindSource.playOnAwake = false;
            ambientWindSource.spatialBlend = 0f;
            ambientWindSource.loop = true;
            ambientWindSource.volume = 0f;

            BuildCueConfigs();
            BuildClips();
            ConfigureAmbientSources();
        }

        private void BuildCueConfigs()
        {
            // Tier 1: Critical / Unduckable (ducks combat & ambient transiently)
            cueConfigs["error"] = new CueConfig(AudioBus.UI, AudioPriority.Tier1Critical, 2, 0.09f);
            cueConfigs["upgrade_max"] = new CueConfig(AudioBus.UI, AudioPriority.Tier1Critical, 2, 0.04f);
            cueConfigs["branch_unlock"] = new CueConfig(AudioBus.UI, AudioPriority.Tier1Critical, 2, 0.12f);
            cueConfigs["branch_max"] = new CueConfig(AudioBus.UI, AudioPriority.Tier1Critical, 2, 0.25f);
            cueConfigs["battle_start"] = new CueConfig(AudioBus.UI, AudioPriority.Tier1Critical, 1, 0.30f);
            cueConfigs["victory"] = new CueConfig(AudioBus.UI, AudioPriority.Tier1Critical, 1, 0.40f);
            cueConfigs["defeat"] = new CueConfig(AudioBus.UI, AudioPriority.Tier1Critical, 1, 0.40f);
            cueConfigs["life_lost"] = new CueConfig(AudioBus.UI, AudioPriority.Tier1Critical, 2, 0.18f);
            cueConfigs["wall_break"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier1Critical, 2, 0.25f);
            cueConfigs["wave_start"] = new CueConfig(AudioBus.UI, AudioPriority.Tier1Critical, 1, 0.35f);
            cueConfigs["wave_clear"] = new CueConfig(AudioBus.UI, AudioPriority.Tier1Critical, 1, 0.35f);
            cueConfigs["boss_spawn"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier1Critical, 1, 0.50f);

            // Tier 2: Heavy / Hero / Upgrades / Specials / Placement
            cueConfigs["hover"] = new CueConfig(AudioBus.UI, AudioPriority.Tier2Heavy, 2, 0.035f);
            cueConfigs["click"] = new CueConfig(AudioBus.UI, AudioPriority.Tier2Heavy, 2, 0.025f);
            cueConfigs["panel_open"] = new CueConfig(AudioBus.UI, AudioPriority.Tier2Heavy, 2, 0.08f);
            cueConfigs["panel_close"] = new CueConfig(AudioBus.UI, AudioPriority.Tier2Heavy, 2, 0.08f);
            cueConfigs["camera_zoom_in"] = new CueConfig(AudioBus.UI, AudioPriority.Tier2Heavy, 2, 0.055f);
            cueConfigs["camera_zoom_out"] = new CueConfig(AudioBus.UI, AudioPriority.Tier2Heavy, 2, 0.055f);
            cueConfigs["upgrade_step"] = new CueConfig(AudioBus.UI, AudioPriority.Tier2Heavy, 3, 0.03f);
            cueConfigs["upgrade_refund"] = new CueConfig(AudioBus.UI, AudioPriority.Tier2Heavy, 2, 0.03f);
            cueConfigs["tower_place"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.06f);
            cueConfigs["tower_remove"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.06f);
            cueConfigs["tower_select"] = new CueConfig(AudioBus.UI, AudioPriority.Tier2Heavy, 2, 0.04f);
            cueConfigs["wall_hit"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.14f);
            cueConfigs["sling_stun"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 3, 0.09f);
            cueConfigs["spear_special"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 3, 0.055f);
            cueConfigs["armor_crack"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 3, 0.07f);
            cueConfigs["boulder_launch"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 3, 0.12f);
            cueConfigs["falling_whistle"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.16f);
            cueConfigs["rock_impact"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 3, 0.11f);
            cueConfigs["rock_quake"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.18f);
            cueConfigs["rock_shatter"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 3, 0.14f);
            cueConfigs["mammoth_windup"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.30f);
            cueConfigs["mammoth_charge"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.35f);
            cueConfigs["mammoth_step"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.12f);
            cueConfigs["mammoth_slam"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.22f);
            cueConfigs["mammoth_roar"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.40f);
            cueConfigs["mammoth_death"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.35f);
            cueConfigs["boss_slam"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.26f);
            cueConfigs["boss_death"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier1Critical, 1, 0.45f);
            cueConfigs["shaman_heal"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.32f);
            cueConfigs["shaman_zap"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 3, 0.10f);
            cueConfigs["unit_death_heavy"] = new CueConfig(AudioBus.CombatPriority, AudioPriority.Tier2Heavy, 2, 0.14f);

            // Tier 3: Standard / Rapid Horde (density-attenuated, tight per-key voice caps)
            cueConfigs["sling_throw"] = new CueConfig(AudioBus.CombatHorde, AudioPriority.Tier3Standard, 3, 0.065f);
            cueConfigs["sling_hit"] = new CueConfig(AudioBus.CombatHorde, AudioPriority.Tier3Standard, 3, 0.06f);
            cueConfigs["spear_throw"] = new CueConfig(AudioBus.CombatHorde, AudioPriority.Tier3Standard, 3, 0.065f);
            cueConfigs["spear_whoosh"] = new CueConfig(AudioBus.CombatHorde, AudioPriority.Tier3Standard, 2, 0.07f);
            cueConfigs["spear_hit"] = new CueConfig(AudioBus.CombatHorde, AudioPriority.Tier3Standard, 3, 0.055f);
            cueConfigs["caveman_hit"] = new CueConfig(AudioBus.CombatHorde, AudioPriority.Tier3Standard, 3, 0.085f);
            cueConfigs["unit_death"] = new CueConfig(AudioBus.CombatHorde, AudioPriority.Tier3Standard, 2, 0.09f);

            // Tier 4: Ambient beds
            cueConfigs["ambient_wind"] = new CueConfig(AudioBus.Ambient, AudioPriority.Tier4Ambient, 1, 0f);
        }

        private CueConfig GetCueConfig(string key)
        {
            if (cueConfigs.TryGetValue(key, out var cfg))
            {
                return cfg;
            }

            return new CueConfig(AudioBus.CombatHorde, AudioPriority.Tier3Standard, 3, 0.06f);
        }

        private void ConfigureAmbientSources()
        {
            if (Application.isBatchMode)
            {
                return;
            }

            if (clipVariants.TryGetValue("ambient_wind", out var windClips) && windClips != null && windClips.Length > 0)
            {
                ambientWindSource.clip = windClips[0];
            }
        }

        private void Update()
        {
            if (Application.isBatchMode)
            {
                return;
            }

            var dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);

            // Update transient ducking envelope (Tier 1 ducks Combat/Ambient by ~3 dB)
            if (duckHoldRemaining > 0f)
            {
                duckHoldRemaining -= dt;
                var attackStep = (Mathf.Abs(DuckTargetDb) / Mathf.Max(0.001f, DuckAttackSeconds)) * dt;
                duckCurrentDb = Mathf.MoveTowards(duckCurrentDb, DuckTargetDb, attackStep);
            }
            else if (duckCurrentDb < -0.001f)
            {
                var releaseStep = (Mathf.Abs(DuckTargetDb) / Mathf.Max(0.001f, DuckReleaseSeconds)) * dt;
                duckCurrentDb = Mathf.MoveTowards(duckCurrentDb, 0f, releaseStep);
            }

            var duckLinear = DbToLinear(duckCurrentDb);
            var cameraHeightGain = ComputeCameraHeightGain(Camera.main);

            // Update micro-fade voice stealing, live spatialization, camera-height gain, and ducking on active combat voices
            if (combatVoices != null)
            {
                for (var i = 0; i < combatVoices.Length; i++)
                {
                    ref var v = ref combatVoices[i];
                    if (v.Source == null) continue;

                    if (v.FadingOut)
                    {
                        v.FadeOutRemaining -= dt;
                        if (v.FadeOutRemaining <= 0f)
                        {
                            v.Source.Stop();
                            v.Source.volume = 0f;
                            v.FadingOut = false;
                        }
                        else
                        {
                            var frac = Mathf.Clamp01(v.FadeOutRemaining / VoiceStealFadeSeconds);
                            v.Source.volume = v.FadeStartVolume * frac;
                        }
                    }
                    else if (v.Source.isPlaying)
                    {
                        ComputeSpatial(v.WorldPos, out var livePan, out var liveAtten);
                        if (v.Key == "boss_spawn" || v.Key == "boss_death")
                        {
                            liveAtten = Mathf.Max(liveAtten, 0.35f * cameraHeightGain);
                        }

                        var duckMul = v.Priority == AudioPriority.Tier1Critical ? 1f : duckLinear;
                        v.Atten = liveAtten;
                        v.BaseVolume = v.UnattenuatedVolume * liveAtten;
                        v.Source.panStereo = livePan;
                        v.Source.volume = v.BaseVolume * duckMul;
                    }
                }
            }

            // Update looping prehistoric ambient wind scaled by camera height (muted immediately while in upgrade menu)
            if (upgradeMenuOpen)
            {
                SilenceGameplayAudioImmediate();
            }
            else
            {
                UpdateAmbientChannel(ambientWindSource, "ambient_wind", ref currentWindGain, AmbientWindMaxVolume * cameraHeightGain, duckLinear, dt, true);
            }
        }

        private void UpdateAmbientChannel(AudioSource source, string key, ref float currentGain, float targetGain, float duckLinear, float dt, bool wantPlaying)
        {
            if (source == null || source.clip == null)
            {
                return;
            }

            var allowed = !Muted && MasterVolume > 0.0001f && !EffectsQuality.SkipAnimations && !IsKeyMuted(key);
            var desired = (allowed && wantPlaying) ? targetGain * MasterVolume * duckLinear : 0f;
            var speed = desired > currentGain ? 0.25f : 0.40f;
            currentGain = Mathf.MoveTowards(currentGain, desired, speed * dt);

            if (currentGain > 0.0005f)
            {
                if (!source.isPlaying)
                {
                    source.Play();
                }

                source.volume = currentGain;
            }
            else if (source.isPlaying)
            {
                source.volume = 0f;
                source.Stop();
            }
        }

        private void TriggerDuck()
        {
            duckHoldRemaining = DuckHoldSeconds;
        }

        private static float DbToLinear(float db)
        {
            return Mathf.Pow(10f, db / 20f);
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
            Register("camera_zoom_in", CreateZoomWhoosh(true));
            Register("camera_zoom_out", CreateZoomWhoosh(false));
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

            // Combat sounds (multi-layered procedural transients + Resources/Audio/<key> override support)
            Register("sling_throw", CreateWhipSnap(0.085f, 1150f, 360f, 0.30f));
            Register("sling_hit", CreateLayeredHit(0.055f, 520f, 180f, 0.30f, 0.42f));
            Register("sling_stun", CreateHollowBonk(0.14f, 380f, 220f, 0.42f));
            Register("spear_throw", CreateWhoosh(0.11f, 520f, 210f, 0.28f));
            Register("spear_whoosh", CreateWhoosh(0.095f, 680f, 260f, 0.24f));
            Register("spear_hit", CreateLayeredHit(0.10f, 220f, 72f, 0.46f, 0.40f));
            Register("spear_special", CreateLayeredHit(0.16f, 340f, 88f, 0.56f, 0.58f));
            Register("armor_crack", CreateArmorCrack(0.14f, 0.56f));
            Register("caveman_hit", CreateLayeredHit(0.09f, 175f, 65f, 0.38f, 0.32f));
            Register("boulder_launch", CreateWhoosh(0.20f, 240f, 110f, 0.44f));
            Register("falling_whistle", CreateFallingWhistle(0.32f, 880f, 290f, 0.26f));
            Register("rock_impact", CreateHeavyBoom(0.28f, 118f, 38f, 0.62f, 0.60f));
            Register("rock_quake", CreateHeavyBoom(0.36f, 95f, 32f, 0.66f, 0.68f));
            Register("rock_shatter", CreateStoneShatter(0.26f, 0.54f));
            Register("mammoth_windup", CreateMammothTrumpet(0.28f, 130f, 195f, 0.44f));
            Register("mammoth_charge", CreateWarDrumAndHorn(0.42f, 82f, 148f, 0.52f));
            Register("mammoth_step", CreateHeavyBoom(0.11f, 78f, 36f, 0.34f, 0.22f));
            Register("mammoth_slam", CreateHeavyBoom(0.38f, 92f, 30f, 0.72f, 0.65f));
            Register("mammoth_roar", CreateMammothTrumpet(0.48f, 155f, 92f, 0.62f));
            Register("mammoth_death", CreateHeavyBoom(0.55f, 84f, 26f, 0.76f, 0.55f));
            Register("shaman_heal", CreateChordArpeggio(0.28f, new[] { 440f, 554.37f, 659.25f }, 0.03f, 0.28f));
            Register("shaman_zap", CreateCrystalZap(0.18f, 0.38f));
            Register("unit_death", CreateUnitDeath(0.12f, 240f, 95f, 0.28f));
            Register("unit_death_heavy", CreateUnitDeath(0.24f, 135f, 44f, 0.46f));

            // Newly wired gameplay cues (wall, tower placement, horde kills, waves, boss, ambient beds)
            Register("wall_hit", CreateHeavyBoom(0.16f, 145f, 52f, 0.50f, 0.42f));
            Register("wall_break", CreateStoneShatter(0.42f, 0.68f));
            Register("tower_place", CreateHeavyBoom(0.14f, 180f, 70f, 0.46f, 0.35f));
            Register("tower_remove", CreateWhoosh(0.14f, 380f, 140f, 0.36f));
            Register("tower_select", CreateWoodClick(0.052f, 520f, 240f, 0.38f));
            Register("wave_start", CreateWarDrumAndHorn(0.50f, 98f, 196f, 0.52f));
            Register("wave_clear", CreateChordArpeggio(0.55f, new[] { 392f, 493.88f, 587.33f, 783.99f }, 0.05f, 0.48f));
            Register("boss_spawn", CreateMammothTrumpet(0.60f, 110f, 72f, 0.68f));
            Register("boss_slam", CreateHeavyBoom(0.45f, 82f, 26f, 0.78f, 0.72f));
            Register("boss_death", CreateHeavyBoom(0.62f, 74f, 22f, 0.82f, 0.68f));
            Register("ambient_wind", CreateWhoosh(1.2f, 160f, 140f, 0.08f));
        }

        private void Register(string key, AudioClip fallback)
        {
            var fallbackSamples = lastCreatedSamples;
            lastCreatedSamples = null;

            var loaded = new List<AudioClip>(MaxVariantsPerCue);
            for (var i = 1; i <= MaxVariantsPerCue; i++)
            {
                var variant = Resources.Load<AudioClip>($"Audio/{key}_{i:00}");
                if (variant != null)
                {
                    loaded.Add(variant);
                }
            }

            if (loaded.Count == 0)
            {
                var single = Resources.Load<AudioClip>("Audio/" + key);
                if (single != null)
                {
                    loaded.Add(single);
                }
            }

            if (loaded.Count > 0)
            {
                var arr = loaded.ToArray();
                clipVariants[key] = arr;
                var samplesArr = new float[arr.Length][];
                for (var i = 0; i < arr.Length; i++)
                {
                    samplesArr[i] = arr[i].loadType == AudioClipLoadType.Streaming
                        ? Array.Empty<float>()
                        : ExtractMonoResampled(arr[i], RecorderSampleRate);
                }
                clipSamples[key] = samplesArr;
            }
            else if (fallback != null)
            {
                clipVariants[key] = new[] { fallback };
                var resampled = fallbackSamples != null
                    ? ResampleLinear(fallbackSamples, SampleRate, RecorderSampleRate)
                    : ExtractMonoResampled(fallback, RecorderSampleRate);
                clipSamples[key] = new[] { resampled };
            }
        }

        private static float[] ExtractMonoResampled(AudioClip clip, int targetSampleRate)
        {
            if (clip == null || clip.samples <= 0)
            {
                return Array.Empty<float>();
            }

            var totalFrames = clip.samples;
            var channels = Mathf.Max(1, clip.channels);
            var raw = new float[totalFrames * channels];
            if (!clip.GetData(raw, 0))
            {
                return Array.Empty<float>();
            }

            float[] mono;
            if (channels == 1)
            {
                mono = raw;
            }
            else
            {
                mono = new float[totalFrames];
                var invCh = 1f / channels;
                for (var i = 0; i < totalFrames; i++)
                {
                    var sum = 0f;
                    var baseIdx = i * channels;
                    for (var c = 0; c < channels; c++)
                    {
                        sum += raw[baseIdx + c];
                    }
                    mono[i] = sum * invCh;
                }
            }

            return clip.frequency == targetSampleRate
                ? mono
                : ResampleLinear(mono, clip.frequency, targetSampleRate);
        }

        private static float[] ResampleLinear(float[] src, int srcRate, int dstRate)
        {
            if (src == null || src.Length == 0 || srcRate <= 0 || dstRate <= 0)
            {
                return Array.Empty<float>();
            }

            if (srcRate == dstRate)
            {
                return src;
            }

            var ratio = srcRate / (double)dstRate;
            var outLen = Mathf.Max(1, (int)Math.Round(src.Length / ratio));
            var dst = new float[outLen];
            for (var i = 0; i < outLen; i++)
            {
                var pos = i * ratio;
                var i0 = (int)pos;
                if (i0 >= src.Length - 1)
                {
                    dst[i] = src[src.Length - 1];
                }
                else
                {
                    var frac = (float)(pos - i0);
                    dst[i] = src[i0] + (src[i0 + 1] - src[i0]) * frac;
                }
            }

            return dst;
        }

        private int PickVariantIndex(string key, int count)
        {
            if (count <= 1)
            {
                return 0;
            }

            if (!variantBags.TryGetValue(key, out var bag) || bag.Order == null || bag.Order.Length != count)
            {
                bag = new VariantBag
                {
                    Order = new int[count],
                    Cursor = count,
                    LastPlayed = -1
                };
                for (var i = 0; i < count; i++)
                {
                    bag.Order[i] = i;
                }
                variantBags[key] = bag;
            }

            if (bag.Cursor >= count)
            {
                // Fisher-Yates shuffle with guaranteed no-repeat across bag boundary
                for (var i = count - 1; i > 0; i--)
                {
                    var j = UnityEngine.Random.Range(0, i + 1);
                    (bag.Order[i], bag.Order[j]) = (bag.Order[j], bag.Order[i]);
                }

                if (bag.Order[0] == bag.LastPlayed && count > 1)
                {
                    var swapIdx = UnityEngine.Random.Range(1, count);
                    (bag.Order[0], bag.Order[swapIdx]) = (bag.Order[swapIdx], bag.Order[0]);
                }

                bag.Cursor = 0;
            }

            var chosen = bag.Order[bag.Cursor++];
            bag.LastPlayed = chosen;
            return chosen;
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
            if (upgradeMenuOpen && !IsUpgradeMenuAllowedKey(key))
            {
                return;
            }

            if (source == null || IsKeyMuted(key) || !clipVariants.TryGetValue(key, out var variants) || variants == null || variants.Length == 0)
            {
                return;
            }

            var cfg = GetCueConfig(key);
            var effectiveInterval = minInterval > 0f ? minInterval : cfg.MinInterval;
            if (effectiveInterval > 0f && !CheckCooldown(key, effectiveInterval))
            {
                return;
            }

            var variantIdx = PickVariantIndex(key, variants.Length);
            var clip = variants[variantIdx];
            if (clip == null)
            {
                return;
            }

            var clampedPitch = Mathf.Clamp(pitch, 0.5f, 2.2f);
            var clampedVol = Mathf.Clamp01(volume * MasterVolume);
            if (clampedVol <= 0.0001f)
            {
                return;
            }

            if (cfg.Priority == AudioPriority.Tier1Critical)
            {
                TriggerDuck();
            }

            if (recording)
            {
                recordedEvents.Add(new RecordedEvent
                {
                    Time = recordingTime,
                    Key = key,
                    VariantIndex = variantIdx,
                    Volume = clampedVol * 0.95f,
                    Pitch = clampedPitch
                });
            }

            if (!Application.isBatchMode)
            {
                var targetSource = (cfg.Priority == AudioPriority.Tier1Critical && stingerSource != null && Mathf.Abs(clampedPitch - 1f) < 0.001f)
                    ? stingerSource
                    : source;
                targetSource.pitch = clampedPitch;
                targetSource.PlayOneShot(clip, clampedVol);
            }
        }

        private void PlayCombat(string key, float volume, float basePitch, float minInterval, Vector3? worldPos, float pitchJitter = 0.08f)
        {
            if (upgradeMenuOpen)
            {
                return;
            }

            if (combatVoices == null || combatVoices.Length == 0 || IsKeyMuted(key) || !clipVariants.TryGetValue(key, out var variants) || variants == null || variants.Length == 0)
            {
                return;
            }

            var cfg = GetCueConfig(key);
            ComputeSpatial(worldPos, out var pan, out var atten);
            if (key == "boss_spawn" || key == "boss_death")
            {
                atten = Mathf.Max(atten, 0.35f * ComputeCameraHeightGain(Camera.main));
            }
            if (atten <= 0.01f)
            {
                return;
            }

            var now = recording ? recordingTime : Time.unscaledTime;
            var effectiveInterval = Mathf.Max(minInterval, cfg.MinInterval);
            if (effectiveInterval > 0f && lastPlayedAt.TryGetValue(key, out var prevAt) && now - prevAt < effectiveInterval)
            {
                return;
            }

            var variantIdx = PickVariantIndex(key, variants.Length);
            var clip = variants[variantIdx];
            if (clip == null)
            {
                return;
            }

            // Density-scaled gain attenuation for Tier 3 rapid cues when combat voices spike
            var densityGain = 1f;
            if (cfg.Priority == AudioPriority.Tier3Standard && !Application.isBatchMode)
            {
                var activeCombat = CountActiveCombatVoices();
                if (activeCombat > 6)
                {
                    var t = Mathf.Clamp01((activeCombat - 6f) / 14f);
                    densityGain = DbToLinear(-4.5f * t);
                }
            }

            var volJitter = 0.94f + UnityEngine.Random.value * 0.12f;
            var pitch = Mathf.Clamp(basePitch * (1f - pitchJitter + UnityEngine.Random.value * (pitchJitter * 2f)), 0.5f, 2.2f);
            var unattenuatedVol = Mathf.Clamp01(volume * volJitter * densityGain * MasterVolume);
            var clampedVol = Mathf.Clamp01(unattenuatedVol * atten);
            if (clampedVol <= 0.0001f)
            {
                return;
            }

            if (cfg.Priority == AudioPriority.Tier1Critical)
            {
                TriggerDuck();
            }

            lastPlayedAt[key] = now;

            if (recording)
            {
                recordedEvents.Add(new RecordedEvent
                {
                    Time = recordingTime,
                    Key = key,
                    VariantIndex = variantIdx,
                    Volume = clampedVol * 0.80f,
                    Pitch = pitch
                });
            }

            if (Application.isBatchMode)
            {
                return;
            }

            // Enforce per-key concurrency cap with 36 ms smooth micro-fade voice stealing on oldest voice
            EnforcePerKeyVoiceCap(key, cfg.MaxVoices);

            var voiceIndex = PickCombatVoice(cfg.Priority);
            if (voiceIndex < 0)
            {
                return;
            }

            ref var voice = ref combatVoices[voiceIndex];
            if (voice.Source == null)
            {
                return;
            }

            if (voice.Source.isPlaying && !voice.FadingOut)
            {
                // Pool completely saturated: trigger fade-out on this lowest-priority oldest voice
                // and skip starting a hard-cut replacement on the exact same voice this frame.
                BeginMicroFadeOut(voiceIndex);
                return;
            }

            voice.Source.Stop();
            voice.Source.clip = clip;
            voice.Source.pitch = pitch;
            voice.UnattenuatedVolume = unattenuatedVol * CombatGain;
            voice.BaseVolume = clampedVol * CombatGain;
            voice.WorldPos = worldPos;
            var duckLinear = cfg.Priority == AudioPriority.Tier1Critical ? 1f : DbToLinear(duckCurrentDb);
            voice.Source.volume = voice.BaseVolume * duckLinear;
            voice.Source.panStereo = pan;
            voice.Key = key;
            voice.Bus = cfg.Bus;
            voice.Priority = cfg.Priority;
            voice.StartTime = now;
            voice.Atten = atten;
            voice.FadingOut = false;
            voice.FadeOutRemaining = 0f;
            voice.Source.Play();
        }

        private int CountActiveCombatVoices()
        {
            var count = 0;
            for (var i = 0; i < combatVoices.Length; i++)
            {
                if (combatVoices[i].Source != null && combatVoices[i].Source.isPlaying && !combatVoices[i].FadingOut)
                {
                    count++;
                }
            }

            return count;
        }

        private void EnforcePerKeyVoiceCap(string key, int maxVoices)
        {
            var activeForKey = 0;
            var oldestIdx = -1;
            var oldestTime = float.MaxValue;
            for (var i = 0; i < combatVoices.Length; i++)
            {
                ref var v = ref combatVoices[i];
                if (v.Source != null && v.Source.isPlaying && !v.FadingOut && v.Key == key)
                {
                    activeForKey++;
                    if (v.StartTime < oldestTime)
                    {
                        oldestTime = v.StartTime;
                        oldestIdx = i;
                    }
                }
            }

            if (activeForKey >= maxVoices && oldestIdx >= 0)
            {
                BeginMicroFadeOut(oldestIdx);
            }
        }

        private void BeginMicroFadeOut(int voiceIndex)
        {
            if (voiceIndex < 0 || voiceIndex >= combatVoices.Length)
            {
                return;
            }

            ref var v = ref combatVoices[voiceIndex];
            if (v.Source == null || !v.Source.isPlaying || v.FadingOut)
            {
                return;
            }

            v.FadingOut = true;
            v.FadeOutRemaining = VoiceStealFadeSeconds;
            v.FadeStartVolume = v.Source.volume;
        }

        private int PickCombatVoice(AudioPriority incomingPriority)
        {
            // 1. Prefer completely free voice (not playing and not fading out)
            for (var i = 0; i < combatVoices.Length; i++)
            {
                var idx = (nextCombatVoice + i) % combatVoices.Length;
                var src = combatVoices[idx].Source;
                if (src != null && !src.isPlaying && !combatVoices[idx].FadingOut)
                {
                    nextCombatVoice = (idx + 1) % combatVoices.Length;
                    return idx;
                }
            }

            // 2. Otherwise pick the quietest already-fading voice that is nearly silent
            var quietestFading = -1;
            var quietestVol = float.MaxValue;
            for (var i = 0; i < combatVoices.Length; i++)
            {
                ref var v = ref combatVoices[i];
                if (v.Source != null && v.FadingOut && (v.Source.volume < 0.03f || v.FadeOutRemaining < 0.006f) && v.Source.volume < quietestVol)
                {
                    quietestVol = v.Source.volume;
                    quietestFading = i;
                }
            }

            if (quietestFading >= 0)
            {
                nextCombatVoice = (quietestFading + 1) % combatVoices.Length;
                return quietestFading;
            }

            // 3. All 32 voices actively playing: pick oldest voice of lowest priority to fade out cleanly
            var bestIdx = -1;
            var lowestPrio = (int)incomingPriority;
            var oldestTime = float.MaxValue;
            for (var i = 0; i < combatVoices.Length; i++)
            {
                ref var v = ref combatVoices[i];
                if (v.Source == null) continue;
                var prio = (int)v.Priority;
                if (prio > lowestPrio || (prio == lowestPrio && v.StartTime < oldestTime))
                {
                    lowestPrio = prio;
                    oldestTime = v.StartTime;
                    bestIdx = i;
                }
            }

            if (bestIdx >= 0)
            {
                nextCombatVoice = (bestIdx + 1) % combatVoices.Length;
                return bestIdx;
            }

            return -1;
        }

        private static float ComputeCameraHeightGain(Camera cam)
        {
            if (cam == null)
            {
                return 1f;
            }

            var zoomHeight = Mathf.Clamp(cam.transform.position.y, 4f, 60f);
            var heightNorm = Mathf.InverseLerp(4f, 60f, zoomHeight);
            return Mathf.Lerp(1.0f, 0.22f, Mathf.Pow(heightNorm, 0.85f));
        }

        private static void ComputeSpatial(Vector3? worldPos, out float pan, out float atten)
        {
            pan = 0f;
            var cam = Camera.main;
            var zoomGain = ComputeCameraHeightGain(cam);
            atten = zoomGain;
            if (!worldPos.HasValue || cam == null)
            {
                return;
            }

            var vp = cam.WorldToViewportPoint(worldPos.Value);
            if (vp.z < 0f)
            {
                atten = 0f;
                return;
            }

            var dx = (vp.x - 0.5f) * 2f;
            var dy = (vp.y - 0.5f) * 2f;
            var edgeDist = Mathf.Sqrt(dx * dx + dy * dy);
            if (edgeDist >= 1.22f)
            {
                atten = 0f;
                return;
            }

            pan = Mathf.Clamp((vp.x - 0.5f) * 1.4f, -0.75f, 0.75f);
            var falloffT = Mathf.Clamp01((edgeDist - 0.55f) / 0.67f);
            var spatialAtten = (1f - falloffT) * (1f - falloffT);
            atten = zoomGain * spatialAtten;
        }

        // ---- Public UI API ----

        public static void PlayCameraZoom(bool zoomingIn, float normalizedHeight = 0.5f)
        {
            if (!CanPlay()) return;
            var h = Mathf.Clamp01(normalizedHeight);
            if (zoomingIn)
            {
                var pitch = Mathf.Lerp(1.14f, 0.90f, h);
                instance.PlayInternal(instance.uiSource, "camera_zoom_in", 0.30f, pitch, 0.055f);
            }
            else
            {
                var pitch = Mathf.Lerp(1.06f, 0.84f, h);
                instance.PlayInternal(instance.uiSource, "camera_zoom_out", 0.28f, pitch, 0.055f);
            }
        }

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

        // ---- Public Combat API (32-voice 2.5D spatial pool, rate-limited for large hordes) ----

        public static void PlaySlingThrow(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("sling_throw", 0.34f, 1.0f, 0.06f, worldPos);
        }

        public static void PlaySlingHit(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("sling_hit", 0.32f, 1.0f, 0.055f, worldPos, 0.12f);
        }

        public static void PlaySlingStun(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("sling_stun", 0.48f, 1.0f, 0.09f, worldPos, 0.08f);
        }

        public static void PlaySpearThrow(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("spear_throw", 0.48f, 1.0f, 0.06f, worldPos, 0.08f);
        }

        public static void PlaySpearWhoosh(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("spear_whoosh", 0.38f, 1.0f, 0.065f, worldPos, 0.10f);
        }

        public static void PlaySpearHit(bool special = false, Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            var key = special ? "spear_special" : "spear_hit";
            instance.PlayCombat(key, special ? 0.72f : 0.54f, 1.0f, 0.045f, worldPos, 0.10f);
        }

        public static void PlayArmorCrack(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("armor_crack", 0.64f, 1.0f, 0.07f, worldPos, 0.09f);
        }

        public static void PlayCavemanHit(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("caveman_hit", 0.42f, 1.0f, 0.08f, worldPos, 0.12f);
        }

        public static void PlayBoulderLaunch(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("boulder_launch", 0.56f, 1.0f, 0.12f, worldPos, 0.08f);
        }

        public static void PlayFallingWhistle(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("falling_whistle", 0.44f, 1.0f, 0.16f, worldPos, 0.07f);
        }

        public static void PlayRockImpact(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("rock_impact", 0.74f, 1.0f, 0.12f, worldPos, 0.08f);
        }

        public static void PlayRockQuake(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("rock_quake", 0.80f, 1.0f, 0.18f, worldPos, 0.08f);
        }

        public static void PlayRockShatter(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("rock_shatter", 0.66f, 1.0f, 0.14f, worldPos, 0.10f);
        }

        public static void PlayMammothWindUp(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("mammoth_windup", 0.58f, 1.0f, 0.30f, worldPos, 0.07f);
        }

        public static void PlayMammothCharge(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("mammoth_charge", 0.70f, 1.0f, 0.35f, worldPos, 0.07f);
        }

        public static void PlayMammothStep(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("mammoth_step", 0.42f, 1.0f, 0.12f, worldPos, 0.10f);
        }

        public static void PlayMammothSlam(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("mammoth_slam", 0.84f, 1.0f, 0.22f, worldPos, 0.07f);
        }

        public static void PlayMammothRoar(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("mammoth_roar", 0.76f, 1.0f, 0.40f, worldPos, 0.06f);
        }

        public static void PlayMammothDeath(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("mammoth_death", 0.86f, 1.0f, 0.35f, worldPos, 0.06f);
        }

        public static void PlayShamanHeal(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("shaman_heal", 0.40f, 1.0f, 0.32f, worldPos, 0.06f);
        }

        public static void PlayShamanZap(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("shaman_zap", 0.42f, 1.0f, 0.10f, worldPos, 0.09f);
        }

        public static void PlayUnitDeath(bool heavy = false, Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            var key = heavy ? "unit_death_heavy" : "unit_death";
            instance.PlayCombat(key, heavy ? 0.56f : 0.32f, 1.0f, heavy ? 0.14f : 0.09f, worldPos, 0.10f);
        }

        public static void PlayWallHit(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("wall_hit", 0.58f, 1.0f, 0.14f, worldPos, 0.08f);
        }

        public static void PlayWallBreak(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("wall_break", 0.90f, 1.0f, 0.25f, worldPos, 0.05f);
        }

        public static void PlayTowerPlace(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("tower_place", 0.62f, 1.0f, 0.06f, worldPos, 0.06f);
        }

        public static void PlayTowerRemove(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("tower_remove", 0.54f, 1.0f, 0.06f, worldPos, 0.06f);
        }

        public static void PlayTowerSelect(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "tower_select", 0.48f, 0.97f + UnityEngine.Random.value * 0.06f, 0.04f);
        }

        public static void PlayHordeKill(Vector3? worldPos = null)
        {
            // Regular enemy sounds are intentionally disabled for now.
        }

        public static void PlayBruteKill(Vector3? worldPos = null)
        {
            // Regular enemy sounds are intentionally disabled for now.
        }

        public static void PlayWaveStart()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "wave_start", 0.78f, 1.0f, 0.35f);
        }

        public static void PlayWaveClear()
        {
            if (!CanPlay()) return;
            instance.PlayInternal(instance.uiSource, "wave_clear", 0.84f, 1.0f, 0.35f);
        }

        public static void PlayBossSpawn(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("boss_spawn", 0.94f, 1.0f, 0.50f, worldPos, 0.04f);
        }

        public static void PlayBossSlam(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("boss_slam", 0.88f, 1.0f, 0.26f, worldPos, 0.06f);
        }

        public static void PlayBossDeath(Vector3? worldPos = null)
        {
            if (!CanPlay()) return;
            instance.PlayCombat("boss_death", 0.92f, 1.0f, 0.45f, worldPos, 0.05f);
        }

        public static void SetHordeDensity(float normalizedDensity)
        {
            // Ambient horde enemy sound is intentionally disabled for now.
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

        private static AudioClip CreateZoomWhoosh(bool zoomingIn)
        {
            var duration = zoomingIn ? 0.075f : 0.085f;
            var fStart = zoomingIn ? 250f : 440f;
            var fEnd = zoomingIn ? 540f : 195f;
            var amp = zoomingIn ? 0.26f : 0.24f;
            var phase = 0f;
            var seed = zoomingIn ? 48271u : 71933u;
            var lp = 0f;
            return MakeClip(zoomingIn ? "camera_zoom_in" : "camera_zoom_out", duration, (t, u) =>
            {
                seed = seed * 1664525u + 1013904223u;
                var white = ((seed >> 8) / (float)(1 << 24)) * 2f - 1f;
                var curve = zoomingIn ? Mathf.Pow(u, 0.75f) : Mathf.Pow(u, 1.15f);
                var freq = Mathf.Lerp(fStart, fEnd, curve);
                var alpha = Mathf.Clamp01(freq / (SampleRate * 0.35f));
                lp += (white - lp) * alpha;
                phase += 2f * Mathf.PI * freq / SampleRate;
                var env = Mathf.Sin(Mathf.Min(1f, u * 4f) * Mathf.PI * 0.5f) * Mathf.Pow(1f - u, 1.45f);
                var air = lp * 0.62f + Mathf.Sin(phase) * 0.26f + Mathf.Sin(phase * 1.5f) * 0.12f;
                return air * env * amp;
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

        private static AudioClip CreateWhipSnap(float duration, float fStart, float fEnd, float amp)
        {
            var phase = 0f;
            var seed = 31415u;
            var hp = 0f;
            var prev = 0f;
            return MakeClip("whip_snap", duration, (t, u) =>
            {
                seed = seed * 1664525u + 1013904223u;
                var white = ((seed >> 8) / (float)(1 << 24)) * 2f - 1f;
                hp = 0.85f * (hp + white - prev);
                prev = white;
                var freq = Mathf.Lerp(fStart, fEnd, Mathf.Pow(u, 0.5f));
                phase += 2f * Mathf.PI * freq / SampleRate;
                var crack = hp * Mathf.Exp(-Mathf.Abs(u - 0.18f) * 28f) * 0.72f;
                var tail = Mathf.Sin(phase) * Mathf.Exp(-u * 9.5f) * 0.35f;
                return (crack + tail) * amp;
            });
        }

        private static AudioClip CreateLayeredHit(float duration, float fStart, float fEnd, float amp, float noiseMix)
        {
            var phase = 0f;
            var subPhase = 0f;
            var seed = 91827u;
            var lp = 0f;
            return MakeClip("layered_hit", duration, (t, u) =>
            {
                seed = seed * 1664525u + 1013904223u;
                var white = ((seed >> 8) / (float)(1 << 24)) * 2f - 1f;
                lp += (white - lp) * 0.35f;
                var freq = Mathf.Lerp(fStart, fEnd, Mathf.Pow(u, 0.42f));
                phase += 2f * Mathf.PI * freq / SampleRate;
                subPhase += 2f * Mathf.PI * (freq * 0.5f) / SampleRate;
                var body = (Mathf.Sin(phase) * 0.65f + Mathf.Sin(subPhase) * 0.45f) * Mathf.Exp(-u * 6.8f);
                var transient = (white * 0.6f + lp * 0.4f) * Mathf.Exp(-u * 18f) * noiseMix;
                return (body + transient) * amp;
            });
        }

        private static AudioClip CreateHollowBonk(float duration, float fStart, float fEnd, float amp)
        {
            var phase = 0f;
            return MakeClip("hollow_bonk", duration, (t, u) =>
            {
                var freq = Mathf.Lerp(fStart, fEnd, Mathf.Pow(u, 0.4f));
                phase += 2f * Mathf.PI * freq / SampleRate;
                var env = Mathf.Clamp01(t / 0.004f) * Mathf.Exp(-u * 7.5f);
                var wood = Mathf.Sin(phase) * 0.65f + Mathf.Sin(phase * 2.75f) * 0.25f + Mathf.Sin(phase * 4.1f) * 0.10f;
                return wood * env * amp;
            });
        }

        private static AudioClip CreateArmorCrack(float duration, float amp)
        {
            var phase = 0f;
            var seed = 77123u;
            return MakeClip("armor_crack", duration, (t, u) =>
            {
                seed = seed * 1664525u + 1013904223u;
                var white = ((seed >> 8) / (float)(1 << 24)) * 2f - 1f;
                var freq = Mathf.Lerp(920f, 260f, Mathf.Pow(u, 0.35f));
                phase += 2f * Mathf.PI * freq / SampleRate;
                var ring = (Mathf.Sin(phase) * 0.55f + Mathf.Sin(phase * 2.31f) * 0.30f + Mathf.Sin(phase * 3.77f) * 0.15f) * Mathf.Exp(-u * 9f);
                var crunch = white * Mathf.Exp(-u * 15f) * 0.65f;
                return (ring + crunch) * amp;
            });
        }

        private static AudioClip CreateFallingWhistle(float duration, float fStart, float fEnd, float amp)
        {
            var phase = 0f;
            var seed = 44219u;
            var lp = 0f;
            return MakeClip("falling_whistle", duration, (t, u) =>
            {
                seed = seed * 1664525u + 1013904223u;
                var white = ((seed >> 8) / (float)(1 << 24)) * 2f - 1f;
                var freq = Mathf.Lerp(fStart, fEnd, u * u);
                phase += 2f * Mathf.PI * freq / SampleRate;
                lp += (white - lp) * 0.14f;
                var env = Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI) * (0.4f + 0.6f * u);
                return (Mathf.Sin(phase) * 0.58f + lp * 0.42f) * env * amp;
            });
        }

        private static AudioClip CreateHeavyBoom(float duration, float fStart, float fEnd, float amp, float noiseMix)
        {
            var phase = 0f;
            var subPhase = 0f;
            var seed = 66109u;
            var lp = 0f;
            return MakeClip("heavy_boom", duration, (t, u) =>
            {
                seed = seed * 1664525u + 1013904223u;
                var white = ((seed >> 8) / (float)(1 << 24)) * 2f - 1f;
                lp += (white - lp) * 0.18f;
                var freq = Mathf.Lerp(fStart, fEnd, Mathf.Pow(u, 0.35f));
                phase += 2f * Mathf.PI * freq / SampleRate;
                subPhase += 2f * Mathf.PI * (freq * 0.52f) / SampleRate;
                var punch = (Mathf.Sin(phase) * 0.60f + Mathf.Sin(subPhase) * 0.55f) * Mathf.Exp(-u * 5.2f);
                var rumble = lp * Mathf.Exp(-u * 4.0f) * noiseMix;
                var crack = white * Mathf.Exp(-u * 22f) * (noiseMix * 0.55f);
                return (punch + rumble + crack) * amp;
            });
        }

        private static AudioClip CreateStoneShatter(float duration, float amp)
        {
            var phase = 0f;
            var seed = 23891u;
            return MakeClip("stone_shatter", duration, (t, u) =>
            {
                seed = seed * 1664525u + 1013904223u;
                var white = ((seed >> 8) / (float)(1 << 24)) * 2f - 1f;
                var freq = Mathf.Lerp(420f, 110f, Mathf.Pow(u, 0.45f));
                phase += 2f * Mathf.PI * freq / SampleRate;
                var burst1 = white * Mathf.Exp(-u * 16f) * 0.70f;
                var burst2 = u > 0.18f ? white * Mathf.Exp(-(u - 0.18f) * 18f) * 0.45f : 0f;
                var burst3 = u > 0.36f ? white * Mathf.Exp(-(u - 0.36f) * 15f) * 0.30f : 0f;
                var body = Mathf.Sin(phase) * Mathf.Exp(-u * 9f) * 0.45f;
                return (body + burst1 + burst2 + burst3) * amp;
            });
        }

        private static AudioClip CreateMammothTrumpet(float duration, float fStart, float fEnd, float amp)
        {
            var phase = 0f;
            var seed = 55109u;
            var lp = 0f;
            return MakeClip("mammoth_trumpet", duration, (t, u) =>
            {
                seed = seed * 1664525u + 1013904223u;
                var white = ((seed >> 8) / (float)(1 << 24)) * 2f - 1f;
                lp += (white - lp) * 0.12f;
                var vib = 1f + 0.05f * Mathf.Sin(2f * Mathf.PI * 16f * t);
                var freq = Mathf.Lerp(fStart, fEnd, Mathf.Pow(u, 0.55f)) * vib;
                phase += 2f * Mathf.PI * freq / SampleRate;
                var brass = Mathf.Sin(phase) * 0.55f + Mathf.Sin(phase * 2f) * 0.30f + Mathf.Sin(phase * 3f) * 0.18f;
                var env = Mathf.Clamp01(u / 0.10f) * Mathf.Exp(-u * 2.8f);
                return (brass * 0.80f + lp * 0.25f) * env * amp;
            });
        }

        private static AudioClip CreateCrystalZap(float duration, float amp)
        {
            var phase = 0f;
            var seed = 81203u;
            return MakeClip("crystal_zap", duration, (t, u) =>
            {
                seed = seed * 1664525u + 1013904223u;
                var white = ((seed >> 8) / (float)(1 << 24)) * 2f - 1f;
                var freq = Mathf.Lerp(1480f, 520f, Mathf.Pow(u, 0.45f));
                phase += 2f * Mathf.PI * freq / SampleRate;
                var chime = (Mathf.Sin(phase) * 0.65f + Mathf.Sin(phase * 2.02f) * 0.25f) * Mathf.Exp(-u * 8.5f);
                var fizz = white * Mathf.Exp(-u * 14f) * 0.22f;
                return (chime + fizz) * amp;
            });
        }

        private static AudioClip CreateUnitDeath(float duration, float fStart, float fEnd, float amp)
        {
            var phase = 0f;
            var seed = 10947u;
            var lp = 0f;
            return MakeClip("unit_death", duration, (t, u) =>
            {
                seed = seed * 1664525u + 1013904223u;
                var white = ((seed >> 8) / (float)(1 << 24)) * 2f - 1f;
                lp += (white - lp) * 0.22f;
                var freq = Mathf.Lerp(fStart, fEnd, Mathf.Pow(u, 0.5f));
                phase += 2f * Mathf.PI * freq / SampleRate;
                var grunt = (Mathf.Sin(phase) * 0.62f + Mathf.Sin(phase * 1.5f) * 0.24f) * Mathf.Exp(-u * 6.5f);
                var thud = lp * Mathf.Exp(-u * 10f) * 0.35f;
                return (grunt + thud) * amp;
            });
        }
    }
}
