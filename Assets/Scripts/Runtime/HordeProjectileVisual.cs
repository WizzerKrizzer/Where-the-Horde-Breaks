using System;
using System.Collections.Generic;
using UnityEngine;

namespace TowerDefense.Runtime
{
    public sealed class HordeProjectileVisual : MonoBehaviour
    {
        private static readonly Dictionary<uint, HordeProjectileVisual> ActiveProjectiles = new();
        private Vector3 start;
        private Vector3 end;
        private float duration;
        private float impactRadius;
        private float elapsed;
        private bool arc;
        private Color impactColor;
        private Action<Vector3, Vector3> travelCallback;
        private Vector3 previousPosition;
        private uint projectileId;
        // A thrown spear (Spear Throwers): a long shaft on a low arc that drops to the ground at the
        // end of its flight, nose following the arc; where it stops, onStopped gets the ground point
        // and the flight direction (it sticks in the ground there).
        private bool spear;
        private Action<Vector3, Vector3> stoppedCallback;
        private bool stopped;
        private const float SpearArcHeight = 0.6f;
        private const float SpearLength = 1.05f;
        // A pebble (the slingers' ricochet and shrapnel): a small stone on a low hop, with a puff
        // of dust where it comes down.
        private float hop;
        private Action<Vector3> landedCallback;

        public static void SpawnPebble(Vector3 from, Vector3 to, Color color, float travelDuration, float hopHeight, float size,
            Action<Vector3> onLanded = null)
        {
            if (EffectsQuality.SkipAnimations && onLanded == null)
            {
                return;
            }

            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "HordePebbleVisual";
            go.transform.position = from;
            go.transform.localScale = Vector3.one * size;
            go.GetComponent<Renderer>().sharedMaterial = BootstrapMaterials.Get(color);
            SpearVisuals.RemoveColliders(go);
            var visual = go.AddComponent<HordeProjectileVisual>();
            visual.hop = hopHeight;
            visual.landedCallback = onLanded;
            visual.Initialize(from, to, color, false, travelDuration, 0.05f, null, 0u);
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

            var go = GameObject.CreatePrimitive(arcProjectile ? PrimitiveType.Sphere : PrimitiveType.Capsule);
            go.name = arcProjectile ? "HordeBoulderVisual" : "HordeProjectileVisual";
            go.transform.position = from;
            go.transform.localScale = arcProjectile ? Vector3.one * 0.34f : new Vector3(0.08f, 0.08f, 0.34f);
            go.GetComponent<Renderer>().sharedMaterial = BootstrapMaterials.Get(color);
            var components = go.GetComponents<Component>();
            for (var i = components.Length - 1; i >= 0; i--)
            {
                var component = components[i];
                if (component != null && component.GetType().Name.Contains("Collider"))
                {
                    Destroy(component);
                }
            }

            var visual = go.AddComponent<HordeProjectileVisual>();
            visual.Initialize(from, to, color, arcProjectile, travelDuration, markerRadius, onTravel, trackedProjectileId);
        }

        public static void SpawnSpear(Vector3 from, Vector3 groundEnd, Color color, float travelDuration, Action<Vector3, Vector3> onTravel, uint trackedProjectileId, Action<Vector3, Vector3> onStopped)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "HordeSpearVisual";
            go.transform.position = from;
            go.transform.localScale = new Vector3(0.06f, 0.06f, SpearLength);
            go.GetComponent<Renderer>().sharedMaterial = BootstrapMaterials.Get(color);
            SpearVisuals.RemoveColliders(go);

            var visual = go.AddComponent<HordeProjectileVisual>();
            visual.spear = true;
            visual.stoppedCallback = onStopped;
            groundEnd.y = 0f;
            var aim = groundEnd - from;
            if (aim.sqrMagnitude > 0.0001f)
            {
                go.transform.rotation = Quaternion.LookRotation(aim.normalized, Vector3.up);
            }
            visual.Initialize(from, groundEnd, color, false, travelDuration, 0.1f, onTravel, trackedProjectileId);
        }

        public static void CompleteProjectile(uint trackedProjectileId)
        {
            if (trackedProjectileId != 0u && ActiveProjectiles.TryGetValue(trackedProjectileId, out var visual) && visual != null)
            {
                visual.Stop();
                Destroy(visual.gameObject);
            }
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

        private void Initialize(Vector3 from, Vector3 to, Color color, bool arcProjectile, float travelDuration, float markerRadius, Action<Vector3, Vector3> onTravel, uint trackedProjectileId)
        {
            start = from;
            end = to;
            arc = arcProjectile;
            impactColor = color;
            duration = Mathf.Max(0.04f, travelDuration);
            impactRadius = Mathf.Max(0.05f, markerRadius);
            elapsed = 0f;
            travelCallback = onTravel;
            previousPosition = start;
            projectileId = trackedProjectileId;
            if (projectileId != 0u)
            {
                ActiveProjectiles[projectileId] = this;
            }
            transform.position = start;
        }

        private void OnDestroy()
        {
            if (projectileId != 0u && ActiveProjectiles.TryGetValue(projectileId, out var visual) && visual == this)
            {
                ActiveProjectiles.Remove(projectileId);
            }
        }

        private void Update()
        {
            elapsed += Time.deltaTime;
            var t = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, duration));
            var position = Vector3.Lerp(start, end, t);
            if (arc)
            {
                position.y += Mathf.Sin(t * Mathf.PI) * 2.1f;
            }
            else if (spear)
            {
                position.y += Mathf.Sin(t * Mathf.PI) * SpearArcHeight;
            }
            else if (hop > 0f)
            {
                position.y += Mathf.Sin(t * Mathf.PI) * hop;
            }

            transform.position = position;
            travelCallback?.Invoke(previousPosition, position);
            if (spear)
            {
                var velocity = position - previousPosition;
                if (velocity.sqrMagnitude > 0.000001f)
                {
                    transform.rotation = Quaternion.LookRotation(velocity.normalized, Vector3.up);
                }
            }
            previousPosition = position;
            if (!arc && !spear)
            {
                var direction = end - start;
                direction.y = 0f;
                if (direction.sqrMagnitude > 0.001f)
                {
                    transform.rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
                }
            }

            if (t >= 1f)
            {
                if (arc)
                {
                    SpawnImpactMarker(end, impactColor, true, impactRadius);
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
                Destroy(gameObject);
            }
        }

        private static void SpawnImpactMarker(Vector3 position, Color color, bool arcProjectile, float radius)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            var marker = GameObject.CreatePrimitive(arcProjectile ? PrimitiveType.Cylinder : PrimitiveType.Sphere);
            marker.name = arcProjectile ? "HordeBoulderImpactMarker" : "HordeProjectileImpactMarker";
            marker.transform.position = position + Vector3.up * 0.035f;
            marker.transform.localScale = arcProjectile ? new Vector3(radius * 2f, 0.025f, radius * 2f) : Vector3.one * radius;
            var impactColor = arcProjectile
                ? PlaceholderPalette.Grey(.437f, 0.86f)
                : new Color(color.r, color.g, color.b, 0.75f);
            marker.GetComponent<Renderer>().sharedMaterial = BootstrapMaterials.Get(impactColor);
            var components = marker.GetComponents<Component>();
            for (var i = components.Length - 1; i >= 0; i--)
            {
                var component = components[i];
                if (component != null && component.GetType().Name.Contains("Collider"))
                {
                    Destroy(component);
                }
            }

            Destroy(marker, arcProjectile ? 0.55f : 0.1f);
        }
    }
}
