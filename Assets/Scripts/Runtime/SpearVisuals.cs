using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TowerDefense.Runtime
{
    internal sealed class SpearVisuals : MonoBehaviour
    {
        private const float StuckSpearSeconds = 4f;
        private const float StuckSpearSinkSeconds = 0.5f;
        private const float StuckSpearTiltDegrees = 55f;
        private const float StuckBuryDepth = 0.24f;
        private const int MaximumStuckSpears = 40;
        private const float HeavyFlashSeconds = 0.22f;

        private static readonly List<SpearVisuals> ActiveStuckSpears = new();
        private static readonly Queue<SpearVisuals> StuckSpearPool = new();
        private static readonly Color HeavyFlashColor = new(0.92f, 0.16f, 0.12f, 1f);
        private static Material poisonedSpearMaterial;

        private enum Kind
        {
            StuckSpear,
            HeavyFlash
        }

        private Kind kind;
        private float elapsed;
        private float lifetime;
        private Transform model;
        private Renderer modelRenderer;
        private Vector3 stuckPosition;
        private bool active;

        public static int DustCloudsSpawned { get; private set; }
        public static int SpearsStuck { get; private set; }
        public static int HeavyFlashesSpawned { get; private set; }

        private static Material GetPoisonedSpearMaterial()
        {
            if (poisonedSpearMaterial != null)
            {
                return poisonedSpearMaterial;
            }

            poisonedSpearMaterial = new Material(SpearModel.Material) { name = "StuckPoisonedSpear" };
            poisonedSpearMaterial.SetColor("_Color", new Color(0.55f, 0.92f, 0.38f, 1f));
            return poisonedSpearMaterial;
        }

        // Pooled dust kick around the hunter's feet on spear throw.
        public static void SpawnThrowDust(Vector3 feet)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            DustCloudsSpawned++;
            SpecialEffectVisuals.SpawnDustPuff(feet + Vector3.up * 0.08f, Vector3.up * 0.55f, 0.52f, 5);
        }

        // Pooled textured SpearModel stuck in the ground with a 0.25s damped 70 rad/s bite-in shudder.
        public static void SpawnStuckSpear(Vector3 groundPoint, Vector3 flightDirection, Color color)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            flightDirection.y = 0f;
            if (flightDirection.sqrMagnitude < 0.0001f)
            {
                flightDirection = Vector3.forward;
            }
            flightDirection.Normalize();

            SpearsStuck++;
            groundPoint.y = 0f;

            var visual = RentStuckSpear();
            visual.kind = Kind.StuckSpear;
            visual.elapsed = 0f;
            visual.lifetime = StuckSpearSeconds;
            visual.active = true;

            var isPoisoned = color.g > color.r + 0.15f && color.g > color.b + 0.15f;
            if (visual.modelRenderer != null)
            {
                visual.modelRenderer.sharedMaterial = isPoisoned ? GetPoisonedSpearMaterial() : SpearModel.Material;
            }

            // Tip points down along flight, buried into ground; shaft leans back toward the thrower.
            var pointing = Quaternion.LookRotation(flightDirection, Vector3.up) * Quaternion.Euler(StuckSpearTiltDegrees, 0f, 0f);
            var down = pointing * Vector3.forward;
            visual.stuckPosition = groundPoint + down * (StuckBuryDepth / Mathf.Max(0.1f, -down.y));
            visual.transform.SetPositionAndRotation(visual.stuckPosition, pointing);
            if (visual.model != null)
            {
                visual.model.localRotation = Quaternion.identity;
            }
            visual.gameObject.SetActive(true);

            SpecialEffectVisuals.SpawnRockChips(groundPoint + Vector3.up * 0.05f, -flightDirection, 4, 2.8f);
            SpecialEffectVisuals.SpawnDustPuff(groundPoint + Vector3.up * 0.05f, Vector3.up * 0.45f, 0.42f, 2);

            ActiveStuckSpears.RemoveAll(item => item == null || !item.active);
            ActiveStuckSpears.Add(visual);
            while (ActiveStuckSpears.Count > MaximumStuckSpears)
            {
                var oldest = ActiveStuckSpears[0];
                ActiveStuckSpears.RemoveAt(0);
                if (oldest != null)
                {
                    oldest.ReleaseStuckSpear();
                }
            }
        }

        private static SpearVisuals RentStuckSpear()
        {
            while (StuckSpearPool.Count > 0)
            {
                var pooled = StuckSpearPool.Dequeue();
                if (pooled != null)
                {
                    return pooled;
                }
            }

            var go = new GameObject("StuckSpear");
            var visual = go.AddComponent<SpearVisuals>();
            visual.model = SpearModel.Create(go.transform, "Spear");
            visual.model.localScale = Vector3.one * 0.92f;
            visual.modelRenderer = visual.model.GetComponent<Renderer>();
            if (visual.modelRenderer != null)
            {
                visual.modelRenderer.shadowCastingMode = ShadowCastingMode.On;
            }
            return visual;
        }

        private void ReleaseStuckSpear()
        {
            if (!active)
            {
                return;
            }

            active = false;
            gameObject.SetActive(false);
            StuckSpearPool.Enqueue(this);
        }

        // A short red burst on a heavy goblin hit by the big-game hunters.
        public static void SpawnHeavyHitFlash(Vector3 position)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            HeavyFlashesSpawned++;
            SpecialEffectVisuals.SpawnCritBurst(position);
            DynamicLightManager.Flash(position + Vector3.up * 0.7f, HeavyFlashColor, 3.2f, 1.35f, HeavyFlashSeconds);
        }

        // The physics module is not in the project, so colliders are found by their type name.
        internal static void RemoveColliders(GameObject go)
        {
            var components = go.GetComponents<Component>();
            for (var i = components.Length - 1; i >= 0; i--)
            {
                var component = components[i];
                if (component != null && component.GetType().Name.Contains("Collider"))
                {
                    Destroy(component);
                }
            }
        }

        public static void ResetCounters()
        {
            DustCloudsSpawned = 0;
            SpearsStuck = 0;
            HeavyFlashesSpawned = 0;
        }

        private void Update()
        {
            if (!active || kind != Kind.StuckSpear)
            {
                return;
            }

            elapsed += Time.deltaTime;
            if (model != null)
            {
                // 0.25s damped 70 rad/s shaft vibration as the spear bites into the ground.
                var shake = elapsed < 0.25f ? Mathf.Sin(elapsed * 70f) * (0.25f - elapsed) * 14f : 0f;
                model.localRotation = Quaternion.Euler(shake, 0f, 0f);
            }

            var sinkStart = Mathf.Max(0.1f, lifetime - StuckSpearSinkSeconds);
            if (elapsed > sinkStart)
            {
                var sink = Mathf.Clamp01((elapsed - sinkStart) / StuckSpearSinkSeconds);
                transform.position = stuckPosition + transform.forward * (SpearModel.Length * 0.92f * sink * sink);
                if (sink >= 1f)
                {
                    ReleaseStuckSpear();
                }
            }
        }
    }
}
