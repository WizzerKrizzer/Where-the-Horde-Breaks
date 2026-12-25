using UnityEngine;

namespace TowerDefense.Runtime
{
    /// <summary>
    /// Pause-safe micro time-dilation (hitstop) layered onto RuntimeHud's active simulation speed.
    /// Automatically skipped when paused, in fast-forward (> 2x), or when animations are skipped.
    /// </summary>
    public static class TimeFeedback
    {
        private const float DefaultCooldown = 0.25f;

        private static bool active;
        private static bool hudDriven;
        private static float pulseScale = 1f;
        private static float remainingUnscaled;
        private static float nextAllowedUnscaled = -10f;

        public static bool IsActive => active;

        /// <summary>Triggers a brief micro time-dilation pulse (e.g. 0.15x for 40ms) with cooldown.</summary>
        public static void Pulse(float scale = 0.15f, float durationUnscaled = 0.04f, float cooldown = DefaultCooldown)
        {
            if (!hudDriven || EffectsQuality.SkipAnimations || durationUnscaled <= 0.001f)
            {
                return;
            }

            if (Time.unscaledTime < nextAllowedUnscaled)
            {
                return;
            }

            pulseScale = Mathf.Clamp(scale, 0.05f, 1f);
            remainingUnscaled = Mathf.Clamp(durationUnscaled, 0.01f, 0.12f);
            nextAllowedUnscaled = Time.unscaledTime + Mathf.Max(0.05f, cooldown);
            active = true;
        }

        /// <summary>Clears any active pulse immediately (called on pause, surrender, or speed change).</summary>
        public static void Clear()
        {
            active = false;
            remainingUnscaled = 0f;
            pulseScale = 1f;
        }

        /// <summary>
        /// Driven once per frame by RuntimeHud. Applies the pulse multiplier to baseSpeed and restores
        /// baseSpeed cleanly when the pulse ends.
        /// </summary>
        public static void Tick(float baseSpeed, bool paused)
        {
            hudDriven = true;
            if (!active)
            {
                return;
            }

            if (paused || baseSpeed > 2.01f || EffectsQuality.SkipAnimations)
            {
                Clear();
                if (!paused && baseSpeed > 0f)
                {
                    Time.timeScale = baseSpeed;
                }

                return;
            }

            remainingUnscaled -= Time.unscaledDeltaTime;
            if (remainingUnscaled <= 0f)
            {
                Clear();
                Time.timeScale = Mathf.Max(0.1f, baseSpeed);
                Time.maximumDeltaTime = Mathf.Max(0.3333333f, 0.1f * Time.timeScale);
                return;
            }

            Time.timeScale = Mathf.Max(0.05f, baseSpeed * pulseScale);
        }
    }

    /// <summary>
    /// Unified trauma + directional camera impulse + orthographic zoom punch-in.
    /// Backward-compatible with GroundTremor.Shake(strength, duration) while adding
    /// GroundTremor.Kick(worldPos, dir, trauma, punchZoom) with view-center distance attenuation.
    /// </summary>
    public static class GroundTremor
    {
        private const float TraumaDecayPerSecond = 2.4f;
        private const float KickDecayRate = 18f;
        private const float PunchDecayRate = 11f;
        private const float MaxTraumaDisplacementShare = 0.016f;
        private const float MaxKickMeters = 0.65f;
        private const float MaxPunchZoom = 0.032f;

        private static float trauma;
        private static float customDecayRate = TraumaDecayPerSecond;
        private static Vector3 kickOffset;
        private static float punchZoomCurrent;
        private static float punchZoomTarget;
        private static int lastStepFrame = -1;

        /// <summary>
        /// Legacy non-directional tremor (strength as a share of camera height, for duration seconds).
        /// Never overwrites a stronger active shake.
        /// </summary>
        public static void Shake(float shakeStrength, float duration)
        {
            if (EffectsQuality.SkipAnimations || shakeStrength <= 0f)
            {
                return;
            }

            var addedTrauma = Mathf.Clamp01(Mathf.Sqrt(Mathf.Clamp01(shakeStrength / MaxTraumaDisplacementShare)));
            trauma = Mathf.Clamp01(Mathf.Max(trauma, addedTrauma));
            var requestedDecay = 1f / Mathf.Max(0.08f, duration);
            customDecayRate = Mathf.Min(customDecayRate, Mathf.Clamp(requestedDecay, 0.8f, 4.5f));
        }

        /// <summary>
        /// Adds distance-attenuated trauma, a directional world-space impulse along `direction`,
        /// and an optional negative orthographic zoom punch-in (`punchZoom` in 0.015..0.028).
        /// </summary>
        public static void Kick(Vector3 worldPos, Vector3 direction, float addTrauma, float punchZoom = 0f)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            var atten = ComputeViewAttenuation(worldPos);
            if (atten <= 0.02f)
            {
                return;
            }

            if (addTrauma > 0f)
            {
                trauma = Mathf.Clamp01(trauma + addTrauma * atten);
                customDecayRate = TraumaDecayPerSecond;
            }

            direction.y = 0f;
            if (direction.sqrMagnitude > 0.0001f)
            {
                var kickMag = Mathf.Clamp(addTrauma * 0.6f, 0.04f, 0.45f) * atten;
                kickOffset = Vector3.ClampMagnitude(kickOffset + direction.normalized * kickMag, MaxKickMeters);
            }

            if (punchZoom > 0f)
            {
                var target = Mathf.Clamp(punchZoom * atten, 0f, MaxPunchZoom);
                punchZoomTarget = Mathf.Max(punchZoomTarget, target);
            }
        }

        /// <summary>World-space camera offset combining Perlin trauma shake and directional kick.</summary>
        public static Vector3 Offset(Transform camera)
        {
            StepIfNeeded();
            if (camera == null || (trauma <= 0.0001f && kickOffset.sqrMagnitude <= 0.000001f))
            {
                return Vector3.zero;
            }

            var shake = trauma * trauma;
            var amp = shake * MaxTraumaDisplacementShare * Mathf.Max(4f, camera.position.y);
            var t = Time.unscaledTime * 27f;
            var nx = (Mathf.PerlinNoise(t, 1.37f) - 0.5f) * 2f;
            var nz = (Mathf.PerlinNoise(4.91f, t * 1.13f) - 0.5f) * 2f;
            var forward = Vector3.ProjectOnPlane(camera.forward, Vector3.up).normalized;
            var traumaOffset = camera.right * (nx * amp) + forward * (nz * amp * 0.78f);
            return traumaOffset + kickOffset;
        }

        /// <summary>
        /// Orthographic size multiplier for punch-in feedback (&lt;= 1.0, e.g. 0.972..1.0).
        /// </summary>
        public static float OrthoZoomMultiplier()
        {
            StepIfNeeded();
            return 1f - Mathf.Clamp(punchZoomCurrent, 0f, MaxPunchZoom);
        }

        private static void StepIfNeeded()
        {
            var frame = Time.frameCount;
            if (frame == lastStepFrame)
            {
                return;
            }

            lastStepFrame = frame;
            var dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);
            if (dt <= 0f)
            {
                return;
            }

            if (trauma > 0f)
            {
                trauma = Mathf.Max(0f, trauma - customDecayRate * dt);
                if (trauma <= 0.0001f)
                {
                    trauma = 0f;
                    customDecayRate = TraumaDecayPerSecond;
                }
            }

            if (kickOffset.sqrMagnitude > 0.000001f)
            {
                kickOffset *= Mathf.Exp(-KickDecayRate * dt);
                if (kickOffset.sqrMagnitude < 0.00001f)
                {
                    kickOffset = Vector3.zero;
                }
            }

            if (punchZoomTarget > 0.0001f || punchZoomCurrent > 0.0001f)
            {
                // Snap rapidly into punch-in, then smoothly rebound back to 0.
                if (punchZoomTarget > punchZoomCurrent)
                {
                    punchZoomCurrent = Mathf.Lerp(punchZoomCurrent, punchZoomTarget, 1f - Mathf.Exp(-42f * dt));
                    if (punchZoomTarget - punchZoomCurrent < 0.001f)
                    {
                        punchZoomTarget = 0f;
                    }
                }
                else
                {
                    punchZoomTarget = 0f;
                    punchZoomCurrent *= Mathf.Exp(-PunchDecayRate * dt);
                    if (punchZoomCurrent < 0.0002f)
                    {
                        punchZoomCurrent = 0f;
                    }
                }
            }
        }

        private static float ComputeViewAttenuation(Vector3 worldPos)
        {
            var cam = Camera.main;
            if (cam == null)
            {
                return 1f;
            }

            var ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            var plane = new Plane(Vector3.up, Vector3.zero);
            var center = plane.Raycast(ray, out var enter) ? ray.GetPoint(enter) : cam.transform.position;
            var dist = Vector2.Distance(new Vector2(center.x, center.z), new Vector2(worldPos.x, worldPos.z));
            var reach = Mathf.Max(14f, cam.orthographic ? cam.orthographicSize * 2.4f : cam.transform.position.y * 1.4f);
            return Mathf.Clamp01(1f - Mathf.Max(0f, dist - reach * 0.25f) / reach);
        }
    }
}
