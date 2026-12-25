using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace TowerDefense.Runtime
{
    /// <summary>
    /// A tower whose crew throw by hand (user, 2026-11-11): the Spear Throwers' hunters on their rock
    /// and the Slingers on their tipi. When the models are installed (Tools/Animation/
    /// install_crew_models.sh, git-ignored Resources), they replace the greybox. The tower starts a
    /// throw when it has a target, and its shot leaves the thrower's hand at the throw's release
    /// (TowerActor).
    /// </summary>
    public abstract class TowerCrewVisual : MonoBehaviour
    {
        protected const string Meshy = "Meshy/";
        protected const string Mixamo = "Mixamo/";
        // The building and its crew together, about the tower's spot: 25% smaller than in the
        // approved captures, which were too big (user, 2026-11-11). TEMPORARY.
        protected const float VisualScale = 0.75f;
        // The building stands back from the tower's spot with its front this far out from it towards
        // the road, as the mammoth's pen and the cave: centred on the spot it reached into the road
        // (user, 2026-11-11). Placing keeps the spot off the road.
        protected const float FrontAhead = 0.3f;

        // How far back to build so that, once scaled about the spot, the front `reach` ahead of the
        // building's middle ends FrontAhead out from the spot.
        protected static float BackOff(float reach) => Mathf.Max(0f, reach - FrontAhead / VisualScale);

        // A height on the built tower once it is scaled about its spot.
        protected static float Scaled(float y, float baseY) => baseY + (y - baseY) * VisualScale;

        // The tower's root stands on its spot; everything is built at full size, then scaled about it.
        protected static T MakeRoot<T>(TowerActor tower, string name) where T : TowerCrewVisual
        {
            var root = new GameObject(name);
            root.transform.SetParent(tower.transform.parent, false);
            root.transform.position = tower.transform.position;
            return root.AddComponent<T>();
        }

        protected void FinishBuild()
        {
            transform.localScale = Vector3.one * VisualScale;
        }

        /// <summary>Seconds from the start of a throw to the release.</summary>
        public abstract float ReleaseLead { get; }

        /// <summary>A free thrower starts a throw at `aim`; his index, or -1 when none is free.</summary>
        public abstract int StartThrow(Vector3 aim);

        /// <summary>Thrower `index` turns after his goblin, now at `aim`.</summary>
        public void Aim(int index, Vector3 aim)
        {
            var thrower = Crew[index];
            thrower.TargetYaw = YawTo(thrower.Pivot.position, aim);
        }

        protected abstract List<Thrower> Crew { get; }

        /// <summary>Which way thrower `index` faces, in degrees about the vertical.</summary>
        public float FacingYaw(int index) => Crew[index].Yaw;

        /// <summary>Where the shot leaves thrower `index`'s hand now.</summary>
        public abstract Vector3 ReleasePoint(int index);

        /// <summary>Where thrower `index` stands.</summary>
        public abstract Vector3 Feet(int index);

        /// <summary>How many throwers this tower has.</summary>
        public int CrewCount => Crew.Count;

        // The building itself, set back from the tower's spot so its front stays off the road.
        protected Transform centerPoint;

        /// <summary>
        /// The middle of the building on the ground (user, 2026-11-18: the range circle must be
        /// centred on the tower, not on the spot it was placed from).
        /// </summary>
        public Vector3 Center => centerPoint != null
            ? new Vector3(centerPoint.position.x, transform.position.y, centerPoint.position.z)
            : transform.position;

        /// <summary>One thrower's whole throw, in seconds at normal speed (0: not timed by a cycle).</summary>
        public virtual float CycleSeconds => 0f;

        /// <summary>How much faster than normal the throws play (faster fire, user 2026-11-18).</summary>
        public float ThrowSpeed { get; set; } = 1f;

        /// <summary>The crew for this tower, or null when it has none or its models are missing.</summary>
        public static TowerCrewVisual TryCreate(TowerActor tower, Data.TowerDefinition definition, Simulation.PathRoute route)
        {
            if (definition == null)
            {
                return null;
            }

            var toRoad = ToRoad(tower.transform.position, route);
            if (definition.throwsSpears)
            {
                return SpearRockVisual.TryCreate(tower, toRoad, definition.crewSize > 0 ? definition.crewSize : 1);
            }

            return definition.id == "slingers"
                ? SlingerTowerVisual.TryCreate(tower, toRoad, definition.crewSize > 0 ? definition.crewSize : 8)
                : null;
        }

        private static Vector3 ToRoad(Vector3 position, Simulation.PathRoute route)
        {
            var toRoad = Vector3.forward;
            if (route != null && route.TotalLength > 0f)
            {
                toRoad = route.GetNearestRoadPoint(position, out _) - position;
            }

            toRoad.y = 0f;
            return toRoad.sqrMagnitude > 1e-6f ? toRoad.normalized : Vector3.forward;
        }

        protected static Shader Skinned => Shader.Find("TowerDefense/StyleSkinned");

        protected static Material Textured(string name, Texture2D texture, float shadowPlane, bool vertexColor = false)
        {
            var material = new Material(Skinned) { name = name };
            if (texture != null)
            {
                material.SetTexture("_MainTex", texture);
            }

            material.SetFloat("_ShadowPlane", shadowPlane);
            material.SetFloat("_VertexColor", vertexColor ? 1f : 0f);
            return material;
        }

        protected static Transform Bone(GameObject rig, string suffix)
        {
            foreach (var bone in rig.GetComponentsInChildren<Transform>())
            {
                if (bone.name.EndsWith(suffix))
                {
                    return bone;
                }
            }

            return null;
        }

        protected static AnimationClip Clip(string path, string part)
        {
            foreach (var clip in Resources.LoadAll<AnimationClip>(path))
            {
                if (!clip.name.StartsWith("__preview__") && clip.name.Contains(part))
                {
                    return clip;
                }
            }

            return null;
        }

        // The lowest and highest point of a rig's skinned meshes in a pose, in the rig's own space.
        protected static (float min, float max) Heights(GameObject rig, AnimationClip clip, float time, System.Func<SkinnedMeshRenderer, bool> include = null)
        {
            clip.SampleAnimation(rig, time);
            var min = float.MaxValue;
            var max = float.MinValue;
            var mesh = new Mesh();
            foreach (var skin in rig.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (include != null && !include(skin))
                {
                    continue;
                }

                skin.BakeMesh(mesh);
                var local = rig.transform.worldToLocalMatrix * skin.transform.localToWorldMatrix;
                foreach (var vertex in mesh.vertices)
                {
                    var y = local.MultiplyPoint3x4(vertex).y;
                    min = Mathf.Min(min, y);
                    max = Mathf.Max(max, y);
                }
            }

            Destroy(mesh);
            return (min, max);
        }

        // One thrower: a pivot on the ground where he stands, turned to his aim, holding the rig.
        protected sealed class Thrower
        {
            public Transform Pivot;
            public GameObject Rig;
            public Transform Spine;
            public Vector3 Seat;
            public float Yaw;
            public float TargetYaw;
            public float FootLockYaw;
            public bool Throwing;
            public float Time;
            public float IdleTime;
            public float LungeTimer;
            // The way he faces at rest, and his own beat for looking about.
            public float RestYaw;
            public float Phase;
        }

        // 3-phase non-linear playback speed: fast reload absorbs fire-rate upgrades, tense coil
        // hold before release, and an explosive 2.15x whip snap across the release frame.
        protected static float EvalPhaseSpeed(float clipTime, float windupStart, float releaseTime, float cycleEnd, float throwSpeed)
        {
            var speed = Mathf.Max(1f, throwSpeed);
            var whipStart = Mathf.Max(windupStart + 0.02f, releaseTime - 0.06f);
            var whipEnd = Mathf.Min(cycleEnd, releaseTime + 0.08f);

            const float whipSpeed = 2.15f;
            const float windupAvgSpeed = 0.88f;
            var recoverySpeed = Mathf.Max(1f, speed * 0.85f);

            var whipDur = Mathf.Max(0f, whipEnd - whipStart) / whipSpeed;
            var windupDur = Mathf.Max(0f, whipStart - windupStart) / windupAvgSpeed;
            var recoveryDur = Mathf.Max(0f, cycleEnd - whipEnd) / recoverySpeed;
            var targetTotal = cycleEnd / speed;
            var reloadBudget = Mathf.Max(0.08f, targetTotal - whipDur - windupDur - recoveryDur);
            var reloadSpeed = windupStart > 0.001f ? Mathf.Clamp(windupStart / reloadBudget, 1f, 6f) : speed;

            if (clipTime < windupStart)
            {
                return reloadSpeed;
            }

            if (clipTime < whipStart)
            {
                var u = Mathf.Clamp01((clipTime - windupStart) / Mathf.Max(0.001f, whipStart - windupStart));
                // Tense coil hold: dips to ~0.58x at the apex right before the whip snap.
                return Mathf.Lerp(1.05f, 0.58f, u * u);
            }

            if (clipTime < whipEnd)
            {
                return whipSpeed;
            }

            return recoverySpeed;
        }

        protected static float ComputeWarpedReleaseLead(float windupStart, float releaseTime, float cycleEnd, float throwSpeed)
        {
            const int steps = 32;
            var dtClip = releaseTime / steps;
            var total = 0f;
            for (var i = 0; i < steps; i++)
            {
                var sample = (i + 0.5f) * dtClip;
                total += dtClip / Mathf.Max(0.1f, EvalPhaseSpeed(sample, windupStart, releaseTime, cycleEnd, throwSpeed));
            }

            return total;
        }

        protected static void ApplyAdditiveSpineAimAndLunge(Thrower thrower, float aimYaw, float clipTime, float releaseTime)
        {
            if (thrower.Spine == null)
            {
                return;
            }

            var spineYaw = Mathf.Clamp(Mathf.DeltaAngle(aimYaw, thrower.TargetYaw), -25f, 25f);
            var lungeDeg = 0f;
            if (thrower.LungeTimer > 0f)
            {
                var elapsed = 0.28f - thrower.LungeTimer;
                if (elapsed < 0.06f)
                {
                    lungeDeg = Mathf.Lerp(0f, 10f, elapsed / 0.06f);
                }
                else
                {
                    var t = Mathf.Clamp01((elapsed - 0.06f) / 0.22f);
                    // Damped spring settle back to neutral over 220ms.
                    lungeDeg = 10f * Mathf.Exp(-6.5f * t) * Mathf.Cos(t * Mathf.PI * 1.5f);
                }
            }

            if (Mathf.Abs(spineYaw) > 0.05f || Mathf.Abs(lungeDeg) > 0.05f)
            {
                var pitchAxis = Quaternion.Euler(0f, aimYaw, 0f) * Vector3.right;
                var delta = Quaternion.AngleAxis(lungeDeg, pitchAxis) * Quaternion.AngleAxis(spineYaw, Vector3.up);
                thrower.Spine.rotation = delta * thrower.Spine.rotation;
            }
        }

        protected Thrower MakeThrower(GameObject prefab, Vector3 seat, float yaw, float fit, float minY, Material body, Material rope)
        {
            var pivot = new GameObject("Thrower").transform;
            pivot.SetParent(transform, false);
            pivot.SetPositionAndRotation(seat, Quaternion.Euler(0f, yaw, 0f));
            pivot.localScale = Vector3.one * fit;
            var rig = Instantiate(prefab, pivot, false);
            rig.transform.localPosition = new Vector3(0f, -minY, 0f);
            foreach (var renderer in rig.GetComponentsInChildren<Renderer>())
            {
                renderer.sharedMaterial = rope != null && renderer.name.StartsWith("Sling") ? rope : body;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (renderer is SkinnedMeshRenderer skinned)
                {
                    skinned.updateWhenOffscreen = true;
                }
            }

            foreach (var animator in rig.GetComponentsInChildren<Animator>())
            {
                animator.enabled = false;
            }

            var spine = Bone(rig, "Spine2") ?? Bone(rig, "Spine1") ?? Bone(rig, "Spine");
            return new Thrower { Pivot = pivot, Rig = rig, Spine = spine, Seat = seat, Yaw = yaw, TargetYaw = yaw, FootLockYaw = yaw, RestYaw = yaw, Phase = Random.value };
        }

        // The next free thrower after `last`, round the crew; -1 when all are throwing.
        protected static int NextFree(List<Thrower> crew, ref int last)
        {
            for (var step = 1; step <= crew.Count; step++)
            {
                var index = (last + step) % crew.Count;
                if (!crew[index].Throwing)
                {
                    last = index;
                    return index;
                }
            }

            return -1;
        }

        protected static float YawTo(Vector3 from, Vector3 to)
        {
            var direction = to - from;
            return Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
        }
    }

    /// <summary>
    /// The Spear Throwers: the Meshy rock (widened, as approved 2026-11-10) with three hunters on its
    /// flat top. Each throws in turn: he reaches back, draws a spear out of the bundle on his back and
    /// hurls it at the goblin the tower picked; the spear leaves his hand at the release.
    /// </summary>
    public sealed class SpearRockVisual : TowerCrewVisual
    {
        private const float HunterHeight = 1.95f;
        // The 74-frame Cycle clip at 30 fps (build_hunter.py's report): the spear leaves at frame 35.
        private const float CycleFps = 30f;
        private const int ReleaseFrame = 35;
        private const float SpearLength = 2.0f;
        private const float GripFromButt = 0.9f;
        private const float GripUnderHead = 0.45f;
        // TEMPORARY sizes (approved in the capture, 2026-11-10): 4.6 m across, widened 1.8 times.
        private const float RockWidth = 4.6f;
        private const float RockWiden = 1.8f;
        private const float TurnDegreesPerSecond = 540f;
        // Three seats across the flat top: sideways, and towards the road (negative is back).
        // Five spots across the flat top; 1..4 hunters sit symmetrically from middle-out.
        private static readonly (float side, float depth)[] Seats = { (-1.35f, -0.45f), (-0.40f, -0.05f), (0.20f, -0.05f), (0.85f, -0.05f), (1.75f, -0.45f) };
        private static readonly int[][] SeatsForCrew =
        {
            new[] { 2 },
            new[] { 1, 3 },
            new[] { 0, 2, 4 },
            new[] { 0, 1, 3, 4 },
        };

        private sealed class Kind
        {
            public GameObject Prefab;
            public AnimationClip Cycle;
            public AnimationClip Idle;
            public Material Body;
            public Material Spear;
            public Material Rock;
            public Mesh RockMesh;
            public Mesh SpearMesh;
            public Mesh AtlatlMesh;
            public Material AtlatlMaterial;
            public float Fit;
            public float MinY;
            public float FacingOffset;
            public int GrabFrame;
            public Quaternion[] Lies;
            public float[] Helds;
        }

        private static Kind loaded;
        private static bool tried;
        private readonly List<Thrower> crew = new();
        private readonly List<Transform> spears = new();
        private readonly List<Transform> props = new();
        private Kind kind;
        private int last = -1;

        private static readonly float ReleaseSeconds = ReleaseFrame / CycleFps;
        private const float WindupStartSeconds = 0.68f;

        public override float ReleaseLead => ComputeWarpedReleaseLead(WindupStartSeconds, ReleaseSeconds, Mathf.Max(ReleaseSeconds + 0.2f, CycleSeconds), ThrowSpeed);

        public override float CycleSeconds => kind != null && kind.Cycle != null ? kind.Cycle.length : 0f;

        public static SpearRockVisual TryCreate(TowerActor tower, Vector3 toRoad, int hunters = 4)
        {
            var kind = Load();
            if (kind == null)
            {
                return null;
            }

            var visual = MakeRoot<SpearRockVisual>(tower, "SpearRock");
            visual.kind = kind;
            visual.Build(tower.transform.position, toRoad, Mathf.Clamp(hunters, 1, SeatsForCrew.Length));
            visual.FinishBuild();
            return visual;
        }

        private void Build(Vector3 at, Vector3 toRoad, int hunters)
        {
            var mesh = kind.RockMesh;
            var scale = RockWidth / Mathf.Max(0.01f, Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.z));
            at -= toRoad * BackOff(mesh.bounds.size.z * 0.5f * scale * RockWiden);
            var rock = new GameObject("Rock");
            rock.transform.SetParent(transform, false);
            rock.transform.SetPositionAndRotation(at, Quaternion.LookRotation(toRoad, Vector3.up));
            centerPoint = rock.transform;
            rock.transform.localScale = new Vector3(scale * RockWiden, scale, scale * RockWiden);
            var body = new GameObject("RockMesh");
            body.transform.SetParent(rock.transform, false);
            body.transform.localPosition = new Vector3(-mesh.bounds.center.x, -mesh.bounds.min.y, -mesh.bounds.center.z);
            body.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = body.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = kind.Rock;
            GroundContactShadow.AttachDisc(transform, transform.InverseTransformPoint(at), RockWidth * RockWiden * 0.62f, RockWidth * RockWiden * 0.58f, 1.15f, 0.022f / VisualScale);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // The rock's surface under a point: the highest triangle over it (no physics here).
            var toWorld = body.transform.localToWorldMatrix;
            var vertices = mesh.vertices;
            for (var i = 0; i < vertices.Length; i++)
            {
                vertices[i] = toWorld.MultiplyPoint3x4(vertices[i]);
            }

            var triangles = mesh.triangles;
            float TopAt(Vector3 point)
            {
                var top = at.y;
                for (var i = 0; i < triangles.Length; i += 3)
                {
                    var a = vertices[triangles[i]];
                    var b = vertices[triangles[i + 1]];
                    var c = vertices[triangles[i + 2]];
                    var d = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                    if (Mathf.Abs(d) < 1e-9f)
                    {
                        continue;
                    }

                    var u = ((b.z - c.z) * (point.x - c.x) + (c.x - b.x) * (point.z - c.z)) / d;
                    var v = ((c.z - a.z) * (point.x - c.x) + (a.x - c.x) * (point.z - c.z)) / d;
                    if (u < 0f || v < 0f || u + v > 1f)
                    {
                        continue;
                    }

                    top = Mathf.Max(top, u * a.y + v * b.y + (1f - u - v) * c.y);
                }

                return top;
            }

            var rockTop = TopAt(at);
            var bodyOnRock = new Material(kind.Body);
            bodyOnRock.SetFloat("_ShadowPlane", Scaled(rockTop, at.y) + 0.02f);
            var spearOnRock = new Material(kind.Spear);
            spearOnRock.SetFloat("_ShadowPlane", Scaled(rockTop, at.y) + 0.02f);
            var across = Vector3.Cross(Vector3.up, toRoad);
            var facing = Mathf.Atan2(toRoad.x, toRoad.z) * Mathf.Rad2Deg;
            var seatOrder = SeatsForCrew[Mathf.Clamp(hunters, 1, SeatsForCrew.Length) - 1];
            foreach (var seatIndex in seatOrder)
            {
                var (side, depth) = Seats[seatIndex];
                var seat = at + across * side + toRoad * depth;
                seat.y = TopAt(seat);
                var hunter = MakeThrower(kind.Prefab, seat, facing + kind.FacingOffset, kind.Fit, kind.MinY, bodyOnRock, null);
                hunter.Yaw = hunter.TargetYaw = hunter.FootLockYaw = facing;
                hunter.IdleTime = Random.Range(0f, kind.Idle.length);
                crew.Add(hunter);
                var propBone = Bone(hunter.Rig, "RightHandProp");
                props.Add(propBone);
                if (propBone != null && kind.AtlatlMesh != null)
                {
                    var atlatl = new GameObject("Atlatl");
                    atlatl.transform.SetParent(propBone, false);
                    atlatl.transform.localScale = Vector3.one / Mathf.Max(0.01f, kind.Fit);
                    atlatl.AddComponent<MeshFilter>().sharedMesh = kind.AtlatlMesh;
                    var atlatlRenderer = atlatl.AddComponent<MeshRenderer>();
                    atlatlRenderer.sharedMaterial = kind.AtlatlMaterial;
                    atlatlRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }

                var spear = new GameObject("Spear");
                spear.transform.SetParent(transform, false);
                spear.transform.localScale = Vector3.one * (SpearLength / SpearModel.Length);
                spear.AddComponent<MeshFilter>().sharedMesh = kind.SpearMesh;
                var spearRenderer = spear.AddComponent<MeshRenderer>();
                spearRenderer.sharedMaterial = spearOnRock;
                spearRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                spear.SetActive(false);
                spears.Add(spear.transform);
            }
        }

        public override int StartThrow(Vector3 aim)
        {
            var index = NextFree(crew, ref last);
            if (index < 0)
            {
                return -1;
            }

            var hunter = crew[index];
            hunter.Throwing = true;
            hunter.Time = 0f;
            hunter.TargetYaw = YawTo(hunter.Pivot.position, aim);
            return index;
        }

        public override Vector3 ReleasePoint(int index) => props[index] != null ? props[index].position : crew[index].Pivot.position + Vector3.up * 1.9f * VisualScale;

        protected override List<Thrower> Crew => crew;

        public override Vector3 Feet(int index) => crew[index].Pivot.position;

        private void LateUpdate()
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            var dt = Time.deltaTime;
            var cycleLen = Mathf.Max(ReleaseSeconds + 0.2f, kind.Cycle.length);
            for (var i = 0; i < crew.Count; i++)
            {
                var hunter = crew[i];
                var prevTime = hunter.Time;
                var footLocked = hunter.Throwing && hunter.Time >= ReleaseSeconds - 0.18f && hunter.Time <= ReleaseSeconds + 0.15f;
                if (!footLocked)
                {
                    hunter.Yaw = Mathf.MoveTowardsAngle(hunter.Yaw, hunter.TargetYaw, TurnDegreesPerSecond * dt);
                    hunter.FootLockYaw = hunter.Yaw;
                }

                hunter.Pivot.localRotation = Quaternion.Euler(0f, hunter.Yaw + kind.FacingOffset, 0f);
                if (hunter.Throwing)
                {
                    var phaseSpeed = EvalPhaseSpeed(hunter.Time, WindupStartSeconds, ReleaseSeconds, cycleLen, ThrowSpeed);
                    hunter.Time += dt * phaseSpeed;
                    if (prevTime < ReleaseSeconds && hunter.Time >= ReleaseSeconds)
                    {
                        hunter.LungeTimer = 0.28f;
                    }

                    if (hunter.Time >= kind.Cycle.length)
                    {
                        hunter.Throwing = false;
                        hunter.IdleTime = 0f;
                    }
                }

                if (hunter.LungeTimer > 0f)
                {
                    hunter.LungeTimer = Mathf.Max(0f, hunter.LungeTimer - dt);
                }

                if (hunter.Throwing)
                {
                    kind.Cycle.SampleAnimation(hunter.Rig, hunter.Time);
                    ApplyAdditiveSpineAimAndLunge(hunter, hunter.Yaw, hunter.Time, ReleaseSeconds);
                }
                else
                {
                    hunter.IdleTime += dt;
                    kind.Idle.SampleAnimation(hunter.Rig, Mathf.Repeat(hunter.IdleTime, kind.Idle.length));
                    if (hunter.LungeTimer > 0f)
                    {
                        ApplyAdditiveSpineAimAndLunge(hunter, hunter.Yaw, ReleaseSeconds, ReleaseSeconds);
                    }
                }

                // The spear in his hand from the grab until the release.
                var frame = hunter.Throwing ? hunter.Time * CycleFps : -1f;
                var spear = spears[i];
                var held = frame >= kind.GrabFrame && frame < ReleaseFrame && props[i] != null;
                if (spear.gameObject.activeSelf != held)
                {
                    spear.gameObject.SetActive(held);
                }

                if (!held)
                {
                    continue;
                }

                var at = Mathf.FloorToInt(frame);
                var step = frame - at;
                var rotation = Quaternion.Euler(0f, hunter.Yaw + kind.FacingOffset, 0f) * Quaternion.Slerp(kind.Lies[at], kind.Lies[at + 1], step);
                var grip = Mathf.Lerp(kind.Helds[at], kind.Helds[at + 1], step);
                // SpearModel has tip at origin and shaft along -Z; offset tip forward by (SpearLength - grip).
                spear.SetPositionAndRotation(props[i].position + rotation * Vector3.forward * ((SpearLength - grip) * VisualScale), rotation);
            }
        }

        private static Kind Load()
        {
            if (tried)
            {
                return loaded;
            }

            tried = true;
            var prefab = Resources.Load<GameObject>(Mixamo + "spearhunter");
            var rockPrefab = Resources.Load<GameObject>(Meshy + "spearrock");
            var cycle = Clip(Mixamo + "spearhunter", "Cycle");
            var idle = Clip(Mixamo + "spearhunter", "Idle");
            if (prefab == null || rockPrefab == null || cycle == null || idle == null || Skinned == null)
            {
                return null;
            }

            var kind = new Kind
            {
                Prefab = prefab,
                Cycle = cycle,
                Idle = idle,
                Body = Textured("SpearHunter", Resources.Load<Texture2D>(Meshy + "spearhunter-tex"), 0f),
                Spear = new Material(SpearModel.Material) { name = "TowerSpear" },
                Rock = Textured("SpearRock", Resources.Load<Texture2D>(Meshy + "spearrock-tex"), 0f),
                RockMesh = Upright(rockPrefab),
                SpearMesh = SpearModel.Mesh,
                AtlatlMesh = BuildAtlatl(),
                AtlatlMaterial = Textured("Atlatl", null, 0f, true)
            };

            // Measured on a probe rig standing at the origin, as the capture test does.
            var rig = Instantiate(prefab);
            rig.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var (minY, maxY) = Heights(rig, idle, 0f);
            kind.MinY = minY;
            kind.Fit = HunterHeight / Mathf.Max(0.01f, maxY - minY);
            var prop = Bone(rig, "RightHandProp");
            var hand = Bone(rig, "RightHand");
            var bundleBase = Bone(rig, "SpearBundle");
            var bundleTop = Bone(rig, "SpearBundleTip");
            if (prop == null || hand == null || bundleBase == null || bundleTop == null)
            {
                Destroy(rig);
                return null;
            }

            // A spear thrower stands side-on: "facing" is the yaw that turns the hand's flight at the
            // release onto +Z.
            cycle.SampleAnimation(rig, (ReleaseFrame - 1) / CycleFps);
            var before = prop.position;
            cycle.SampleAnimation(rig, (ReleaseFrame + 1) / CycleFps);
            var swing = (prop.position - before).normalized;
            kind.FacingOffset = -Mathf.Atan2(swing.x, swing.z) * Mathf.Rad2Deg;
            var spearAxis = Vector3.forward;
            var best = float.MinValue;
            foreach (var axis in new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back })
            {
                var dot = Vector3.Dot(prop.TransformDirection(axis), swing);
                if (dot > best)
                {
                    best = dot;
                    spearAxis = axis;
                }
            }

            // The grab: where the empty hand comes closest to the bundle's top; then the spear slides
            // out along the bundle while the hand still rises along it.
            int grabFrame = 0, pulledFrame = 0;
            var closest = float.MaxValue;
            for (var frame = 0; frame < ReleaseFrame - 8; frame++)
            {
                cycle.SampleAnimation(rig, frame / CycleFps);
                var distance = Vector3.Distance(prop.position, bundleTop.position);
                if (distance < closest)
                {
                    closest = distance;
                    grabFrame = frame;
                }
            }

            var highest = float.MinValue;
            for (var frame = grabFrame; frame < ReleaseFrame - 8; frame++)
            {
                cycle.SampleAnimation(rig, frame / CycleFps);
                var along = Vector3.Dot(prop.position - bundleTop.position, (bundleTop.position - bundleBase.position).normalized);
                if (along <= highest)
                {
                    break;
                }

                highest = along;
                pulledFrame = frame;
            }

            Vector3 AxisAt(int frame)
            {
                cycle.SampleAnimation(rig, frame / CycleFps);
                return prop.TransformDirection(spearAxis).normalized;
            }

            Quaternion Lie(Vector3 along)
            {
                var up = Vector3.ProjectOnPlane(hand.up, along);
                if (Vector3.Dot(up, Vector3.up) < 0f)
                {
                    up = -up;
                }

                return Quaternion.LookRotation(along, up.sqrMagnitude < 1e-6f ? Vector3.up : up);
            }

            var settleFrame = pulledFrame + 1;
            while (settleFrame < ReleaseFrame - 2 && Vector3.Angle(AxisAt(settleFrame), AxisAt(settleFrame + 1)) > 3f)
            {
                settleFrame++;
            }

            kind.GrabFrame = grabFrame;
            kind.Lies = new Quaternion[ReleaseFrame + 2];
            kind.Helds = new float[ReleaseFrame + 2];
            cycle.SampleAnimation(rig, pulledFrame / CycleFps);
            var drawnLie = Lie((bundleTop.position - bundleBase.position).normalized);
            AxisAt(settleFrame);
            var aimLie = Lie(prop.TransformDirection(spearAxis));
            for (var frame = 0; frame <= ReleaseFrame + 1; frame++)
            {
                cycle.SampleAnimation(rig, frame / CycleFps);
                if (frame <= pulledFrame)
                {
                    kind.Lies[frame] = Lie((bundleTop.position - bundleBase.position).normalized);
                    kind.Helds[frame] = SpearLength - GripUnderHead;
                }
                else if (frame < settleFrame)
                {
                    var turn = Mathf.SmoothStep(0f, 1f, (frame - pulledFrame) / (float)(settleFrame - pulledFrame));
                    kind.Lies[frame] = Quaternion.Slerp(drawnLie, aimLie, turn);
                    kind.Helds[frame] = Mathf.Lerp(SpearLength - GripUnderHead, GripFromButt, turn);
                }
                else
                {
                    kind.Lies[frame] = Lie(prop.TransformDirection(spearAxis));
                    kind.Helds[frame] = GripFromButt;
                }
            }

            // The probe's lies are in its own scale: the grip distances are world metres, as drawn.
            Destroy(rig);
            loaded = kind;
            return kind;
        }

        // A Meshy model's mesh with its node and root transforms baked in, so it stands upright.
        internal static Mesh Upright(GameObject prefab)
        {
            Mesh source;
            Transform node;
            var filter = prefab.GetComponentInChildren<MeshFilter>();
            if (filter != null)
            {
                source = filter.sharedMesh;
                node = filter.transform;
            }
            else
            {
                var skinned = prefab.GetComponentInChildren<SkinnedMeshRenderer>();
                source = skinned.sharedMesh;
                node = skinned.transform;
            }

            // Keep the root's own rotation: a one-mesh Meshy FBX imports with its Z-up to Y-up turn
            // on the root itself, and dropping it laid the rock on its side.
            var toRoot = Matrix4x4.Translate(-prefab.transform.position) * node.localToWorldMatrix;
            var mesh = Instantiate(source);
            var vertices = mesh.vertices;
            for (var i = 0; i < vertices.Length; i++)
            {
                vertices[i] = toRoot.MultiplyPoint3x4(vertices[i]);
            }

            mesh.vertices = vertices;
            if (toRoot.determinant < 0f)
            {
                for (var sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    var triangles = mesh.GetTriangles(sub);
                    for (var i = 0; i < triangles.Length; i += 3)
                    {
                        (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
                    }

                    mesh.SetTriangles(triangles, sub);
                }
            }

            mesh.RecalculateBounds();
            mesh.RecalculateNormals();
            return mesh;
        }

        // A 0.55 m wooden atlatl throwing-lever with a rear hook spur and leather grip.
        private static Mesh BuildAtlatl()
        {
            var vertices = new List<Vector3>();
            var colors = new List<Color>();
            var triangles = new List<int>();
            var wood = new Color(0.50f, 0.33f, 0.18f);
            var darkWood = new Color(0.34f, 0.21f, 0.11f);
            var spurColor = new Color(0.74f, 0.68f, 0.54f);

            void Segment(float z0, float z1, float r0, float r1, float y0, float y1, Color color)
            {
                const int sides = 5;
                for (var i = 0; i < sides; i++)
                {
                    var a0 = i * Mathf.PI * 2f / sides;
                    var a1 = (i + 1) * Mathf.PI * 2f / sides;
                    var b = vertices.Count;
                    vertices.Add(new Vector3(Mathf.Cos(a0) * r0, y0 + Mathf.Sin(a0) * r0, z0));
                    vertices.Add(new Vector3(Mathf.Cos(a1) * r0, y0 + Mathf.Sin(a1) * r0, z0));
                    vertices.Add(new Vector3(Mathf.Cos(a1) * r1, y1 + Mathf.Sin(a1) * r1, z1));
                    vertices.Add(new Vector3(Mathf.Cos(a0) * r1, y1 + Mathf.Sin(a0) * r1, z1));
                    colors.AddRange(new[] { color, color, color, color });
                    triangles.AddRange(new[] { b, b + 2, b + 1, b, b + 3, b + 2 });
                }
            }

            // Grip at hand (z = -0.05..0.06), tapered throwing arm back to z = -0.50, bone spur hook at rear.
            Segment(-0.05f, 0.06f, 0.022f, 0.020f, 0f, 0f, darkWood);
            Segment(-0.50f, -0.05f, 0.015f, 0.021f, 0.025f, 0f, wood);
            Segment(-0.54f, -0.46f, 0.008f, 0.016f, 0.075f, 0.025f, spurColor);

            var mesh = new Mesh { name = "Atlatl" };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // A plain spear: a hexagonal wooden shaft and a knapped stone tip, butt at the origin, along +Z.
        private static Mesh BuildSpear()
        {
            var vertices = new List<Vector3>();
            var colors = new List<Color>();
            var triangles = new List<int>();
            var wood = new Color(0.55f, 0.38f, 0.22f);
            var stone = new Color(0.62f, 0.6f, 0.56f);
            var binding = new Color(0.36f, 0.24f, 0.15f);

            void Ring(float z0, float z1, float r0, float r1, Color color, int sides)
            {
                for (var i = 0; i < sides; i++)
                {
                    var a0 = i * Mathf.PI * 2f / sides;
                    var a1 = (i + 1) * Mathf.PI * 2f / sides;
                    var b = vertices.Count;
                    vertices.Add(new Vector3(Mathf.Cos(a0) * r0, Mathf.Sin(a0) * r0, z0));
                    vertices.Add(new Vector3(Mathf.Cos(a1) * r0, Mathf.Sin(a1) * r0, z0));
                    vertices.Add(new Vector3(Mathf.Cos(a1) * r1, Mathf.Sin(a1) * r1, z1));
                    vertices.Add(new Vector3(Mathf.Cos(a0) * r1, Mathf.Sin(a0) * r1, z1));
                    colors.AddRange(new[] { color, color, color, color });
                    triangles.AddRange(new[] { b, b + 2, b + 1, b, b + 3, b + 2 });
                }
            }

            const float shaft = SpearLength - 0.2f;
            Ring(0f, shaft, 0.02f, 0.017f, wood, 6);
            Ring(shaft - 0.08f, shaft, 0.024f, 0.024f, binding, 6);
            Ring(shaft - 0.02f, shaft + 0.06f, 0.02f, 0.05f, stone, 4);
            Ring(shaft + 0.06f, SpearLength, 0.05f, 0.0f, stone, 4);
            var mesh = new Mesh { name = "Spear" };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>
    /// The Slingers: the approved one-deck tipi with eight slingers in an arc on its deck (user,
    /// 2026-11-07). They throw in turn: each whirls the sling over his head and lets the stone go at
    /// the goblin the tower picked; the stone leaves the sling at the release.
    /// </summary>
    public sealed class SlingerTowerVisual : TowerCrewVisual
    {
        private const float SlingerHeight = 1.95f;
        // The throw's cycle and the stone's release in it (approved 2026-11-06).
        private const float Period = 2.6f;
        private const float Release = 1.45f;
        // The throw is over here: after it the clip only stands still (measured 2026-11-18,
        // SlingerThrowTimingTests), so he is ready to throw again (user: no waiting after a throw).
        private const float ThrowEnd = 2.3f;
        private const float DeckHeight = 2.5f;
        private const float TurnDegreesPerSecond = 900f;
        // Waiting: a 3.4 s sway through the throw's first 0.15 s, and a 9 s look 25 degrees each way.
        private const float IdleSwaySeconds = 3.4f;
        private const float IdleSwayDepth = 0.15f;
        private const float IdleLookSeconds = 9f;
        private const float IdleLookDegrees = 25f;
        // Seats on the deck in the tipi's frame (270 degrees: the ladder, towards the road), picked so
        // the feet stay on the planks through the whole throw (Tools/Animation/meshy/footing.py).
        private static readonly (float angle, float radius, float height)[] Seats =
        {
            (165f, 2.4f, 2.54f), (190f, 2.05f, 2.52f), (222.5f, 2.15f, 2.54f), (250f, 2.05f, 2.53f),
            (297.5f, 2.05f, 2.54f), (325f, 2.2f, 2.54f), (352.5f, 2.05f, 2.53f), (17.5f, 2.3f, 2.53f),
        };

        // A narrower tipi for a smaller crew (user, 2026-11-18: a tower that wide looks silly with
        // one or two slingers on it). The tipi is squeezed across, its height kept, and the crew
        // stands on the seats above scaled with it, so the feet stay on the planks. Which seats
        // each crew size uses, spread round the front with the ladder between them.
        // TEMPORARY squeezes.
        public static readonly int[] CrewSizes = { 2, 4, 6, 8 };
        private static readonly float[] Squeezes = { 0.55f, 0.7f, 0.85f, 1f };
        // In the order they fill (user, 2026-11-18: a crew of 3, 5 or 7 stands on the next tipi up,
        // with one seat still empty): the two beside the ladder first, then outwards.
        private static readonly int[][] SeatsForCrew =
        {
            new[] { 2, 5 },
            new[] { 3, 4, 1, 6 },
            new[] { 3, 4, 2, 5, 1, 6 },
            new[] { 3, 4, 2, 5, 1, 6, 0, 7 },
        };

        /// <summary>How much narrower than the full tipi the one for this crew is (1: the full 8).</summary>
        public static float SqueezeFor(int slingers) =>
            Squeezes[System.Array.IndexOf(CrewSizes, CrewSizeFor(slingers > 0 ? slingers : 8))];

        /// <summary>The crew size a tower of <paramref name="slingers"/> is drawn as: 2, 4, 6 or 8.</summary>
        public static int CrewSizeFor(int slingers)
        {
            foreach (var size in CrewSizes)
            {
                if (slingers <= size)
                {
                    return size;
                }
            }

            return CrewSizes[CrewSizes.Length - 1];
        }

        private sealed class Kind
        {
            public GameObject Prefab;
            public AnimationClip Throw;
            public Texture2D Texture;
            public string TipiText;
            public readonly Mesh[] Tipis = new Mesh[4];
            public Material TipiMaterial;
            public float Fit;
            public float MinY;
        }

        private static Kind loaded;
        private static bool tried;
        private readonly List<Thrower> crew = new();
        private readonly List<Transform> stones = new();
        private Kind kind;
        private int last = -1;
        private Transform tipiTransform;
        private Vector3 tipiBasePos;
        private Quaternion tipiBaseRot;
        private float deckRecoilDip;
        private float deckRecoilVel;
        private Vector3 deckRecoilAxis = Vector3.right;
        private const float WindupStartSeconds = 0.85f;

        public override float ReleaseLead => ComputeWarpedReleaseLead(WindupStartSeconds, Release, ThrowEnd, ThrowSpeed);

        public override float CycleSeconds => ThrowEnd;

        public static SlingerTowerVisual TryCreate(TowerActor tower, Vector3 toRoad, int slingers = 8)
        {
            var kind = Load();
            if (kind == null)
            {
                return null;
            }

            var visual = MakeRoot<SlingerTowerVisual>(tower, "SlingerTower");
            visual.kind = kind;
            visual.Build(tower.transform.position, toRoad, System.Array.IndexOf(CrewSizes, CrewSizeFor(slingers)), Mathf.Clamp(slingers, 1, 8));
            visual.FinishBuild();
            return visual;
        }

        private void Build(Vector3 at, Vector3 toRoad, int variant, int slingers)
        {
            var squeeze = Squeezes[variant];
            kind.Tipis[variant] ??= Triangles(kind.TipiText, squeeze);
            var tipiMesh = kind.Tipis[variant];
            // The ladder (the tipi's -Z) faces the road.
            at -= toRoad * BackOff(-tipiMesh.bounds.min.z);
            var place = Matrix4x4.TRS(at, Quaternion.LookRotation(-toRoad, Vector3.up), Vector3.one);
            var tipi = new GameObject("Tipi");
            tipi.transform.SetParent(transform, false);
            centerPoint = tipi.transform;
            tipiTransform = tipi.transform;
            tipi.transform.SetPositionAndRotation(at, Quaternion.LookRotation(-toRoad, Vector3.up));
            tipiBasePos = tipiTransform.localPosition;
            tipiBaseRot = tipiTransform.localRotation;
            tipi.AddComponent<MeshFilter>().sharedMesh = tipiMesh;
            var renderer = tipi.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = kind.TipiMaterial;
            var tipiRadiusX = Mathf.Max(1.2f, tipiMesh.bounds.extents.x * 1.18f);
            var tipiRadiusZ = Mathf.Max(1.2f, tipiMesh.bounds.extents.z * 1.18f);
            GroundContactShadow.AttachDisc(tipi.transform, new Vector3(tipiMesh.bounds.center.x, 0f, tipiMesh.bounds.center.z), tipiRadiusX, tipiRadiusZ, 1.05f, 0.022f / VisualScale);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var deck = Scaled(at.y + DeckHeight, at.y) + 0.04f;
            var body = Textured("Slinger", kind.Texture, deck);
            var rope = Textured("Sling", kind.Texture, deck, true);
            var facing = Mathf.Atan2(toRoad.x, toRoad.z) * Mathf.Rad2Deg;
            var seats = SeatsForCrew[variant];
            for (var s = 0; s < Mathf.Min(slingers, seats.Length); s++)
            {
                var (angle, radius, height) = Seats[seats[s]];
                radius *= squeeze;
                var outward = new Vector3(Mathf.Cos(angle * Mathf.Deg2Rad), 0f, Mathf.Sin(angle * Mathf.Deg2Rad));
                var seat = place.MultiplyPoint3x4(outward * radius + Vector3.up * height);
                var slinger = MakeThrower(kind.Prefab, seat, facing, kind.Fit, kind.MinY, body, rope);
                crew.Add(slinger);
                stones.Add(Bone(slinger.Rig, "SlingStone"));
            }
        }

        public override int StartThrow(Vector3 aim)
        {
            var index = NextFree(crew, ref last);
            if (index < 0)
            {
                return -1;
            }

            var slinger = crew[index];
            slinger.Throwing = true;
            slinger.Time = 0f;
            slinger.TargetYaw = YawTo(slinger.Pivot.position, aim);
            return index;
        }

        public override Vector3 ReleasePoint(int index) => stones[index] != null ? stones[index].position : crew[index].Pivot.position + Vector3.up * 1.6f * VisualScale;

        protected override List<Thrower> Crew => crew;

        public override Vector3 Feet(int index) => crew[index].Pivot.position;

        private void LateUpdate()
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            var dt = Time.deltaTime;
            foreach (var slinger in crew)
            {
                var prevTime = slinger.Time;
                var footLocked = slinger.Throwing && slinger.Time >= Release - 0.18f && slinger.Time <= Release + 0.15f;
                if (!footLocked)
                {
                    // He turns to his goblin while he raises the sling.
                    // (Waiting, he turns back slowly.)
                    slinger.Yaw = Mathf.MoveTowardsAngle(slinger.Yaw, slinger.TargetYaw, (slinger.Throwing ? TurnDegreesPerSecond : 120f) * dt);
                    slinger.FootLockYaw = slinger.Yaw;
                }

                slinger.Pivot.localRotation = Quaternion.Euler(0f, slinger.Yaw, 0f);
                if (slinger.Throwing)
                {
                    var phaseSpeed = EvalPhaseSpeed(slinger.Time, WindupStartSeconds, Release, ThrowEnd, ThrowSpeed);
                    slinger.Time += dt * phaseSpeed;
                    if (prevTime < Release && slinger.Time >= Release)
                    {
                        slinger.LungeTimer = 0.28f;
                        // Subtle deck-plank spring recoil (-0.03 m dip / 1.5° tilt) on sling release.
                        deckRecoilVel -= 0.42f;
                        deckRecoilAxis = Quaternion.Euler(0f, slinger.Yaw, 0f) * Vector3.right;
                    }

                    if (slinger.Time >= ThrowEnd)
                    {
                        slinger.Throwing = false;
                        slinger.IdleTime = 0f;
                    }
                }

                if (slinger.LungeTimer > 0f)
                {
                    slinger.LungeTimer = Mathf.Max(0f, slinger.LungeTimer - dt);
                }

                // Between throws he waits ready (user, 2026-11-12): he shifts his weight back and
                // forth in the throw's first moments, and looks slowly up and down the road.
                float time;
                if (slinger.Throwing)
                {
                    time = slinger.Time;
                }
                else
                {
                    slinger.IdleTime += dt;
                    var beat = slinger.IdleTime / IdleSwaySeconds + slinger.Phase;
                    time = IdleSwayDepth * (0.5f - 0.5f * Mathf.Cos(beat * Mathf.PI * 2f));
                    var look = Mathf.Sin((slinger.IdleTime / IdleLookSeconds + slinger.Phase) * Mathf.PI * 2f);
                    slinger.TargetYaw = slinger.RestYaw + IdleLookDegrees * look;
                }

                kind.Throw.SampleAnimation(slinger.Rig, time / Period * kind.Throw.length);
                if (slinger.Throwing || slinger.LungeTimer > 0f)
                {
                    ApplyAdditiveSpineAimAndLunge(slinger, slinger.Yaw, time, Release);
                }
            }

            if (tipiTransform != null && (Mathf.Abs(deckRecoilDip) > 0.0002f || Mathf.Abs(deckRecoilVel) > 0.0005f))
            {
                const float springK = 190f;
                const float damping = 18f;
                deckRecoilVel += (-springK * deckRecoilDip - damping * deckRecoilVel) * dt;
                deckRecoilDip = Mathf.Clamp(deckRecoilDip + deckRecoilVel * dt, -0.045f, 0.015f);
                var tiltDeg = Mathf.Clamp(-deckRecoilDip / 0.03f * 1.5f, -2f, 2f);
                tipiTransform.localPosition = tipiBasePos + Vector3.up * (deckRecoilDip / VisualScale);
                tipiTransform.localRotation = Quaternion.AngleAxis(tiltDeg, deckRecoilAxis) * tipiBaseRot;
            }
        }

        private static Kind Load()
        {
            if (tried)
            {
                return loaded;
            }

            tried = true;
            var prefab = Resources.Load<GameObject>(Mixamo + "stonehide");
            var hurl = Clip(Mixamo + "stonehide", "Throw");
            var walk = Clip(Mixamo + "stonehide", "Walking") ?? hurl;
            var tipi = Resources.Load<TextAsset>(Meshy + "slinger-tower");
            if (prefab == null || hurl == null || tipi == null || Skinned == null)
            {
                return null;
            }

            var kind = new Kind
            {
                Prefab = prefab,
                Throw = hurl,
                Texture = Resources.Load<Texture2D>(Meshy + "stonehide-tex"),
                TipiText = tipi.text,
                TipiMaterial = Textured("Tipi", null, 0f, true)
            };

            // Fitted to 1.95 m in the walk's first pose, the slings left out, as in the approved capture.
            var rig = Instantiate(prefab);
            rig.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var (minY, maxY) = Heights(rig, walk, 0f, skin => !skin.name.StartsWith("Sling"));
            Destroy(rig);
            kind.MinY = minY;
            kind.Fit = SlingerHeight / Mathf.Max(0.01f, maxY - minY);
            loaded = kind;
            return kind;
        }

        // Triangles baked by a Blender script, one per line: 'ax ay az bx by bz cx cy cz nx ny nz r g b'.
        // Squeeze narrows it across (x and z), its height kept.
        private static Mesh Triangles(string text, float squeeze)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var colors = new List<Color>();
            var triangles = new List<int>();
            var culture = CultureInfo.InvariantCulture;
            foreach (var line in text.Split('\n'))
            {
                var parts = line.Trim().Split(' ');
                if (parts.Length < 15)
                {
                    continue;
                }

                var v = new float[15];
                for (var i = 0; i < 15; i++)
                {
                    v[i] = float.Parse(parts[i], culture);
                }

                var a = new Vector3(v[0] * squeeze, v[1], v[2] * squeeze);
                var b = new Vector3(v[3] * squeeze, v[4], v[5] * squeeze);
                var c = new Vector3(v[6] * squeeze, v[7], v[8] * squeeze);
                // A normal is squeezed the other way.
                var facing = new Vector3(v[9] / squeeze, v[10], v[11] / squeeze);
                var normal = Vector3.Cross(b - a, c - a);
                if (normal.sqrMagnitude < 1e-10f)
                {
                    continue;
                }

                if (Vector3.Dot(normal, facing) < 0f)
                {
                    (b, c) = (c, b);
                    normal = -normal;
                }

                normal.Normalize();
                var start = vertices.Count;
                vertices.Add(a);
                vertices.Add(b);
                vertices.Add(c);
                var color = new Color(v[12], v[13], v[14], 1f);
                for (var i = 0; i < 3; i++)
                {
                    normals.Add(normal);
                    colors.Add(color);
                }

                triangles.Add(start);
                triangles.Add(start + 1);
                triangles.Add(start + 2);
            }

            var mesh = new Mesh { name = "Tipi", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
