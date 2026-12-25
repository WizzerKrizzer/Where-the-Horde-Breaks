using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TowerDefense.Runtime
{
    public sealed class HordeProjectileVisual : MonoBehaviour
    {
        private enum Archetype
        {
            Stone,
            Boulder,
            Spear,
            Pebble
        }

        private static readonly Dictionary<uint, HordeProjectileVisual> ActiveProjectiles = new();
        private static readonly Queue<HordeProjectileVisual>[] Pools =
        {
            new(), new(), new(), new()
        };

        private const int PrewarmStone = 24;
        private const int PrewarmBoulder = 8;
        private const int PrewarmSpear = 16;
        private const int PrewarmPebble = 24;

        private const float StoneGravity = 24f;
        private const float SpearGravity = 10f;
        private const float BoulderGravity = 18f;

        private static bool prewarmed;
        private static Material poisonedSpearMaterial;
        private static Material trailMaterial;
        private static MaterialPropertyBlock colorBlock;

        private Archetype archetype;
        private Transform visualChild;
        private Renderer visualRenderer;
        private TrailRenderer trail;
        private Transform groundShadow;
        private float baseShadowRadius;

        private Vector3 start;
        private Vector3 end;
        private float duration;
        private float impactRadius;
        private float elapsed;
        private bool arc;
        private float gravity;
        private float maxArcApex;
        private Color impactColor;
        private Action<Vector3, Vector3> travelCallback;
        private Vector3 previousPosition;
        private uint projectileId;
        private bool spear;
        private Action<Vector3, Vector3> stoppedCallback;
        private bool stopped;
        private float hop;
        private Action<Vector3> landedCallback;
        private Vector3 spinAxis;
        private float spinSpeed;
        private bool inUse;

        private static void EnsurePrewarmed()
        {
            if (prewarmed)
            {
                return;
            }

            prewarmed = true;
            Prewarm(Archetype.Stone, PrewarmStone);
            Prewarm(Archetype.Boulder, PrewarmBoulder);
            Prewarm(Archetype.Spear, PrewarmSpear);
            Prewarm(Archetype.Pebble, PrewarmPebble);
        }

        private static void Prewarm(Archetype type, int count)
        {
            var pool = Pools[(int)type];
            while (pool.Count < count)
            {
                var item = CreatePooled(type);
                item.gameObject.SetActive(false);
                pool.Enqueue(item);
            }
        }

        private static HordeProjectileVisual Rent(Archetype type)
        {
            EnsurePrewarmed();
            var pool = Pools[(int)type];
            while (pool.Count > 0)
            {
                var item = pool.Dequeue();
                if (item != null)
                {
                    return item;
                }
            }

            return CreatePooled(type);
        }

        private static HordeProjectileVisual CreatePooled(Archetype type)
        {
            var go = new GameObject(type switch
            {
                Archetype.Boulder => "HordeBoulderVisual",
                Archetype.Spear => "HordeSpearVisual",
                Archetype.Pebble => "HordePebbleVisual",
                _ => "HordeProjectileVisual"
            });

            var visual = go.AddComponent<HordeProjectileVisual>();
            visual.archetype = type;

            var child = new GameObject("Mesh");
            child.transform.SetParent(go.transform, false);
            visual.visualChild = child.transform;

            var filter = child.AddComponent<MeshFilter>();
            var renderer = child.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            visual.visualRenderer = renderer;

            switch (type)
            {
                case Archetype.Spear:
                    filter.sharedMesh = SpearModel.Mesh;
                    renderer.sharedMaterial = SpearModel.Material;
                    child.transform.localScale = Vector3.one * 0.92f;
                    visual.baseShadowRadius = 0.24f;
                    break;
                case Archetype.Boulder:
                    filter.sharedMesh = LowPolyShapes.Puff;
                    renderer.sharedMaterial = BootstrapMaterials.Get(PlaceholderPalette.Grey(.369f));
                    child.transform.localScale = new Vector3(0.42f, 0.34f, 0.39f);
                    visual.baseShadowRadius = 0.48f;
                    break;
                case Archetype.Pebble:
                    filter.sharedMesh = LowPolyShapes.Gem;
                    renderer.sharedMaterial = BootstrapMaterials.Get(PlaceholderPalette.Grey(.841f));
                    child.transform.localScale = Vector3.one * 0.14f;
                    visual.baseShadowRadius = 0.14f;
                    break;
                default:
                    filter.sharedMesh = LowPolyShapes.Gem;
                    renderer.sharedMaterial = BootstrapMaterials.Get(PlaceholderPalette.Grey(.841f));
                    child.transform.localScale = new Vector3(0.18f, 0.14f, 0.21f);
                    visual.baseShadowRadius = 0.19f;
                    break;
            }

            visual.trail = ConfigureTrail(go, type);

            // SpearModel uses StyleSkinned.shader which already projects a planar shadow onto the ground.
            if (type != Archetype.Spear)
            {
                var shadowGo = GroundContactShadow.AttachDisc(go.transform, Vector3.zero, visual.baseShadowRadius, visual.baseShadowRadius,
                    type == Archetype.Boulder ? 1.1f : 0.85f, 0.03f);
                if (shadowGo != null)
                {
                    shadowGo.transform.SetParent(null, true);
                    shadowGo.SetActive(false);
                    visual.groundShadow = shadowGo.transform;
                }
            }

            return visual;
        }

        private static TrailRenderer ConfigureTrail(GameObject go, Archetype type)
        {
            var tr = go.AddComponent<TrailRenderer>();
            tr.shadowCastingMode = ShadowCastingMode.Off;
            tr.receiveShadows = false;
            tr.minVertexDistance = 0.08f;
            tr.numCornerVertices = 0;
            tr.numCapVertices = 0;
            tr.alignment = LineAlignment.View;
            tr.textureMode = LineTextureMode.Stretch;
            tr.sharedMaterial = GetTrailMaterial();

            float startWidth;
            float time;
            Color headColor;
            switch (type)
            {
                case Archetype.Boulder:
                    startWidth = 0.24f;
                    time = 0.13f;
                    headColor = new Color(0.86f, 0.78f, 0.64f, 0.52f);
                    break;
                case Archetype.Spear:
                    startWidth = 0.09f;
                    time = 0.11f;
                    headColor = new Color(0.95f, 0.90f, 0.78f, 0.58f);
                    break;
                case Archetype.Pebble:
                    startWidth = 0.06f;
                    time = 0.08f;
                    headColor = new Color(0.84f, 0.80f, 0.72f, 0.42f);
                    break;
                default:
                    startWidth = 0.09f;
                    time = 0.09f;
                    headColor = new Color(0.92f, 0.86f, 0.74f, 0.50f);
                    break;
            }

            tr.time = time;
            tr.widthCurve = new AnimationCurve(new Keyframe(0f, startWidth), new Keyframe(1f, 0f));
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(headColor, 0f), new GradientColorKey(headColor, 1f) },
                new[] { new GradientAlphaKey(headColor.a, 0f), new GradientAlphaKey(0f, 1f) });
            tr.colorGradient = grad;
            tr.emitting = false;
            return tr;
        }

        private static Material GetTrailMaterial()
        {
            if (trailMaterial != null)
            {
                return trailMaterial;
            }

            var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended");
            trailMaterial = shader != null
                ? new Material(shader) { name = "HordeProjectileTrail" }
                : BootstrapMaterials.GetUnlit(new Color(0.92f, 0.86f, 0.74f, 0.5f));
            return trailMaterial;
        }

        private static Material GetPoisonedSpearMaterial()
        {
            if (poisonedSpearMaterial != null)
            {
                return poisonedSpearMaterial;
            }

            poisonedSpearMaterial = new Material(SpearModel.Material) { name = "PoisonedTowerSpear" };
            poisonedSpearMaterial.SetColor("_Color", new Color(0.55f, 0.92f, 0.38f, 1f));
            return poisonedSpearMaterial;
        }

        public static void SpawnPebble(Vector3 from, Vector3 to, Color color, float travelDuration, float hopHeight, float size,
            Action<Vector3> onLanded = null)
        {
            if (EffectsQuality.SkipAnimations && onLanded == null)
            {
                return;
            }

            var visual = Rent(Archetype.Pebble);
            visual.visualChild.localScale = Vector3.one * Mathf.Max(0.08f, size * 1.45f);
            visual.ApplyTint(color, false);
            visual.hop = hopHeight;
            visual.landedCallback = onLanded;
            var dur = Mathf.Max(0.04f, travelDuration);
            var hopGravity = hopHeight > 0.001f ? Mathf.Max(StoneGravity, 8f * hopHeight / (dur * dur)) : StoneGravity;
            visual.Initialize(from, to, color, false, false, dur, 0.05f, hopGravity, 1.5f, null, 0u, null);
        }

        public static void Spawn(Vector3 from, Vector3 to, Color color, bool arcProjectile)
        {
            Spawn(from, to, color, arcProjectile, arcProjectile ? 0.42f : 0.16f, arcProjectile ? 0.95f : 0.16f);
        }

        public static void Spawn(Vector3 from, Vector3 to, Color color, bool arcProjectile, float travelDuration, float markerRadius)
        {
            Spawn(from, to, color, arcProjectile, travelDuration, markerRadius, null);
        }

        public static void Spawn(Vector3 from, Vector3 to, Color color, bool arcProjectile, float travelDuration, float markerRadius, Action<Vector3, Vector3> onTravel, uint trackedProjectileId = 0u)
        {
            if (EffectsQuality.SkipAnimations && onTravel == null)
            {
                return;
            }

            var type = arcProjectile ? Archetype.Boulder : Archetype.Stone;
            var visual = Rent(type);
            visual.ApplyTint(color, false);
            visual.hop = 0f;
            visual.landedCallback = null;
            var g = arcProjectile ? BoulderGravity : StoneGravity;
            var maxApex = arcProjectile ? 5.2f : 2.2f;
            visual.Initialize(from, to, color, arcProjectile, false, travelDuration, markerRadius, g, maxApex, onTravel, trackedProjectileId, null);
        }

        public static void SpawnSpear(Vector3 from, Vector3 groundEnd, Color color, float travelDuration, Action<Vector3, Vector3> onTravel, uint trackedProjectileId, Action<Vector3, Vector3> onStopped)
        {
            var visual = Rent(Archetype.Spear);
            var isPoisoned = color.g > color.r + 0.15f && color.g > color.b + 0.15f;
            visual.ApplyTint(color, isPoisoned);
            visual.hop = 0f;
            visual.landedCallback = null;
            groundEnd.y = 0f;
            visual.Initialize(from, groundEnd, color, false, true, travelDuration, 0.1f, SpearGravity, 0.42f, onTravel, trackedProjectileId, onStopped);
        }

        public static void CompleteProjectile(uint trackedProjectileId)
        {
            if (trackedProjectileId != 0u && ActiveProjectiles.TryGetValue(trackedProjectileId, out var visual) && visual != null)
            {
                visual.Stop();
                visual.ReleaseToPool();
            }
        }

        private void ApplyTint(Color color, bool poisonedSpear)
        {
            if (visualRenderer == null)
            {
                return;
            }

            if (archetype == Archetype.Spear)
            {
                visualRenderer.sharedMaterial = poisonedSpear ? GetPoisonedSpearMaterial() : SpearModel.Material;
                if (trail != null)
                {
                    var headColor = poisonedSpear
                        ? new Color(0.45f, 0.88f, 0.28f, 0.65f)
                        : new Color(0.95f, 0.90f, 0.78f, 0.58f);
                    var grad = new Gradient();
                    grad.SetKeys(
                        new[] { new GradientColorKey(headColor, 0f), new GradientColorKey(headColor, 1f) },
                        new[] { new GradientAlphaKey(headColor.a, 0f), new GradientAlphaKey(0f, 1f) });
                    trail.colorGradient = grad;
                }
                return;
            }

            colorBlock ??= new MaterialPropertyBlock();
            visualRenderer.GetPropertyBlock(colorBlock);
            colorBlock.SetColor("_Color", color);
            colorBlock.SetColor("_BaseColor", color);
            visualRenderer.SetPropertyBlock(colorBlock);
        }

        private void Stop()
        {
            if (stopped)
            {
                return;
            }

            stopped = true;
            var direction = end - start;
            direction.y = 0f;
            var ground = transform.position;
            ground.y = 0f;
            stoppedCallback?.Invoke(ground, direction);
        }

        private void Initialize(
            Vector3 from,
            Vector3 to,
            Color color,
            bool arcProjectile,
            bool isSpear,
            float travelDuration,
            float markerRadius,
            float gravityAccel,
            float apexCap,
            Action<Vector3, Vector3> onTravel,
            uint trackedProjectileId,
            Action<Vector3, Vector3> onStopped)
        {
            start = from;
            end = to;
            arc = arcProjectile;
            spear = isSpear;
            impactColor = color;
            duration = Mathf.Max(0.04f, travelDuration);
            impactRadius = Mathf.Max(0.05f, markerRadius);
            gravity = gravityAccel;
            maxArcApex = apexCap;
            elapsed = 0f;
            stopped = false;
            travelCallback = onTravel;
            stoppedCallback = onStopped;
            previousPosition = start;
            projectileId = trackedProjectileId;
            if (projectileId != 0u)
            {
                ActiveProjectiles[projectileId] = this;
            }

            transform.position = start;
            var initialVelocity = EvaluatePosition(0.02f) - start;
            if (initialVelocity.sqrMagnitude > 1e-6f)
            {
                transform.rotation = Quaternion.LookRotation(initialVelocity.normalized, Vector3.up);
            }

            if (visualChild != null)
            {
                if (spear)
                {
                    visualChild.localRotation = Quaternion.identity;
                    spinSpeed = 0f;
                }
                else
                {
                    visualChild.localRotation = UnityEngine.Random.rotation;
                    spinAxis = UnityEngine.Random.onUnitSphere;
                    spinSpeed = archetype == Archetype.Boulder
                        ? UnityEngine.Random.Range(380f, 560f)
                        : UnityEngine.Random.Range(540f, 900f);
                }
            }

            inUse = true;
            gameObject.SetActive(true);

            if (trail != null)
            {
                trail.Clear();
                trail.emitting = !EffectsQuality.SkipAnimations;
            }

            if (groundShadow != null)
            {
                groundShadow.gameObject.SetActive(!EffectsQuality.SkipAnimations);
                UpdateGroundShadow(start);
            }
        }

        private Vector3 EvaluatePosition(float t)
        {
            var position = Vector3.Lerp(start, end, t);
            var rawApex = 0.125f * gravity * duration * duration;
            if (arc)
            {
                rawApex = Mathf.Clamp(rawApex, 1.55f, maxArcApex);
            }
            else if (spear)
            {
                rawApex = Mathf.Min(rawApex, maxArcApex);
            }
            else
            {
                rawApex = Mathf.Min(rawApex, maxArcApex);
            }

            // True gravity parabola: 0.5 * g * T^2 * t * (1 - t) = 4 * apex * t * (1 - t).
            position.y += 4f * rawApex * t * (1f - t);
            return position;
        }

        private void UpdateGroundShadow(Vector3 worldPos)
        {
            if (groundShadow == null)
            {
                return;
            }

            var altitude = Mathf.Max(0f, worldPos.y);
            var factor = Mathf.Lerp(1f, 0.42f, Mathf.Clamp01(altitude / 4.5f));
            var r = baseShadowRadius * factor;
            groundShadow.position = new Vector3(worldPos.x, 0.03f, worldPos.z);
            groundShadow.rotation = Quaternion.identity;
            groundShadow.localScale = new Vector3(r, 1f, r);
        }

        private void ReleaseToPool()
        {
            if (!inUse)
            {
                return;
            }

            inUse = false;
            if (projectileId != 0u && ActiveProjectiles.TryGetValue(projectileId, out var visual) && visual == this)
            {
                ActiveProjectiles.Remove(projectileId);
            }

            projectileId = 0u;
            travelCallback = null;
            stoppedCallback = null;
            landedCallback = null;

            if (trail != null)
            {
                trail.emitting = false;
                trail.Clear();
            }

            if (groundShadow != null)
            {
                groundShadow.gameObject.SetActive(false);
            }

            gameObject.SetActive(false);
            Pools[(int)archetype].Enqueue(this);
        }

        private void OnDestroy()
        {
            if (projectileId != 0u && ActiveProjectiles.TryGetValue(projectileId, out var visual) && visual == this)
            {
                ActiveProjectiles.Remove(projectileId);
            }

            if (groundShadow != null)
            {
                Destroy(groundShadow.gameObject);
            }
        }

        private void Update()
        {
            if (!inUse)
            {
                return;
            }

            var dt = Time.deltaTime;
            elapsed += dt;
            var t = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, duration));
            var position = EvaluatePosition(t);

            transform.position = position;
            travelCallback?.Invoke(previousPosition, position);

            var velocity = position - previousPosition;
            if (velocity.sqrMagnitude > 1e-6f)
            {
                transform.rotation = Quaternion.LookRotation(velocity.normalized, Vector3.up);
            }

            if (spinSpeed > 0f && visualChild != null)
            {
                visualChild.Rotate(spinAxis * (spinSpeed * dt), Space.Self);
            }

            UpdateGroundShadow(position);
            previousPosition = position;

            if (t >= 1f)
            {
                if (arc)
                {
                    SpecialEffectVisuals.SpawnDustRing(end, Mathf.Max(0.6f, impactRadius), 8);
                }
                if (spear)
                {
                    Stop();
                }
                if (hop > 0f)
                {
                    SpecialEffectVisuals.SpawnPuff(end, 0.7f);
                    landedCallback?.Invoke(end);
                }
                ReleaseToPool();
            }
        }
    }
}
