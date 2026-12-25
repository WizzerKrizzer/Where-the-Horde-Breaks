using UnityEngine;

namespace TowerDefense.Runtime
{
    /// <summary>
    /// The cavemen's cave (the Meshy "Primal Cave Dwelling", user 2026-11-11), when installed
    /// (Tools/Animation/install_cave.sh into the git-ignored Resources/Meshy): it stands back from the
    /// tower's spot with its mouth facing the road, and the cavemen come out of its mouth.
    /// </summary>
    public static class CaveVisual
    {
        private const string Folder = "Meshy/";
        // TEMPORARY: the cave's depth on the map (front of its floor to the back of its rocks).
        public const float Depth = 6.5f;
        // The cave's mouth: this share of its depth back from the front of its floor (the fire pit
        // lies before it); and deep inside, under its rocks, where the cavemen come from.
        private const float MouthBack = 0.36f;
        private const float InsideBack = 0.62f;
        // Its front this far out from the tower's spot towards the road, as the mammoth's pen.
        private const float FrontAhead = 0.3f;

        /// <summary>The cave on the map beside the road, or null when the model is not installed.</summary>
        public static GameObject TryCreate(Transform parent, Vector3 spot, Vector3 outward, out Vector3 mouth, out Vector3 inside)
        {
            mouth = spot;
            inside = spot;
            var prefab = Resources.Load<GameObject>(Folder + "cave");
            var shader = Shader.Find("TowerDefense/StyleSkinned");
            if (prefab == null || shader == null)
            {
                return null;
            }

            var material = new Material(shader) { name = "Cave" };
            material.SetTexture("_MainTex", Resources.Load<Texture2D>(Folder + "cave-tex"));
            var pivot = new GameObject("Cave");
            pivot.transform.SetParent(parent, false);
            var cave = Object.Instantiate(prefab, pivot.transform, false);
            var bounds = new Bounds();
            var first = true;
            foreach (var renderer in cave.GetComponentsInChildren<Renderer>())
            {
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (first)
                {
                    bounds = renderer.bounds;
                    first = false;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            // The model's middle over the pivot and its floor on the ground. Its mouth faces +Z.
            cave.transform.localPosition = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);
            var scale = Depth / Mathf.Max(0.01f, bounds.size.z);
            pivot.transform.localScale = Vector3.one * scale;
            outward.y = 0f;
            var facing = outward.sqrMagnitude > 1e-6f ? outward.normalized : Vector3.forward;
            var front = spot + facing * FrontAhead;
            pivot.transform.SetPositionAndRotation(front - facing * Depth * 0.5f, Quaternion.LookRotation(facing, Vector3.up));
            mouth = front - facing * Depth * MouthBack;
            mouth.y = spot.y;
            inside = front - facing * Depth * InsideBack;
            inside.y = spot.y;

            // Warm hearth glow right outside the cave mouth so the cave reads clearly from high camera.
            AddHearthFire(pivot.transform, front - facing * (Depth * 0.22f) + Vector3.up * 0.04f);
            // Soft ground-contact darkening under the cave rock footprint.
            GroundContactShadow.AttachDisc(pivot.transform, Vector3.zero, (Depth * 0.62f) / scale, (Depth * 0.60f) / scale, 1.15f, 0.022f / scale);
            return pivot;
        }

        private static Material hearthGlowMaterial;

        private static void AddHearthFire(Transform parent, Vector3 worldPos)
        {
            var hearth = new GameObject("CaveHearth");
            hearth.transform.position = worldPos;
            hearth.transform.SetParent(parent, true);

            // Warm ember bed disc.
            var embers = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            embers.name = "Embers";
            embers.transform.SetParent(hearth.transform, false);
            embers.transform.localScale = new Vector3(0.92f, 0.04f, 0.92f);
            foreach (var c in embers.GetComponents<Component>())
            {
                if (c != null && c.GetType().Name.Contains("Collider"))
                {
                    Object.Destroy(c);
                }
            }
            var emberRenderer = embers.GetComponent<Renderer>();
            emberRenderer.sharedMaterial = BootstrapMaterials.GetUnlit(new Color(0.95f, 0.42f, 0.12f, 1f));
            emberRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Additive warm ground glow disc via StyleGlow.shader.
            var glowShader = Shader.Find("TowerDefense/StyleGlow");
            if (glowShader != null)
            {
                if (hearthGlowMaterial == null)
                {
                    hearthGlowMaterial = new Material(glowShader) { name = "CaveHearthGlow" };
                    hearthGlowMaterial.SetColor("_Color", new Color(1f, 0.46f, 0.12f, 0.52f));
                    hearthGlowMaterial.SetFloat("_Flicker", 0.28f);
                }

                var glow = new GameObject("HearthGlow");
                glow.transform.SetParent(hearth.transform, false);
                glow.transform.localPosition = Vector3.up * 0.025f;
                glow.transform.localScale = Vector3.one * 3.4f;
                glow.AddComponent<MeshFilter>().sharedMesh = LowPolyShapes.Disc;
                var glowRenderer = glow.AddComponent<MeshRenderer>();
                glowRenderer.sharedMaterial = hearthGlowMaterial;
                glowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                glowRenderer.receiveShadows = false;
            }

            // Flickering dynamic point light illuminating nearby cavemen, cave rocks, and road.
            DynamicLightManager.RegisterEmitter(
                hearth.transform,
                Vector3.up * 0.55f,
                new Color(1f, 0.52f, 0.16f),
                radius: 4.8f,
                intensity: 0.72f,
                flickerAmount: 0.22f,
                flickerSpeed: 8.5f);

            // Flickering flame tongues via FlameVisual (reuses existing flame system).
            var flameHolder = new GameObject("Flame");
            flameHolder.transform.SetParent(hearth.transform, false);
            flameHolder.transform.localPosition = Vector3.up * 0.06f;
            flameHolder.transform.localScale = Vector3.one * 1.15f;
            flameHolder.AddComponent<FlameVisual>();
        }
    }
}
