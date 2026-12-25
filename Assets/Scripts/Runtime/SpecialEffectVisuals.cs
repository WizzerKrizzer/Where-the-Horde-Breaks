using System.Collections.Generic;
using UnityEngine;

namespace TowerDefense.Runtime
{
    // Greybox effects of the special upgrades (user, 2026-11-09: "improve the effects"): the rock's
    // quake, burning trail and shattering, and the slingers' bouncing and bursting stones. Plain
    // primitives that move, grow and shrink, like the spear's dust, until the real art comes.
    // Gameplay stays where it was (RollingRock, TowerActor); this only draws. Sizes are TEMPORARY.
    public sealed class SpecialEffectVisuals : MonoBehaviour
    {
        // Warm stylized prehistoric palette (replaces flat greybox placeholders).
        private static readonly Color DustColor = new(0.76f, 0.67f, 0.52f, 1f);
        private static readonly Color CrackColor = new(0.16f, 0.11f, 0.08f, 1f);
        private static readonly Color ShockColor = new(0.98f, 0.86f, 0.54f, 1f);
        private static readonly Color ScorchColor = new(0.11f, 0.08f, 0.06f, 1f);
        private static readonly Color RockColor = new(0.50f, 0.43f, 0.34f, 1f);
        private static readonly Color SparkColor = new(1.0f, 0.90f, 0.52f, 1f);

        private const int MaxEmissionsPerFrame = 64;
        private const int MaxGroundDecals = 36;
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private sealed class WorldFxPool : MonoBehaviour
        {
            private struct GroundDecalSlot
            {
                public GameObject Root;
                public Renderer Renderer;
                public float Age;
                public float Duration;
                public float BaseAlpha;
                public Color BaseColor;
                public bool Active;
            }

            public ParticleSystem Dust;
            public ParticleSystem Sparks;
            public ParticleSystem Chips;

            private GroundDecalSlot[] decals;
            private int nextDecal;
            private MaterialPropertyBlock decalBlock;
            private int lastEmissionFrame = -1;
            private int emittedThisFrame;

            public bool TryConsumeEmission(int requested, out int allowed)
            {
                var frame = Time.frameCount;
                if (frame != lastEmissionFrame)
                {
                    lastEmissionFrame = frame;
                    emittedThisFrame = 0;
                }

                var remaining = MaxEmissionsPerFrame - emittedThisFrame;
                if (remaining <= 0 || requested <= 0)
                {
                    allowed = 0;
                    return false;
                }

                allowed = Mathf.Min(requested, remaining);
                emittedThisFrame += allowed;
                return true;
            }

            public void Build()
            {
                decalBlock = new MaterialPropertyBlock();
                Dust = CreateDustSystem(transform);
                Sparks = CreateSparkSystem(transform);
                Chips = CreateChipSystem(transform);
                BuildDecalPool();
            }

            public void SpawnCrater(Vector3 position, float radius, float duration)
            {
                if (decals == null || decals.Length == 0)
                {
                    return;
                }

                var idx = nextDecal;
                nextDecal = (nextDecal + 1) % decals.Length;
                ref var slot = ref decals[idx];
                if (slot.Root == null)
                {
                    return;
                }

                position.y = 0.024f;
                slot.Root.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                var r = Mathf.Max(0.25f, radius);
                slot.Root.transform.localScale = new Vector3(r * 2f, 1f, r * 2f);
                slot.Age = 0f;
                slot.Duration = Mathf.Max(1f, duration);
                slot.BaseColor = ScorchColor;
                slot.BaseAlpha = 0.52f;
                slot.Active = true;
                slot.Root.SetActive(true);
                ApplyDecalColor(ref slot, slot.BaseAlpha);
            }

            private void Update()
            {
                if (decals == null)
                {
                    return;
                }

                var dt = Time.deltaTime;
                for (var i = 0; i < decals.Length; i++)
                {
                    ref var slot = ref decals[i];
                    if (!slot.Active || slot.Root == null)
                    {
                        continue;
                    }

                    slot.Age += dt;
                    if (slot.Age >= slot.Duration)
                    {
                        slot.Active = false;
                        slot.Root.SetActive(false);
                        continue;
                    }

                    var fadeStart = slot.Duration * 0.65f;
                    var alpha = slot.Age > fadeStart
                        ? slot.BaseAlpha * (1f - Mathf.Clamp01((slot.Age - fadeStart) / Mathf.Max(0.1f, slot.Duration - fadeStart)))
                        : slot.BaseAlpha;
                    ApplyDecalColor(ref slot, alpha);
                }
            }

            private void ApplyDecalColor(ref GroundDecalSlot slot, float alpha)
            {
                if (slot.Renderer == null)
                {
                    return;
                }

                var c = slot.BaseColor;
                c.a = alpha;
                slot.Renderer.GetPropertyBlock(decalBlock);
                decalBlock.SetColor(ColorId, c);
                slot.Renderer.SetPropertyBlock(decalBlock);
            }

            private void BuildDecalPool()
            {
                var shader = Resources.Load<Shader>("GroundContactShadow")
                             ?? Shader.Find("TowerDefense/GroundContactShadow")
                             ?? Shader.Find("Sprites/Default");
                var mat = shader != null
                    ? new Material(shader) { name = "EarthyCraterDecal", enableInstancing = true }
                    : BootstrapMaterials.GetUnlit(new Color(0.11f, 0.08f, 0.06f, 0.5f));
                mat.SetColor(ColorId, new Color(0.11f, 0.08f, 0.06f, 0.52f));

                decals = new GroundDecalSlot[MaxGroundDecals];
                for (var i = 0; i < MaxGroundDecals; i++)
                {
                    var go = new GameObject($"CraterDecal_{i}");
                    go.transform.SetParent(transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = LowPolyShapes.Disc;
                    var rend = go.AddComponent<MeshRenderer>();
                    rend.sharedMaterial = mat;
                    rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    rend.receiveShadows = false;
                    go.SetActive(false);
                    decals[i] = new GroundDecalSlot { Root = go, Renderer = rend };
                }
            }

            private static ParticleSystem CreateDustSystem(Transform parent)
            {
                var go = new GameObject("PooledDust");
                go.transform.SetParent(parent, false);
                var ps = go.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = ps.main;
                main.loop = false;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 400;
                main.startLifetime = 0.65f;
                main.startSpeed = 0f;
                main.startSize = 0.7f;
                main.gravityModifier = -0.06f;
                var emission = ps.emission;
                emission.enabled = false;
                var shape = ps.shape;
                shape.enabled = false;

                var sizeOverLife = ps.sizeOverLifetime;
                sizeOverLife.enabled = true;
                sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 0.55f),
                    new Keyframe(0.35f, 1.25f),
                    new Keyframe(1f, 1.75f)));

                var colOverLife = ps.colorOverLifetime;
                colOverLife.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] { new GradientColorKey(DustColor, 0f), new GradientColorKey(new Color(0.70f, 0.63f, 0.52f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.68f, 0.14f), new GradientAlphaKey(0.42f, 0.55f), new GradientAlphaKey(0f, 1f) });
                colOverLife.color = grad;

                var velDrag = ps.limitVelocityOverLifetime;
                velDrag.enabled = true;
                velDrag.dampen = 0.08f;
                velDrag.limit = 1.2f;

                var shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended") ?? Shader.Find("Sprites/Default");
                var mat = shader != null
                    ? new Material(shader) { name = "PooledDustMat", mainTexture = MammothVisual.SoftPuff() }
                    : BootstrapMaterials.GetUnlit(DustColor);
                var rend = go.GetComponent<ParticleSystemRenderer>();
                rend.sharedMaterial = mat;
                rend.renderMode = ParticleSystemRenderMode.Billboard;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
                return ps;
            }

            private static ParticleSystem CreateSparkSystem(Transform parent)
            {
                var go = new GameObject("PooledSparks");
                go.transform.SetParent(parent, false);
                var ps = go.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = ps.main;
                main.loop = false;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 240;
                main.startLifetime = 0.28f;
                main.startSpeed = 0f;
                main.startSize = 0.12f;
                main.gravityModifier = 0.75f;
                var emission = ps.emission;
                emission.enabled = false;
                var shape = ps.shape;
                shape.enabled = false;

                var sizeOverLife = ps.sizeOverLifetime;
                sizeOverLife.enabled = true;
                sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));

                var rend = go.GetComponent<ParticleSystemRenderer>();
                rend.renderMode = ParticleSystemRenderMode.Mesh;
                rend.mesh = LowPolyShapes.Gem;
                rend.sharedMaterial = BootstrapMaterials.GetUnlit(SparkColor);
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
                return ps;
            }

            private static ParticleSystem CreateChipSystem(Transform parent)
            {
                var go = new GameObject("PooledChips");
                go.transform.SetParent(parent, false);
                var ps = go.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = ps.main;
                main.loop = false;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 200;
                main.startLifetime = 0.65f;
                main.startSpeed = 0f;
                main.startSize = 0.16f;
                main.gravityModifier = 1.6f;
                var emission = ps.emission;
                emission.enabled = false;
                var shape = ps.shape;
                shape.enabled = false;

                var sizeOverLife = ps.sizeOverLifetime;
                sizeOverLife.enabled = true;
                sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 1f),
                    new Keyframe(0.75f, 0.9f),
                    new Keyframe(1f, 0f)));

                var rotOverLife = ps.rotationOverLifetime;
                rotOverLife.enabled = true;
                rotOverLife.z = new ParticleSystem.MinMaxCurve(-8f, 8f);

                var rend = go.GetComponent<ParticleSystemRenderer>();
                rend.renderMode = ParticleSystemRenderMode.Mesh;
                rend.mesh = LowPolyShapes.Gem;
                rend.sharedMaterial = BootstrapMaterials.Get(RockColor);
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
                return ps;
            }
        }

        private static WorldFxPool pool;
        private static Material firePatchGlowMaterial;

        private static WorldFxPool EnsurePool()
        {
            if (pool != null)
            {
                return pool;
            }

            var go = new GameObject("WorldFxPool");
            DontDestroyOnLoad(go);
            pool = go.AddComponent<WorldFxPool>();
            pool.Build();
            return pool;
        }

        /// <summary>Emits soft warm earth dust puffs via the pooled world ParticleSystem (0 GC).</summary>
        public static void SpawnDustPuff(Vector3 position, Vector3 velocity, float size = 0.65f, int count = 1)
        {
            if (EffectsQuality.SkipAnimations || count <= 0)
            {
                return;
            }

            var scaledCount = EffectsQuality.Pieces(count, keepOneAtMinimal: count == 1);
            if (scaledCount <= 0)
            {
                return;
            }

            var fx = EnsurePool();
            if (fx == null || fx.Dust == null || !fx.TryConsumeEmission(scaledCount, out var allowed))
            {
                return;
            }

            for (var i = 0; i < allowed; i++)
            {
                var jitter = new Vector3(Random.Range(-0.18f, 0.18f), Random.Range(0f, 0.1f), Random.Range(-0.18f, 0.18f));
                var velJitter = new Vector3(Random.Range(-0.45f, 0.45f), Random.Range(0.2f, 0.65f), Random.Range(-0.45f, 0.45f));
                var emit = new ParticleSystem.EmitParams
                {
                    position = position + jitter,
                    velocity = velocity + velJitter,
                    startSize = size * Random.Range(0.75f, 1.25f),
                    startLifetime = Random.Range(0.42f, 0.78f),
                    rotation = Random.Range(0f, 360f),
                    angularVelocity = Random.Range(-45f, 45f)
                };
                fx.Dust.Emit(emit, 1);
            }
        }

        /// <summary>Emits an expanding radial ring of warm earth dust puffs (0 GC).</summary>
        public static void SpawnDustRing(Vector3 center, float radius, int count = 10)
        {
            if (EffectsQuality.SkipAnimations || count <= 0)
            {
                return;
            }

            var scaledCount = EffectsQuality.Pieces(count);
            if (scaledCount <= 0)
            {
                return;
            }

            var fx = EnsurePool();
            if (fx == null || fx.Dust == null || !fx.TryConsumeEmission(scaledCount, out var allowed))
            {
                return;
            }

            center.y = Mathf.Max(0.08f, center.y);
            var turn = Random.Range(0f, 360f);
            var r = Mathf.Max(0.25f, radius);
            for (var i = 0; i < allowed; i++)
            {
                var angle = (turn + i * 360f / allowed + Random.Range(-10f, 10f)) * Mathf.Deg2Rad;
                var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var emit = new ParticleSystem.EmitParams
                {
                    position = center + outward * (r * 0.25f),
                    velocity = outward * (r * Random.Range(1.2f, 2.1f)) + Vector3.up * Random.Range(0.45f, 1.15f),
                    startSize = Mathf.Clamp(r * 0.36f, 0.35f, 1.35f) * Random.Range(0.8f, 1.2f),
                    startLifetime = Random.Range(0.45f, 0.85f),
                    rotation = Random.Range(0f, 360f),
                    angularVelocity = Random.Range(-55f, 55f)
                };
                fx.Dust.Emit(emit, 1);
            }
        }

        /// <summary>Emits sharp flint/armor impact sparks directed along or away from `direction` (0 GC).</summary>
        public static void SpawnArmorSparks(Vector3 position, Vector3 direction, int count = 6)
        {
            if (EffectsQuality.SkipAnimations || count <= 0)
            {
                return;
            }

            var scaledCount = EffectsQuality.Pieces(count, keepOneAtMinimal: true);
            if (scaledCount <= 0)
            {
                return;
            }

            var fx = EnsurePool();
            if (fx == null || fx.Sparks == null || !fx.TryConsumeEmission(scaledCount, out var allowed))
            {
                return;
            }

            var baseDir = direction.sqrMagnitude > 0.001f ? direction.normalized : Vector3.up;
            for (var i = 0; i < allowed; i++)
            {
                var scatter = (baseDir * 0.6f + Random.onUnitSphere * 0.75f + Vector3.up * 0.55f).normalized;
                var emit = new ParticleSystem.EmitParams
                {
                    position = position + Vector3.up * 0.38f,
                    velocity = scatter * Random.Range(2.4f, 5.2f),
                    startSize = Random.Range(0.08f, 0.16f),
                    startLifetime = Random.Range(0.16f, 0.32f),
                    startColor = i % 2 == 0 ? SparkColor : new Color(1f, 0.98f, 0.86f, 1f)
                };
                fx.Sparks.Emit(emit, 1);
            }
        }

        /// <summary>Emits tumbling low-poly rock/dirt chips (0 GC).</summary>
        public static void SpawnRockChips(Vector3 position, Vector3 direction, int count = 6, float speed = 3.5f)
        {
            if (EffectsQuality.SkipAnimations || count <= 0)
            {
                return;
            }

            var scaledCount = EffectsQuality.Pieces(count);
            if (scaledCount <= 0)
            {
                return;
            }

            var fx = EnsurePool();
            if (fx == null || fx.Chips == null || !fx.TryConsumeEmission(scaledCount, out var allowed))
            {
                return;
            }

            var bias = direction.sqrMagnitude > 0.001f ? direction.normalized * 0.45f : Vector3.zero;
            for (var i = 0; i < allowed; i++)
            {
                var dir = (Random.insideUnitSphere * 0.8f + bias + Vector3.up * 0.9f).normalized;
                var emit = new ParticleSystem.EmitParams
                {
                    position = position + Vector3.up * 0.15f,
                    velocity = dir * (speed * Random.Range(0.65f, 1.35f)),
                    startSize = Random.Range(0.10f, 0.22f),
                    startLifetime = Random.Range(0.45f, 0.85f),
                    rotation3D = Random.rotation.eulerAngles
                };
                fx.Chips.Emit(emit, 1);
            }
        }

        /// <summary>Places a pooled, smoothly fading earthy scorch/crater decal on the ground (no blood).</summary>
        public static void SpawnGroundCrater(Vector3 position, float radius, float duration = 9f)
        {
            if (EffectsQuality.SkipAnimations || EffectsQuality.Current == EffectsQuality.Level.Minimal)
            {
                return;
            }

            var fx = EnsurePool();
            fx?.SpawnCrater(position, radius, duration);
        }

        private struct Part
        {
            public Transform Transform;
            public Vector3 From;
            public Vector3 To;
            public Vector3 ScaleFrom;
            public Vector3 ScaleTo;
            public float Delay;
            public float Duration;
            // Height of a hop along the way (0: a straight line).
            public float Hop;
            public Vector3 Spin;
            // Flames: the height flickers.
            public float Flicker;
            public float Phase;
            // Fades (shrinks) away over the last this many seconds of the effect.
            public float FadeOut;
            // Gone as soon as its own move is done (the quake's running ring).
            public bool Vanish;
        }

        private readonly List<Part> parts = new();
        private float elapsed;
        private float lifetime;

        public static int QuakesShown { get; private set; }
        public static int FirePatchesShown { get; private set; }
        public static int BurstsShown { get; private set; }

        /// <summary>
        /// The rock's quake: a shock ring runs out over the ground, cracks open from the middle and
        /// dust jumps up around it; the cracks stay a moment, then close.
        /// </summary>
        public static void SpawnQuake(Vector3 center, float radius, bool playAudio = true)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            QuakesShown++;
            if (playAudio)
            {
                GameAudio.PlayRockQuake(center);
            }
            DynamicLightManager.Flash(center + Vector3.up * 0.6f, new Color(1f, 0.72f, 0.34f), Mathf.Max(3.2f, radius * 1.4f), 0.95f, 0.24f);
            SpawnGroundCrater(center, radius * 0.65f, 10f);
            SpawnDustRing(center, radius, 14);
            SpawnRockChips(center, Vector3.up, 8, 4.2f);
            center.y = 0f;
            var effect = Create("RockQuake", center, 1.6f);
            const int ringPieces = 28;
            for (var i = 0; i < ringPieces; i++)
            {
                var angle = i * Mathf.PI * 2f / ringPieces;
                var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var piece = effect.AddPart(PrimitiveType.Cube, ShockColor);
                piece.localRotation = Quaternion.LookRotation(Vector3.Cross(Vector3.up, outward), Vector3.up);
                effect.parts.Add(new Part
                {
                    Transform = piece,
                    From = outward * radius * 0.25f + Vector3.up * 0.04f,
                    To = outward * radius + Vector3.up * 0.04f,
                    ScaleFrom = new Vector3(0.14f, 0.05f, radius * 0.12f),
                    ScaleTo = new Vector3(0.04f, 0.02f, radius * 0.24f),
                    Duration = 0.45f,
                    Vanish = true
                });
            }

            // Fewer cracks and no branches at lower effect settings; the running ring always shows.
            var cracks = EffectsQuality.Pieces(Random.Range(6, 9));
            var turn = Random.Range(0f, 360f);
            for (var i = 0; i < cracks; i++)
            {
                var angle = (turn + i * 360f / cracks + Random.Range(-14f, 14f)) * Mathf.Deg2Rad;
                var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var length = radius * Random.Range(0.45f, 0.85f);
                effect.AddCrack(Vector3.zero, outward, length, 0.09f, 0f);
                // A branch off the outer half of most cracks.
                if (EffectsQuality.Current == EffectsQuality.Level.Full && Random.value < 0.7f)
                {
                    var branchStart = outward * length * Random.Range(0.45f, 0.7f);
                    var branch = Quaternion.Euler(0f, Random.Range(25f, 45f) * (Random.value < 0.5f ? -1f : 1f), 0f) * outward;
                    effect.AddCrack(branchStart, branch, length * Random.Range(0.3f, 0.45f), 0.06f, 0.08f);
                }
            }

            // Dust ring is emitted via pooled particle system above.
        }

        /// <summary>
        /// One patch of the fire rock's trail: scorched ground with flames licking up from it,
        /// lasting seconds; the flames die down over the last of it.
        /// </summary>
        public static GameObject SpawnFirePatch(Vector3 position, float radius, float seconds)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return null;
            }

            FirePatchesShown++;
            position.y = 0f;
            var effect = Create("FireTrail", position, seconds);
            var glowShader = Shader.Find("TowerDefense/StyleGlow");
            if (glowShader != null)
            {
                if (firePatchGlowMaterial == null)
                {
                    firePatchGlowMaterial = new Material(glowShader) { name = "FirePatchGlow" };
                    firePatchGlowMaterial.SetColor("_Color", new Color(1f, 0.45f, 0.10f, 0.48f));
                    firePatchGlowMaterial.SetFloat("_Flicker", 0.26f);
                }

                var glow = new GameObject("FireGlow");
                glow.transform.SetParent(effect.transform, false);
                glow.transform.localPosition = Vector3.up * 0.03f;
                glow.AddComponent<MeshFilter>().sharedMesh = LowPolyShapes.Disc;
                var glowRend = glow.AddComponent<MeshRenderer>();
                glowRend.sharedMaterial = firePatchGlowMaterial;
                glowRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                glowRend.receiveShadows = false;
                effect.parts.Add(new Part
                {
                    Transform = glow.transform,
                    From = Vector3.up * 0.03f,
                    To = Vector3.up * 0.03f,
                    ScaleFrom = Vector3.one * (radius * 2.2f),
                    ScaleTo = Vector3.one * (radius * 2.6f),
                    Duration = 0.25f,
                    FadeOut = 0.7f
                });
            }

            DynamicLightManager.RegisterEmitter(
                effect.transform,
                Vector3.up * 0.45f,
                new Color(1f, 0.48f, 0.14f),
                radius: Mathf.Max(2.6f, radius * 2.4f),
                intensity: 0.62f,
                flickerAmount: 0.24f,
                flickerSpeed: 9.5f);
            var scorch = effect.AddMesh(LowPolyShapes.Disc, ScorchColor, true);
            scorch.localRotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            effect.parts.Add(new Part
            {
                Transform = scorch,
                From = Vector3.up * 0.02f,
                To = Vector3.up * 0.02f,
                ScaleFrom = new Vector3(radius * 1.1f, 0.01f, radius * 1.1f),
                ScaleTo = new Vector3(radius * 1.5f, 0.01f, radius * 1.5f),
                Duration = 0.25f,
                FadeOut = 0.6f
            });

            // At Minimal one flame stays, so a burning patch still shows where it burns.
            var flames = EffectsQuality.Pieces(Random.Range(5, 8), true);
            for (var i = 0; i < flames; i++)
            {
                var spot = Random.insideUnitCircle * radius * 0.6f;
                var inner = i % 3 == 0;
                // Low-poly flames (user, 2026-11-12), standing on their roots.
                var flame = effect.AddFlame();
                var height = Random.Range(0.45f, 0.85f) * (inner ? 0.7f : 1f);
                var width = Random.Range(0.26f, 0.38f) * (inner ? 0.75f : 1f);
                var at = new Vector3(spot.x, 0.02f, spot.y);
                effect.parts.Add(new Part
                {
                    Transform = flame,
                    From = at,
                    To = at,
                    ScaleFrom = Vector3.zero,
                    ScaleTo = new Vector3(width, height, width),
                    Delay = Random.Range(0f, 0.15f),
                    Duration = 0.2f,
                    Flicker = Random.Range(7f, 12f),
                    Phase = Random.Range(0f, 6.28f),
                    FadeOut = 0.8f
                });
            }

            return effect.gameObject;
        }

        /// <summary>The rock bursting: a cloud of dust where it stood.</summary>
        public static void SpawnShatterBurst(Vector3 center)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            BurstsShown++;
            center.y = 0f;
            SpawnDustRing(center + Vector3.up * 0.2f, 1.35f, 12);
            SpawnRockChips(center, Vector3.up, 7, 3.8f);
            DynamicLightManager.Flash(center + Vector3.up * 0.45f, new Color(1f, 0.78f, 0.42f), 3.4f, 0.65f, 0.16f);
        }

        /// <summary>
        /// The heavy spear's blow (user, 2026-11-12): short cracks run out from where it bit into
        /// the ground and a ring of dust rolls out to `radius`.
        /// </summary>
        public static void SpawnSpearShock(Vector3 center, float radius)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            BurstsShown++;
            center.y = 0f;
            var effect = Create("SpearShock", center, 0.9f);
            // Warm golden-white expanding shock ring for immediate impact readability.
            var ringPieces = EffectsQuality.Pieces(18, keepOneAtMinimal: true);
            for (var i = 0; i < ringPieces; i++)
            {
                var angle = i * Mathf.PI * 2f / Mathf.Max(1, ringPieces);
                var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var piece = effect.AddPart(PrimitiveType.Cube, ShockColor, unlit: true);
                piece.localRotation = Quaternion.LookRotation(Vector3.Cross(Vector3.up, outward), Vector3.up);
                effect.parts.Add(new Part
                {
                    Transform = piece,
                    From = outward * radius * 0.22f + Vector3.up * 0.06f,
                    To = outward * radius + Vector3.up * 0.06f,
                    ScaleFrom = new Vector3(0.11f, 0.04f, radius * 0.14f),
                    ScaleTo = new Vector3(0.03f, 0.02f, radius * 0.26f),
                    Duration = 0.28f,
                    Vanish = true
                });
            }

            var cracks = EffectsQuality.Pieces(Random.Range(5, 7));
            var turn = Random.Range(0f, 360f);
            for (var i = 0; i < cracks; i++)
            {
                var angle = (turn + i * 360f / Mathf.Max(1, cracks) + Random.Range(-15f, 15f)) * Mathf.Deg2Rad;
                var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                effect.AddCrack(Vector3.zero, outward, radius * Random.Range(0.4f, 0.7f), 0.06f, 0f);
            }

            SpawnDustRing(center, radius, 12);
            SpawnGroundCrater(center, radius * 0.45f, 7f);
            DynamicLightManager.Flash(center + Vector3.up * 0.4f, new Color(1f, 0.86f, 0.48f), Mathf.Max(2.4f, radius * 1.3f), 0.75f, 0.16f);
        }

        /// <summary>
        /// A precise strike (user, 2026-11-12): a red low-poly burst on the goblin, a few red sparks
        /// flying off it.
        /// </summary>
        public static void SpawnCritBurst(Vector3 position)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            BurstsShown++;
            position.y = 0f;
            SpawnArmorSparks(position, Vector3.up, 8);
            SpawnDustPuff(position + Vector3.up * 0.15f, Vector3.up * 0.6f, 0.55f, 2);
            DynamicLightManager.Flash(position + Vector3.up * 0.5f, new Color(1f, 0.45f, 0.22f), 2.8f, 0.85f, 0.16f);
            var effect = Create("SpearCrit", position + Vector3.up * 0.45f, 0.24f);
            var core = effect.AddMesh(LowPolyShapes.Puff, new Color(0.95f, 0.14f, 0.1f, 1f), true);
            core.localRotation = Random.rotation;
            effect.parts.Add(new Part
            {
                Transform = core,
                From = Vector3.zero,
                To = Vector3.zero,
                ScaleFrom = Vector3.one * 0.5f,
                ScaleTo = Vector3.one * 1.1f,
                Duration = 0.22f,
                Vanish = true
            });
        }

        /// <summary>Short crisp white-gold flash and warm sparks on spear/weapon hit.</summary>
        public static void SpawnImpactFlash(Vector3 position, bool special = false)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            position.y = 0f;
            SpawnArmorSparks(position, Vector3.up, special ? 6 : 3);
            DynamicLightManager.Flash(
                position + Vector3.up * 0.45f,
                special ? new Color(1f, 0.85f, 0.42f) : new Color(1f, 0.94f, 0.78f),
                special ? 2.5f : 1.7f,
                special ? 0.72f : 0.42f,
                0.12f);
            var effect = Create("ImpactFlash", position + Vector3.up * 0.42f, 0.16f);
            var flashColor = special ? new Color(1f, 0.88f, 0.45f, 1f) : new Color(1f, 0.96f, 0.84f, 1f);
            var flash = effect.AddMesh(LowPolyShapes.Gem, flashColor, unlit: true);
            flash.localRotation = Random.rotation;
            effect.parts.Add(new Part
            {
                Transform = flash,
                From = Vector3.zero,
                To = Vector3.up * 0.12f,
                ScaleFrom = Vector3.one * (special ? 0.42f : 0.28f),
                ScaleTo = Vector3.one * 0.02f,
                Duration = 0.14f,
                Vanish = true
            });
        }

        /// <summary>Spectacular green healing explosion emitted by a Shaman.</summary>
        public static void SpawnHealPulse(Vector3 center, float radius)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            BurstsShown++;
            GameAudio.PlayShamanHeal(center);
            DynamicLightManager.Flash(center + Vector3.up * 0.9f, new Color(0.28f, 1f, 0.52f), Mathf.Max(3.0f, radius * 1.3f), 0.85f, 0.28f);
            center.y = 0f;
            var effect = Create("ShamanHealPulse", center + Vector3.up * 0.08f, 0.78f);
            var targetRadius = Mathf.Max(0.8f, radius);
            var startRadius = targetRadius * 0.14f;

            // 1. Vertical translucent emerald light pillar over the Shaman.
            var pillarCore = effect.AddTranslucentPart(PrimitiveType.Cylinder, new Color(0.72f, 1f, 0.82f, 0.36f));
            effect.parts.Add(new Part
            {
                Transform = pillarCore,
                From = Vector3.up * 2.2f,
                To = Vector3.up * 2.9f,
                ScaleFrom = new Vector3(0.55f, 2.3f, 0.55f),
                ScaleTo = new Vector3(0.08f, 3.0f, 0.08f),
                Duration = 0.56f,
                Vanish = true
            });

            var pillarAura = effect.AddTranslucentPart(PrimitiveType.Cylinder, new Color(0.22f, 0.96f, 0.46f, 0.18f));
            effect.parts.Add(new Part
            {
                Transform = pillarAura,
                From = Vector3.up * 1.9f,
                To = Vector3.up * 2.5f,
                ScaleFrom = new Vector3(1.15f, 2.0f, 1.15f),
                ScaleTo = new Vector3(0.25f, 2.6f, 0.25f),
                Duration = 0.62f,
                Vanish = true
            });

            // 2. Expanding translucent emerald energy dome / ground fill.
            var fill = effect.AddTranslucentMesh(LowPolyShapes.SmoothCircle, new Color(0.22f, 0.92f, 0.46f, 0.24f));
            effect.parts.Add(new Part
            {
                Transform = fill,
                From = Vector3.up * 0.02f,
                To = Vector3.up * 0.06f,
                ScaleFrom = new Vector3(startRadius, 1f, startRadius),
                ScaleTo = new Vector3(targetRadius, 1f, targetRadius),
                Duration = 0.52f,
                Vanish = true
            });

            var dome = effect.AddTranslucentPart(PrimitiveType.Sphere, new Color(0.30f, 0.98f, 0.54f, 0.16f));
            effect.parts.Add(new Part
            {
                Transform = dome,
                From = Vector3.up * 0.05f,
                To = Vector3.up * 0.14f,
                ScaleFrom = new Vector3(startRadius * 1.3f, 0.55f, startRadius * 1.3f),
                ScaleTo = new Vector3(targetRadius * 1.65f, 1.15f, targetRadius * 1.65f),
                Duration = 0.50f,
                Vanish = true
            });

            // 3. Primary bright white-green expanding shock-ring + delayed secondary emerald ring.
            var ringMain = effect.AddMesh(LowPolyShapes.SmoothRing, new Color(0.84f, 1f, 0.88f, 0.96f), true);
            effect.parts.Add(new Part
            {
                Transform = ringMain,
                From = Vector3.up * 0.04f,
                To = Vector3.up * 0.10f,
                ScaleFrom = new Vector3(startRadius, 1f, startRadius),
                ScaleTo = new Vector3(targetRadius * 1.04f, 1f, targetRadius * 1.04f),
                Duration = 0.52f,
                Vanish = true
            });

            var ringSecond = effect.AddMesh(LowPolyShapes.SmoothRing, new Color(0.28f, 0.98f, 0.52f, 0.82f), true);
            effect.parts.Add(new Part
            {
                Transform = ringSecond,
                From = Vector3.up * 0.03f,
                To = Vector3.up * 0.09f,
                ScaleFrom = new Vector3(startRadius * 0.8f, 1f, startRadius * 0.8f),
                ScaleTo = new Vector3(targetRadius * 0.92f, 1f, targetRadius * 0.92f),
                Delay = 0.09f,
                Duration = 0.52f,
                Vanish = true
            });

            // 4. Rising glowing healing motes across the radius.
            var wisps = EffectsQuality.Pieces(14);
            for (var i = 0; i < wisps; i++)
            {
                var angle = (i * 360f / Mathf.Max(1, wisps) + Random.Range(-14f, 14f)) * Mathf.Deg2Rad;
                var dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var bright = (i & 1) == 0;
                var moteColor = bright
                    ? new Color(0.82f, 1f, 0.88f, 0.96f)
                    : new Color(0.32f, 1f, 0.54f, 0.92f);
                var wisp = effect.AddMesh(LowPolyShapes.Gem, moteColor, true);
                wisp.localRotation = Random.rotation;
                var rStart = targetRadius * Random.Range(0.14f, 0.42f);
                var rEnd = targetRadius * Random.Range(0.68f, 1.02f);
                var heightEnd = Random.Range(1.25f, 2.35f);
                var sz = Random.Range(0.10f, 0.17f);
                effect.parts.Add(new Part
                {
                    Transform = wisp,
                    From = dir * rStart + Vector3.up * 0.18f,
                    To = dir * rEnd + Vector3.up * heightEnd,
                    ScaleFrom = new Vector3(sz, sz * 1.45f, sz),
                    ScaleTo = Vector3.zero,
                    Delay = Random.Range(0f, 0.10f),
                    Duration = Random.Range(0.46f, 0.66f),
                    Spin = new Vector3(Random.Range(-160f, 160f), Random.Range(-180f, 180f), 0f),
                    Vanish = true
                });
            }
        }

        /// <summary>Thin light-blue laser beam from the Shaman's staff crystal with a crisp impact burst.</summary>
        public static void SpawnShamanLaser(Vector3 crystalStart, Vector3 targetWorldPos)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            BurstsShown++;
            var targetHit = new Vector3(targetWorldPos.x, Mathf.Max(0.68f, targetWorldPos.y), targetWorldPos.z);
            var delta = targetHit - crystalStart;
            var dist = delta.magnitude;
            if (dist < 0.08f)
            {
                return;
            }

            var dir = delta / dist;
            var mid = (crystalStart + targetHit) * 0.5f;
            GameAudio.PlayShamanZap(crystalStart);
            DynamicLightManager.Flash(crystalStart, new Color(0.42f, 0.92f, 1f), 2.4f, 0.65f, 0.16f);
            DynamicLightManager.Flash(targetHit, new Color(0.42f, 0.92f, 1f), 2.8f, 0.78f, 0.18f);
            var effect = Create("ShamanLaser", Vector3.zero, 0.34f);

            // 1. Muzzle charge flash at the staff's crystal tip.
            var muzzle = effect.AddPart(PrimitiveType.Sphere, new Color(0.76f, 0.98f, 1f, 0.96f), true);
            effect.parts.Add(new Part
            {
                Transform = muzzle,
                From = crystalStart,
                To = crystalStart,
                ScaleFrom = Vector3.one * 0.24f,
                ScaleTo = Vector3.zero,
                Duration = 0.22f,
                Vanish = true
            });

            // 2. Thin light-blue laser beam (bright cyan-white core + soft sky-blue outer sheath).
            var beamRot = Quaternion.FromToRotation(Vector3.up, dir);
            var core = effect.AddPart(PrimitiveType.Cylinder, new Color(0.84f, 0.99f, 1f, 0.98f), true);
            core.localRotation = beamRot;
            effect.parts.Add(new Part
            {
                Transform = core,
                From = mid,
                To = mid,
                ScaleFrom = new Vector3(0.055f, dist * 0.5f, 0.055f),
                ScaleTo = new Vector3(0.008f, dist * 0.5f, 0.008f),
                Duration = 0.20f,
                Vanish = true
            });

            var sheath = effect.AddTranslucentPart(PrimitiveType.Cylinder, new Color(0.32f, 0.86f, 1f, 0.36f));
            sheath.localRotation = beamRot;
            effect.parts.Add(new Part
            {
                Transform = sheath,
                From = mid,
                To = mid,
                ScaleFrom = new Vector3(0.125f, dist * 0.5f, 0.125f),
                ScaleTo = new Vector3(0.02f, dist * 0.5f, 0.02f),
                Duration = 0.22f,
                Vanish = true
            });

            // 3. Visible impact on the target: bright flash orb + expanding vertical shock-ring + cyan sparks.
            var impactOrb = effect.AddPart(PrimitiveType.Sphere, new Color(0.80f, 0.98f, 1f, 0.96f), true);
            effect.parts.Add(new Part
            {
                Transform = impactOrb,
                From = targetHit,
                To = targetHit,
                ScaleFrom = Vector3.one * 0.42f,
                ScaleTo = Vector3.zero,
                Duration = 0.24f,
                Vanish = true
            });

            var impactRing = effect.AddMesh(LowPolyShapes.SmoothRing, new Color(0.68f, 0.96f, 1f, 0.94f), true);
            impactRing.localRotation = Quaternion.FromToRotation(Vector3.up, -dir);
            effect.parts.Add(new Part
            {
                Transform = impactRing,
                From = targetHit,
                To = targetHit,
                ScaleFrom = new Vector3(0.18f, 1f, 0.18f),
                ScaleTo = new Vector3(0.95f, 1f, 0.95f),
                Duration = 0.24f,
                Vanish = true
            });

            var sparks = EffectsQuality.Pieces(7);
            for (var i = 0; i < sparks; i++)
            {
                var sparkDir = (Random.onUnitSphere - dir * 0.5f).normalized;
                var spark = effect.AddMesh(LowPolyShapes.Gem, new Color(0.58f, 0.94f, 1f, 0.95f), true);
                spark.localRotation = Random.rotation;
                effect.parts.Add(new Part
                {
                    Transform = spark,
                    From = targetHit,
                    To = targetHit + sparkDir * Random.Range(0.45f, 0.95f),
                    ScaleFrom = new Vector3(0.06f, 0.10f, 0.06f),
                    ScaleTo = Vector3.zero,
                    Duration = Random.Range(0.18f, 0.30f),
                    Hop = 0.22f,
                    Spin = new Vector3(Random.Range(-220f, 220f), Random.Range(-220f, 220f), 0f),
                    Vanish = true
                });
            }
        }

        /// <summary>A small puff where a stone or a rock chip hits the ground.</summary>
        public static void SpawnPuff(Vector3 position, float size = 1f)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            BurstsShown++;
            position.y = 0.08f;
            SpawnDustRing(position, Mathf.Max(0.35f, 0.65f * size), 7);
        }

        /// <summary>A chunk of rock that tumbles as it flies (the shattering rock's shards).</summary>
        public static Transform CreateRockChip(Transform parent, float size)
        {
            var chip = new GameObject("RockShard");
            chip.AddComponent<MeshFilter>().sharedMesh = LowPolyShapes.Gem;
            chip.AddComponent<MeshRenderer>();
            chip.transform.SetParent(parent, false);
            chip.transform.localScale = new Vector3(Random.Range(0.8f, 1.3f), Random.Range(0.6f, 1f), Random.Range(0.8f, 1.4f)) * size;
            chip.transform.rotation = Random.rotation;
            chip.GetComponent<Renderer>().sharedMaterial = BootstrapMaterials.Get(RockColor);
            return chip.transform;
        }

        // Props on a caveman for the cave's specials. They hang off the unit's own primitive, which
        // is scaled unevenly, so each prop root undoes that scale and is laid out in metres.
        private static readonly Color WoodColor = new(0.36f, 0.24f, 0.14f, 1f);
        private static readonly Color HideColor = new(0.62f, 0.5f, 0.34f, 1f);
        private static readonly Color HornColor = PlaceholderPalette.Grey(.9f);

        /// <summary>A burning torch in the caveman's hand (the Torches special).</summary>
        public static void AttachTorch(Transform holder)
        {
            if (holder.Find("Torch") != null)
            {
                return;
            }

            var size = holder.lossyScale;
            var effect = AttachRoot(holder, "Torch");
            var stick = effect.AddPart(PrimitiveType.Cube, WoodColor);
            var hand = new Vector3(size.x * 0.62f, 0f, size.z * 0.2f);
            stick.localRotation = Quaternion.Euler(18f, 0f, -12f);
            var top = hand + stick.localRotation * Vector3.up * 0.25f;
            effect.parts.Add(new Part
            {
                Transform = stick,
                From = hand,
                To = hand,
                ScaleFrom = new Vector3(0.06f, 0.5f, 0.06f),
                ScaleTo = new Vector3(0.06f, 0.5f, 0.06f),
                Duration = 0.01f
            });
            for (var i = 0; i < 2; i++)
            {
                var inner = i == 1;
                var flame = effect.AddFlame();
                var width = inner ? 0.12f : 0.2f;
                var height = inner ? 0.22f : 0.34f;
                effect.parts.Add(new Part
                {
                    Transform = flame,
                    From = top,
                    To = top,
                    ScaleFrom = new Vector3(width, height, width),
                    ScaleTo = new Vector3(width, height, width),
                    Duration = 0.01f,
                    Flicker = inner ? 13f : 9f,
                    Phase = Random.Range(0f, 6.28f)
                });
            }
        }

        /// <summary>A round hide shield on the caveman's other arm (the Shields special).</summary>
        public static void AttachShield(Transform holder)
        {
            if (holder.Find("Shield") != null)
            {
                return;
            }

            var size = holder.lossyScale;
            var effect = AttachRoot(holder, "Shield");
            var shield = effect.AddPart(PrimitiveType.Cylinder, HideColor);
            // Upright on the left side, facing out and a little forward.
            shield.localRotation = Quaternion.Euler(0f, -25f, 90f);
            var at = new Vector3(-size.x * 0.62f, size.y * 0.1f, size.z * 0.12f);
            effect.parts.Add(new Part
            {
                Transform = shield,
                From = at,
                To = at,
                ScaleFrom = new Vector3(0.5f, 0.03f, 0.5f),
                ScaleTo = new Vector3(0.5f, 0.03f, 0.5f),
                Duration = 0.01f
            });
        }

        /// <summary>Two horns on the chief's head, so he stands out from his cavemen.</summary>
        public static void AttachChiefHorns(Transform holder)
        {
            if (holder.Find("ChiefHorns") != null)
            {
                return;
            }

            var size = holder.lossyScale;
            var effect = AttachRoot(holder, "ChiefHorns");
            // On top of the unit's own shape, whatever primitive it is.
            var filter = holder.GetComponent<MeshFilter>();
            var top = (filter != null && filter.sharedMesh != null ? filter.sharedMesh.bounds.max.y : 0.5f) * size.y;
            foreach (var side in new[] { -1f, 1f })
            {
                var horn = effect.AddPart(PrimitiveType.Cylinder, HornColor);
                // Leaning outwards from the sides of the head.
                horn.localRotation = Quaternion.Euler(0f, 0f, -35f * side);
                var at = new Vector3(side * size.x * 0.42f, top + 0.12f, 0f) + horn.localRotation * Vector3.up * 0.1f;
                effect.parts.Add(new Part
                {
                    Transform = horn,
                    From = at,
                    To = at,
                    ScaleFrom = new Vector3(0.08f, 0.2f, 0.08f),
                    ScaleTo = new Vector3(0.08f, 0.2f, 0.08f),
                    Duration = 0.01f
                });
            }
        }

        private static SpecialEffectVisuals AttachRoot(Transform holder, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(holder, false);
            var scale = holder.lossyScale;
            go.transform.localScale = new Vector3(1f / Mathf.Max(0.001f, scale.x), 1f / Mathf.Max(0.001f, scale.y),
                1f / Mathf.Max(0.001f, scale.z));
            var effect = go.AddComponent<SpecialEffectVisuals>();
            effect.lifetime = float.PositiveInfinity;
            return effect;
        }

        private static SpecialEffectVisuals Create(string name, Vector3 position, float seconds)
        {
            var go = new GameObject(name);
            go.transform.position = position;
            var effect = go.AddComponent<SpecialEffectVisuals>();
            effect.lifetime = seconds;
            return effect;
        }

        private Transform AddPart(PrimitiveType shape, Color color, bool unlit = false)
        {
            var go = GameObject.CreatePrimitive(shape);
            SpearVisuals.RemoveColliders(go);
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.zero;
            go.GetComponent<Renderer>().sharedMaterial = unlit ? BootstrapMaterials.GetUnlit(color) : BootstrapMaterials.Get(color);
            return go.transform;
        }

        private static readonly Dictionary<Color, Material> TranslucentMaterials = new();

        private static Material GetTranslucentMaterial(Color color)
        {
            if (TranslucentMaterials.TryGetValue(color, out var existing) && existing != null)
            {
                return existing;
            }

            var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
            var mat = shader != null ? new Material(shader) : BootstrapMaterials.GetUnlit(color);
            mat.color = color;
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            TranslucentMaterials[color] = mat;
            return mat;
        }

        private Transform AddTranslucentPart(PrimitiveType shape, Color color)
        {
            var t = AddPart(shape, color, true);
            var renderer = t.GetComponent<Renderer>();
            renderer.sharedMaterial = GetTranslucentMaterial(color);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return t;
        }

        private Transform AddTranslucentMesh(Mesh mesh, Color color)
        {
            var go = new GameObject(mesh.name);
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.zero;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = GetTranslucentMaterial(color);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        private Transform AddMesh(Mesh mesh, Color color, bool unlit = false)
        {
            var go = new GameObject(mesh.name);
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.zero;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = unlit ? BootstrapMaterials.GetUnlit(color) : BootstrapMaterials.Get(color);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        // A low-poly flame (FlameVisual's mesh), sized by its part's scale.
        private Transform AddFlame()
        {
            var flame = FlameVisual.CreateMesh(transform, "Flame").transform;
            flame.localScale = Vector3.zero;
            return flame;
        }

        // A crack: a thin dark slab that opens from start outwards along direction.
        private void AddCrack(Vector3 start, Vector3 direction, float length, float width, float delay)
        {
            var crack = AddPart(PrimitiveType.Cube, CrackColor, true);
            crack.localRotation = Quaternion.LookRotation(direction, Vector3.up);
            parts.Add(new Part
            {
                Transform = crack,
                From = start + Vector3.up * 0.025f,
                To = start + direction * length * 0.5f + Vector3.up * 0.025f,
                ScaleFrom = new Vector3(width, 0.02f, 0.01f),
                ScaleTo = new Vector3(width * 0.6f, 0.02f, length),
                Delay = delay,
                Duration = 0.16f,
                FadeOut = 0.45f
            });
        }

        private void Update()
        {
            elapsed += Time.deltaTime;
            var remaining = lifetime - elapsed;
            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                if (part.Transform == null)
                {
                    continue;
                }

                var u = Mathf.Clamp01((elapsed - part.Delay) / Mathf.Max(0.01f, part.Duration));
                if (elapsed < part.Delay || (part.Vanish && u >= 1f))
                {
                    part.Transform.localScale = Vector3.zero;
                    continue;
                }

                var eased = 1f - (1f - u) * (1f - u);
                var position = Vector3.Lerp(part.From, part.To, eased);
                position.y += part.Hop * 4f * u * (1f - u);
                part.Transform.localPosition = position;
                var scale = Vector3.Lerp(part.ScaleFrom, part.ScaleTo, eased);
                if (part.Flicker > 0f)
                {
                    var flicker = 0.75f + 0.25f * Mathf.Sin(elapsed * part.Flicker + part.Phase) +
                                  0.1f * Mathf.Sin(elapsed * part.Flicker * 2.3f + part.Phase * 1.7f);
                    scale.y *= flicker;
                }

                if (part.FadeOut > 0f && remaining < part.FadeOut)
                {
                    scale *= Mathf.Clamp01(remaining / part.FadeOut);
                }

                part.Transform.localScale = scale;
                if (part.Spin != Vector3.zero)
                {
                    part.Transform.Rotate(part.Spin * Time.deltaTime, Space.World);
                }
            }

            if (elapsed >= lifetime)
            {
                Destroy(gameObject);
            }
        }
    }
}
