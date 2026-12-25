using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TowerDefense.Runtime
{
    /// <summary>
    /// Shared stylized scenery materials (StyleScenery) and soft ground-contact ambient-occlusion
    /// decals (GroundContactShadow) that anchor towers, palisade walls, trees and boulders into the terrain.
    /// </summary>
    public static class GroundContactShadow
    {
        public const string ObjectName = "GroundContactShadow";

        private static Mesh discMesh;
        private static Mesh stripMesh;
        private static Shader contactShader;
        private static Shader sceneryShader;
        private static readonly Dictionary<int, Material> ContactMaterials = new();
        private static readonly Dictionary<int, Material> SceneryMaterials = new();

        public static Material SceneryVertexMaterial(float shadowStrength = 0.38f, float groundShade = 0.20f) =>
            SceneryMaterial(Color.white, shadowStrength, groundShade);

        public static Material SceneryMaterial(Color tint, float shadowStrength = 0.38f, float groundShade = 0.20f)
        {
            var key = HashKey(tint, shadowStrength, groundShade);
            if (SceneryMaterials.TryGetValue(key, out var existing) && existing != null)
            {
                return existing;
            }

            if (sceneryShader == null)
            {
                sceneryShader = Resources.Load<Shader>("StyleScenery") ?? Shader.Find("TowerDefense/StyleScenery");
            }

            if (sceneryShader == null)
            {
                return BootstrapMaterials.Get(tint);
            }

            var material = new Material(sceneryShader)
            {
                name = "StyleScenery",
                enableInstancing = true
            };
            material.SetColor("_Color", tint);
            material.SetFloat("_ShadowStrength", shadowStrength);
            material.SetFloat("_GroundShade", groundShade);
            SceneryMaterials[key] = material;
            return material;
        }

        public static GameObject AttachDisc(Transform parent, Vector3 localPosition, float radiusX, float radiusZ, float strength = 1f, float yOffset = 0.022f)
        {
            if (parent == null || radiusX <= 0.01f || radiusZ <= 0.01f)
            {
                return null;
            }

            var material = GetContactMaterial(strength);
            if (material == null)
            {
                return null;
            }

            var go = new GameObject(ObjectName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(localPosition.x, yOffset, localPosition.z);
            go.transform.localScale = new Vector3(radiusX, 1f, radiusZ);
            go.AddComponent<MeshFilter>().sharedMesh = DiscMesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go;
        }

        public static GameObject AttachStrip(Transform parent, Vector3 localPosition, float width, float depth, float strength = 1f, float yOffset = 0.022f)
        {
            if (parent == null || width <= 0.01f || depth <= 0.01f)
            {
                return null;
            }

            var material = GetContactMaterial(strength);
            if (material == null)
            {
                return null;
            }

            var go = new GameObject(ObjectName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(localPosition.x, yOffset, localPosition.z);
            go.transform.localScale = new Vector3(width, 1f, depth);
            go.AddComponent<MeshFilter>().sharedMesh = StripMesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go;
        }

        private static Material GetContactMaterial(float strength)
        {
            var bucket = Mathf.Clamp(Mathf.RoundToInt(strength * 20f), 1, 40);
            if (ContactMaterials.TryGetValue(bucket, out var existing) && existing != null)
            {
                return existing;
            }

            if (contactShader == null)
            {
                contactShader = Resources.Load<Shader>("GroundContactShadow") ?? Shader.Find("TowerDefense/GroundContactShadow");
            }

            if (contactShader == null)
            {
                return null;
            }

            var material = new Material(contactShader)
            {
                name = $"GroundContactShadow_{bucket}",
                enableInstancing = true
            };
            var alpha = Mathf.Clamp01(0.32f * (bucket / 20f));
            material.SetColor("_Color", new Color(0.07f, 0.05f, 0.04f, alpha));
            ContactMaterials[bucket] = material;
            return material;
        }

        private static Mesh DiscMesh
        {
            get
            {
                if (discMesh != null)
                {
                    return discMesh;
                }

                const int sides = 14;
                var vertices = new List<Vector3>(1 + sides * 3);
                var colors = new List<Color>(1 + sides * 3);
                var triangles = new List<int>(sides * 15);

                vertices.Add(Vector3.zero);
                colors.Add(new Color(1f, 1f, 1f, 1f));

                var ringRadii = new[] { 0.50f, 0.78f, 1.00f };
                var ringAlphas = new[] { 0.85f, 0.36f, 0.00f };

                for (var r = 0; r < ringRadii.Length; r++)
                {
                    for (var s = 0; s < sides; s++)
                    {
                        var angle = s * Mathf.PI * 2f / sides;
                        vertices.Add(new Vector3(Mathf.Cos(angle) * ringRadii[r], 0f, Mathf.Sin(angle) * ringRadii[r]));
                        colors.Add(new Color(1f, 1f, 1f, ringAlphas[r]));
                    }
                }

                // Inner fan
                for (var s = 0; s < sides; s++)
                {
                    var next = (s + 1) % sides;
                    triangles.Add(0);
                    triangles.Add(1 + next);
                    triangles.Add(1 + s);
                }

                // Outer fade rings
                for (var r = 0; r < ringRadii.Length - 1; r++)
                {
                    var innerBase = 1 + r * sides;
                    var outerBase = 1 + (r + 1) * sides;
                    for (var s = 0; s < sides; s++)
                    {
                        var next = (s + 1) % sides;
                        triangles.Add(innerBase + s);
                        triangles.Add(innerBase + next);
                        triangles.Add(outerBase + next);
                        triangles.Add(innerBase + s);
                        triangles.Add(outerBase + next);
                        triangles.Add(outerBase + s);
                    }
                }

                discMesh = new Mesh { name = "GroundContactDisc" };
                discMesh.SetVertices(vertices);
                discMesh.SetColors(colors);
                discMesh.SetTriangles(triangles, 0);
                discMesh.RecalculateBounds();
                return discMesh;
            }
        }

        private static Mesh StripMesh
        {
            get
            {
                if (stripMesh != null)
                {
                    return stripMesh;
                }

                // Feathered 3x3 quad grid in [-0.5, 0.5] x [-0.5, 0.5]
                var xs = new[] { -0.50f, -0.40f, 0.40f, 0.50f };
                var zs = new[] { -0.50f, -0.24f, 0.24f, 0.50f };
                var xa = new[] { 0f, 1f, 1f, 0f };
                var za = new[] { 0f, 1f, 1f, 0f };

                var vertices = new List<Vector3>(16);
                var colors = new List<Color>(16);
                var triangles = new List<int>(54);

                for (var iz = 0; iz < 4; iz++)
                {
                    for (var ix = 0; ix < 4; ix++)
                    {
                        vertices.Add(new Vector3(xs[ix], 0f, zs[iz]));
                        colors.Add(new Color(1f, 1f, 1f, xa[ix] * za[iz]));
                    }
                }

                for (var iz = 0; iz < 3; iz++)
                {
                    for (var ix = 0; ix < 3; ix++)
                    {
                        var a = iz * 4 + ix;
                        var b = a + 1;
                        var c = a + 4;
                        var d = c + 1;
                        triangles.Add(a);
                        triangles.Add(c);
                        triangles.Add(b);
                        triangles.Add(b);
                        triangles.Add(c);
                        triangles.Add(d);
                    }
                }

                stripMesh = new Mesh { name = "GroundContactStrip" };
                stripMesh.SetVertices(vertices);
                stripMesh.SetColors(colors);
                stripMesh.SetTriangles(triangles, 0);
                stripMesh.RecalculateBounds();
                return stripMesh;
            }
        }

        private static int HashKey(Color c, float shadowStrength, float groundShade)
        {
            unchecked
            {
                var h = 17;
                h = h * 31 + Mathf.RoundToInt(c.r * 255f);
                h = h * 31 + Mathf.RoundToInt(c.g * 255f);
                h = h * 31 + Mathf.RoundToInt(c.b * 255f);
                h = h * 31 + Mathf.RoundToInt(shadowStrength * 100f);
                h = h * 31 + Mathf.RoundToInt(groundShade * 100f);
                return h;
            }
        }
    }
}
