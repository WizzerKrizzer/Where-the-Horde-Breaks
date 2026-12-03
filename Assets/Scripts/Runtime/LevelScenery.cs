using System.Collections.Generic;
using TowerDefense.Simulation;
using UnityEngine;

namespace TowerDefense.Runtime
{
    /// <summary>
    /// Greybox scenery for a map (user, 2026-11-17): a river, rocks, trees and bushes, so the
    /// ground does not feel empty. Trees, rocks and the river keep towers off them; bushes do
    /// not. Everything stays clear of the road. Built once when the map loads.
    /// </summary>
    public sealed class LevelScenery : MonoBehaviour
    {
        // Every scenery built, so a tower check finds the one of its own road.
        private static readonly List<LevelScenery> All = new();
        // The ground that towers cannot use on this map: circles (x, z, radius).
        private readonly List<Vector3> Blocked = new();
        private PathRoute route;
        private static Mesh cone;
        private static Mesh rock;

        // Only this much of each blocked circle keeps a tower off, so a tower may touch a rock's or a
        // tree's edge (user, 2026-11-27: many spots looked free but said blocked).
        private const float BlockedCore = 0.8f;

        /// <summary>True when a tower's real outline (x, z) touches a tree, rock or the river.</summary>
        public static bool BlocksTower(PathRoute road, Vector2[] border)
        {
            if (border == null || border.Length < 3)
            {
                return false;
            }

            foreach (var scenery in All)
            {
                if (scenery != null && scenery.route == road && scenery.Blocks(border))
                {
                    return true;
                }
            }

            return false;
        }

        // The outline was a circle 3/4 as wide as the tower's furthest corner around its front spot,
        // which reached well past the tipi towards the road; now it is the outline itself.
        private bool Blocks(Vector2[] border)
        {
            for (var i = 0; i < Blocked.Count; i++)
            {
                var circle = Blocked[i];
                var centre = new Vector2(circle.x, circle.y);
                var radius = circle.z * BlockedCore;
                if (Inside(border, centre))
                {
                    return true;
                }

                for (int a = 0, b = border.Length - 1; a < border.Length; b = a++)
                {
                    var edge = border[a] - border[b];
                    var t = Mathf.Clamp01(Vector2.Dot(centre - border[b], edge) / Mathf.Max(1e-6f, edge.sqrMagnitude));
                    if ((border[b] + edge * t - centre).sqrMagnitude < radius * radius)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool Inside(Vector2[] polygon, Vector2 point)
        {
            var inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                if ((polygon[i].y > point.y) != (polygon[j].y > point.y) &&
                    point.x < (polygon[j].x - polygon[i].x) * (point.y - polygon[i].y) / (polygon[j].y - polygon[i].y) + polygon[i].x)
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        private void OnDestroy()
        {
            All.Remove(this);
        }

        /// <summary>Level 1: a river in the lower left, woods along the edges, open ground at the turns.</summary>
        public static LevelScenery CreateLevelOne(Transform parent, PathRoute route, Rect area)
        {
            var root = new GameObject("LevelScenery").AddComponent<LevelScenery>();
            root.route = route;
            All.Add(root);
            root.transform.SetParent(parent, false);
            var random = new System.Random(20261117);

            // The river runs from the left edge to the bottom edge, below the road's first stretch
            // (layout A, 2026-11-18: that stretch now runs at z = -2, so the river is lower).
            var river = new[]
            {
                new Vector3(area.xMin - 14f, 0f, -7.5f),
                new Vector3(area.xMin + 1f, 0f, -8f),
                new Vector3(area.xMin + 6f, 0f, -9.5f),
                new Vector3(area.xMin + 8.5f, 0f, -11.5f),
                new Vector3(area.xMin + 9.5f, 0f, area.yMin - 14f)
            };
            root.BuildRiver(river, 3.2f, random);

            // Woods: thick past the map's edges, thin inside, never on the road.
            var outer = new Rect(area.xMin - 14f, area.yMin - 12f, area.width + 28f, area.height + 24f);
            for (var x = outer.xMin; x < outer.xMax; x += 2.6f)
            {
                for (var z = outer.yMin; z < outer.yMax; z += 2.6f)
                {
                    var p = new Vector3(x + Jitter(random, 1.1f), 0f, z + Jitter(random, 1.1f));
                    var inside = area.Contains(new Vector2(p.x, p.z));
                    var edge = Mathf.Min(p.x - area.xMin, area.xMax - p.x, p.z - area.yMin, area.yMax - p.z);
                    // Inside the map only a few trees near its edges; outside, a forest.
                    var chance = inside ? (edge < 3.5f ? 0.28f : 0.02f) : 0.8f;
                    // Inside the map no tree within 8 m of the road, where towers go (user, 2026-11-19:
                    // they kept getting in the way). Outside it the forest comes up to the road.
                    if (random.NextDouble() > chance || route.IsInsideCorridor(p, inside ? 8f : 2.4f) || NearRiver(river, p, 2.6f))
                    {
                        continue;
                    }

                    root.Tree(p, 0.8f + (float)random.NextDouble() * 0.6f, random, inside);
                }
            }

            // Rocks: a few boulders on open ground and along the river.
            for (var i = 0; i < 26; i++)
            {
                var p = new Vector3(Mathf.Lerp(area.xMin - 4f, area.xMax + 4f, (float)random.NextDouble()), 0f,
                    Mathf.Lerp(area.yMin - 4f, area.yMax + 4f, (float)random.NextDouble()));
                if (route.IsInsideCorridor(p, 1.6f) || NearRiver(river, p, 1.8f))
                {
                    continue;
                }

                var size = i < 8 ? 1.2f + (float)random.NextDouble() * 0.9f : 0.4f + (float)random.NextDouble() * 0.5f;
                // Level 1's rocks never keep a tower off (user, 2026-11-26).
                root.Rock(p, size, random, false);
            }

            // Bushes: small, everywhere off the road; towers may stand on them.
            for (var i = 0; i < 70; i++)
            {
                var p = new Vector3(Mathf.Lerp(area.xMin - 2f, area.xMax + 2f, (float)random.NextDouble()), 0f,
                    Mathf.Lerp(area.yMin - 2f, area.yMax + 2f, (float)random.NextDouble()));
                if (route.IsInsideCorridor(p, 0.9f) || NearRiver(river, p, 1.0f))
                {
                    continue;
                }

                root.Bush(p, 0.5f + (float)random.NextDouble() * 0.5f, random);
            }

            return root;
        }

        /// <summary>
        /// Level 2, a stone gorge (Handoff 2026-11-22): cliffs of big boulders round the map, a few
        /// boulders inside, a stream in the upper right, an abandoned hunting camp and mammoth
        /// bones. Open ground stays along the long straight and by the gap, where a mammoth pen or
        /// a cave would go, without forcing them there.
        /// </summary>
        public static LevelScenery CreateStoneGorge(Transform parent, PathRoute route, Rect area)
        {
            var root = new GameObject("LevelScenery").AddComponent<LevelScenery>();
            root.route = route;
            All.Add(root);
            root.transform.SetParent(parent, false);
            var random = new System.Random(20261122);

            // The stream comes in at the top right and leaves at the right edge, far from the road.
            var stream = new[]
            {
                new Vector3(area.xMax - 12f, 0f, area.yMax + 12f),
                new Vector3(area.xMax - 11f, 0f, area.yMax - 2f),
                new Vector3(area.xMax - 7f, 0f, area.yMax - 12f),
                new Vector3(area.xMax - 1f, 0f, area.yMax - 19f),
                new Vector3(area.xMax + 26f, 0f, area.yMax - 23f)
            };
            root.BuildRiver(stream, 2.2f, random);

            // Cliffs: big boulders packed past the map's edges and along them, and up to the road
            // outside the map, so the road runs between rock walls.
            var outer = new Rect(area.xMin - 14f, area.yMin - 12f, area.width + 28f, area.height + 24f);
            for (var x = outer.xMin; x < outer.xMax; x += 2.4f)
            {
                for (var z = outer.yMin; z < outer.yMax; z += 2.4f)
                {
                    var p = new Vector3(x + Jitter(random, 1f), 0f, z + Jitter(random, 1f));
                    var inside = area.Contains(new Vector2(p.x, p.z));
                    var edge = Mathf.Min(p.x - area.xMin, area.xMax - p.x, p.z - area.yMin, area.yMax - p.z);
                    var chance = inside ? (edge < 3f ? 0.45f : 0f) : 0.85f;
                    if (random.NextDouble() > chance || route.IsInsideCorridor(p, inside ? 6f : 2.2f) || NearRiver(stream, p, 2f))
                    {
                        continue;
                    }

                    var size = 1.6f + (float)random.NextDouble() * 1.6f;
                    // Room for towers above the last stretch, up to the wall (user, 2026-11-27): the
                    // cliffs there start further right. The same draws are used, so the rest of the
                    // gorge stays as it was.
                    if (p.x > area.xMax - 3f && p.x < 45f && p.z > -18.5f && p.z < -5f)
                    {
                        for (var draw = 0; draw < 4; draw++)
                        {
                            random.NextDouble();
                        }

                        continue;
                    }

                    root.Rock(p, size, random, inside);
                }
            }

            // Rock walls on both sides of the gap, so it reads as a narrow passage.
            for (var x = 2.6f; x <= 7.4f; x += 1.6f)
            {
                // Closer in for the 1 m gap (2026-12-02; were 1.9 m out for the 2 m gap).
                root.Rock(new Vector3(x, 0f, -12f + 1.4f + Jitter(random, 0.1f)), 1.3f, random, true);
                root.Rock(new Vector3(x, 0f, -12f - 1.4f + Jitter(random, 0.1f)), 1.3f, random, true);
            }

            // A few boulders and stones on open ground.
            for (var i = 0; i < 30; i++)
            {
                var p = new Vector3(Mathf.Lerp(area.xMin, area.xMax, (float)random.NextDouble()), 0f,
                    Mathf.Lerp(area.yMin, area.yMax, (float)random.NextDouble()));
                var big = i < 6;
                if (route.IsInsideCorridor(p, big ? 5f : 1.4f) || NearRiver(stream, p, 1.6f))
                {
                    continue;
                }

                root.Rock(p, big ? 1.2f + (float)random.NextDouble() * 0.8f : 0.3f + (float)random.NextDouble() * 0.4f, random, true);
            }

            root.HuntingCamp(new Vector3(17f, 0f, 2f), random);
            root.MammothBones(new Vector3(22f, 0f, -10f), random);

            // Dry tufts here and there; towers may stand on them.
            for (var i = 0; i < 35; i++)
            {
                var p = new Vector3(Mathf.Lerp(area.xMin, area.xMax, (float)random.NextDouble()), 0f,
                    Mathf.Lerp(area.yMin, area.yMax, (float)random.NextDouble()));
                if (route.IsInsideCorridor(p, 0.9f) || NearRiver(stream, p, 1f))
                {
                    continue;
                }

                root.Bush(p, 0.35f + (float)random.NextDouble() * 0.35f, random);
            }

            return root;
        }

        // Three hide tents round a cold fire ring.
        private void HuntingCamp(Vector3 center, System.Random random)
        {
            var camp = new GameObject("HuntingCamp").transform;
            camp.SetParent(transform, false);
            camp.position = center;
            var hide = new Color(0.52f, 0.42f, 0.31f);
            for (var i = 0; i < 3; i++)
            {
                var angle = i * Mathf.PI * 2f / 3f + 0.4f;
                var tent = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 2.4f;
                Mesh(camp, Cone, hide * (0.9f + (float)random.NextDouble() * 0.15f), tent, new Vector3(2f, 2.2f, 2f));
                Part(camp, PrimitiveType.Cylinder, new Color(0.3f, 0.24f, 0.18f), tent + Vector3.up * 2.3f, new Vector3(0.08f, 0.35f, 0.08f));
            }

            for (var i = 0; i < 8; i++)
            {
                var angle = i * Mathf.PI * 2f / 8f;
                Mesh(camp, RockMesh, PlaceholderPalette.Grey(0.42f), new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 0.7f, Vector3.one * 0.3f);
            }

            Part(camp, PrimitiveType.Cylinder, new Color(0.16f, 0.15f, 0.14f), new Vector3(0f, 0.01f, 0f), new Vector3(1.1f, 0.01f, 1.1f));
            Blocked.Add(new Vector3(center.x, center.z, 4f));
        }

        // A fallen mammoth: a skull, two tusks and a row of ribs.
        private void MammothBones(Vector3 center, System.Random random)
        {
            var bones = new GameObject("MammothBones").transform;
            bones.SetParent(transform, false);
            bones.position = center;
            bones.rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
            var bone = new Color(0.82f, 0.78f, 0.68f);
            Mesh(bones, RockMesh, bone, new Vector3(-2.2f, 0f, 0f), new Vector3(1.3f, 0.9f, 1.1f));
            for (var side = -1; side <= 1; side += 2)
            {
                var tusk = new GameObject("Tusk").transform;
                tusk.SetParent(bones, false);
                tusk.localPosition = new Vector3(-3f, 0.3f, side * 0.45f);
                tusk.localRotation = Quaternion.Euler(side * 20f, 0f, 70f);
                Part(tusk, PrimitiveType.Capsule, bone, Vector3.zero, new Vector3(0.22f, 1.1f, 0.22f));
            }

            for (var i = 0; i < 6; i++)
            {
                for (var side = -1; side <= 1; side += 2)
                {
                    var rib = new GameObject("Rib").transform;
                    rib.SetParent(bones, false);
                    rib.localPosition = new Vector3(-1f + i * 0.55f, 0.45f, side * 0.55f);
                    rib.localRotation = Quaternion.Euler(side * -35f, 0f, 0f);
                    Part(rib, PrimitiveType.Capsule, bone, Vector3.zero, new Vector3(0.12f, 0.6f, 0.12f));
                }
            }

            Blocked.Add(new Vector3(center.x, center.z, 2.8f));
        }

        private void BuildRiver(Vector3[] points, float width, System.Random random)
        {
            var water = BootstrapMaterials.Get(new Color(0.24f, 0.29f, 0.33f));
            var bank = BootstrapMaterials.Get(PlaceholderPalette.Grey(0.36f));
            var smooth = Smooth(points, 6);
            Strip(smooth, width + 1.2f, 0.012f, bank, "RiverBank");
            Strip(smooth, width, 0.02f, water, "River");
            for (var i = 0; i < smooth.Count; i++)
            {
                Blocked.Add(new Vector3(smooth[i].x, smooth[i].z, width * 0.5f + 0.3f));
                if (i % 3 == 0)
                {
                    var side = random.NextDouble() < 0.5 ? -1f : 1f;
                    var along = (smooth[Mathf.Min(i + 1, smooth.Count - 1)] - smooth[Mathf.Max(i - 1, 0)]).normalized;
                    var across = new Vector3(-along.z, 0f, along.x);
                    Rock(smooth[i] + across * side * (width * 0.5f + 0.3f), 0.35f + (float)random.NextDouble() * 0.3f, random, false);
                }
            }
        }

        private void Tree(Vector3 position, float size, System.Random random, bool blocks)
        {
            var tree = new GameObject("Tree").transform;
            tree.SetParent(transform, false);
            tree.position = position;
            tree.rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
            Part(tree, PrimitiveType.Cylinder, new Color(0.27f, 0.22f, 0.17f), new Vector3(0f, 0.6f * size, 0f), new Vector3(0.3f, 0.6f, 0.3f) * size);
            var shade = (float)random.NextDouble() * 0.05f;
            var leaves = new Color(0.2f + shade, 0.3f + shade, 0.2f + shade);
            Mesh(tree, Cone, leaves, new Vector3(0f, 1.1f * size, 0f), new Vector3(2.2f, 2.0f, 2.2f) * size);
            Mesh(tree, Cone, leaves, new Vector3(0f, 2.1f * size, 0f), new Vector3(1.6f, 1.7f, 1.6f) * size);
            if (blocks)
            {
                Blocked.Add(new Vector3(position.x, position.z, 1.0f * size));
            }
        }

        private void Rock(Vector3 position, float size, System.Random random, bool blocks)
        {
            var stone = new GameObject("Rock").transform;
            stone.SetParent(transform, false);
            stone.position = position;
            stone.rotation = Quaternion.Euler(Jitter(random, 12f), (float)random.NextDouble() * 360f, Jitter(random, 12f));
            Mesh(stone, RockMesh, PlaceholderPalette.Grey(0.4f + (float)random.NextDouble() * 0.08f),
                new Vector3(0f, 0.25f * size, 0f), new Vector3(1.3f, 0.75f, 1.0f) * size);
            if (blocks && size > 0.9f)
            {
                Blocked.Add(new Vector3(position.x, position.z, 0.65f * size));
            }
        }

        private void Bush(Vector3 position, float size, System.Random random)
        {
            var bush = new GameObject("Bush").transform;
            bush.SetParent(transform, false);
            bush.position = position;
            bush.rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
            var shade = (float)random.NextDouble() * 0.04f;
            // Dry and yellowish, so a bush never reads as a goblin.
            var colour = new Color(0.46f + shade, 0.42f + shade, 0.27f + shade);
            Mesh(bush, LowPolyShapes.Puff, colour, new Vector3(0f, 0.25f * size, 0f), new Vector3(1.2f, 0.7f, 1.0f) * size);
            Mesh(bush, LowPolyShapes.Puff, colour, new Vector3(0.35f * size, 0.18f * size, 0.2f * size), new Vector3(0.8f, 0.55f, 0.8f) * size);
        }

        private void Strip(IReadOnlyList<Vector3> points, float width, float height, Material material, string name)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (var i = 0; i < points.Count; i++)
            {
                var along = (points[Mathf.Min(i + 1, points.Count - 1)] - points[Mathf.Max(i - 1, 0)]).normalized;
                var across = new Vector3(-along.z, 0f, along.x) * (width * 0.5f);
                vertices.Add(points[i] - across + Vector3.up * height);
                vertices.Add(points[i] + across + Vector3.up * height);
                if (i > 0)
                {
                    var b = vertices.Count - 4;
                    triangles.AddRange(new[] { b, b + 1, b + 2, b + 1, b + 3, b + 2 });
                }
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static List<Vector3> Smooth(Vector3[] points, int steps)
        {
            var result = new List<Vector3>();
            for (var i = 0; i < points.Length - 1; i++)
            {
                var p0 = points[Mathf.Max(i - 1, 0)];
                var p1 = points[i];
                var p2 = points[i + 1];
                var p3 = points[Mathf.Min(i + 2, points.Length - 1)];
                for (var s = 0; s < steps; s++)
                {
                    var t = s / (float)steps;
                    var t2 = t * t;
                    var t3 = t2 * t;
                    result.Add(0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
                }
            }

            result.Add(points[^1]);
            return result;
        }

        private static bool NearRiver(Vector3[] river, Vector3 p, float reach)
        {
            var flat = new Vector2(p.x, p.z);
            for (var i = 0; i < river.Length - 1; i++)
            {
                var a = new Vector2(river[i].x, river[i].z);
                var b = new Vector2(river[i + 1].x, river[i + 1].z);
                var ab = b - a;
                var t = Mathf.Clamp01(Vector2.Dot(flat - a, ab) / Mathf.Max(0.0001f, ab.sqrMagnitude));
                if ((a + ab * t - flat).sqrMagnitude < (reach + 1.6f) * (reach + 1.6f))
                {
                    return true;
                }
            }

            return false;
        }

        private static float Jitter(System.Random random, float amount) => ((float)random.NextDouble() * 2f - 1f) * amount;

        private void Part(Transform parent, PrimitiveType type, Color colour, Vector3 position, Vector3 scale)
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
            part.transform.localScale = scale;
            part.GetComponent<Renderer>().sharedMaterial = BootstrapMaterials.Get(colour);
        }

        private static void Mesh(Transform parent, Mesh mesh, Color colour, Vector3 position, Vector3 scale)
        {
            var go = new GameObject(mesh.name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = BootstrapMaterials.Get(colour);
        }

        // A seven-sided cone one unit across and one tall, base at y 0, flat shaded.
        private static Mesh Cone
        {
            get
            {
                if (cone != null)
                {
                    return cone;
                }

                const int sides = 7;
                var vertices = new List<Vector3>();
                var triangles = new List<int>();
                var tip = new Vector3(0f, 1f, 0f);
                for (var i = 0; i < sides; i++)
                {
                    var a = Ring(i, sides, 0.5f);
                    var b = Ring(i + 1, sides, 0.5f);
                    AddTriangle(vertices, triangles, a, tip, b);
                    AddTriangle(vertices, triangles, b, Vector3.zero, a);
                }

                cone = Build("SceneryCone", vertices, triangles);
                return cone;
            }
        }

        // A lumpy boulder: a squashed, uneven icosahedron, flat shaded.
        private static Mesh RockMesh
        {
            get
            {
                if (rock != null)
                {
                    return rock;
                }

                var source = LowPolyShapes.Puff;
                var src = source.vertices;
                var random = new System.Random(5);
                var lump = new Dictionary<Vector3, float>();
                var vertices = new List<Vector3>();
                var triangles = new List<int>();
                foreach (var v in src)
                {
                    if (!lump.ContainsKey(v))
                    {
                        lump[v] = 0.8f + (float)random.NextDouble() * 0.4f;
                    }

                    var p = v * lump[v];
                    vertices.Add(new Vector3(p.x, Mathf.Max(p.y, -0.1f), p.z));
                }

                triangles.AddRange(source.triangles);
                rock = Build("SceneryRock", vertices, triangles);
                return rock;
            }
        }

        private static Vector3 Ring(int i, int sides, float radius)
        {
            var angle = i * Mathf.PI * 2f / sides;
            return new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
        }

        private static void AddTriangle(List<Vector3> vertices, List<int> triangles, Vector3 a, Vector3 b, Vector3 c)
        {
            triangles.Add(vertices.Count);
            vertices.Add(a);
            triangles.Add(vertices.Count);
            vertices.Add(b);
            triangles.Add(vertices.Count);
            vertices.Add(c);
        }

        private static Mesh Build(string name, List<Vector3> vertices, List<int> triangles)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
