using System.Collections.Generic;
using UnityEngine;

namespace TowerDefense.Runtime
{
    /// <summary>
    /// Global 8-slot dynamic point-light manager for stylized custom shaders
    /// (HordeIndirect, StyleScenery, StyleSkinned, StyleShaman, RoadSurface).
    /// Uploads _TdLightPosRadius[8], _TdLightColor[8], and _TdLightCount once per frame
    /// so impacts, fires, and spells illuminate thousands of GPU-instanced units with zero ForwardAdd passes.
    /// </summary>
    public sealed class DynamicLightManager : MonoBehaviour
    {
        public const int MaxLights = 8;

        private static readonly int PosRadiusArrayId = Shader.PropertyToID("_TdLightPosRadius");
        private static readonly int ColorArrayId = Shader.PropertyToID("_TdLightColor");
        private static readonly int CountId = Shader.PropertyToID("_TdLightCount");

        private static DynamicLightManager instance;

        private struct FlashLight
        {
            public Vector3 Position;
            public Color Color;
            public float Radius;
            public float PeakIntensity;
            public float Age;
            public float Duration;
        }

        private sealed class PersistentEmitter
        {
            public int Id;
            public Transform Target;
            public Vector3 LocalOffset;
            public Vector3 WorldPosition;
            public Color Color;
            public float Radius;
            public float Intensity;
            public float FlickerAmount;
            public float FlickerSpeed;
            public float Seed;
        }

        private struct Candidate
        {
            public Vector4 PosRadius;
            public Vector4 ColorIntensity;
            public float Score;
        }

        private readonly List<FlashLight> flashes = new(16);
        private readonly List<PersistentEmitter> emitters = new(16);
        private readonly List<Candidate> candidates = new(32);
        private readonly Vector4[] posRadiusBuffer = new Vector4[MaxLights];
        private readonly Vector4[] colorBuffer = new Vector4[MaxLights];
        private int nextEmitterId = 1;

        public static void EnsureInitialized()
        {
            if (instance != null)
            {
                return;
            }

            var existing = FindFirstObjectByType<DynamicLightManager>();
            if (existing != null)
            {
                instance = existing;
                return;
            }

            var go = new GameObject("DynamicLightManager");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<DynamicLightManager>();
        }

        /// <summary>Triggers a short decaying point-light flash (explosions, impacts, spells).</summary>
        public static void Flash(Vector3 position, Color color, float radius, float intensity, float duration)
        {
            if (EffectsQuality.SkipAnimations || radius <= 0.05f || intensity <= 0.001f || duration <= 0.005f)
            {
                return;
            }

            EnsureInitialized();
            if (instance == null)
            {
                return;
            }

            var flash = new FlashLight
            {
                Position = position,
                Color = color,
                Radius = radius,
                PeakIntensity = intensity,
                Age = 0f,
                Duration = duration
            };

            if (instance.flashes.Count >= 16)
            {
                var replaceIdx = 0;
                var lowestRemain = float.MaxValue;
                for (var i = 0; i < instance.flashes.Count; i++)
                {
                    var rem = instance.flashes[i].Duration - instance.flashes[i].Age;
                    if (rem < lowestRemain)
                    {
                        lowestRemain = rem;
                        replaceIdx = i;
                    }
                }

                instance.flashes[replaceIdx] = flash;
            }
            else
            {
                instance.flashes.Add(flash);
            }
        }

        /// <summary>Registers a persistent flickering light attached to a Transform (hearth, burning rock, fire patch).</summary>
        public static int RegisterEmitter(
            Transform target,
            Vector3 localOffset,
            Color color,
            float radius,
            float intensity,
            float flickerAmount = 0.18f,
            float flickerSpeed = 7.5f)
        {
            if (target == null || radius <= 0.05f || intensity <= 0.001f)
            {
                return 0;
            }

            EnsureInitialized();
            if (instance == null)
            {
                return 0;
            }

            var id = instance.nextEmitterId++;
            instance.emitters.Add(new PersistentEmitter
            {
                Id = id,
                Target = target,
                LocalOffset = localOffset,
                WorldPosition = target.TransformPoint(localOffset),
                Color = color,
                Radius = radius,
                Intensity = intensity,
                FlickerAmount = Mathf.Clamp01(flickerAmount),
                FlickerSpeed = Mathf.Max(0.1f, flickerSpeed),
                Seed = (id * 1.6180339f) % 10f
            });
            return id;
        }

        /// <summary>Updates a registered emitter's world position, radius, and intensity.</summary>
        public static void UpdateEmitter(int id, Vector3 worldPosition, float radius, float intensity)
        {
            if (id <= 0 || instance == null)
            {
                return;
            }

            for (var i = 0; i < instance.emitters.Count; i++)
            {
                var emitter = instance.emitters[i];
                if (emitter.Id == id)
                {
                    emitter.WorldPosition = worldPosition;
                    emitter.Radius = radius;
                    emitter.Intensity = intensity;
                    return;
                }
            }
        }

        public static void UnregisterEmitter(int id)
        {
            if (id <= 0 || instance == null)
            {
                return;
            }

            for (var i = instance.emitters.Count - 1; i >= 0; i--)
            {
                if (instance.emitters[i].Id == id)
                {
                    instance.emitters.RemoveAt(i);
                    return;
                }
            }
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            UploadEmpty();
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                UploadEmpty();
                instance = null;
            }
        }

        private void LateUpdate()
        {
            if (EffectsQuality.SkipAnimations)
            {
                flashes.Clear();
                UploadEmpty();
                return;
            }

            var dt = Time.unscaledDeltaTime;
            var time = Time.unscaledTime;
            var focus = GetCameraFocus();
            candidates.Clear();

            for (var i = flashes.Count - 1; i >= 0; i--)
            {
                var flash = flashes[i];
                flash.Age += dt;
                if (flash.Age >= flash.Duration)
                {
                    flashes.RemoveAt(i);
                    continue;
                }

                flashes[i] = flash;
                var u = Mathf.Clamp01(flash.Age / flash.Duration);
                var env = (1f - u) * (1f - u);
                var intensity = flash.PeakIntensity * env;
                if (intensity <= 0.005f)
                {
                    continue;
                }

                var dist = Vector2.Distance(new Vector2(flash.Position.x, flash.Position.z), focus);
                var score = (intensity * flash.Radius * 2.5f) / (1f + dist * 0.08f);
                candidates.Add(new Candidate
                {
                    PosRadius = new Vector4(flash.Position.x, flash.Position.y, flash.Position.z, flash.Radius),
                    ColorIntensity = new Vector4(flash.Color.r, flash.Color.g, flash.Color.b, intensity),
                    Score = score
                });
            }

            for (var i = emitters.Count - 1; i >= 0; i--)
            {
                var emitter = emitters[i];
                if (emitter.Target == null)
                {
                    emitters.RemoveAt(i);
                    continue;
                }

                if (!emitter.Target.gameObject.activeInHierarchy || emitter.Intensity <= 0.005f || emitter.Radius <= 0.05f)
                {
                    continue;
                }

                var pos = emitter.Target.TransformPoint(emitter.LocalOffset);
                emitter.WorldPosition = pos;
                var flicker = 1f - emitter.FlickerAmount *
                    (0.5f + 0.5f * Mathf.Sin(time * emitter.FlickerSpeed + emitter.Seed) *
                     Mathf.Sin(time * emitter.FlickerSpeed * 0.63f + emitter.Seed * 2.1f));
                var intensity = emitter.Intensity * flicker;
                var dist = Vector2.Distance(new Vector2(pos.x, pos.z), focus);
                var score = (intensity * emitter.Radius) / (1f + dist * 0.1f);
                candidates.Add(new Candidate
                {
                    PosRadius = new Vector4(pos.x, pos.y, pos.z, emitter.Radius),
                    ColorIntensity = new Vector4(emitter.Color.r, emitter.Color.g, emitter.Color.b, intensity),
                    Score = score
                });
            }

            var count = Mathf.Min(MaxLights, candidates.Count);
            if (candidates.Count > MaxLights)
            {
                // Partial selection of top MaxLights by score (no allocation).
                for (var i = 0; i < MaxLights; i++)
                {
                    var best = i;
                    var bestScore = candidates[i].Score;
                    for (var j = i + 1; j < candidates.Count; j++)
                    {
                        if (candidates[j].Score > bestScore)
                        {
                            bestScore = candidates[j].Score;
                            best = j;
                        }
                    }

                    if (best != i)
                    {
                        (candidates[i], candidates[best]) = (candidates[best], candidates[i]);
                    }
                }
            }

            for (var i = 0; i < count; i++)
            {
                posRadiusBuffer[i] = candidates[i].PosRadius;
                colorBuffer[i] = candidates[i].ColorIntensity;
            }

            for (var i = count; i < MaxLights; i++)
            {
                posRadiusBuffer[i] = Vector4.zero;
                colorBuffer[i] = Vector4.zero;
            }

            Shader.SetGlobalVectorArray(PosRadiusArrayId, posRadiusBuffer);
            Shader.SetGlobalVectorArray(ColorArrayId, colorBuffer);
            Shader.SetGlobalInt(CountId, count);
        }

        private void UploadEmpty()
        {
            for (var i = 0; i < MaxLights; i++)
            {
                posRadiusBuffer[i] = Vector4.zero;
                colorBuffer[i] = Vector4.zero;
            }

            Shader.SetGlobalVectorArray(PosRadiusArrayId, posRadiusBuffer);
            Shader.SetGlobalVectorArray(ColorArrayId, colorBuffer);
            Shader.SetGlobalInt(CountId, 0);
        }

        private static Vector2 GetCameraFocus()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                return Vector2.zero;
            }

            var ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            var plane = new Plane(Vector3.up, Vector3.zero);
            if (plane.Raycast(ray, out var enter))
            {
                var pt = ray.GetPoint(enter);
                return new Vector2(pt.x, pt.z);
            }

            return new Vector2(cam.transform.position.x, cam.transform.position.z);
        }
    }
}
