using System.Collections.Generic;
using TowerDefense.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace TowerDefense.Runtime
{
    /// <summary>
    /// Stylized low-poly prehistoric scenery for a map: river, sculpted rocks/cliffs, multi-tier
    /// conifers, dry steppe bushes, hunting camp, mammoth bones and shaman totems. Trees, rocks and
    /// the river keep towers off them; bushes do not. Everything stays clear of the road. Built once
    /// when the map loads.
    /// </summary>
    public sealed class LevelScenery : MonoBehaviour
    {
        // Every scenery built, so a tower check finds the one of its own road.
        private static readonly List<LevelScenery> All = new();
        // The ground that towers cannot use on this map: circles (x, z, radius).
        private readonly List<Vector3> Blocked = new();
        private PathRoute route;

        // Shared faceted low-poly meshes (built once, vertex-coloured, flat-shaded by StyleScenery).
        private static Mesh trunkMesh;
        private static Mesh pineTierMesh;
        private static Mesh[] rockMeshes;
        private static Mesh bushMesh;
        private static Mesh tentMesh;
        private static Mesh tuskMesh;
        private static Mesh ribMesh;
        private static Mesh totemPoleMesh;
        private static Mesh plateauSlabMesh;
        private static readonly Dictionary<int, Material> RiverMaterials = new();
        private static readonly Dictionary<int, Material> QueuedSceneryMaterials = new();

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

            // The river runs from the left edge to the bottom edge, below the road's first stretch.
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
                    var chance = inside ? (edge < 3.5f ? 0.28f : 0.02f) : 0.8f;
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
        /// Level 2, a stone gorge: cliffs of big boulders round the map, a few boulders inside,
        /// a stream in the upper right, an abandoned hunting camp and mammoth bones.
        /// </summary>
        public static LevelScenery CreateStoneGorge(Transform parent, PathRoute route, Rect area, bool includeGapRocks = true)
        {
            var root = new GameObject("LevelScenery").AddComponent<LevelScenery>();
            root.route = route;
            All.Add(root);
            root.transform.SetParent(parent, false);
            var random = new System.Random(20261122);

            var stream = new[]
            {
                new Vector3(area.xMax - 12f, 0f, area.yMax + 12f),
                new Vector3(area.xMax - 11f, 0f, area.yMax - 2f),
                new Vector3(area.xMax - 7f, 0f, area.yMax - 12f),
                new Vector3(area.xMax - 1f, 0f, area.yMax - 19f),
                new Vector3(area.xMax + 26f, 0f, area.yMax - 23f)
            };
            root.BuildRiver(stream, 2.2f, random);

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

            if (includeGapRocks)
            {
                for (var x = 2.6f; x <= 7.4f; x += 1.6f)
                {
                    root.Rock(new Vector3(x, 0f, -12f + 1.9f + Jitter(random, 0.1f)), 1.3f, random, true);
                    root.Rock(new Vector3(x, 0f, -12f - 1.9f + Jitter(random, 0.1f)), 1.3f, random, true);
                }
            }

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

        /// <summary>
        /// Level 3 — Split Valley: a warm red-ochre prehistoric canyon with a jagged rock spire
        /// splitting the horde after the central cauldron, a clear high plateau, shaman totems,
        /// mammoth bones, and dry canyon scrub.
        /// </summary>
        public static LevelScenery CreateSplitValley(Transform parent, PathRoute route, Rect area)
        {
            var root = new GameObject("LevelScenery").AddComponent<LevelScenery>();
            root.route = route;
            All.Add(root);
            root.transform.SetParent(parent, false);
            var random = new System.Random(20261216);
            var isSurprise = route != null && route.QuaternaryWaypoints != null && route.QuaternaryWaypoints.Count > 1;

            var outer = new Rect(area.xMin - 14f, area.yMin - 12f, area.width + 28f, area.height + 24f);
            for (var x = outer.xMin; x < outer.xMax; x += 2.6f)
            {
                for (var z = outer.yMin; z < outer.yMax; z += 2.6f)
                {
                    var p = new Vector3(x + Jitter(random, 1f), 0f, z + Jitter(random, 1f));
                    var inside = area.Contains(new Vector2(p.x, p.z));
                    var edge = Mathf.Min(p.x - area.xMin, area.xMax - p.x, p.z - area.yMin, area.yMax - p.z);
                    var chance = inside ? (edge < 3.2f ? 0.42f : 0f) : 0.84f;
                    if (random.NextDouble() > chance || route.IsInsideCorridor(p, inside ? 5.5f : 2.3f))
                    {
                        continue;
                    }

                    if ((p.x > 6f && p.x < 22f && p.z > -6f && p.z < 6f) ||
                        (p.x > 30f && p.x < 46f && p.z > 1f && p.z < 16f))
                    {
                        continue;
                    }

                    if (isSurprise &&
                        ((p.x > -8f && p.x < 44f && p.z > 16f && p.z < 26.5f) ||
                         (p.x > 44f && p.x < 55.5f && p.z > -26f && p.z < 15f)))
                    {
                        continue;
                    }

                    var size = 1.7f + (float)random.NextDouble() * 1.9f;
                    root.CanyonRock(p, size, random, inside);
                }
            }

            // Central plateau visual terrace slab (faceted terraced stone, towers stand freely on it).
            var plateauTrim = new GameObject("CentralPlateauTrim").transform;
            plateauTrim.SetParent(root.transform, false);
            plateauTrim.position = new Vector3(13f, 0f, 0.5f);
            StyledMesh(plateauTrim, PlateauSlabMesh, new Color(0.50f, 0.37f, 0.27f), new Vector3(0f, 0.018f, 0f), new Vector3(9.6f, 0.04f, 7.6f), 0f, 0f, 1991);
            StyledMesh(plateauTrim, PlateauSlabMesh, new Color(0.56f, 0.42f, 0.30f), new Vector3(0f, 0.028f, 0f), new Vector3(8.3f, 0.03f, 6.3f), 0f, 0f, 1992);

            if (!isSurprise)
            {
                root.CanyonRock(new Vector3(7.4f, 0f, 1.3f), 1.35f, random, true);
                root.CanyonRock(new Vector3(8.2f, 0f, 2.2f), 0.85f, random, true);
            }

            root.ShamanTotem(new Vector3(-28f, 0f, 16.0f), random);
            root.ShamanTotem(new Vector3(-30f, 0f, -14.5f), random);

            root.MammothBones(new Vector3(-25f, 0f, 1.5f), random);
            root.MammothBones(new Vector3(21.5f, 0f, -21.0f), random);

            for (var i = 0; i < 36; i++)
            {
                var p = new Vector3(Mathf.Lerp(area.xMin, area.xMax, (float)random.NextDouble()), 0f,
                    Mathf.Lerp(area.yMin, area.yMax, (float)random.NextDouble()));
                if ((p.x > 7.5f && p.x < 19.5f && p.z > -5f && p.z < 5.5f) ||
                    (p.x > 30f && p.x < 46f && p.z > 1f && p.z < 16f) ||
                    (p.x > 22f && p.x < 40f && p.z > -15f && p.z < 2f))
                {
                    continue;
                }

                var big = i < 6;
                if (route.IsInsideCorridor(p, big ? 4.8f : 1.3f))
                {
                    continue;
                }

                root.CanyonRock(p, big ? 1.1f + (float)random.NextDouble() * 0.7f : 0.28f + (float)random.NextDouble() * 0.38f, random, true);
            }

            for (var i = 0; i < 40; i++)
            {
                var p = new Vector3(Mathf.Lerp(area.xMin, area.xMax, (float)random.NextDouble()), 0f,
                    Mathf.Lerp(area.yMin, area.yMax, (float)random.NextDouble()));
                if (route.IsInsideCorridor(p, 0.9f))
                {
                    continue;
                }

                root.Bush(p, 0.32f + (float)random.NextDouble() * 0.32f, random);
            }

            return root;
        }

        // Preserve exact random draw count (5) so every canyon rock stays at the same map coordinate.
        private void CanyonRock(Vector3 position, float size, System.Random random, bool blocksTowers)
        {
            var go = new GameObject("CanyonRock");
            go.transform.SetParent(transform, false);
            go.transform.position = position;
            go.transform.rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
            var shade = Quantize((float)random.NextDouble() * 0.10f, 5);
            var colour = new Color(0.54f - shade, 0.35f - shade * 0.7f, 0.24f - shade * 0.5f, 1f);
            var scale = new Vector3(size * (0.9f + (float)random.NextDouble() * 0.35f),
                size * (0.75f + (float)random.NextDouble() * 0.55f),
                size * (0.9f + (float)random.NextDouble() * 0.35f));

            var variant = PosVariant(position, RockMeshes.Length);
            StyledMesh(go.transform, RockMeshes[variant], colour, Vector3.zero, scale);
            if (size >= 0.75f)
            {
                GroundContactShadow.AttachDisc(go.transform, Vector3.zero, scale.x * 0.68f, scale.z * 0.68f, 1.0f);
            }

            if (blocksTowers && size > 0.9f)
            {
                Blocked.Add(new Vector3(position.x, position.z, 0.65f * size));
            }
        }

        // Preserve exact random draw count (1).
        private void ShamanTotem(Vector3 position, System.Random random)
        {
            var totem = new GameObject("ShamanTotem").transform;
            totem.SetParent(transform, false);
            totem.position = position;
            totem.rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);

            StyledMesh(totem, TotemPoleMesh, Color.white, Vector3.zero, Vector3.one);
            // Faceted glowing emerald spirit crystal at the top of the totem (matches Shaman's staff).
            var gem = new GameObject("TotemCrystal");
            gem.transform.SetParent(totem, false);
            gem.transform.localPosition = new Vector3(0f, 2.52f, 0f);
            gem.transform.localScale = new Vector3(0.30f, 0.44f, 0.30f);
            gem.AddComponent<MeshFilter>().sharedMesh = LowPolyShapes.Gem;
            var gemRenderer = gem.AddComponent<MeshRenderer>();
            gemRenderer.sharedMaterial = BootstrapMaterials.GetUnlit(new Color(0.26f, 0.94f, 0.46f, 1f));
            gemRenderer.shadowCastingMode = ShadowCastingMode.Off;

            GroundContactShadow.AttachDisc(totem, Vector3.zero, 0.95f, 0.95f, 0.95f);
            Blocked.Add(new Vector3(position.x, position.z, 0.75f));
        }

        // Three faceted hide tents round a stone fire ring. Preserve exact random draw count (3).
        private void HuntingCamp(Vector3 center, System.Random random)
        {
            var camp = new GameObject("HuntingCamp").transform;
            camp.SetParent(transform, false);
            camp.position = center;
            var hide = new Color(0.56f, 0.44f, 0.31f);
            for (var i = 0; i < 3; i++)
            {
                var angle = i * Mathf.PI * 2f / 3f + 0.4f;
                var tentPos = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 2.4f;
                var shade = 0.9f + (float)random.NextDouble() * 0.15f;
                var tent = new GameObject($"HideTent_{i}").transform;
                tent.SetParent(camp, false);
                tent.localPosition = tentPos;
                tent.localRotation = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg + 90f, 0f);
                StyledMesh(tent, TentMesh, hide * shade, Vector3.zero, new Vector3(2.05f, 2.25f, 2.05f));
                GroundContactShadow.AttachDisc(tent, Vector3.zero, 1.35f, 1.35f, 0.95f);
            }

            var fireRock = new Color(0.34f, 0.30f, 0.26f);
            for (var i = 0; i < 8; i++)
            {
                var angle = i * Mathf.PI * 2f / 8f;
                var pos = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 0.72f;
                StyledMesh(camp, RockMeshes[i % RockMeshes.Length], fireRock, pos, new Vector3(0.34f, 0.24f, 0.30f), 0.25f);
            }

            // Ash & charred hearth bed safely above RoadSurface (0.015f).
            StyledMesh(camp, PlateauSlabMesh, new Color(0.16f, 0.14f, 0.13f), new Vector3(0f, 0.019f, 0f), new Vector3(1.15f, 0.02f, 1.15f), 0f, 0f, 1992);
            GroundContactShadow.AttachDisc(camp, Vector3.zero, 1.05f, 1.05f, 0.8f);
            Blocked.Add(new Vector3(center.x, center.z, 4f));
        }

        // A fallen mammoth: faceted skull, curved low-poly tusks and a row of curved ribs.
        // Preserve exact random draw count (1).
        private void MammothBones(Vector3 center, System.Random random)
        {
            var bones = new GameObject("MammothBones").transform;
            bones.SetParent(transform, false);
            bones.position = center;
            bones.rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
            var bone = new Color(0.84f, 0.79f, 0.67f);
            var agedBone = new Color(0.76f, 0.70f, 0.58f);

            StyledMesh(bones, SkullMesh, bone, new Vector3(-2.15f, 0.02f, 0f), new Vector3(1.25f, 0.92f, 1.05f));
            for (var side = -1; side <= 1; side += 2)
            {
                var tusk = new GameObject("Tusk").transform;
                tusk.SetParent(bones, false);
                tusk.localPosition = new Vector3(-2.65f, 0.18f, side * 0.36f);
                tusk.localRotation = Quaternion.Euler(0f, side * 24f, 0f);
                tusk.localScale = new Vector3(1f, 1f, side);
                StyledMesh(tusk, TuskMesh, bone, Vector3.zero, Vector3.one);
            }

            for (var i = 0; i < 6; i++)
            {
                var ribScale = 1.05f - Mathf.Abs(i - 2.3f) * 0.11f;
                for (var side = -1; side <= 1; side += 2)
                {
                    var rib = new GameObject("Rib").transform;
                    rib.SetParent(bones, false);
                    rib.localPosition = new Vector3(-1.05f + i * 0.52f, 0f, side * 0.16f);
                    rib.localRotation = Quaternion.Euler(0f, side * 6f, 0f);
                    rib.localScale = new Vector3(ribScale, ribScale, side * ribScale);
                    StyledMesh(rib, RibMesh, i % 2 == 0 ? bone : agedBone, Vector3.zero, Vector3.one);
                }
            }

            GroundContactShadow.AttachDisc(bones, new Vector3(-0.35f, 0f, 0f), 2.85f, 1.35f, 0.75f);
            Blocked.Add(new Vector3(center.x, center.z, 2.8f));
        }

        private void BuildRiver(Vector3[] points, float width, System.Random random)
        {
            // Layered cleanly above RoadSurface (y = 0.015, Queue Geometry-20) and below planar shadows (y = 0.028).
            var bank = RiverMaterial(new Color(0.46f, 0.38f, 0.27f), 1990);
            var foam = RiverMaterial(new Color(0.66f, 0.77f, 0.74f), 1991);
            var water = RiverMaterial(new Color(0.16f, 0.42f, 0.49f), 1992);
            var sheen = RiverMaterial(new Color(0.24f, 0.54f, 0.60f), 1993);

            var smooth = Smooth(points, 6);
            Strip(smooth, width + 1.55f, 0.017f, bank, "RiverBank");
            Strip(smooth, width + 0.28f, 0.019f, foam, "RiverFoam");
            Strip(smooth, width, 0.021f, water, "River");
            Strip(smooth, width * 0.42f, 0.023f, sheen, "RiverCurrent");
            for (var i = 0; i < smooth.Count; i++)
            {
                Blocked.Add(new Vector3(smooth[i].x, smooth[i].z, width * 0.5f + 0.3f));
                if (i % 3 == 0)
                {
                    var side = random.NextDouble() < 0.5 ? -1f : 1f;
                    var along = (smooth[Mathf.Min(i + 1, smooth.Count - 1)] - smooth[Mathf.Max(i - 1, 0)]).normalized;
                    var across = new Vector3(-along.z, 0f, along.x);
                    Rock(smooth[i] + across * side * (width * 0.5f + 0.35f), 0.35f + (float)random.NextDouble() * 0.3f, random, false);
                }
            }
        }

        // Preserve exact random draw count (2).
        private void Tree(Vector3 position, float size, System.Random random, bool blocks)
        {
            var tree = new GameObject("Tree").transform;
            tree.SetParent(transform, false);
            tree.position = position;
            tree.rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);

            var shade = Quantize((float)random.NextDouble() * 0.05f, 4);
            var hash = PosHash(position);
            var leanX = (hash - 0.5f) * 5.5f;
            var leanZ = (PosHash(position + new Vector3(13.7f, 0f, -7.3f)) - 0.5f) * 5.5f;

            // Faceted bark trunk with flared roots.
            var trunk = StyledMesh(tree, TrunkMesh, new Color(0.32f, 0.22f, 0.14f), Vector3.zero, Vector3.one * size);
            trunk.transform.localRotation = Quaternion.Euler(leanX * 0.5f, 0f, leanZ * 0.5f);

            // Three-tier irregular low-poly conifer canopy: deeper shade below, warmer sunlit crown on top.
            var lowerLeaves = new Color(0.16f + shade, 0.28f + shade, 0.15f + shade);
            var midLeaves = new Color(0.22f + shade, 0.35f + shade, 0.17f + shade);
            var topLeaves = new Color(0.29f + shade, 0.42f + shade, 0.19f + shade);

            var t1 = StyledMesh(tree, PineTierMesh, lowerLeaves, new Vector3(0f, 0.90f * size, 0f), new Vector3(2.40f, 1.75f, 2.40f) * size);
            t1.transform.localRotation = Quaternion.Euler(leanX, 0f, leanZ);

            var t2 = StyledMesh(tree, PineTierMesh, midLeaves, new Vector3(0.04f * size, 1.82f * size, -0.03f * size), new Vector3(1.85f, 1.65f, 1.85f) * size);
            t2.transform.localRotation = Quaternion.Euler(-leanZ * 0.7f, 38f, leanX * 0.7f);

            var t3 = StyledMesh(tree, PineTierMesh, topLeaves, new Vector3(-0.03f * size, 2.62f * size, 0.03f * size), new Vector3(1.22f, 1.48f, 1.22f) * size);
            t3.transform.localRotation = Quaternion.Euler(leanX * 0.8f, 76f, -leanZ * 0.8f);

            GroundContactShadow.AttachDisc(tree, Vector3.zero, 1.28f * size, 1.28f * size, 0.95f);

            if (blocks)
            {
                Blocked.Add(new Vector3(position.x, position.z, 1.0f * size));
            }
        }

        // Preserve exact random draw count (4: 3 in rotation + 1 for colour shade).
        private void Rock(Vector3 position, float size, System.Random random, bool blocks)
        {
            var stone = new GameObject("Rock").transform;
            stone.SetParent(transform, false);
            stone.position = position;
            stone.rotation = Quaternion.Euler(Jitter(random, 8f), (float)random.NextDouble() * 360f, Jitter(random, 8f));
            var v = Quantize((float)random.NextDouble() * 0.08f, 5);
            var warmStone = new Color(0.49f + v, 0.44f + v * 0.9f, 0.36f + v * 0.7f);
            var variant = PosVariant(position, RockMeshes.Length);

            StyledMesh(stone, RockMeshes[variant], warmStone, Vector3.zero, new Vector3(1.32f, 0.84f, 1.06f) * size);
            if (size > 0.7f)
            {
                var sideStone = new Color(0.42f + v, 0.38f + v * 0.8f, 0.31f + v * 0.6f);
                var sideVariant = (variant + 1) % RockMeshes.Length;
                var side = StyledMesh(stone, RockMeshes[sideVariant], sideStone,
                    new Vector3(0.52f * size, 0f, 0.30f * size), new Vector3(0.68f, 0.48f, 0.60f) * size);
                side.transform.localRotation = Quaternion.Euler(0f, 65f, 0f);
                GroundContactShadow.AttachDisc(stone, new Vector3(0.14f * size, 0f, 0.08f * size), 1.05f * size, 0.88f * size, 1.0f);
            }

            if (blocks && size > 0.9f)
            {
                Blocked.Add(new Vector3(position.x, position.z, 0.65f * size));
            }
        }

        // Preserve exact random draw count (2).
        private void Bush(Vector3 position, float size, System.Random random)
        {
            var bush = new GameObject("Bush").transform;
            bush.SetParent(transform, false);
            bush.position = position;
            bush.rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
            var shade = Quantize((float)random.NextDouble() * 0.05f, 4);
            // Warm golden-olive dry steppe foliage so bushes feel prehistoric and never read as green goblins.
            var mainCol = new Color(0.50f + shade, 0.44f + shade, 0.25f + shade);
            var accentCol = new Color(0.57f + shade, 0.49f + shade, 0.27f + shade);

            StyledMesh(bush, BushMesh, mainCol, Vector3.zero, new Vector3(1.25f, 0.72f, 1.08f) * size, 0.24f);
            var tuft = StyledMesh(bush, BushMesh, accentCol, new Vector3(0.32f * size, 0f, 0.20f * size), new Vector3(0.80f, 0.56f, 0.78f) * size, 0.20f);
            tuft.transform.localRotation = Quaternion.Euler(0f, 110f, 0f);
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
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        private static Material RiverMaterial(Color color, int renderQueue)
        {
            var key = renderQueue * 1000003 ^ color.GetHashCode();
            if (RiverMaterials.TryGetValue(key, out var existing) && existing != null)
            {
                return existing;
            }

            var mat = new Material(BootstrapMaterials.GetUnlit(color))
            {
                name = $"River_{renderQueue}",
                renderQueue = renderQueue
            };
            RiverMaterials[key] = mat;
            return mat;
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

        private static float Quantize(float value, int steps) => Mathf.Round(value * steps) / steps;

        private static float PosHash(Vector3 p)
        {
            var v = Mathf.Sin(p.x * 12.9898f + p.z * 78.233f) * 43758.5453f;
            return v - Mathf.Floor(v);
        }

        private static int PosVariant(Vector3 p, int count) => Mathf.Clamp(Mathf.FloorToInt(PosHash(p) * count), 0, count - 1);

        private static GameObject StyledMesh(Transform parent, Mesh mesh, Color tint, Vector3 position, Vector3 scale,
            float shadowStrength = 0.38f, float groundShade = 0.20f, int renderQueueOverride = -1)
        {
            var go = new GameObject(mesh.name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            var mat = GroundContactShadow.SceneryMaterial(tint, shadowStrength, groundShade);
            if (renderQueueOverride > 0)
            {
                var qKey = renderQueueOverride * 1000003 ^ mat.GetInstanceID();
                if (!QueuedSceneryMaterials.TryGetValue(qKey, out var queued) || queued == null)
                {
                    queued = new Material(mat) { renderQueue = renderQueueOverride };
                    QueuedSceneryMaterials[qKey] = queued;
                }

                mat = queued;
            }

            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go;
        }

        // ---- Shared faceted low-poly procedural meshes ----

        private static Mesh TrunkMesh
        {
            get
            {
                if (trunkMesh != null) return trunkMesh;
                var vertices = new List<Vector3>();
                var colors = new List<Color>();
                var triangles = new List<int>();
                const int sides = 6;
                var heights = new[] { -0.06f, 0.22f, 1.15f };
                var radii = new[] { 0.30f, 0.18f, 0.12f };
                var shades = new[] { new Color(0.72f, 0.68f, 0.65f), new Color(0.95f, 0.93f, 0.90f), new Color(1.04f, 1.02f, 0.98f) };

                for (var r = 0; r < heights.Length - 1; r++)
                {
                    for (var s = 0; s < sides; s++)
                    {
                        var next = (s + 1) % sides;
                        var flaredA = r == 0 && s % 2 == 0 ? 1.22f : 1f;
                        var flaredB = r == 0 && next % 2 == 0 ? 1.22f : 1f;
                        var a0 = RingPoint(s, sides, radii[r] * flaredA, heights[r]);
                        var b0 = RingPoint(next, sides, radii[r] * flaredB, heights[r]);
                        var a1 = RingPoint(s, sides, radii[r + 1], heights[r + 1]);
                        var b1 = RingPoint(next, sides, radii[r + 1], heights[r + 1]);
                        AddColoredQuad(vertices, colors, triangles, a0, b0, b1, a1, shades[r], shades[r + 1]);
                    }
                }

                trunkMesh = BuildColored("SceneryTrunk", vertices, colors, triangles);
                return trunkMesh;
            }
        }

        private static Mesh PineTierMesh
        {
            get
            {
                if (pineTierMesh != null) return pineTierMesh;
                var vertices = new List<Vector3>();
                var colors = new List<Color>();
                var triangles = new List<int>();
                const int sides = 7;
                var tip = new Vector3(0.03f, 1.0f, -0.02f);
                var bottom = new Vector3(0f, 0.08f, 0f);
                var radii = new[] { 0.52f, 0.44f, 0.54f, 0.46f, 0.50f, 0.43f, 0.53f };
                var drops = new[] { -0.05f, 0.04f, -0.06f, 0.02f, -0.04f, 0.05f, -0.03f };
                var tipCol = new Color(1.12f, 1.10f, 1.04f);
                var rimCol = new Color(0.92f, 0.94f, 0.92f);
                var underCol = new Color(0.70f, 0.74f, 0.76f);

                for (var i = 0; i < sides; i++)
                {
                    var next = (i + 1) % sides;
                    var a = RingPoint(i, sides, radii[i], drops[i]);
                    var b = RingPoint(next, sides, radii[next], drops[next]);
                    AddColoredTriangle(vertices, colors, triangles, a, tip, b, rimCol, tipCol, rimCol);
                    AddColoredTriangle(vertices, colors, triangles, b, bottom, a, underCol, underCol, underCol);
                }

                pineTierMesh = BuildColored("SceneryPineTier", vertices, colors, triangles);
                return pineTierMesh;
            }
        }

        private static Mesh[] RockMeshes
        {
            get
            {
                if (rockMeshes != null) return rockMeshes;
                rockMeshes = new[]
                {
                    BuildChiseledRock("SceneryRockA", 11, 1.0f, 0.92f),
                    BuildChiseledRock("SceneryRockB", 29, 1.12f, 0.78f),
                    BuildChiseledRock("SceneryRockC", 53, 0.88f, 1.15f)
                };
                return rockMeshes;
            }
        }

        private static Mesh BuildChiseledRock(string name, int seed, float widthBias, float heightBias)
        {
            var source = LowPolyShapes.Puff;
            var src = source.vertices;
            var random = new System.Random(seed);
            var displace = new Dictionary<Vector3, Vector3>();
            var vertices = new List<Vector3>(src.Length);
            var colors = new List<Color>(src.Length);
            var triangles = new List<int>(source.triangles);

            foreach (var v in src)
            {
                if (!displace.TryGetValue(v, out var mapped))
                {
                    var lump = 0.78f + (float)random.NextDouble() * 0.42f;
                    var px = v.x * lump * widthBias;
                    var pz = v.z * lump;
                    var py = (v.y + 0.38f) * lump * heightBias;
                    if (py < 0.04f)
                    {
                        py = -0.04f;
                        px *= 1.16f;
                        pz *= 1.16f;
                    }

                    mapped = new Vector3(px, py, pz);
                    displace[v] = mapped;
                }

                vertices.Add(mapped);
                var h = Mathf.Clamp01(mapped.y / Mathf.Max(0.2f, 0.85f * heightBias));
                // Stratified stone tone: darker grounded base, warm sunlit crest.
                var col = Color.Lerp(new Color(0.76f, 0.74f, 0.74f), new Color(1.10f, 1.07f, 1.02f), h);
                colors.Add(col);
            }

            return BuildColored(name, vertices, colors, triangles);
        }

        private static Mesh BushMesh
        {
            get
            {
                if (bushMesh != null) return bushMesh;
                var source = LowPolyShapes.Puff;
                var src = source.vertices;
                var random = new System.Random(71);
                var displace = new Dictionary<Vector3, Vector3>();
                var vertices = new List<Vector3>(src.Length);
                var colors = new List<Color>(src.Length);
                var triangles = new List<int>(source.triangles);

                foreach (var v in src)
                {
                    if (!displace.TryGetValue(v, out var mapped))
                    {
                        var lump = 0.82f + (float)random.NextDouble() * 0.36f;
                        var py = Mathf.Max(-0.02f, (v.y + 0.35f) * lump);
                        mapped = new Vector3(v.x * lump, py, v.z * lump);
                        displace[v] = mapped;
                    }

                    vertices.Add(mapped);
                    var h = Mathf.Clamp01(mapped.y / 0.75f);
                    colors.Add(Color.Lerp(new Color(0.72f, 0.70f, 0.66f), new Color(1.12f, 1.10f, 1.02f), h));
                }

                bushMesh = BuildColored("SceneryBush", vertices, colors, triangles);
                return bushMesh;
            }
        }

        private static Mesh TentMesh
        {
            get
            {
                if (tentMesh != null) return tentMesh;
                var vertices = new List<Vector3>();
                var colors = new List<Color>();
                var triangles = new List<int>();
                const int sides = 7;
                var baseCol = new Color(0.82f, 0.78f, 0.74f);
                var midCol = new Color(1.02f, 1.00f, 0.96f);
                var smokeCol = new Color(0.65f, 0.58f, 0.52f);
                var poleCol = new Color(0.46f, 0.34f, 0.24f);

                for (var i = 0; i < sides; i++)
                {
                    var next = (i + 1) % sides;
                    var a0 = RingPoint(i, sides, 0.50f, -0.02f);
                    var b0 = RingPoint(next, sides, 0.50f, -0.02f);
                    var a1 = RingPoint(i, sides, 0.14f, 0.82f);
                    var b1 = RingPoint(next, sides, 0.14f, 0.82f);
                    var a2 = RingPoint(i, sides, 0.06f, 0.96f);
                    var b2 = RingPoint(next, sides, 0.06f, 0.96f);
                    AddColoredQuad(vertices, colors, triangles, a0, b0, b1, a1, baseCol, midCol);
                    AddColoredQuad(vertices, colors, triangles, a1, b1, b2, a2, midCol, smokeCol);
                }

                // Crossed wooden smoke-hole poles sticking out the peak.
                for (var p = 0; p < 3; p++)
                {
                    var ang = p * Mathf.PI * 2f / 3f + 0.3f;
                    var dir = new Vector3(Mathf.Cos(ang) * 0.14f, 0.32f, Mathf.Sin(ang) * 0.14f);
                    AddFacetedRod(vertices, colors, triangles, new Vector3(0f, 0.82f, 0f), new Vector3(0f, 0.82f, 0f) + dir, 0.025f, 0.015f, poleCol, 5);
                }

                tentMesh = BuildColored("SceneryHideTent", vertices, colors, triangles);
                return tentMesh;
            }
        }

        private static Mesh SkullMesh => RockMeshes[0];

        private static Mesh TuskMesh
        {
            get
            {
                if (tuskMesh != null) return tuskMesh;
                var vertices = new List<Vector3>();
                var colors = new List<Color>();
                var triangles = new List<int>();
                var pts = new[]
                {
                    new Vector3(0f, 0f, 0f),
                    new Vector3(-0.48f, -0.04f, 0.24f),
                    new Vector3(-0.98f, 0.12f, 0.42f),
                    new Vector3(-1.35f, 0.44f, 0.48f),
                    new Vector3(-1.55f, 0.78f, 0.42f)
                };
                var radii = new[] { 0.14f, 0.12f, 0.09f, 0.055f, 0.015f };
                var cols = new[]
                {
                    new Color(0.84f, 0.80f, 0.74f),
                    new Color(0.95f, 0.93f, 0.88f),
                    new Color(1.02f, 1.00f, 0.96f),
                    new Color(1.06f, 1.04f, 1.00f),
                    new Color(1.08f, 1.06f, 1.02f)
                };
                AddCurvedTube(vertices, colors, triangles, pts, radii, cols, 6);
                tuskMesh = BuildColored("SceneryTusk", vertices, colors, triangles);
                return tuskMesh;
            }
        }

        private static Mesh RibMesh
        {
            get
            {
                if (ribMesh != null) return ribMesh;
                var vertices = new List<Vector3>();
                var colors = new List<Color>();
                var triangles = new List<int>();
                var pts = new[]
                {
                    new Vector3(0f, -0.04f, 0f),
                    new Vector3(0f, 0.26f, 0.34f),
                    new Vector3(0f, 0.62f, 0.56f),
                    new Vector3(0f, 0.92f, 0.42f),
                    new Vector3(0f, 1.04f, 0.18f)
                };
                var radii = new[] { 0.075f, 0.068f, 0.058f, 0.042f, 0.018f };
                var cols = new[]
                {
                    new Color(0.78f, 0.74f, 0.68f),
                    new Color(0.92f, 0.90f, 0.85f),
                    new Color(1.02f, 1.00f, 0.95f),
                    new Color(1.04f, 1.02f, 0.97f),
                    new Color(0.98f, 0.95f, 0.90f)
                };
                AddCurvedTube(vertices, colors, triangles, pts, radii, cols, 5);
                ribMesh = BuildColored("SceneryRib", vertices, colors, triangles);
                return ribMesh;
            }
        }

        private static Mesh TotemPoleMesh
        {
            get
            {
                if (totemPoleMesh != null) return totemPoleMesh;
                var vertices = new List<Vector3>();
                var colors = new List<Color>();
                var triangles = new List<int>();
                var wood = new Color(0.34f, 0.23f, 0.14f);
                var woodDark = new Color(0.24f, 0.16f, 0.10f);
                var cord = new Color(0.18f, 0.13f, 0.09f);
                var bone = new Color(0.86f, 0.81f, 0.70f);

                // Main carved wooden pole.
                AddFacetedRod(vertices, colors, triangles, new Vector3(0f, -0.05f, 0f), new Vector3(0f, 2.28f, 0f), 0.18f, 0.13f, wood, 6);
                // Cross-arm timber + lashing band.
                AddFacetedRod(vertices, colors, triangles, new Vector3(-0.66f, 1.56f, 0f), new Vector3(0.66f, 1.56f, 0f), 0.09f, 0.08f, woodDark, 5);
                AddFacetedRod(vertices, colors, triangles, new Vector3(0f, 1.44f, 0f), new Vector3(0f, 1.68f, 0f), 0.19f, 0.19f, cord, 6);

                // Faceted bone skull mounted near top.
                var src = LowPolyShapes.Puff;
                var start = vertices.Count;
                foreach (var v in src.vertices)
                {
                    vertices.Add(new Vector3(v.x * 0.46f, 2.02f + v.y * 0.50f, v.z * 0.44f));
                    colors.Add(bone);
                }

                foreach (var idx in src.triangles)
                {
                    triangles.Add(start + idx);
                }

                // Small curved horns flanking the skull.
                for (var side = -1; side <= 1; side += 2)
                {
                    var pts = new[]
                    {
                        new Vector3(side * 0.18f, 2.12f, 0f),
                        new Vector3(side * 0.40f, 2.24f, 0.06f),
                        new Vector3(side * 0.48f, 2.46f, 0.10f)
                    };
                    var rad = new[] { 0.06f, 0.042f, 0.015f };
                    var col = new[] { bone * 0.9f, bone, bone * 1.05f };
                    AddCurvedTube(vertices, colors, triangles, pts, rad, col, 5);
                }

                totemPoleMesh = BuildColored("SceneryTotem", vertices, colors, triangles);
                return totemPoleMesh;
            }
        }

        private static Mesh PlateauSlabMesh
        {
            get
            {
                if (plateauSlabMesh != null) return plateauSlabMesh;
                var vertices = new List<Vector3>();
                var colors = new List<Color>();
                var triangles = new List<int>();
                const int sides = 10;
                var topCol = new Color(1.04f, 1.02f, 0.98f);
                var rimCol = new Color(0.84f, 0.80f, 0.76f);
                var radii = new[] { 0.50f, 0.47f, 0.51f, 0.48f, 0.52f, 0.47f, 0.50f, 0.48f, 0.51f, 0.46f };

                for (var i = 0; i < sides; i++)
                {
                    var next = (i + 1) % sides;
                    var topA = RingPoint(i, sides, radii[i] * 0.92f, 0.5f);
                    var topB = RingPoint(next, sides, radii[next] * 0.92f, 0.5f);
                    var botA = RingPoint(i, sides, radii[i], -0.5f);
                    var botB = RingPoint(next, sides, radii[next], -0.5f);
                    AddColoredTriangle(vertices, colors, triangles, new Vector3(0f, 0.5f, 0f), topB, topA, topCol, topCol, topCol);
                    AddColoredQuad(vertices, colors, triangles, botA, botB, topB, topA, rimCol, topCol);
                }

                plateauSlabMesh = BuildColored("SceneryPlateauSlab", vertices, colors, triangles);
                return plateauSlabMesh;
            }
        }

        private static Vector3 RingPoint(int i, int sides, float radius, float y)
        {
            var angle = i * Mathf.PI * 2f / sides;
            return new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius);
        }

        private static void AddColoredTriangle(List<Vector3> vertices, List<Color> colors, List<int> triangles,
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

        private static void AddColoredQuad(List<Vector3> vertices, List<Color> colors, List<int> triangles,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color botColor, Color topColor)
        {
            AddColoredTriangle(vertices, colors, triangles, a, d, c, botColor, topColor, topColor);
            AddColoredTriangle(vertices, colors, triangles, a, c, b, botColor, topColor, botColor);
        }

        private static void AddFacetedRod(List<Vector3> vertices, List<Color> colors, List<int> triangles,
            Vector3 from, Vector3 to, float radiusFrom, float radiusTo, Color color, int sides)
        {
            var dir = (to - from).normalized;
            var side = Vector3.Cross(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            var up = Vector3.Cross(side, dir);
            var dark = color * 0.88f;

            for (var s = 0; s < sides; s++)
            {
                var u0 = s * Mathf.PI * 2f / sides;
                var u1 = (s + 1) * Mathf.PI * 2f / sides;
                var n0 = side * Mathf.Cos(u0) + up * Mathf.Sin(u0);
                var n1 = side * Mathf.Cos(u1) + up * Mathf.Sin(u1);
                AddColoredQuad(vertices, colors, triangles,
                    from + n0 * radiusFrom, from + n1 * radiusFrom,
                    to + n1 * radiusTo, to + n0 * radiusTo,
                    dark, color);
                AddColoredTriangle(vertices, colors, triangles, to, to + n0 * radiusTo, to + n1 * radiusTo, color, color, color);
            }
        }

        private static void AddCurvedTube(List<Vector3> vertices, List<Color> colors, List<int> triangles,
            Vector3[] centers, float[] radii, Color[] cols, int sides)
        {
            var ringPoints = new Vector3[centers.Length, sides];
            for (var i = 0; i < centers.Length; i++)
            {
                var dir = (centers[Mathf.Min(i + 1, centers.Length - 1)] - centers[Mathf.Max(i - 1, 0)]).normalized;
                var side = Vector3.Cross(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
                var up = Vector3.Cross(side, dir);
                for (var s = 0; s < sides; s++)
                {
                    var u = s * Mathf.PI * 2f / sides;
                    ringPoints[i, s] = centers[i] + (side * Mathf.Cos(u) + up * Mathf.Sin(u)) * radii[i];
                }
            }

            for (var i = 0; i < centers.Length - 1; i++)
            {
                for (var s = 0; s < sides; s++)
                {
                    var next = (s + 1) % sides;
                    AddColoredQuad(vertices, colors, triangles,
                        ringPoints[i, s], ringPoints[i, next],
                        ringPoints[i + 1, next], ringPoints[i + 1, s],
                        cols[i], cols[i + 1]);
                }
            }

            var last = centers.Length - 1;
            for (var s = 0; s < sides; s++)
            {
                var next = (s + 1) % sides;
                AddColoredTriangle(vertices, colors, triangles, centers[last], ringPoints[last, s], ringPoints[last, next], cols[last], cols[last], cols[last]);
            }
        }

        private static Mesh BuildColored(string name, List<Vector3> vertices, List<Color> colors, List<int> triangles)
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
