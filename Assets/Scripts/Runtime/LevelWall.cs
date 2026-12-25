using System.Collections.Generic;
using TowerDefense.Data;
using TowerDefense.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace TowerDefense.Runtime
{
    /// <summary>
    /// The prehistoric timber-and-bone palisade wall across the end of the road. Goblins stop at it
    /// and keep hitting it. A broken wall alone does not lose the level; the run is lost when a
    /// goblin walks through the breach.
    /// </summary>
    public sealed class LevelWall : MonoBehaviour, ICombatTarget, IOrientedCombatTarget
    {
        // The walls of the map that is loaded now; GameSession sets them up at the start of every run.
        public static LevelWall Active { get; private set; }
        public static readonly List<LevelWall> ActiveAll = new();

        private const float Depth = 0.9f;
        private EnemyManager enemies;
        private float maxHealth = 20f;
        private float health = 20f;
        private float halfLength = 3f;
        private bool registered;
        private bool built = true;
        private float baseHealth = 20f;
        private Transform[] stakes;
        private Transform gate;
        private Transform healthFill;
        private Transform healthBar;

        // Shared faceted low-poly palisade meshes.
        private static Mesh stakeMesh;
        private static Mesh beamMesh;
        private static Mesh gateMesh;
        private static Mesh braceMesh;

        public Vector3 Position => transform.position;
        public bool IsAlive => health > 0f;
        public CombatTargetKind TargetKind => CombatTargetKind.Barrier;
        public float CombatRadius => Depth * 0.5f;
        public float BlockCapacity => 99999f;
        public float CurrentBlockedMass => 0f;
        public float CurrentHealth => health;
        public float MaximumHealth => maxHealth;
        public float Armor => 0f;
        public float PhysicalResistance => 0f;
        public float FireResistance => 0f;
        public float SlowResistance => 0f;
        public float ThornsDamage => 0f;
        public Vector3 CombatAxis => transform.right;
        public float CombatHalfLength => halfLength;
        public float CombatHalfDepth => Depth * 0.5f;

        /// <summary>Builds the wall across the road at `distance` metres along it.</summary>
        public static LevelWall Create(Transform parent, PathRoute route, float distance, float wallHealth, float roadWidth)
        {
            var point = route.Sample(distance);
            var ahead = route.Sample(Mathf.Min(route.TotalLength, distance + 0.5f)) - point;
            ahead.y = 0f;
            return CreateAt(parent, point, ahead, wallHealth, roadWidth);
        }

        /// <summary>
        /// Builds one wall per unique exit on the route (primary, secondary, tertiary),
        /// each `distanceFromEnd` metres before its exit with identical `wallHealth`.
        /// </summary>
        public static void CreateForRoute(Transform parent, PathRoute route, float distanceFromEnd, float wallHealth, float roadWidth)
        {
            if (route == null || !route.HasUsableRoute)
            {
                return;
            }

            var endpoints = new List<Vector3>(3);
            TryCreateWallForPolyline(parent, route.Waypoints, route.WaypointHalfWidths, distanceFromEnd, wallHealth, roadWidth, endpoints);
            TryCreateWallForPolyline(parent, route.SecondaryWaypoints, route.SecondaryWaypointHalfWidths, distanceFromEnd, wallHealth, roadWidth, endpoints);
            TryCreateWallForPolyline(parent, route.TertiaryWaypoints, route.TertiaryWaypointHalfWidths, distanceFromEnd, wallHealth, roadWidth, endpoints);
        }

        private static void TryCreateWallForPolyline(
            Transform parent,
            IReadOnlyList<Vector3> polyline,
            IReadOnlyList<float> halfWidths,
            float distanceFromEnd,
            float wallHealth,
            float roadWidth,
            List<Vector3> usedEndpoints)
        {
            if (polyline == null || polyline.Count < 2)
            {
                return;
            }

            var exit = polyline[polyline.Count - 1];
            exit.y = 0f;
            for (var i = 0; i < usedEndpoints.Count; i++)
            {
                if ((usedEndpoints[i] - exit).sqrMagnitude <= 4f)
                {
                    return;
                }
            }

            usedEndpoints.Add(exit);
            SampleFromEnd(polyline, halfWidths, Mathf.Max(0f, distanceFromEnd), roadWidth, out var point, out var ahead, out var sampledWidth);
            CreateAt(parent, point, ahead, wallHealth, sampledWidth);
        }

        private static void SampleFromEnd(
            IReadOnlyList<Vector3> polyline,
            IReadOnlyList<float> halfWidths,
            float distanceFromEnd,
            float fallbackWidth,
            out Vector3 point,
            out Vector3 forward,
            out float fullWidth)
        {
            var remaining = distanceFromEnd;
            var hasWidths = halfWidths != null && halfWidths.Count == polyline.Count;
            for (var i = polyline.Count - 1; i >= 1; i--)
            {
                var to = polyline[i];
                var from = polyline[i - 1];
                to.y = from.y = 0f;
                var seg = to - from;
                var len = seg.magnitude;
                if (len <= 0.0001f)
                {
                    continue;
                }

                if (remaining <= len || i == 1)
                {
                    var t = Mathf.Clamp01(1f - remaining / len);
                    point = Vector3.Lerp(from, to, t);
                    forward = seg / len;
                    fullWidth = hasWidths
                        ? Mathf.Max(1f, Mathf.Lerp(halfWidths[i - 1], halfWidths[i], t) * 2f)
                        : fallbackWidth;
                    return;
                }

                remaining -= len;
            }

            point = polyline[polyline.Count - 1];
            point.y = 0f;
            forward = Vector3.right;
            fullWidth = hasWidths ? Mathf.Max(1f, halfWidths[polyline.Count - 1] * 2f) : fallbackWidth;
        }

        private static LevelWall CreateAt(Transform parent, Vector3 point, Vector3 ahead, float wallHealth, float roadWidth)
        {
            ahead.y = 0f;
            var go = new GameObject("LevelWall");
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(point.x, 0f, point.z);
            go.transform.rotation = Quaternion.LookRotation(ahead.sqrMagnitude > 0.0001f ? ahead.normalized : Vector3.right, Vector3.up);
            var wall = go.AddComponent<LevelWall>();
            // A little wider than the road, so no goblin slips past its ends.
            wall.halfLength = roadWidth * 0.5f + 0.6f;
            wall.maxHealth = Mathf.Max(1f, wallHealth);
            wall.baseHealth = wall.maxHealth;
            wall.health = wall.maxHealth;
            wall.BuildVisual();
            ActiveAll.Add(wall);
            if (Active == null)
            {
                Active = wall;
            }

            return wall;
        }

        public static void ConfigureAll(bool isBuilt, float extraHealth)
        {
            for (var i = ActiveAll.Count - 1; i >= 0; i--)
            {
                if (ActiveAll[i] == null)
                {
                    ActiveAll.RemoveAt(i);
                    continue;
                }

                ActiveAll[i].Configure(isBuilt, extraHealth);
            }
        }

        public static void BeginRunAll(EnemyManager enemyManager)
        {
            for (var i = ActiveAll.Count - 1; i >= 0; i--)
            {
                if (ActiveAll[i] == null)
                {
                    ActiveAll.RemoveAt(i);
                    continue;
                }

                ActiveAll[i].BeginRun(enemyManager);
            }
        }

        public static bool AnyWallHit()
        {
            if (ActiveAll.Count == 0)
            {
                return true;
            }

            for (var i = 0; i < ActiveAll.Count; i++)
            {
                var w = ActiveAll[i];
                if (w == null || !w.IsBuilt || w.CurrentHealth < w.MaximumHealth - 0.01f)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool AnyWallBroken()
        {
            for (var i = 0; i < ActiveAll.Count; i++)
            {
                var w = ActiveAll[i];
                if (w != null && w.IsBuilt && !w.IsAlive)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether it is bought, and the health its upgrades add to the level's own.</summary>
        public void Configure(bool isBuilt, float extraHealth)
        {
            built = isBuilt;
            maxHealth = Mathf.Max(1f, baseHealth + Mathf.Max(0f, extraHealth));
            health = maxHealth;
            gameObject.SetActive(built);
            if (built)
            {
                UpdateVisual();
            }
        }

        public bool IsBuilt => built;

        /// <summary>A new run: whole again, and a target for the horde (when it is bought).</summary>
        public void BeginRun(EnemyManager enemyManager)
        {
            if (registered && enemies != null)
            {
                enemies.UnregisterCombatTarget(this);
                registered = false;
            }

            if (!built)
            {
                return;
            }

            enemies = enemyManager;
            health = maxHealth;
            UpdateVisual();
            enemies?.RegisterCombatTarget(this);
            registered = enemies != null;
        }

        public bool TryAddBlocker(EnemyActor enemy) => IsAlive;
        public void RemoveBlocker(EnemyActor enemy) { }

        public void TakeDamage(float damage, EnemyActor source)
        {
            if (!IsAlive)
            {
                return;
            }

            var before = health;
            health = Mathf.Max(0f, health - Mathf.Max(0f, damage));
            UpdateVisual();
            if (health <= 0f)
            {
                Break();
            }
            else if (health < before - 0.001f)
            {
                GameAudio.PlayWallHit(transform.position);
            }
        }

        public void ApplyGpuCombatState(float authoritativeHealth, bool destroyed, EnemyDefinition sourceDefinition)
        {
            var wasAlive = IsAlive;
            var before = health;
            health = Mathf.Clamp(authoritativeHealth, 0f, maxHealth);
            if (destroyed)
            {
                health = 0f;
            }

            UpdateVisual();
            if (wasAlive && health <= 0f)
            {
                Break();
            }
            else if (wasAlive && health < before - 0.001f)
            {
                GameAudio.PlayWallHit(transform.position);
            }
        }

        private void Break()
        {
            GameAudio.PlayWallBreak(transform.position);
            if (registered)
            {
                enemies?.UnregisterCombatTarget(this);
                registered = false;
            }
        }

        private void OnDestroy()
        {
            if (registered)
            {
                enemies?.UnregisterCombatTarget(this);
            }

            ActiveAll.Remove(this);
            if (Active == this)
            {
                Active = ActiveAll.Count > 0 ? ActiveAll[0] : null;
            }
        }

        private void BuildVisual()
        {
            var woodMaterial = GroundContactShadow.SceneryVertexMaterial(0.40f, 0.22f);
            var count = Mathf.Max(6, Mathf.RoundToInt(halfLength * 2f / 0.44f));
            stakes = new Transform[count];
            var random = new System.Random(17);

            // Soft ground-contact strip anchoring the palisade into the road.
            GroundContactShadow.AttachStrip(transform, new Vector3(0f, 0f, 0.12f), halfLength * 2.15f, 1.85f, 1.15f);

            for (var i = 0; i < count; i++)
            {
                var x = -halfLength + (i + 0.5f) * (halfLength * 2f / count);
                var height = 2.05f + (float)random.NextDouble() * 0.55f;
                var width = 0.92f + (float)random.NextDouble() * 0.18f;
                var stake = new GameObject($"Stake_{i}").transform;
                stake.SetParent(transform, false);
                stake.localPosition = new Vector3(x, 0f, (float)random.NextDouble() * 0.08f - 0.04f);
                stake.localRotation = Quaternion.Euler(
                    (float)random.NextDouble() * 6f - 3f,
                    (float)random.NextDouble() * 360f,
                    (float)random.NextDouble() * 6f - 3f);

                MeshPart("Log", stake, StakeMesh, woodMaterial, Vector3.zero, new Vector3(width, height, width));
                stakes[i] = stake;
            }

            // Two rough-hewn horizontal crossbeams with dark rawhide lashings.
            MeshPart("CrossBeamLow", transform, BeamMesh, woodMaterial, new Vector3(0f, 0.72f, -0.25f), new Vector3(halfLength * 2.02f, 1f, 1f));
            MeshPart("CrossBeamHigh", transform, BeamMesh, woodMaterial, new Vector3(0f, 1.56f, -0.25f), new Vector3(halfLength * 2.02f, 1f, 1f));

            // Angled wooden brace struts planted behind the palisade.
            var braceCount = Mathf.Max(2, Mathf.RoundToInt(halfLength / 1.35f));
            for (var b = 0; b < braceCount; b++)
            {
                var t = braceCount == 1 ? 0.5f : b / (float)(braceCount - 1);
                var bx = Mathf.Lerp(-halfLength * 0.78f, halfLength * 0.78f, t);
                if (Mathf.Abs(bx) < 0.85f)
                {
                    continue;
                }

                MeshPart($"Brace_{b}", transform, BraceMesh, woodMaterial, new Vector3(bx, 0f, 0.12f), Vector3.one);
            }

            // Reinforced timber & bone gate in the center.
            gate = new GameObject("Gate").transform;
            gate.SetParent(transform, false);
            MeshPart("GateBody", gate, GateMesh, woodMaterial, new Vector3(0f, 0f, -0.32f), Vector3.one);

            healthBar = new GameObject("WallHealth").transform;
            healthBar.SetParent(transform, false);
            healthBar.localPosition = new Vector3(0f, 3.25f, 0f);
            Part(PrimitiveType.Cube, healthBar, BootstrapMaterials.GetUnlit(new Color(0.11f, 0.09f, 0.08f, 1f)), Vector3.zero, new Vector3(3.2f, 0.12f, 0.36f));
            healthFill = Part(PrimitiveType.Cube, healthBar, BootstrapMaterials.GetUnlit(new Color(0.92f, 0.74f, 0.28f, 1f)), new Vector3(0f, 0.02f, 0f), new Vector3(3.1f, 0.12f, 0.28f)).transform;
            UpdateVisual();
        }

        private void LateUpdate()
        {
            var camera = Camera.main;
            if (healthBar != null && camera != null)
            {
                healthBar.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized, Vector3.up);
            }
        }

        private void UpdateVisual()
        {
            if (stakes == null)
            {
                return;
            }

            var fraction = Mathf.Clamp01(health / Mathf.Max(1f, maxHealth));
            var standing = Mathf.CeilToInt(stakes.Length * Mathf.Ceil(fraction * 4f) / 4f);
            for (var i = 0; i < stakes.Length; i++)
            {
                var fromMiddle = Mathf.Abs(i - (stakes.Length - 1) * 0.5f);
                var rank = stakes.Length - 1 - Mathf.RoundToInt(fromMiddle * 2f);
                var up = rank < standing;
                stakes[i].localScale = up ? Vector3.one : new Vector3(1f, 0.18f, 1f);
            }

            if (gate != null)
            {
                gate.gameObject.SetActive(fraction > 0.5f);
            }

            if (healthFill != null)
            {
                healthFill.localScale = new Vector3(3.1f * fraction, 0.12f, 0.28f);
                healthFill.localPosition = new Vector3(-1.55f * (1f - fraction), 0.02f, 0f);
                healthBar.gameObject.SetActive(fraction > 0f);
            }
        }

        private static GameObject MeshPart(string name, Transform parent, Mesh mesh, Material material, Vector3 position, Vector3 scale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go;
        }

        private static GameObject Part(PrimitiveType type, Transform parent, Material material, Vector3 position, Vector3 scale, Quaternion? rotation = null)
        {
            var part = GameObject.CreatePrimitive(type);
            foreach (var component in part.GetComponents<Component>())
            {
                if (component != null && component.GetType().Name.Contains("Collider"))
                {
                    Destroy(component);
                }
            }

            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localRotation = rotation ?? Quaternion.identity;
            part.transform.localScale = scale;
            var renderer = part.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return part;
        }

        // ---- Shared faceted low-poly palisade meshes ----

        private static Mesh StakeMesh
        {
            get
            {
                if (stakeMesh != null) return stakeMesh;
                var vertices = new List<Vector3>();
                var colors = new List<Color>();
                var triangles = new List<int>();

                const int sides = 6;
                var barkDark = new Color(0.28f, 0.19f, 0.12f);
                var barkMid = new Color(0.40f, 0.28f, 0.18f);
                var splitWood = new Color(0.72f, 0.56f, 0.36f);
                var tipWood = new Color(0.82f, 0.68f, 0.46f);

                var tip = new Vector3(0.02f, 1.12f, -0.01f);
                for (var s = 0; s < sides; s++)
                {
                    var next = (s + 1) % sides;
                    var a0 = RingPoint(s, sides, 0.22f, -0.04f);
                    var b0 = RingPoint(next, sides, 0.22f, -0.04f);
                    var a1 = RingPoint(s, sides, 0.19f, 0.88f);
                    var b1 = RingPoint(next, sides, 0.19f, 0.88f);
                    AddQuad(vertices, colors, triangles, a0, b0, b1, a1, barkDark, barkMid);
                    AddTri(vertices, colors, triangles, a1, tip, b1, splitWood, tipWood, splitWood);
                }

                stakeMesh = BuildMesh("PalisadeStake", vertices, colors, triangles);
                return stakeMesh;
            }
        }

        private static Mesh BeamMesh
        {
            get
            {
                if (beamMesh != null) return beamMesh;
                var vertices = new List<Vector3>();
                var colors = new List<Color>();
                var triangles = new List<int>();

                var timber = new Color(0.30f, 0.21f, 0.13f);
                var lash = new Color(0.18f, 0.13f, 0.09f);
                AddBox(vertices, colors, triangles, Vector3.zero, new Vector3(1f, 0.17f, 0.14f), timber);

                // Dark rawhide lashing bands along the beam.
                for (var i = -2; i <= 2; i++)
                {
                    AddBox(vertices, colors, triangles, new Vector3(i * 0.21f, 0f, 0f), new Vector3(0.035f, 0.21f, 0.18f), lash);
                }

                beamMesh = BuildMesh("PalisadeBeam", vertices, colors, triangles);
                return beamMesh;
            }
        }

        private static Mesh BraceMesh
        {
            get
            {
                if (braceMesh != null) return braceMesh;
                var vertices = new List<Vector3>();
                var colors = new List<Color>();
                var triangles = new List<int>();

                var wood = new Color(0.34f, 0.24f, 0.15f);
                var dark = new Color(0.24f, 0.17f, 0.11f);
                // Diagonal log bracing from ground behind the wall up to the top beam.
                var from = new Vector3(0f, -0.04f, 1.05f);
                var to = new Vector3(0f, 1.65f, 0.06f);
                var dir = (to - from).normalized;
                var side = Vector3.right;
                var up = Vector3.Cross(side, dir);
                const int sides = 5;
                for (var s = 0; s < sides; s++)
                {
                    var u0 = s * Mathf.PI * 2f / sides;
                    var u1 = (s + 1) * Mathf.PI * 2f / sides;
                    var n0 = side * Mathf.Cos(u0) + up * Mathf.Sin(u0);
                    var n1 = side * Mathf.Cos(u1) + up * Mathf.Sin(u1);
                    AddQuad(vertices, colors, triangles,
                        from + n0 * 0.13f, from + n1 * 0.13f,
                        to + n1 * 0.10f, to + n0 * 0.10f,
                        dark, wood);
                }

                braceMesh = BuildMesh("PalisadeBrace", vertices, colors, triangles);
                return braceMesh;
            }
        }

        private static Mesh GateMesh
        {
            get
            {
                if (gateMesh != null) return gateMesh;
                var vertices = new List<Vector3>();
                var colors = new List<Color>();
                var triangles = new List<int>();

                var plankA = new Color(0.34f, 0.23f, 0.14f);
                var plankB = new Color(0.28f, 0.19f, 0.12f);
                var frame = new Color(0.22f, 0.15f, 0.10f);
                var bone = new Color(0.86f, 0.80f, 0.67f);

                // Vertical timber planks with slight height variation.
                for (var i = 0; i < 6; i++)
                {
                    var x = -0.92f + i * 0.368f;
                    var h = 1.98f + (i == 2 || i == 3 ? 0.14f : 0f);
                    AddBox(vertices, colors, triangles, new Vector3(x, h * 0.5f, 0f), new Vector3(0.33f, h, 0.12f), i % 2 == 0 ? plankA : plankB);
                }

                // Heavy top/bottom horizontal gate bars and center seam.
                AddBox(vertices, colors, triangles, new Vector3(0f, 0.45f, -0.07f), new Vector3(2.26f, 0.18f, 0.10f), frame);
                AddBox(vertices, colors, triangles, new Vector3(0f, 1.52f, -0.07f), new Vector3(2.26f, 0.18f, 0.10f), frame);
                AddBox(vertices, colors, triangles, new Vector3(0f, 1.05f, -0.09f), new Vector3(0.11f, 2.08f, 0.08f), frame);

                // Prehistoric bone accents mounted on the upper gate leaves.
                AddBox(vertices, colors, triangles, new Vector3(-0.56f, 1.18f, -0.10f), new Vector3(0.55f, 0.12f, 0.08f), bone);
                AddBox(vertices, colors, triangles, new Vector3(0.56f, 1.18f, -0.10f), new Vector3(0.55f, 0.12f, 0.08f), bone);

                gateMesh = BuildMesh("PalisadeGate", vertices, colors, triangles);
                return gateMesh;
            }
        }

        private static Vector3 RingPoint(int i, int sides, float radius, float y)
        {
            var angle = i * Mathf.PI * 2f / sides;
            return new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius);
        }

        private static void AddTri(List<Vector3> vertices, List<Color> colors, List<int> triangles,
            Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc)
        {
            var start = vertices.Count;
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            colors.Add(ca);
            colors.Add(cb);
            colors.Add(cc);
            triangles.Add(start);
            triangles.Add(start + 1);
            triangles.Add(start + 2);
        }

        private static void AddQuad(List<Vector3> vertices, List<Color> colors, List<int> triangles,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color botColor, Color topColor)
        {
            AddTri(vertices, colors, triangles, a, d, c, botColor, topColor, topColor);
            AddTri(vertices, colors, triangles, a, c, b, botColor, topColor, botColor);
        }

        private static void AddBox(List<Vector3> vertices, List<Color> colors, List<int> triangles,
            Vector3 center, Vector3 size, Color color)
        {
            var h = size * 0.5f;
            var p000 = center + new Vector3(-h.x, -h.y, -h.z);
            var p100 = center + new Vector3(h.x, -h.y, -h.z);
            var p110 = center + new Vector3(h.x, h.y, -h.z);
            var p010 = center + new Vector3(-h.x, h.y, -h.z);
            var p001 = center + new Vector3(-h.x, -h.y, h.z);
            var p101 = center + new Vector3(h.x, -h.y, h.z);
            var p111 = center + new Vector3(h.x, h.y, h.z);
            var p011 = center + new Vector3(-h.x, h.y, h.z);

            var bot = color * 0.86f;
            var top = color * 1.06f;
            AddQuad(vertices, colors, triangles, p000, p100, p110, p010, bot, top); // front (-Z)
            AddQuad(vertices, colors, triangles, p101, p001, p011, p111, bot, top); // back (+Z)
            AddQuad(vertices, colors, triangles, p001, p000, p010, p011, bot, top); // left (-X)
            AddQuad(vertices, colors, triangles, p100, p101, p111, p110, bot, top); // right (+X)
            AddQuad(vertices, colors, triangles, p010, p110, p111, p011, top, top); // top (+Y)
        }

        private static Mesh BuildMesh(string name, List<Vector3> vertices, List<Color> colors, List<int> triangles)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
