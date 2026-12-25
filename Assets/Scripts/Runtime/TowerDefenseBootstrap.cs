using System.Collections.Generic;
using TowerDefense.Data;
using TowerDefense.Input;
using TowerDefense.Simulation;
using TowerDefense.UI;
using UnityEngine;

namespace TowerDefense.Runtime
{
    public sealed class TowerDefenseBootstrap : MonoBehaviour
    {
        private Camera mainCamera;
        private TopDownCameraController cameraController;
        private GameObject mapRoot;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureRuntimeBootstrap()
        {
            if (FindAnyObjectByType<TowerDefenseBootstrap>() != null)
            {
                return;
            }

            new GameObject("TowerDefenseBootstrap").AddComponent<TowerDefenseBootstrap>();
        }

        private void Awake()
        {
            ConfigureRuntimePerformanceDefaults();
            var content = SampleContent.Create();
            var camera = CreateCamera();
            mainCamera = camera;
            CreateLight();
            DynamicLightManager.EnsureInitialized();
            var route = LoadLevelMap(content.Level);

            var input = gameObject.AddComponent<PlayerInputRouter>();
            input.Initialize(camera);

            cameraController = gameObject.AddComponent<TopDownCameraController>();
            cameraController.Initialize(camera, input);
            ApplyLevelCamera(content.Level);

            var enemyManager = new GameObject("EnemyManager").AddComponent<EnemyManager>();
            var hordeManager = new GameObject("HordeEnemyManager").AddComponent<HordeEnemyManager>();
            var corpseManager = new GameObject("EnemyCorpses").AddComponent<EnemyCorpseManager>();
            enemyManager.SetCorpseManager(corpseManager);
            enemyManager.SetHordePrototype(hordeManager);
            var towerManager = new GameObject("TowerManager").AddComponent<TowerManager>();
            var activeWeapon = new GameObject("ActiveWeapon").AddComponent<ActiveWeaponController>();
            activeWeapon.Initialize(enemyManager, input, towerManager, cameraController);
            var popups = new GameObject("WorldPopups").AddComponent<WorldPopupManager>();
            popups.Initialize(camera);

            var session = gameObject.AddComponent<GameSession>();
            session.Initialize(
                content.Levels,
                content.Level,
                content.SkillTree,
                route,
                LoadLevelMap,
                content.Towers,
                enemyManager,
                towerManager,
                activeWeapon,
                popups,
                input);

            var placementFeedback = new GameObject("TowerPlacementFeedback").AddComponent<TowerPlacementFeedback>();
            placementFeedback.Initialize(session, input, towerManager);

            RuntimeHud.Create(session, input, towerManager, enemyManager, activeWeapon);
        }

        private static void ConfigureRuntimePerformanceDefaults()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
        }

        private PathRoute LoadLevelMap(LevelDefinition level)
        {
            if (mapRoot != null)
            {
                Destroy(mapRoot);
            }

            mapRoot = new GameObject("LevelMap");
            CreateGround(mapRoot.transform, level);
            var route = CreatePath(level, mapRoot.transform);
            if (level != null && (level.sceneryLayout == 1 || level.sceneryLayout == 2 || level.sceneryLayout == 3 || level.sceneryLayout == 4))
            {
                var size = level.groundSize;
                var center = level.groundCenter;
                var area = new Rect(center.x - size.x * 0.5f, center.z - size.z * 0.5f, size.x, size.z);
                if (level.sceneryLayout == 1)
                {
                    LevelScenery.CreateLevelOne(mapRoot.transform, route, area);
                }
                else if (level.sceneryLayout == 4)
                {
                    LevelScenery.CreateSplitValley(mapRoot.transform, route, area);
                }
                else
                {
                    LevelScenery.CreateStoneGorge(mapRoot.transform, route, area, level.sceneryLayout != 3);
                }
            }

            if (level != null && level.wallHealth > 0f && route.HasUsableRoute)
            {
                LevelWall.CreateForRoute(mapRoot.transform, route, level.wallDistanceFromEnd,
                    level.wallHealth, level.roadWidth);
            }

            ApplyLevelCamera(level);
            return route;
        }

        private void ApplyLevelCamera(LevelDefinition level)
        {
            if (level == null || mainCamera == null)
            {
                return;
            }

            mainCamera.transform.position = level.cameraPosition;
            mainCamera.fieldOfView = level.cameraFieldOfView;
            cameraController?.ApplyView(level.cameraPosition, level.cameraFieldOfView, level.cameraMinHeight, level.cameraMaxHeight, level.cameraPanSpeed, level.cameraMouseDragSensitivity, level.cameraMinBounds, level.cameraMaxBounds);
        }

        private static Camera CreateCamera()
        {
            var camera = Camera.main;
            var go = camera != null ? camera.gameObject : new GameObject("Main Camera");
            go.tag = "MainCamera";
            camera ??= go.AddComponent<Camera>();
            camera.transform.position = new Vector3(0f, 24f, -20f);
            camera.transform.rotation = Quaternion.Euler(75f, 0f, 0f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = PlaceholderPalette.Background;
            camera.fieldOfView = 45f;
            camera.orthographic = true;
            camera.orthographicSize = 24f / Mathf.Sin(75f * Mathf.Deg2Rad) * Mathf.Tan(22.5f * Mathf.Deg2Rad);
            return camera;
        }

        private static void CreateLight()
        {
            var lights = FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            Light light = null;
            for (var i = 0; i < lights.Length; i++)
            {
                if (lights[i].type == LightType.Directional)
                {
                    light = lights[i];
                    break;
                }
            }

            var go = light != null ? light.gameObject : new GameObject("Sun");
            light ??= go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.08f;
            light.color = new Color(1.00f, 0.96f, 0.89f);
            light.shadows = LightShadows.Soft;
            light.shadowStrength = .7f;
            light.shadowBias = .035f;
            light.shadowNormalBias = .18f;
            go.transform.rotation = Quaternion.Euler(52f, -38f, 0f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.38f, 0.36f, 0.33f);
            RenderSettings.sun = light;
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowDistance = 110f;
        }

        private static void CreateGround(Transform parent, LevelDefinition level)
        {
            if (level != null && level.useCircularArena)
            {
                var arenaGround = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                arenaGround.name = "BuildableGround";
                arenaGround.transform.SetParent(parent, false);
                arenaGround.transform.position = level.groundCenter;
                var groundRadius = Mathf.Max(2f, level.arenaRadius + 5f);
                arenaGround.transform.localScale = new Vector3(groundRadius * 2f, 0.05f, groundRadius * 2f);
                arenaGround.GetComponent<Renderer>().material = BootstrapMaterials.Get(PlaceholderPalette.Dark);
                RemovePrimitiveCollider(arenaGround);
                return;
            }

            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "BuildableGround";
            ground.transform.SetParent(parent, false);
            ground.transform.position = level != null ? level.groundCenter : new Vector3(0f, -0.08f, 1.5f);
            ground.transform.localScale = level != null ? level.groundSize : new Vector3(82f, 0.1f, 50f);
            ground.GetComponent<Renderer>().material = BootstrapMaterials.Get(PlaceholderPalette.Dark);
        }


        private static void RemovePrimitiveCollider(GameObject target)
        {
            var components = target.GetComponents<Component>();
            for (var i = 0; i < components.Length; i++)
            {
                var component = components[i];
                if (component != null && component.GetType().Name.Contains("Collider"))
                {
                    Destroy(component);
                }
            }
        }

        private static PathRoute CreatePath(LevelDefinition level, Transform parent)
        {
            var routeObject = new GameObject("PathRoute");
            routeObject.transform.SetParent(parent, false);
            var route = routeObject.AddComponent<PathRoute>();
            var points = level?.pathWaypoints != null && level.pathWaypoints.Length > 1
                ? level.pathWaypoints
                : new[]
            {
                new Vector3(-32f, 0f, 9.5f),
                new Vector3(-20.5f, 0f, 9.5f),
                new Vector3(-13.2f, 0f, 9.2f),
                new Vector3(-13.2f, 0f, -7.8f),
                new Vector3(3.8f, 0f, -7.8f),
                new Vector3(3.8f, 0f, 10.2f),
                new Vector3(15.6f, 0f, 10.2f),
                new Vector3(26.5f, 0f, 10.2f)
            };

            var roadWidth = Mathf.Max(1f, level != null ? level.roadWidth : 5.4f);
            var waypointWidths = ResolveWaypointWidths(points, level?.pathWaypointWidths, roadWidth);
            var useSquareCorners = level != null && level.useSquarePathCorners;
            route.SetWaypoints(points, waypointWidths);
            route.SetSquareCorners(useSquareCorners);
            if (level != null && level.useCircularArena)
            {
                CreateCircularArenaVisual(parent, points[0], Mathf.Max(1f, level.arenaRadius));
                return route;
            }

            if (level?.secondaryPathWaypoints != null && level.secondaryPathWaypoints.Length > 1)
            {
                var secondaryWidths = ResolveWaypointWidths(
                    level.secondaryPathWaypoints,
                    level.secondaryPathWaypointWidths,
                    roadWidth);
                route.SetSecondaryWaypoints(level.secondaryPathWaypoints, secondaryWidths);
            }
            if (level?.tertiaryPathWaypoints != null && level.tertiaryPathWaypoints.Length > 1)
            {
                var tertiaryWidths = ResolveWaypointWidths(
                    level.tertiaryPathWaypoints,
                    level.tertiaryPathWaypointWidths,
                    roadWidth);
                route.SetTertiaryWaypoints(level.tertiaryPathWaypoints, tertiaryWidths);
            }
            if (level?.quaternaryPathWaypoints != null && level.quaternaryPathWaypoints.Length > 1)
            {
                var quaternaryWidths = ResolveWaypointWidths(
                    level.quaternaryPathWaypoints,
                    level.quaternaryPathWaypointWidths,
                    roadWidth);
                route.SetQuaternaryWaypoints(level.quaternaryPathWaypoints, quaternaryWidths);
            }

            RoadSurface.Create(parent, route, level);
            return route;
        }

        private static void CreateCircularArenaVisual(Transform parent, Vector3 center, float radius)
        {
            CreateArenaDisc(parent, "ArenaContactShadow", center, radius + 0.45f, 0.002f,
                BootstrapMaterials.Get(PlaceholderPalette.Dark));
            CreateArenaDisc(parent, "ArenaFloor", center, radius, 0.092f,
                BootstrapMaterials.Get(PlaceholderPalette.Road));

            var boundary = new GameObject("ArenaBoundary");
            boundary.transform.SetParent(parent, false);
            var line = boundary.AddComponent<LineRenderer>();
            const int segmentCount = 96;
            line.useWorldSpace = true;
            line.loop = true;
            line.positionCount = segmentCount;
            line.widthMultiplier = 0.22f;
            line.numCornerVertices = 2;
            line.material = BootstrapMaterials.Get(PlaceholderPalette.Ground);
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            for (var i = 0; i < segmentCount; i++)
            {
                var angle = i * Mathf.PI * 2f / segmentCount;
                line.SetPosition(i, center + new Vector3(Mathf.Cos(angle) * radius, 0.165f, Mathf.Sin(angle) * radius));
            }
        }

        private static void CreateArenaDisc(
            Transform parent,
            string name,
            Vector3 center,
            float radius,
            float height,
            Material material)
        {
            var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            disc.name = name;
            disc.transform.SetParent(parent, false);
            disc.transform.position = center + Vector3.up * height;
            disc.transform.localScale = new Vector3(radius * 2f, 0.025f, radius * 2f);
            disc.GetComponent<Renderer>().material = material;
            RemovePrimitiveCollider(disc);
        }

        private static float[] ResolveWaypointWidths(Vector3[] points, float[] authoredWidths, float fallbackWidth)
        {
            var widths = new float[points.Length];
            for (var i = 0; i < widths.Length; i++)
            {
                widths[i] = authoredWidths != null && authoredWidths.Length == points.Length
                    ? Mathf.Max(1f, authoredWidths[i])
                    : fallbackWidth;
            }

            return widths;
        }
    }

    internal sealed class SampleContent
    {
        public LevelDefinition Level { get; private set; }
        // The former Level 1 wave (170 Goblin Runners and 45 Orc Brutes), for tests on the Level 1
        // road now that the level itself has no enemies.
        public WaveDefinition LevelOneTestWave { get; private set; }
        // The former Level 1 road and settings, for the tests built on them (not a level of the game).
        public LevelDefinition LevelOneTestLevel { get; private set; }
        // Not in any level yet: the fourth prehistoric map is still being designed.
        public EnemyDefinition PrehistoricBoss { get; private set; }
        public IReadOnlyList<LevelDefinition> Levels { get; private set; }
        public SkillTreeDefinition SkillTree { get; private set; }
        public IReadOnlyList<TowerDefinition> Towers { get; private set; }

        public static SampleContent Create()
        {
            var balanceTuning = BalanceTuningJson.Load();
            // Half the old 5.35 m/s (user, 2026-11-13: "twice as slow", with the new goblin model).
            var runner = CreateEnemy("runner", "Goblin Runner", EnemyRole.Runner,
                "Fast and fragile. Dangerous in large groups because it slips past slow towers.",
                "Weak to rapid-fire towers, bends with overlapping coverage, and well-timed spear throws.",
                12f, 2.675f, 1, 1, PlaceholderPalette.Enemy, 0.36f);
            var brute = CreateEnemy("brute", "Orc Brute", EnemyRole.Heavy,
                "Slow but durable. It soaks repeated hits and punishes weak single-target damage.",
                "Weak to heavy single-target damage and long-range focus fire before it reaches the gate.",
                // 2.14: about 20% slower than the goblin's 2.675 (user, 2026-11-15; it was 2.28).
                72f, 2.14f, 2, 4, PlaceholderPalette.Enemy, 0.4875f);
            // Its own model in the horde, 2.5 m tall (user, 2026-11-15; it was about 2 m), its body in
            // the crowd wider by as much (visualScale 0.4875, was 0.39).
            brute.hordeBody = HordeBody.Brute;
            var shaman = CreateEnemy("shaman", "Prehistoric Shaman", EnemyRole.Support,
                "Walks behind Brutes, heals up to 18 nearby allies for 22% max HP every 2.4 s (prioritising Brutes, never itself or other Shamans), and strikes defenders from 5.5 m with its staff.",
                "Zero armour and 45 HP: snipe with the active spear, pierce/shrapnel, or scatter it away from Brutes with the Mammoth.",
                45f, 2.35f, 1, 5, new Color(0.22f, 0.72f, 0.36f, 1f), 0.52f);
            var vampire = CreateEnemy("vampire", "Vampire", EnemyRole.Saboteur,
                "A duelist that hunts allied troops. Damaging allied units heals it and can raise its maximum health.",
                "Weak to ranged focus fire before it reaches your frontline.",
                48f, 3.55f, 2, 5, PlaceholderPalette.Enemy, 0.52f);
            var harpy = CreateEnemy("harpy", "Harpy", EnemyRole.Flying,
                "Flying enemy. It ignores ground pressure and can only be hit by anti-air towers or archers.",
                "Weak to Archer Towers, Ballistae, and Archer units from barracks.",
                24f, 4.2f, 1, 3, PlaceholderPalette.Enemy, 0.44f);
            var zombie = CreateEnemy("zombie", "Gravebound Zombie", EnemyRole.Undead,
                "Slow undead. The first time it falls, it rises once more at half health.",
                "Weak to sustained damage after its revival has been spent.",
                34f, 2.05f, 1, 2, PlaceholderPalette.Enemy, 0.5f);
            // The prehistoric boss, on the era's last map (docs/Handoff.md): big, heavy, slow, with a
            // lot of health and no special skills. Nothing pushes it; cavemen and the mammoth only
            // slow it. Its look and race are not decided yet. TEMPORARY numbers until balancing.
            var prehistoricBoss = CreateEnemy("prehistoric_boss", "Prehistoric Boss", EnemyRole.Boss,
                "A huge, slow brute leading the horde. Nothing can push it, and the cavemen only slow it down.",
                "Weak to heavy single hits: Spear Throwers are the main damage against it.",
                1500f, 1.5f, 10, 50, PlaceholderPalette.Enemy, 1.1f);
            prehistoricBoss.mass = 20f;
            prehistoricBoss.cannotBePushed = true;
            prehistoricBoss.passesBlockers = true;
            prehistoricBoss.attackDamage = 8f;
            prehistoricBoss.attackInterval = 1.2f;
            // The prehistoric era has only the Runner, the Brute and the Shaman; these three come in
            // the medieval era (docs/Handoff.md, 2026-11-08).
            vampire.eraIndex = (int)EraId.Medieval;
            harpy.eraIndex = (int)EraId.Medieval;
            zombie.eraIndex = (int)EraId.Medieval;
            runner.mass = 1f;
            // One damage to a wall per blow (user, 2026-11-17: level 1). TEMPORARY.
            runner.wallDamageMultiplier = 0.5f;
            // A blow at the wall every 1 s, not 0.9 s (user, 2026-11-18).
            runner.attackInterval = 1f;
            // The Brute hits a little harder than the Runner; its strength is that it lasts
            // (docs/Handoff.md). TEMPORARY value until balancing.
            brute.alliedDamageMultiplier = 1.3f;
            brute.wallDamageMultiplier = 1.8f;
            brute.mass = 3f;
            // Slower, heavier blows (user, 2026-11-16): one every 1.8 s instead of 0.9, each twice
            // as hard, so the damage over time stays as it was. TEMPORARY until balancing.
            brute.attackInterval = 1.8f;
            brute.attackDamage = 4f;
            shaman.healsEnemies = true;
            shaman.healAmount = 0.22f;
            shaman.healInterval = 2.4f;
            shaman.healRadius = 4.025f;
            shaman.mass = 1.6f;
            shaman.rewardMass = 5f;
            shaman.armor = 0f;
            shaman.attackDamage = 2f;
            shaman.attackInterval = 2f;
            shaman.alliedDamageMultiplier = 1f;
            shaman.wallDamageMultiplier = 0.5f;
            vampire.alliedDamageMultiplier = 2.1f;
            vampire.drainsAllies = true;
            vampire.drainHealMultiplier = 1.4f;
            vampire.mass = 2f;
            harpy.isFlying = true;
            harpy.mass = 1f;
            zombie.revivesOnce = true;
            zombie.infectsAllies = true;
            zombie.mass = 1.4f;

            var archer = CreateTower("archer", "Archer Tower", TowerRole.ArcherLine,
                "Reliable rapid-fire turret. Good against steady streams and weak enemies, but struggles with heavy targets.",
                "Weak against high-health enemies and dense waves once too many targets pass through at once.",
                (int)EraId.Medieval, 1, 7f, 4.2f, 1f / 2.3f, 18f, PlaceholderPalette.Tower);
            archer.canHitFlying = true;
            var ballista = CreateTower("ballista", "Ballista", TowerRole.ArtilleryLine,
                "Long-range heavy hitter. Excellent against brutes and priority targets, but its slow rate can waste shots on swarms.",
                "Weak against fast swarms, overkill on tiny enemies, and enemies that slip past between shots.",
                (int)EraId.Medieval, 1, 11f, 16f, 1f / 0.7f, 14f, PlaceholderPalette.Tower);
            ballista.canHitFlying = true;
            ballista.flyThroughShot = true;
            // Prehistoric era (user, 2026-11-07): Slingers (to come) evolve into the Archer Tower,
            // Spear Throwers into the Ballista and the Tamed Mammoth into a war elephant.
            var spearThrower = CreateTower("spear_thrower", "Spear Throwers", TowerRole.ArtilleryLine,
                "Hunters hurl long spears with atlatls. Long range and heavy hits; each spear flies on along its line past the target.",
                "Weak against fast swarms: the throws are slow, and goblins slip past between spears.",
                (int)EraId.Prehistoric, 1, 9.5f, 15.5f, balanceTuning.towers.spearBaseFireInterval, 24f, PlaceholderPalette.Tower);
            // The spear flies at 24 m/s, as hard as the hunter's swing looks (it was 12; user,
            // 2026-11-11). TEMPORARY.
            spearThrower.canHitFlying = true;
            spearThrower.flyThroughShot = true;
            // User, 2026-11-08: up to 3 hunters on a rock outcrop; they aim at the heaviest goblin
            // first (the boss, brutes). Knockback size is TEMPORARY.
            spearThrower.throwsSpears = true;
            spearThrower.crewSize = 1;
            spearThrower.pierce = Mathf.Max(0, balanceTuning.towers.spearBasePierce);
            spearThrower.heavyDamageMultiplier = Mathf.Max(1f, balanceTuning.towers.spearBaseHeavyMult);
            spearThrower.defaultTargetingMode = TowerTargetingMode.Heaviest;
            spearThrower.knockbackDistance = 0.35f;
            spearThrower.nextEvolution = ballista;
            // Fast, regular throws with small damage: they finish off the goblins that slipped past
            // the mammoth (docs/Handoff.md). TEMPORARY numbers until balancing.
            var slingers = CreateTower("slingers", "Slingers", TowerRole.ArcherLine,
                "Hunters whirl slings and pelt the road with stones. Fast, steady throws with small hits; they finish off goblins that slip past.",
                "Weak against tough enemies: each stone hits lightly.",
                (int)EraId.Prehistoric, 0, 6.5f, 6f, 1f / (1.15f * 1.15f), 16f, PlaceholderPalette.Tower);
            slingers.nextEvolution = archer;
            // Level 1 (user, 2026-11-18): only the first tipi, 2 slingers, a stone of 6 (was 4),
            // throwing 30% and then twice 15% faster than their 2.6 s throw allows two (every 0.76 s,
            // was 1.3 s): the throw itself plays that much faster. Quick Slings speeds it up more;
            // Extra Slinger adds throwers for Challenge Sigils. None can be built until bought: the first tower costs 1 Kill Essence
            // (Slingers), the next three come with More Towers. TEMPORARY numbers.
            slingers.crewSize = 2;
            // Cavemen with bones come out of a cave beside the road and hold the goblins back; they
            // hit lightly, holding is their job. One at first, up to five with upgrades; one shared
            // timer brings the next one only while fewer than the maximum are out (docs/Handoff.md,
            // user 2026-11-08). TEMPORARY numbers until balancing.
            var cave = CreateTower("cave", "Cave", TowerRole.BarracksLine,
                "A cave beside the road. Cavemen with bones come out and hold the goblins back on the road.",
                "Weak against thick hordes and heavy enemies: the cavemen hold, but hit lightly.",
                (int)EraId.Prehistoric, 1, 8.0f, 0f, 1f, 0f, PlaceholderPalette.Tower);
            cave.behavior = TowerBehavior.Barracks;
            cave.barracksUnitType = AlliedUnitType.Caveman;
            cave.barracksCapacity = 1;
            // A new caveman 50% faster: every 5.3 s instead of 8 (user, 2026-11-11). TEMPORARY.
            cave.barracksRespawnSeconds = 8f / 1.5f;
            // 40 health and 3 a blow (user, 2026-11-27; were 26 and 2).
            cave.alliedUnitHealth = balanceTuning.towers.cavemanBaseHp;
            cave.alliedUnitDamage = balanceTuning.towers.cavemanBaseDamage;
            // Each caveman holds up to five goblins in front of him, the chief fifteen (user, 2026-11-27). TEMPORARY.
            cave.alliedUnitBlockCapacity = 5f;
            // Slower, heavier blows; the chief's hurt up to two goblins at once.
            cave.alliedUnitAttackInterval = 1.1f;
            cave.alliedUnitSplashTargets = 2; // the chief's blow: 2 goblins
            cave.alliedUnitMoveSpeed = 2.2f;
            cave.alliedUnitAggroRange = 6f;
            var mammoth = CreateTower("mammoth", "Tamed Mammoth", TowerRole.ControlLine,
                "A mammoth waits in its pen beside the road. When goblins come near, it charges along the road into them, trampling and throwing the horde aside until the crowd slows it to a halt. Then it fights where it stands until it falls, and a new mammoth takes its place.",
                "Weak against thick hordes: they stop the charge early, and the road is open until the next mammoth is ready.",
                (int)EraId.Prehistoric, 1, 8f, balanceTuning.towers.mammothBaseDamage, balanceTuning.towers.mammothBaseCooldown, 0f, PlaceholderPalette.Tower);
            mammoth.behavior = TowerBehavior.Charge;
            // A stronger base mammoth (user, 2026-12-02: no mammoth build won level 2 in the
            // calculator): 12 damage (was 9), the next one in 3.5 s (was 7), holds 24 goblins (was 8).
            mammoth.beastHealth = balanceTuning.towers.mammothBaseHealth;
            mammoth.beastBlockCapacity = 12f;
            mammoth.slamDamageMultiplier = 2.0f;
            // The trample throws goblins into the air: in a jammed road they fly over the crowd
            // instead of having nowhere to go (user, 2026-11-07).
            mammoth.knockbackDistance = 1.0f;
            mammoth.knockbackLaunch = 0.8f;
            // The longest charge, on an empty road; a crowd stops it much sooner (user, 2026-11-07).
            mammoth.chargeDistance = 24f;
            // 30% slower than the first 9 m/s (user, 2026-11-11). TEMPORARY.
            mammoth.chargeSpeed = 6.3f;
            // Wide enough to reach the whole road: the horde hugs the inside of bends, and the beast
            // runs down the middle.
            mammoth.chargeRadius = 2.6f;
            var bell = CreateTower("bell", "Bell Tower", TowerRole.ControlLine,
                "A lookout and alarm tower. Once tuned, its ringing slows a capped amount of enemies in its radius.",
                "Weak against very dense hordes until its slow capacity is upgraded.",
                (int)EraId.Medieval, 1, 6.5f, 2.4f, 0.24f, 22f, PlaceholderPalette.Tower);
            bell.behavior = TowerBehavior.SlowAura;
            var catapult = CreateTower("catapult", "Catapult", TowerRole.ArtilleryLine,
                "Throws boulders in a high arc. When a boulder lands, it damages enemies in an area and knocks survivors outward.",
                "Weak against single fast enemies because the shot lands where the target was when fired.",
                (int)EraId.Medieval, 1, 9.5f, 7.5f, 2.8f, 8.5f, PlaceholderPalette.Tower, ProjectilePattern.ArcSplash, 1.75f, 1.15f, 1.65f);
            var barrier = CreateTower("barrier", "Timber Barrier", TowerRole.BarrierLine,
                "A physical barricade that can be placed on the path. It absorbs enemy attacks until destroyed.",
                "Weak to enemies that specialize in breaking walls, especially orcs.",
                (int)EraId.Medieval, 1, 1.4f, 0f, 1f, 0f, PlaceholderPalette.Tower);
            barrier.behavior = TowerBehavior.Barrier;
            barrier.health = 65f;
            var knightBarracks = CreateTower("knight_barracks", "Knight Barracks", TowerRole.BarracksLine,
                "Spawns knights that hold the line and fight enemies in melee.",
                "Weak to enemies that specialize in killing allied troops.",
                (int)EraId.Medieval, 1, 3.2f, 0f, 1f, 0f, PlaceholderPalette.Tower);
            knightBarracks.behavior = TowerBehavior.Barracks;
            knightBarracks.barracksUnitType = AlliedUnitType.Knight;
            knightBarracks.alliedUnitHealth = 26f;
            knightBarracks.alliedUnitDamage = 4.5f;
            knightBarracks.alliedUnitBlockCapacity = 3f;
            knightBarracks.alliedUnitMoveSpeed = 3.2f;
            knightBarracks.alliedUnitAggroRange = 6f;
            var archerBarracks = CreateTower("archer_barracks", "Archer Post", TowerRole.BarracksLine,
                "Spawns archers that stand beside the road and fire arrows into the path.",
                "Weak to future ranged enemies and enemies that bypass the melee line.",
                (int)EraId.Medieval, 1, 3.8f, 0f, 1f, 0f, PlaceholderPalette.Tower);
            archerBarracks.behavior = TowerBehavior.Barracks;
            archerBarracks.barracksUnitType = AlliedUnitType.Archer;
            archerBarracks.alliedUnitCanHitFlying = true;
            archerBarracks.alliedUnitRange = 3.4f;
            archerBarracks.alliedUnitHealth = 16f;
            archerBarracks.alliedUnitDamage = 3.2f;
            archerBarracks.alliedUnitBlockCapacity = 0f;
            archerBarracks.alliedUnitMoveSpeed = 3f;
            archerBarracks.alliedUnitAggroRange = 7f;
            var paladinBarracks = CreateTower("paladin_barracks", "Paladin Chapter", TowerRole.BarracksLine,
                "Spawns a durable paladin. Paladins take more space but bring higher defense.",
                "Weak because each paladin takes extra capacity and respawns slowly.",
                (int)EraId.Medieval, 1, 3.2f, 0f, 1f, 0f, PlaceholderPalette.Tower);
            paladinBarracks.behavior = TowerBehavior.Barracks;
            paladinBarracks.barracksUnitType = AlliedUnitType.Paladin;
            paladinBarracks.barracksCapacity = 2;
            paladinBarracks.alliedUnitSlots = 2;
            paladinBarracks.alliedUnitHealth = 44f;
            paladinBarracks.alliedUnitDamage = 5.8f;
            paladinBarracks.alliedUnitDefense = 1.4f;
            paladinBarracks.alliedUnitBlockCapacity = 10f;
            paladinBarracks.alliedUnitMoveSpeed = 2.65f;
            paladinBarracks.alliedUnitAggroRange = 6f;
            paladinBarracks.barracksRespawnSeconds = 12f;

            var wave = ScriptableObject.CreateInstance<WaveDefinition>();
            wave.id = "wave_01";
            wave.totalEnemyCount = 215;
            wave.spawnInterval = 0.5f;
            wave.randomSpawnBurstMin = 3;
            wave.randomSpawnBurstMax = 8;
            wave.enforceSpawnClearance = true;
            wave.entries = BuildLevelOneWaveEntries(runner, brute);

            // Level 1 (user, 2026-11-17): one wave that never pauses, about 200 Goblin Runners in a
            // random stream of about 10 a second (so about 20 s), 50% faster than the runner's base speed. The player builds before the start and only
            // throws spears during the run. TEMPORARY numbers until balancing.
            var levelOneWave = ScriptableObject.CreateInstance<WaveDefinition>();
            levelOneWave.id = "wave_01_continuous";
            levelOneWave.totalEnemyCount = 200;
            levelOneWave.spawnInterval = 1f;
            // A steady, random stream of about 10 a second, not a burst every second (user, 2026-11-17).
            levelOneWave.continuousSpawnRate = 10f;
            levelOneWave.enemySpeedMultiplier = 1.5f;
            // 4 m/s for real (user, 2026-11-17), and along an edge for about 5 m before walking
            // back to the middle of the road.
            levelOneWave.walkAtFullSpeed = true;
            // Each goblin between 8 and 14 health (user, 2026-11-18), not all 12.
            levelOneWave.runnerHealthMin = 8f;
            levelOneWave.runnerHealthMax = 14f;
            levelOneWave.edgeWalkBeforeCentre = 5f;
            levelOneWave.enforceSpawnClearance = true;
            levelOneWave.roadHalfWidth = 2f;
            levelOneWave.hordeNavigationMode = HordeNavigationMode.Corridor;
            levelOneWave.entries = new[] { new WaveEntry { enemy = runner, count = 200 } };
            // Level 1's hard challenge (user, 2026-11-19): 400 goblins coming twice as fast.
            var levelOneDoubleWave = UnityEngine.Object.Instantiate(levelOneWave);
            levelOneDoubleWave.id = "wave_01_double";
            levelOneDoubleWave.totalEnemyCount = 400;
            levelOneDoubleWave.continuousSpawnRate = 20f;
            levelOneDoubleWave.entries = new[] { new WaveEntry { enemy = runner, count = 400 } };

            var level = ScriptableObject.CreateInstance<LevelDefinition>();
            level.id = "level_01";
            level.displayName = "Broken Green Pass";
            // One life: the first goblin through the broken wall loses the run (user, 2026-11-17).
            level.startingLives = 1;
            level.wave = levelOneWave;
            level.useDataHordePrototype = true;
            level.wallHealth = 20f;
            // At the map's right edge (user, 2026-11-17); the road goes on past the screen.
            level.wallDistanceFromEnd = 8.5f;
            level.sceneryLayout = 1;
            level.pathWaypoints = CreateLevelOnePath();
            level.useSquarePathCorners = true;
            level.roadWidth = 4f;
            level.groundCenter = new Vector3(-3.5f, -0.08f, 0f);
            level.groundSize = new Vector3(33f, 0.1f, 24f);
            level.environmentTilePackage = EnvironmentTilePackageId.Prehistoric;
            level.cameraPosition = new Vector3(-3.5f, 30f, -21f);
            level.cameraFieldOfView = 45f;
            level.cameraMinHeight = 8f;
            level.cameraMaxHeight = 60f;
            level.cameraPanSpeed = 26f;
            level.cameraMouseDragSensitivity = 3.35f;
            level.cameraMinBounds = new Vector2(-24f, -16f);
            level.cameraMaxBounds = new Vector2(17f, 16f);
            level.firstClearReward = new CurrencyAmount(CurrencyType.VictorySigil, 1);
            level.replayReward = new CurrencyAmount(CurrencyType.KillEssence, 8);
            level.bossClearReward = new CurrencyAmount(CurrencyType.BossCore, 1);
            level.challengeReward = new CurrencyAmount(CurrencyType.ChallengeToken, 1);
            level.recommendedTactics = "Goblins pile up where the road turns: put slingers there.";
            // Level 1's challenges (user, 2026-11-19): open after its first win, picked before a run,
            // each paid once in Challenge Sigils. Each gives a budget to spend on a fresh tree (user,
            // 2026-11-19). Bot-tuned 2026-11-25 (mean of 20 ladders): easy try 1, medium ~3, hard ~8-9. TEMPORARY rules, budgets and rewards.
            level.challenges = new[]
            {
                new ChallengeRule { id = "small_outpost", difficulty = "Easy", displayName = "Small Outpost", description = "at most 3 towers",
                    maxTowers = 3, reward = new CurrencyAmount(CurrencyType.ChallengeToken, 1),
                    budget = new[] { new CurrencyAmount(CurrencyType.KillEssence, 185), new CurrencyAmount(CurrencyType.ChallengeToken, 1) } },
                new ChallengeRule { id = "no_spear", difficulty = "Medium", displayName = "No Spear", description = "the spear is not thrown",
                    disallowActiveWeapon = true, reward = new CurrencyAmount(CurrencyType.ChallengeToken, 2),
                    // 3 Sigils to spend inside it (user, 2026-11-27; was 2).
                    budget = new[] { new CurrencyAmount(CurrencyType.KillEssence, 185), new CurrencyAmount(CurrencyType.ChallengeToken, 5) } },
                // 400 goblins in the time of 200, and no wall: one goblin through loses (user, 2026-11-19).
                new ChallengeRule { id = "double_horde", difficulty = "Hard", displayName = "Double Horde", description = "400 goblins, twice as fast, no wall",
                    disableWall = true, wave = levelOneDoubleWave, reward = new CurrencyAmount(CurrencyType.ChallengeToken, 3),
                    budget = new[] { new CurrencyAmount(CurrencyType.KillEssence, 460), new CurrencyAmount(CurrencyType.ChallengeToken, 6) } }
            };

            // Level 2, the stone gorge (Handoff 2026-11-22): two entrances at the top that merge, a
            // long straight down, a 2 m gap, then right to the wall. The goblins are level 1's,
            // 280 of them, half from each entrance, 10 a second. TEMPORARY until the bot calibrates it.
            var stoneGorgeWave = UnityEngine.Object.Instantiate(levelOneWave);
            stoneGorgeWave.id = "wave_02_stone_gorge";
            // 460 goblins and 36 brutes in about 26 s (user, 2026-11-23; 420 earlier that day): ~18 goblins and ~1.4 brutes
            // a second, scattered. TEMPORARY until the bot calibrates it.
            var gorgeRunners = balanceTuning.level2.runners > 0 ? balanceTuning.level2.runners : StoneGorgeRunners;
            var gorgeBrutes = balanceTuning.level2.brutes > 0 ? balanceTuning.level2.brutes : StoneGorgeBrutes;
            var gorgeSeconds = balanceTuning.level2.seconds > 0f ? balanceTuning.level2.seconds : 31f;
            stoneGorgeWave.continuousSpawnRate = (gorgeRunners + gorgeBrutes) / gorgeSeconds;
            // The Orc Brute's numbers decided on 2026-11-22 (Handoff), on a copy so the test maps keep
            // the old brute: 88 to 116 health (user, 2026-11-23; was 72), 2.04 m/s (20% faster than 1.7, user 2026-11-23; the wave's 1.5 times faster walk included), a blow
            // every 1.8 s, 8 to the one in front and 4 to up to two behind it, 3 to the wall, paid
            // like 6 goblins. TEMPORARY until the bot calibrates it.
            var gorgeBrute = UnityEngine.Object.Instantiate(brute);
            gorgeBrute.name = "brute";
            // 1.3 times the health and 20% smaller (user, 2026-11-27; were 88 to 116, scale 0.4875).
            // Then 20% less health and 20% slower (user, 2026-12-02; were 114 to 151, 2.04 m/s).
            // Step 1 Level 2 rebalance (2026-12-06): fewer goblins (445) and tougher Brutes (53, ~137-181 HP, 5 wall dmg)
            // so Cave, Spear Throwers, and Mammoth are all viable while pure Slingers struggle.
            gorgeBrute.maxHealth = balanceTuning.level2.bruteHpMax;
            gorgeBrute.randomHealthMin = balanceTuning.level2.bruteHpMin;
            gorgeBrute.randomHealthMax = balanceTuning.level2.bruteHpMax;
            gorgeBrute.armor = balanceTuning.level2.bruteArmor;
            gorgeBrute.slowResistance = balanceTuning.level2.bruteSlowResistance;
            gorgeBrute.visualScale = 0.50f;
            gorgeBrute.speed = 1.7f * 1.2f * 0.8f / stoneGorgeWave.enemySpeedMultiplier;
            gorgeBrute.attackInterval = 1.8f;
            gorgeBrute.attackDamage = 8f;
            gorgeBrute.alliedDamageMultiplier = 1f;
            gorgeBrute.splashDamage = 4f;
            gorgeBrute.wallDamageMultiplier = balanceTuning.level2.bruteWallDamage / gorgeBrute.attackDamage;
            gorgeBrute.rewardMass = balanceTuning.level2.bruteRewardMass;
            stoneGorgeWave.entries = BuildStoneGorgeWaveEntries(runner, gorgeBrute, gorgeRunners, gorgeBrutes);
            stoneGorgeWave.totalEnemyCount = gorgeRunners + gorgeBrutes;

            var stoneGorge = ScriptableObject.CreateInstance<LevelDefinition>();
            stoneGorge.id = "level_02";
            stoneGorge.displayName = "Stone Gorge";
            stoneGorge.startingLives = 1;
            stoneGorge.wave = stoneGorgeWave;
            stoneGorge.useDataHordePrototype = true;
            stoneGorge.wallHealth = 20f;
            // The wall at x 38, 14 m before the road's end (user, 2026-11-27; was 24 m, at x 28).
            // The wall at x 38, 2.5 m before the road's end (road ends right after the wall).
            stoneGorge.wallDistanceFromEnd = 2.5f;
            stoneGorge.sceneryLayout = 2;
            stoneGorge.pathWaypoints = CreateStoneGorgePath(true);
            stoneGorge.pathWaypointWidths = CreateStoneGorgeWidths();
            stoneGorge.secondaryPathWaypoints = CreateStoneGorgePath(false);
            stoneGorge.secondaryPathWaypointWidths = CreateStoneGorgeWidths();
            stoneGorge.useSquarePathCorners = true;
            stoneGorge.roadWidth = 4f;
            // Light gravel on grey rock, not level 1's brown dirt.
            stoneGorge.roadDirtColor = new Color(0.56f, 0.53f, 0.47f, 1f);
            stoneGorge.groundColor = new Color(0.33f, 0.32f, 0.31f, 1f);
            stoneGorge.groundCenter = new Vector3(7f, -0.08f, -4f);
            stoneGorge.groundSize = new Vector3(52f, 0.1f, 42f);
            stoneGorge.environmentTilePackage = EnvironmentTilePackageId.Prehistoric;
            stoneGorge.cameraPosition = new Vector3(9f, 52f, -38f);
            stoneGorge.cameraFieldOfView = 45f;
            stoneGorge.cameraMinHeight = 8f;
            stoneGorge.cameraMaxHeight = 70f;
            stoneGorge.cameraPanSpeed = 30f;
            // Twice level 1's mouse drag: the gorge is bigger (user, 2026-11-26; was 3.8).
            stoneGorge.cameraMouseDragSensitivity = 7.6f;
            stoneGorge.cameraMinBounds = new Vector2(-22f, -30f);
            stoneGorge.cameraMaxBounds = new Vector2(36f, 22f);
            stoneGorge.firstClearReward = new CurrencyAmount(CurrencyType.VictorySigil, 1);
            stoneGorge.replayReward = new CurrencyAmount(CurrencyType.KillEssence, 8);
            stoneGorge.bossClearReward = new CurrencyAmount(CurrencyType.BossCore, 1);
            stoneGorge.challengeReward = new CurrencyAmount(CurrencyType.ChallengeToken, 1);
            stoneGorge.recommendedTactics = "Two streams meet at the top: hold the long straight and the narrow gap.";

            var stoneGorgeGiantHuntMap = UnityEngine.Object.Instantiate(stoneGorge);
            stoneGorgeGiantHuntMap.id = "level_02_giant_hunt";
            stoneGorgeGiantHuntMap.pathWaypoints = CreateStoneGorgeSmoothPath(true);
            stoneGorgeGiantHuntMap.pathWaypointWidths = null;
            stoneGorgeGiantHuntMap.secondaryPathWaypoints = CreateStoneGorgeSmoothPath(false);
            stoneGorgeGiantHuntMap.secondaryPathWaypointWidths = null;
            stoneGorgeGiantHuntMap.useSquarePathCorners = false;
            stoneGorgeGiantHuntMap.sceneryLayout = 3;

            var stoneGorgeGiantHuntWave = UnityEngine.Object.Instantiate(stoneGorgeWave);
            stoneGorgeGiantHuntWave.id = "wave_02_giant_hunt";
            stoneGorgeGiantHuntWave.totalEnemyCount = 3160 + 200;
            stoneGorgeGiantHuntWave.continuousSpawnRate = 3360f / 15f;
            stoneGorgeGiantHuntWave.entries = BuildStoneGorgeWaveEntries(runner, gorgeBrute, 3160, 200);

            var avalancheRunner = UnityEngine.Object.Instantiate(runner);
            avalancheRunner.name = runner.name;
            avalancheRunner.maxHealth *= 1.15f;
            var avalancheBrute = UnityEngine.Object.Instantiate(gorgeBrute);
            avalancheBrute.name = gorgeBrute.name;
            avalancheBrute.maxHealth *= 1.15f;
            avalancheBrute.randomHealthMin *= 1.15f;
            avalancheBrute.randomHealthMax *= 1.15f;

            var stoneGorgeAvalancheWave = UnityEngine.Object.Instantiate(stoneGorgeWave);
            stoneGorgeAvalancheWave.id = "wave_02_avalanche";
            stoneGorgeAvalancheWave.totalEnemyCount = 1820 + 117;
            stoneGorgeAvalancheWave.continuousSpawnRate = 1937f / 24f;
            stoneGorgeAvalancheWave.enemySpeedMultiplier *= 1.2f;
            if (stoneGorgeAvalancheWave.randomEnemySpeedMin > 0f)
            {
                stoneGorgeAvalancheWave.randomEnemySpeedMin *= 1.2f;
                stoneGorgeAvalancheWave.randomEnemySpeedMax *= 1.2f;
            }
            stoneGorgeAvalancheWave.runnerHealthMin *= 1.15f;
            stoneGorgeAvalancheWave.runnerHealthMax *= 1.15f;
            stoneGorgeAvalancheWave.entries = BuildStoneGorgeWaveEntries(avalancheRunner, avalancheBrute, 1820, 117);

            stoneGorge.challenges = new[]
            {
                new ChallengeRule
                {
                    id = "untouched_barrier",
                    difficulty = "Easy",
                    displayName = "Untouched Barrier",
                    description = "no wall: one enemy through loses; at most 1 cave",
                    disableWall = true,
                    maxCaves = 1,
                    reward = new CurrencyAmount(CurrencyType.ChallengeToken, 2),
                    budget = new[]
                    {
                        new CurrencyAmount(CurrencyType.VictorySigil, 1),
                        new CurrencyAmount(CurrencyType.KillEssence, 1150),
                        new CurrencyAmount(CurrencyType.ChallengeToken, 4)
                    }
                },
                new ChallengeRule
                {
                    id = "giant_hunt",
                    difficulty = "Medium",
                    displayName = "Giant Hunt",
                    description = "3160 goblins & 200 brutes in 15 s; maxed spear & wall, no budget",
                    maxActiveWeaponTree = true,
                    maxWallTree = true,
                    wave = stoneGorgeGiantHuntWave,
                    mapOverride = stoneGorgeGiantHuntMap,
                    reward = new CurrencyAmount(CurrencyType.ChallengeToken, 3),
                    budget = System.Array.Empty<CurrencyAmount>()
                },
                new ChallengeRule
                {
                    id = "gorge_avalanche",
                    difficulty = "Hard",
                    displayName = "Gorge Avalanche",
                    description = "1820 goblins & 117 brutes (+15% HP, +20% speed) in 24 s, at most 4 towers",
                    maxTowers = 4,
                    wave = stoneGorgeAvalancheWave,
                    mapOverride = stoneGorgeGiantHuntMap,
                    reward = new CurrencyAmount(CurrencyType.ChallengeToken, 4),
                    budget = new[]
                    {
                        new CurrencyAmount(CurrencyType.VictorySigil, 2),
                        new CurrencyAmount(CurrencyType.KillEssence, 2200),
                        new CurrencyAmount(CurrencyType.ChallengeToken, 9)
                    }
                }
            };

            var levelTwoWave = ScriptableObject.CreateInstance<WaveDefinition>();
            levelTwoWave.id = "wave_02_placeholder";
            levelTwoWave.totalEnemyCount = 10000;
            levelTwoWave.spawnInterval = 0.009f;
            levelTwoWave.randomSpawnBurstMin = 5;
            levelTwoWave.randomSpawnBurstMax = 12;
            levelTwoWave.useEndpointSeeking = true;
            levelTwoWave.enforceSpawnClearance = true;
            levelTwoWave.enemyScaleMultiplier = 0.7f;
            levelTwoWave.enemyInertiaMultiplier = 1.35f;
            levelTwoWave.enemyMassMultiplier = 1.3f;
            levelTwoWave.collisionPressureMultiplier = 1.2f;
            levelTwoWave.roadHalfWidth = 15f;
            // Level 2 keeps the reference crowd physics, but navigation is constrained to
            // the authored roads. Open-field flow remains available for a separate level.
            levelTwoWave.hordeNavigationMode = HordeNavigationMode.Corridor;
            levelTwoWave.entries = new[]
            {
                new WaveEntry { enemy = runner, count = 10000 }
            };

            var levelTwo = ScriptableObject.CreateInstance<LevelDefinition>();
            // The old level 2, now a test map (2026-11-22): the capture tests still use it.
            levelTwo.id = "test_lanes";
            levelTwo.displayName = "Three-Lane Horde Test";
            levelTwo.startingLives = 12;
            levelTwo.preventLifeLoss = true;
            levelTwo.wave = levelTwoWave;
            levelTwo.useDataHordePrototype = true;
            levelTwo.pathWaypoints = CreateLevelTwoPath();
            levelTwo.pathWaypointWidths = CreateLevelTwoPathWidths();
            levelTwo.secondaryPathWaypoints = CreateLevelTwoUpperPath();
            levelTwo.secondaryPathWaypointWidths = CreateLevelTwoPathWidths();
            levelTwo.tertiaryPathWaypoints = CreateLevelTwoLowerPath();
            levelTwo.tertiaryPathWaypointWidths = CreateLevelTwoPathWidths();
            levelTwo.groundCenter = new Vector3(0f, -0.08f, 0f);
            levelTwo.groundSize = new Vector3(126f, 0.1f, 70f);
            levelTwo.environmentTilePackage = EnvironmentTilePackageId.Prehistoric;
            levelTwo.cameraPosition = new Vector3(0f, 42f, -32f);
            levelTwo.cameraFieldOfView = 50f;
            levelTwo.cameraMinHeight = 10f;
            levelTwo.cameraMaxHeight = 88f;
            levelTwo.cameraPanSpeed = 38f;
            levelTwo.cameraMouseDragSensitivity = 4.75f;
            levelTwo.cameraMinBounds = new Vector2(-62f, -34f);
            levelTwo.cameraMaxBounds = new Vector2(62f, 34f);
            levelTwo.firstClearReward = new CurrencyAmount(CurrencyType.VictorySigil, 1);
            levelTwo.replayReward = new CurrencyAmount(CurrencyType.KillEssence, 12);
            levelTwo.bossClearReward = new CurrencyAmount(CurrencyType.BossCore, 1);
            levelTwo.challengeReward = new CurrencyAmount(CurrencyType.ChallengeToken, 1);
            levelTwo.recommendedTactics = "Horde stress test: 10,000 heavier, high-inertia enemies split between three three-metre lanes before merging into a three-metre finish.";

            var levelTwoPointOneWave = ScriptableObject.CreateInstance<WaveDefinition>();
            levelTwoPointOneWave.id = "wave_02_1_three_exit";
            levelTwoPointOneWave.totalEnemyCount = 10000;
            levelTwoPointOneWave.spawnInterval = 0.009f;
            levelTwoPointOneWave.randomSpawnBurstMin = 5;
            levelTwoPointOneWave.randomSpawnBurstMax = 12;
            levelTwoPointOneWave.useEndpointSeeking = true;
            levelTwoPointOneWave.enforceSpawnClearance = true;
            levelTwoPointOneWave.enemyScaleMultiplier = 0.7f;
            levelTwoPointOneWave.enemyInertiaMultiplier = 1.35f;
            levelTwoPointOneWave.enemyMassMultiplier = 1.3f;
            levelTwoPointOneWave.collisionPressureMultiplier = 1.2f;
            levelTwoPointOneWave.roadHalfWidth = 15f;
            levelTwoPointOneWave.hordeNavigationMode = HordeNavigationMode.Corridor;
            levelTwoPointOneWave.entries = new[]
            {
                new WaveEntry { enemy = runner, count = 10000 }
            };

            var levelTwoPointOne = ScriptableObject.CreateInstance<LevelDefinition>();
            levelTwoPointOne.id = "level_02_1";
            levelTwoPointOne.displayName = "Three-Exit Horde Flow Test";
            levelTwoPointOne.startingLives = 12;
            levelTwoPointOne.preventLifeLoss = true;
            levelTwoPointOne.wave = levelTwoPointOneWave;
            levelTwoPointOne.useDataHordePrototype = true;
            levelTwoPointOne.pathWaypoints = CreateLevelTwoPath();
            levelTwoPointOne.pathWaypointWidths = CreateLevelTwoPathWidths();
            levelTwoPointOne.secondaryPathWaypoints = CreateLevelTwoThreeExitUpperPath();
            levelTwoPointOne.secondaryPathWaypointWidths = CreateLevelTwoPathWidths();
            levelTwoPointOne.tertiaryPathWaypoints = CreateLevelTwoThreeExitLowerPath();
            levelTwoPointOne.tertiaryPathWaypointWidths = CreateLevelTwoPathWidths();
            levelTwoPointOne.groundCenter = new Vector3(0f, -0.08f, 0f);
            levelTwoPointOne.groundSize = new Vector3(126f, 0.1f, 70f);
            levelTwoPointOne.environmentTilePackage = EnvironmentTilePackageId.Prehistoric;
            levelTwoPointOne.cameraPosition = new Vector3(0f, 42f, -32f);
            levelTwoPointOne.cameraFieldOfView = 50f;
            levelTwoPointOne.cameraMinHeight = 10f;
            levelTwoPointOne.cameraMaxHeight = 88f;
            levelTwoPointOne.cameraPanSpeed = 38f;
            levelTwoPointOne.cameraMouseDragSensitivity = 4.75f;
            levelTwoPointOne.cameraMinBounds = new Vector2(-62f, -34f);
            levelTwoPointOne.cameraMaxBounds = new Vector2(62f, 34f);
            levelTwoPointOne.firstClearReward = new CurrencyAmount(CurrencyType.VictorySigil, 1);
            levelTwoPointOne.replayReward = new CurrencyAmount(CurrencyType.KillEssence, 12);
            levelTwoPointOne.bossClearReward = new CurrencyAmount(CurrencyType.BossCore, 1);
            levelTwoPointOne.challengeReward = new CurrencyAmount(CurrencyType.ChallengeToken, 1);
            levelTwoPointOne.recommendedTactics = "Control test: the same 10,000-enemy entrance and middle as Level 2, but each lane keeps an equal three-metre exit instead of merging.";

            var levelThreeWave = UnityEngine.Object.Instantiate(levelOneWave);
            levelThreeWave.id = "wave_03_split_valley";
            levelThreeWave.continuousSpawnRate = 0f;
            levelThreeWave.enforceSpawnClearance = true;
            var levelThreeRunner = UnityEngine.Object.Instantiate(runner);
            levelThreeRunner.name = "runner_level_03";
            levelThreeRunner.armor = 0f;
            var levelThreeBrute = UnityEngine.Object.Instantiate(gorgeBrute);
            levelThreeBrute.name = "brute_level_03";
            levelThreeBrute.maxHealth = 210f;
            levelThreeBrute.randomHealthMin = 165f;
            levelThreeBrute.randomHealthMax = 210f;
            levelThreeBrute.armor = 65f;
            levelThreeBrute.slowResistance = 0.75f;
            levelThreeBrute.speed = 1.65f / levelThreeWave.enemySpeedMultiplier;
            levelThreeBrute.rewardMass = 4f;
            var levelThreeShaman = UnityEngine.Object.Instantiate(shaman);
            levelThreeShaman.name = "shaman_level_03";
            levelThreeShaman.maxHealth = 85f;
            levelThreeShaman.randomHealthMin = 85f;
            levelThreeShaman.randomHealthMax = 85f;
            levelThreeShaman.armor = 0f;
            levelThreeShaman.speed = 2.35f / levelThreeWave.enemySpeedMultiplier;
            levelThreeWave.entries = BuildSplitValleyWaveEntries(levelThreeRunner, levelThreeBrute, levelThreeShaman);
            levelThreeWave.totalEnemyCount = 1518;

            var levelThree = ScriptableObject.CreateInstance<LevelDefinition>();
            levelThree.id = "level_03";
            levelThree.displayName = "Split Valley";
            levelThree.startingLives = 1;
            levelThree.wave = levelThreeWave;
            levelThree.useDataHordePrototype = true;
            levelThree.wallHealth = 20f;
            levelThree.wallDistanceFromEnd = 2.5f;
            levelThree.sceneryLayout = 4;
            levelThree.pathWaypoints = CreateLevelThreePath();
            levelThree.pathWaypointWidths = CreateLevelThreePrimaryWidths();
            levelThree.secondaryPathWaypoints = CreateLevelThreeSecondaryPath();
            levelThree.secondaryPathWaypointWidths = CreateLevelThreeSecondaryWidths();
            levelThree.tertiaryPathWaypoints = CreateLevelThreeAmbushPath();
            levelThree.tertiaryPathWaypointWidths = CreateLevelThreeAmbushWidths();
            levelThree.useSquarePathCorners = false;
            levelThree.roadWidth = 4f;
            // Warm ochre canyon clay on reddish-ochre prehistoric badlands rock.
            levelThree.roadDirtColor = new Color(0.58f, 0.45f, 0.34f, 1f);
            levelThree.groundColor = new Color(0.42f, 0.31f, 0.23f, 1f);
            levelThree.groundCenter = new Vector3(2f, -0.08f, -4f);
            levelThree.groundSize = new Vector3(96f, 0.1f, 54f);
            levelThree.environmentTilePackage = EnvironmentTilePackageId.Prehistoric;
            levelThree.cameraPosition = new Vector3(4f, 58f, -44f);
            levelThree.cameraFieldOfView = 48f;
            levelThree.cameraMinHeight = 10f;
            levelThree.cameraMaxHeight = 85f;
            levelThree.cameraPanSpeed = 36f;
            levelThree.cameraMouseDragSensitivity = 8f;
            levelThree.cameraMinBounds = new Vector2(-44f, -34f);
            levelThree.cameraMaxBounds = new Vector2(46f, 24f);
            levelThree.firstClearReward = new CurrencyAmount(CurrencyType.VictorySigil, 1);
            levelThree.replayReward = new CurrencyAmount(CurrencyType.KillEssence, 16);
            levelThree.bossClearReward = new CurrencyAmount(CurrencyType.BossCore, 1);
            levelThree.challengeReward = new CurrencyAmount(CurrencyType.ChallengeToken, 1);
            levelThree.recommendedTactics = "Double-hourglass canyon: two western streams collide in the cauldron, split around the central plateau, and face a southern ambush. Snipe Shamans behind the Brutes.";

            var levelThreeTripleAmbushWave = UnityEngine.Object.Instantiate(levelThreeWave);
            levelThreeTripleAmbushWave.id = "wave_03_triple_ambush";
            levelThreeTripleAmbushWave.entries = BuildSplitValleyTripleAmbushWaveEntries(levelThreeRunner, levelThreeBrute, levelThreeShaman);
            levelThreeTripleAmbushWave.totalEnemyCount = 2226;

            var levelThreeSurpriseWave = UnityEngine.Object.Instantiate(levelThreeWave);
            levelThreeSurpriseWave.id = "wave_03_surprise";
            levelThreeSurpriseWave.entries = BuildSplitValleySurpriseWaveEntries(levelThreeRunner, levelThreeBrute, levelThreeShaman);
            levelThreeSurpriseWave.totalEnemyCount = 3376;

            var levelThreeSurpriseMap = UnityEngine.Object.Instantiate(levelThree);
            levelThreeSurpriseMap.id = "level_03_surprise";
            levelThreeSurpriseMap.pathWaypointWidths = CreateLevelThreeSurprisePrimaryWidths();
            levelThreeSurpriseMap.secondaryPathWaypointWidths = CreateLevelThreeSurpriseSecondaryWidths();
            levelThreeSurpriseMap.tertiaryPathWaypointWidths = CreateLevelThreeSurpriseAmbushWidths();
            levelThreeSurpriseMap.quaternaryPathWaypoints = CreateLevelThreeSurpriseBypassPath();
            levelThreeSurpriseMap.quaternaryPathWaypointWidths = CreateLevelThreeSurpriseBypassWidths();

            levelThree.challenges = new[]
            {
                new ChallengeRule
                {
                    id = "triple_ambush",
                    difficulty = "Easy",
                    displayName = "Triple Ambush",
                    description = "southern ambush starts immediately with 3x enemies",
                    useDescriptionAsRuleLine = true,
                    wave = levelThreeTripleAmbushWave,
                    reward = new CurrencyAmount(CurrencyType.ChallengeToken, 3),
                    budget = new[]
                    {
                        new CurrencyAmount(CurrencyType.VictorySigil, 2),
                        new CurrencyAmount(CurrencyType.KillEssence, 2800),
                        new CurrencyAmount(CurrencyType.ChallengeToken, 8)
                    }
                },
                new ChallengeRule
                {
                    id = "blood_and_tusks",
                    difficulty = "Medium",
                    displayName = "Blood & Tusks",
                    description = "no Slingers, no Spear Throwers, no Auto Throw",
                    forbiddenTowerIds = new[] { "slingers", "spear_thrower" },
                    disallowAutoThrow = true,
                    reward = new CurrencyAmount(CurrencyType.ChallengeToken, 4),
                    budget = new[]
                    {
                        new CurrencyAmount(CurrencyType.VictorySigil, 2),
                        new CurrencyAmount(CurrencyType.KillEssence, 3400),
                        new CurrencyAmount(CurrencyType.ChallengeToken, 11)
                    }
                },
                new ChallengeRule
                {
                    id = "surprise",
                    difficulty = "Hard",
                    displayName = "Surprise",
                    description = "???",
                    useDescriptionAsRuleLine = true,
                    wave = levelThreeSurpriseWave,
                    mapOverride = levelThreeSurpriseMap,
                    reward = new CurrencyAmount(CurrencyType.ChallengeToken, 5),
                    budget = new[]
                    {
                        new CurrencyAmount(CurrencyType.VictorySigil, 3),
                        new CurrencyAmount(CurrencyType.KillEssence, 4600),
                        new CurrencyAmount(CurrencyType.ChallengeToken, 15)
                    }
                }
            };

            var levelFourWave = ScriptableObject.CreateInstance<WaveDefinition>();
            levelFourWave.id = "wave_04_stress_test";
            levelFourWave.totalEnemyCount = 10000;
            levelFourWave.spawnInterval = 0.24f;
            levelFourWave.randomSpawnBurstMin = 48;
            levelFourWave.randomSpawnBurstMax = 92;
            levelFourWave.useEndpointSeeking = true;
            levelFourWave.enforceSpawnClearance = true;
            levelFourWave.entries = BuildLevelFourStressWaveEntries(runner, brute, shaman, vampire, harpy, zombie);

            var levelFour = ScriptableObject.CreateInstance<LevelDefinition>();
            levelFour.id = "level_04";
            levelFour.displayName = "Stress Field: Ten Thousand";
            levelFour.startingLives = 30;
            levelFour.wave = levelFourWave;
            levelFour.pathWaypoints = CreateLevelFourPath();
            levelFour.groundCenter = new Vector3(0f, -0.08f, 0f);
            levelFour.groundSize = new Vector3(230f, 0.1f, 132f);
            levelFour.environmentTilePackage = EnvironmentTilePackageId.Prehistoric;
            levelFour.useDataHordePrototype = true;
            levelFour.cameraPosition = new Vector3(0f, 78f, -62f);
            levelFour.cameraFieldOfView = 54f;
            levelFour.cameraMinHeight = 16f;
            levelFour.cameraMaxHeight = 180f;
            levelFour.cameraPanSpeed = 72f;
            levelFour.cameraMouseDragSensitivity = 8.5f;
            levelFour.cameraMinBounds = new Vector2(-112f, -63f);
            levelFour.cameraMaxBounds = new Vector2(112f, 63f);
            levelFour.firstClearReward = new CurrencyAmount(CurrencyType.VictorySigil, 1);
            levelFour.replayReward = new CurrencyAmount(CurrencyType.KillEssence, 28);
            levelFour.bossClearReward = new CurrencyAmount(CurrencyType.BossCore, 1);
            levelFour.challengeReward = new CurrencyAmount(CurrencyType.ChallengeToken, 1);
            levelFour.recommendedTactics = "Prototype stress map. The route is oversized and the wave is intentionally excessive so horde rendering, simulation ticking, and endpoint-seeking crowd movement can be profiled under pressure.";

            var levelFiveWave = ScriptableObject.CreateInstance<WaveDefinition>();
            levelFiveWave.id = "wave_05_100k_stress_test";
            levelFiveWave.totalEnemyCount = 100000;
            // Keep the 54 metre entrance physically full without returning to the
            // near-instant spawn that produced jelly and frame spikes. About 62
            // agents every 0.09s yields ~700 agents/second and ~145s for all 100K.
            levelFiveWave.spawnInterval = 0.155f;
            levelFiveWave.randomSpawnBurstMin = 55;
            levelFiveWave.randomSpawnBurstMax = 70;
            levelFiveWave.useEndpointSeeking = true;
            levelFiveWave.enforceSpawnClearance = true;
            levelFiveWave.roadHalfWidth = 26.5f;
            levelFiveWave.entries = new[]
            {
                new WaveEntry { enemy = runner, count = 100000 }
            };

            var levelFive = ScriptableObject.CreateInstance<LevelDefinition>();
            levelFive.id = "level_05";
            levelFive.displayName = "Stress Field: Hundred Thousand";
            levelFive.startingLives = 100000;
            levelFive.wave = levelFiveWave;
            levelFive.pathWaypoints = CreateLevelFivePath();
            levelFive.roadWidth = 54f;
            levelFive.groundCenter = new Vector3(0f, -0.08f, 0f);
            levelFive.groundSize = new Vector3(400f, 0.1f, 360f);
            levelFive.environmentTilePackage = EnvironmentTilePackageId.WeatheredRoad;
            levelFive.useDataHordePrototype = true;
            levelFive.cameraPosition = new Vector3(0f, 150f, -155f);
            levelFive.cameraFieldOfView = 55f;
            levelFive.cameraMinHeight = 20f;
            levelFive.cameraMaxHeight = 360f;
            levelFive.cameraPanSpeed = 96f;
            levelFive.cameraMouseDragSensitivity = 10f;
            levelFive.cameraMinBounds = new Vector2(-190f, -170f);
            levelFive.cameraMaxBounds = new Vector2(190f, 170f);
            levelFive.firstClearReward = new CurrencyAmount(CurrencyType.VictorySigil, 1);
            levelFive.replayReward = new CurrencyAmount(CurrencyType.KillEssence, 40);
            levelFive.bossClearReward = new CurrencyAmount(CurrencyType.BossCore, 1);
            levelFive.challengeReward = new CurrencyAmount(CurrencyType.ChallengeToken, 1);
            levelFive.recommendedTactics = "Dedicated 100,000-enemy GPU stress test. The very long map and rapid batched spawn expose simulation, grid, rendering, combat-command, and frame-stability limits.";

            var levelSixWave = ScriptableObject.CreateInstance<WaveDefinition>();
            levelSixWave.id = "wave_06_right_angle_collision_test";
            levelSixWave.totalEnemyCount = 10000;
            levelSixWave.spawnInterval = 0.009f;
            levelSixWave.randomSpawnBurstMin = 5;
            levelSixWave.randomSpawnBurstMax = 12;
            levelSixWave.useEndpointSeeking = true;
            levelSixWave.enforceSpawnClearance = true;
            levelSixWave.enemyScaleMultiplier = 0.567f;
            levelSixWave.enemyInertiaMultiplier = 1.7f;
            levelSixWave.enemyMassMultiplier = 1.3f;
            levelSixWave.collisionPressureMultiplier = 1.2f;
            levelSixWave.spawnPackingMultiplier = 1.5f;
            levelSixWave.randomEnemySpeedMin = 5f;
            levelSixWave.randomEnemySpeedMax = 7f;
            levelSixWave.colorEnemiesBySpeed = true;
            levelSixWave.roadHalfWidth = 3f;
            levelSixWave.entries = new[]
            {
                new WaveEntry { enemy = runner, count = 10000 }
            };

            var levelSix = ScriptableObject.CreateInstance<LevelDefinition>();
            levelSix.id = "level_06";
            levelSix.displayName = "Right-Angle Collision Lab";
            levelSix.startingLives = 12;
            levelSix.preventLifeLoss = true;
            levelSix.wave = levelSixWave;
            levelSix.pathWaypoints = CreateLevelSixPath();
            levelSix.pathWaypointWidths = CreateLevelSixPathWidths();
            levelSix.roadWidth = 3f;
            levelSix.useSquarePathCorners = true;
            levelSix.groundCenter = new Vector3(0f, -0.08f, 3f);
            levelSix.groundSize = new Vector3(160f, 0.1f, 72f);
            levelSix.environmentTilePackage = EnvironmentTilePackageId.WeatheredRoad;
            levelSix.useDataHordePrototype = true;
            levelSix.cameraPosition = new Vector3(0f, 54f, -43f);
            levelSix.cameraFieldOfView = 52f;
            levelSix.cameraMinHeight = 12f;
            levelSix.cameraMaxHeight = 130f;
            levelSix.cameraPanSpeed = 52f;
            levelSix.cameraMouseDragSensitivity = 6f;
            levelSix.cameraMinBounds = new Vector2(-78f, -34f);
            levelSix.cameraMaxBounds = new Vector2(78f, 38f);
            levelSix.firstClearReward = new CurrencyAmount(CurrencyType.VictorySigil, 1);
            levelSix.replayReward = new CurrencyAmount(CurrencyType.KillEssence, 20);
            levelSix.bossClearReward = new CurrencyAmount(CurrencyType.BossCore, 1);
            levelSix.challengeReward = new CurrencyAmount(CurrencyType.ChallengeToken, 1);
            levelSix.recommendedTactics = "Collision lab: 10,000 high-inertia enemies enter through a six-metre opening before traversing the traced three-metre orthogonal route.";

            var levelSevenWave = ScriptableObject.CreateInstance<WaveDefinition>();
            levelSevenWave.id = "wave_07_explosion_physics_test";
            levelSevenWave.totalEnemyCount = 10000;
            // Keep this laboratory's bodies identical to the Level 2 queue.
            // The arena shape and Shockwave Bomb are the only test variables, so
            // its blast response can be compared directly with the choke point.
            levelSevenWave.spawnInterval = 0.009f;
            levelSevenWave.randomSpawnBurstMin = 5;
            levelSevenWave.randomSpawnBurstMax = 12;
            levelSevenWave.enforceSpawnClearance = true;
            levelSevenWave.stationaryArena = true;
            levelSevenWave.randomArenaMovement = false;
            levelSevenWave.centerSeekingArena = true;
            levelSevenWave.enemyScaleMultiplier = 0.7f;
            levelSevenWave.enemyInertiaMultiplier = 1.35f;
            levelSevenWave.enemyMassMultiplier = 1.3f;
            levelSevenWave.collisionPressureMultiplier = 1.2f;
            levelSevenWave.spawnPackingMultiplier = 1f;
            levelSevenWave.enemySpeedMultiplier = 1f;
            levelSevenWave.openingSpeedDuration = 0f;
            levelSevenWave.openingSpeedMultiplier = 1f;
            levelSevenWave.roadHalfWidth = 60f;
            levelSevenWave.entries = new[]
            {
                new WaveEntry { enemy = runner, count = 10000 }
            };

            var levelSeven = ScriptableObject.CreateInstance<LevelDefinition>();
            levelSeven.id = "level_07";
            levelSeven.displayName = "Explosion Physics Lab";
            levelSeven.startingLives = 10000;
            levelSeven.preventLifeLoss = true;
            levelSeven.wave = levelSevenWave;
            levelSeven.pathWaypoints = CreateLevelSevenPath();
            levelSeven.pathWaypointWidths = new[] { 120f, 120f };
            levelSeven.roadWidth = 120f;
            levelSeven.useCircularArena = true;
            levelSeven.arenaRadius = 60f;
            levelSeven.groundCenter = new Vector3(0f, -0.08f, 0f);
            levelSeven.groundSize = new Vector3(140f, 0.1f, 140f);
            levelSeven.environmentTilePackage = EnvironmentTilePackageId.Arena;
            levelSeven.useDataHordePrototype = true;
            levelSeven.cameraPosition = new Vector3(0f, 104f, -80f);
            levelSeven.cameraFieldOfView = 48f;
            levelSeven.cameraMinHeight = 24f;
            levelSeven.cameraMaxHeight = 270f;
            levelSeven.cameraPanSpeed = 108f;
            levelSeven.cameraMouseDragSensitivity = 6f;
            levelSeven.cameraMinBounds = new Vector2(-70f, -70f);
            levelSeven.cameraMaxBounds = new Vector2(70f, 70f);
            levelSeven.firstClearReward = new CurrencyAmount(CurrencyType.VictorySigil, 1);
            levelSeven.replayReward = new CurrencyAmount(CurrencyType.KillEssence, 20);
            levelSeven.bossClearReward = new CurrencyAmount(CurrencyType.BossCore, 1);
            levelSeven.challengeReward = new CurrencyAmount(CurrencyType.ChallengeToken, 1);
            levelSeven.recommendedTactics = "Explosion lab: the same 10,000 light runners and crowd envelope as Level 2 converge from the edge of a sealed circular arena. Use the Shockwave Bomb to inspect radial knockback, impulse transfer, wall pressure, and crowd recovery.";

            // The prehistoric tree (user, 2026-11-08). The rock sits at the centre with its own
            // stats and specials just above and below it; the four towers branch out two to a
            // side (Slingers and Cave left, Spear Throwers and Mammoth right). Every tower has three
            // Kill Essence stats and three specials bought with Challenge Sigils (2, 3 and 4: about
            // 3 on average), each with two Kill Essence upgrades of its own. Each node shows a pixel
            // icon (SkillTreePixelIcons) instead of a name. The positions come from a layout script
            // (seed 948) that grows each branch outward with some randomness and rejects any square
            // sitting on a line or lines crossing. ALL PRICES AND VALUES ARE TEMPORARY.
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.id = "core_tree";
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    // The rock replaced the Volley of Arrows (user, 2026-11-08), and the thrown spear the rock
                    // (user, 2026-11-12); the volley ids stay so
                    // saved progress keeps its ranks.
                    id = "volley_core",
                    displayName = "Thrown Spear",
                    description = "Your starting active weapon: click a goblin and a spear flies at it. This is the center of the first tree.",
                    iconKey = "javelin",
                    radialPosition = Vector2.zero,
                    maxRanks = 1,
                    startsUnlocked = true,
                    isMajorUnlock = true
                },
                new SkillNodeDefinition
                {
                    id = "slingers_unlock",
                    displayName = "Slingers",
                    // Not free (user, 2026-11-18): the first tower costs 1 Kill Essence, ten goblins
                    // killed with the spear. It unlocks the tower and lets one be built.
                    description = "Hunters with slings: fast, light hits that finish off goblins. Lets you build one tower.",
                    iconKey = "slingers",
                    radialPosition = new Vector2(-499f, 126f),
                    maxRanks = 1,
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 1) },
                    isMajorUnlock = true,
                    prerequisiteNodeIds = new[] { "volley_core" },
                    effects = new[]
                    {
                        TreeEffect(UpgradeEffectType.UnlockTower, 1f, "slingers"),
                        TreeEffect(UpgradeEffectType.PerTypeTowerLimitFlat, 1f, "slingers")
                    }
                },
                // Up to six towers (user, 2026-11-18), each dearer than the last: 3, 7, 15, then 24 and 46
                // Kill Essence (user, 2026-11-19; they were 32 and 71). TEMPORARY prices.
                RankCosts(TreeNode("slingers_towers", "More Towers", "One more Slingers tower can be built.", "slingers|plus", new Vector2(-380f, 190f), 5, CurrencyType.KillEssence, 3, 2.2f, "slingers_unlock", false,
                    TreeEffect(UpgradeEffectType.PerTypeTowerLimitFlat, 1f, "slingers")), 0, 0, 0, 24, 46),
                // One more slinger on every Slingers tower for a Challenge Sigil each (user, 2026-11-18),
                // from 2 up to 5; the tipi widens for the 3rd and 5th.
                // 3 ranks for 3, 4, 5 Sigils (user, 2026-11-28: the era gives about 20 Sigils).
                RankExtraCosts(RankCosts(WithExtraCost(TreeNode("slingers_crew", "Extra Slinger", "Special: two more slingers on every Slingers tower.", "slingers|crew", new Vector2(-420f, 280f), 3, CurrencyType.ChallengeToken, 1, 1f, "slingers_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerCrewFlat, 2f, "slingers")), CurrencyType.KillEssence, 250), 1, 3, 6), 250, 500, 1000),
                // The wall at the end of the road (user, 2026-11-18): bought for 1 Kill Essence like the
                // first tower, then more health for Kill Essence; its other upgrades will be specials.
                // TEMPORARY numbers: 20 health, +5 a rank.
                TreeNode("wall_unlock", "Palisade", "Build the wall across the end of the road (20 health).", "wall", new Vector2(130f, -300f), 1, CurrencyType.KillEssence, 1, 1.2f, "volley_core", true,
                    TreeEffect(UpgradeEffectType.UnlockWall, 1f)),
                TreeNode("wall_health", "Thicker Stakes", "The wall has 5 more health.", "wall|health", new Vector2(220f, -385f), 10, CurrencyType.KillEssence, 2, 1.3f, "wall_unlock", false,
                    TreeEffect(UpgradeEffectType.WallHealthFlat, 5f)),
                MinLevel(2, NeedsPrerequisiteMaxed(RankCosts(TreeNode("wall_health_more", "Reinforced Stakes", "The wall has 10 more health. Opens in Level 2 once Thicker Stakes is full.", "wall|health", new Vector2(310f, -455f), 10, CurrencyType.KillEssence, 28, 1.3f, "wall_health", false,
                    TreeEffect(UpgradeEffectType.WallHealthFlat, 10f)), 28, 36, 47, 61, 79, 103, 133, 173, 225, 293))),
                // Income (user, 2026-11-18): Kill Essence after every run, won or lost. TEMPORARY numbers.
                // +3 a rank (user, 2026-11-18), five ranks: 2, 4, 8, then 10 and 26 (user, 2026-11-19:
                // the last two 6 cheaper than 16 and 32).
                RankCosts(TreeNode("essence_gatherers", "Gatherers", "+3 Kill Essence after each run.", "essence", new Vector2(0f, -200f), 5, CurrencyType.KillEssence, 2, 2f, "volley_core", false,
                    TreeEffect(UpgradeEffectType.LevelEndKillEssenceFlat, 3f)), 0, 0, 0, 10, 26),
                // Slinger stones +12% a rank and throws +8% a rank (user, 2026-11-18; they were 10% and 6%).
                TreeNode("slingers_damage", "Heavier Stones", "Slinger stones hit harder.", "slingers|damage", new Vector2(-481f, -18f), 8, CurrencyType.KillEssence, 2, 1.2f, "slingers_unlock", false,
                    TreeEffect(UpgradeEffectType.TowerDamagePercent, 12f, "slingers")),
                TreeNode("slingers_speed", "Quick Slings", "Slingers throw faster.", "slingers|speed", new Vector2(-667f, 48f), 8, CurrencyType.KillEssence, 3, 1.2f, "slingers_unlock", false,
                    TreeEffect(UpgradeEffectType.TowerFireRatePercent, 8f, "slingers")),
                TreeNode("slingers_range", "Long Cords", "Slingers reach further.", "slingers|range", new Vector2(-571f, 13f), 6, CurrencyType.KillEssence, 4, 1.25f, "slingers_unlock", false,
                    TreeEffect(UpgradeEffectType.TowerRangeFlat, 0.4f, "slingers")),
                // Specials toned down (user, 2026-11-24): each alone won level 2 at once. TEMPORARY numbers.
                TreeNode("slingers_stun", "Stunning Stones", "Special: a stone sometimes (12%) stuns the goblin it hits and up to 6 around it, for 0.7 s; those around take 8% of the stone.", "stun", new Vector2(-674f, 153f), 1, CurrencyType.ChallengeToken, 3, 1.2f, "slingers_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerStunChancePercent, 12f, "slingers"), TreeEffect(UpgradeEffectType.TowerStunSecondsFlat, 0.7f, "slingers"),
                    TreeEffect(UpgradeEffectType.TowerStunTargetsFlat, 6f, "slingers"), // a group (user, 2026-11-28)
                    TreeEffect(UpgradeEffectType.TowerStunShockPercent, 8f, "slingers")), // and a shock (user, 2026-11-28: it did nothing)
                RankCosts(TreeNode("slingers_stun_chance", "Sure Stun", "Stunning Stones: +4% chance to stun.", "stun|up", new Vector2(-777f, 120f), 5, CurrencyType.KillEssence, 18, 1.385f, "slingers_stun", false,
                    TreeEffect(UpgradeEffectType.TowerStunChancePercent, 4f, "slingers")), 18, 26, 35, 48, 66),
                RankCosts(TreeNode("slingers_stun_time", "Long Daze", "Stunning Stones: the stun lasts 0.15 s longer.", "stun|time", new Vector2(-762f, 29f), 5, CurrencyType.KillEssence, 15, 1.295f, "slingers_stun", false,
                    TreeEffect(UpgradeEffectType.TowerStunSecondsFlat, 0.15f, "slingers")), 15, 20, 26, 33, 42),
                TreeNode("slingers_ricochet", "Ricochet", $"Special: a 12% chance that the stone bounces on to one more goblin for {balanceTuning.towers.ricochetBaseDamagePercent:0.#}% of the hit.", "ricochet", new Vector2(-514f, 296f), 1, CurrencyType.ChallengeToken, 2, 1.2f, "slingers_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerRicochetBouncesFlat, 1f, "slingers"), TreeEffect(UpgradeEffectType.TowerRicochetDamagePercent, balanceTuning.towers.ricochetBaseDamagePercent, "slingers"), TreeEffect(UpgradeEffectType.TowerRicochetChancePercent, 12f, "slingers")),
                RankCosts(TreeNode("slingers_ricochet_bounces", "Skipping Stones", "Ricochet: one more bounce.", "ricochet|plus", new Vector2(-418f, 358f), 2, CurrencyType.KillEssence, 66, 1.5f, "slingers_ricochet", false,
                    TreeEffect(UpgradeEffectType.TowerRicochetBouncesFlat, 1f, "slingers")), 66, 148),
                TreeNode("slingers_ricochet_damage", "Lucky Bounce", $"Ricochet: +5% bounce chance (up to 37%) and +{balanceTuning.towers.ricochetStepDamagePercent:0.#}% bounce damage.", "ricochet|up", new Vector2(-605f, 357f), 5, CurrencyType.KillEssence, 14, 1.35f, "slingers_ricochet", false,
                    TreeEffect(UpgradeEffectType.TowerRicochetChancePercent, 5f, "slingers"), TreeEffect(UpgradeEffectType.TowerRicochetDamagePercent, balanceTuning.towers.ricochetStepDamagePercent, "slingers")),
                TreeNode("slingers_shrapnel", "Shrapnel", "Special: an 8% chance that the stone bursts: a pebble flies on and hits 1 goblin behind the target for 38% of the hit; each further pebble hits for 38% of the one before.", "shrapnel", new Vector2(-583f, 215f), 1, CurrencyType.ChallengeToken, 2, 1.2f, "slingers_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerShrapnelTargetsFlat, 1f, "slingers"), TreeEffect(UpgradeEffectType.TowerShrapnelDamagePercent, 38f, "slingers"), TreeEffect(UpgradeEffectType.TowerShrapnelChancePercent, 8f, "slingers")), // 1 goblin, up to 3, each pebble half the one before (user, 2026-11-27; were 2 goblins at 25%)
                // Up to 5 pebbles, each rank 240% dearer than the one before (user, 2026-12-01; was up to 3 from 6).
                RankCosts(TreeNode("slingers_shrapnel_count", "More Pebbles", "Shrapnel: one more pebble, one more goblin (up to 5).", "shrapnel|plus", new Vector2(-680f, 276f), 4, CurrencyType.KillEssence, 8, 3.4f, "slingers_shrapnel", false,
                    TreeEffect(UpgradeEffectType.TowerShrapnelTargetsFlat, 1f, "slingers")), 8, 27, 92, 314),
                TreeNode("slingers_shrapnel_damage", "Brittle Stones", "Shrapnel: 3% more chance to burst (up to 23%).", "shrapnel|up", new Vector2(-756f, 229f), 5, CurrencyType.KillEssence, 6, 1.25f, "slingers_shrapnel", false,
                    TreeEffect(UpgradeEffectType.TowerShrapnelChancePercent, 3f, "slingers")), // a chance, 15% to 30% (user, 2026-11-28; was +5% of the hit)
                // A second window once Brittle Stones is full: 30% to 60%, dearer (user, 2026-12-01).
                NeedsPrerequisiteMaxed(TreeNode("slingers_shrapnel_chance_more", "Cracked Flint", "Shrapnel: +4% burst chance (up to 43%) and +6% pebble damage. Opens when Brittle Stones is full.", "shrapnel|up", new Vector2(-850f, 275f), 5, CurrencyType.KillEssence, 18, 1.25f, "slingers_shrapnel_damage", false,
                    TreeEffect(UpgradeEffectType.TowerShrapnelChancePercent, 4f, "slingers"), TreeEffect(UpgradeEffectType.TowerShrapnelDamagePercent, 6f, "slingers"))),
                TreeNode("spear_unlock", "Spear Throwers", "Hunters hurl long spears: slow, heavy hits, the main damage against the boss. Costs a Victory Sigil.", "spear", new Vector2(469f, -107f), 1, CurrencyType.VictorySigil, 1, 1.2f, "volley_core", true,
                    TreeEffect(UpgradeEffectType.UnlockTower, 1f, "spear_thrower")),
                RankExtraCosts(RankCosts(WithExtraCost(TreeNode("spear_crew", "Extra Spear Thrower", "Special: one more spear thrower on every Spear Thrower rock.", "spear|crew", new Vector2(355f, -65f), 3, CurrencyType.ChallengeToken, 1, 1f, "spear_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerCrewFlat, 1f, "spear_thrower")), CurrencyType.KillEssence, 260), 1, 3, 6), 260, 560, 1000),
                RankCosts(TreeNode("spear_more", "More Spear Throwers", "One more Spear Thrower tower can be built (up to 3).", "spear|plus", new Vector2(345f, 10f), 2, CurrencyType.KillEssence, 180, 1f, "spear_unlock", false,
                    TreeEffect(UpgradeEffectType.PerTypeTowerLimitFlat, 1f, "spear_thrower")), 180, 420),
                TreeNode("spear_damage", "Flint Heads", "Spears hit harder.", "spear|damage", new Vector2(290f, -153f), 10, CurrencyType.KillEssence, 8, 1.22f, "spear_unlock", false,
                    TreeEffect(UpgradeEffectType.TowerDamagePercent, 8f, "spear_thrower")),
                TreeNode("spear_speed", "Practised Throw", "Spear Throwers throw faster.", "spear|speed", new Vector2(562f, 0f), 8, CurrencyType.KillEssence, 8, 1.22f, "spear_unlock", false,
                    TreeEffect(UpgradeEffectType.TowerFireRatePercent, 8f, "spear_thrower")),
                TreeNode("spear_range", "Long Atlatls", "Spears reach further.", "spear|range", new Vector2(406f, 34f), 5, CurrencyType.KillEssence, 6, 1.25f, "spear_unlock", false,
                    TreeEffect(UpgradeEffectType.TowerRangeFlat, 0.5f, "spear_thrower")),
                TreeNode("spear_poison", "Poisoned Tips", "Special: a spear poisons the goblin it hits and a cloud poisons up to 3 around it, 0.9 damage a second for 3 s.", "poison", new Vector2(596f, -187f), 1, CurrencyType.ChallengeToken, 2, 1.2f, "spear_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerPoisonDamagePerSecondFlat, 0.9f, "spear_thrower"), TreeEffect(UpgradeEffectType.TowerPoisonSecondsFlat, 3f, "spear_thrower"),
                    TreeEffect(UpgradeEffectType.TowerPoisonCloudTargetsFlat, 3f, "spear_thrower")), // a cloud of 3 for 3 Sigils (2026-12-02)
                TreeNode("spear_poison_damage", "Strong Poison", "Poisoned Tips: +0.4 poison damage a second.", "poison|up", new Vector2(655f, -304f), 5, CurrencyType.KillEssence, 8, 1.53f, "spear_poison", false,
                    TreeEffect(UpgradeEffectType.TowerPoisonDamagePerSecondFlat, 0.4f, "spear_thrower")),
                TreeNode("spear_poison_time", "Slow Poison", "Poisoned Tips: the poison lasts 0.4 s longer.", "poison|time", new Vector2(719f, -191f), 5, CurrencyType.KillEssence, 8, 1.53f, "spear_poison", false,
                    TreeEffect(UpgradeEffectType.TowerPoisonSecondsFlat, 0.4f, "spear_thrower")),
                TreeNode("spear_poison_slow", "Venom Slow", "Poisoned Tips: poisoned enemies move 10% slower (+7.6% per rank, up to 48%).", "poison|slow", new Vector2(768f, -280f), 6, CurrencyType.KillEssence, 8, 1.42f, "spear_poison", false,
                    new UpgradeEffect { type = UpgradeEffectType.TowerPoisonSlowPercent, targetId = "spear_thrower", firstRankValue = 10f, value = 7.6f }),
                TreeNode("spear_poison_weaken", "Weakening Venom", "Poisoned Tips: poisoned enemies deal 6% less damage per rank (up to 36%).", "poison|down", new Vector2(612f, -370f), 6, CurrencyType.KillEssence, 8, 1.42f, "spear_poison", false,
                    TreeEffect(UpgradeEffectType.TowerPoisonDamageReductionPercent, 6f, "spear_thrower")),
                TreeNode("spear_pierce", "Piercing Spears", "Special: a spear passes through 2 more goblins; each one after the first takes 30% of what the one before took.", "pierce", new Vector2(634f, -94f), 1, CurrencyType.ChallengeToken, 3, 1.2f, "spear_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerPierceFlat, 2f, "spear_thrower"), TreeEffect(UpgradeEffectType.TowerPierceFalloffPercent, 70f, "spear_thrower")), // keeps 30%, up to 55%
                TreeNode("spear_pierce_count", "Longer Shafts", "Piercing Spears: passes through one more goblin.", "pierce|plus", new Vector2(756f, -110f), 5, CurrencyType.KillEssence, 7, 1.38f, "spear_pierce", false,
                    TreeEffect(UpgradeEffectType.TowerPierceFlat, 1f, "spear_thrower")),
                TreeNode("spear_pierce_keep", "Balanced Spears", "Piercing Spears: each next goblin takes 5% more (up to 55%).", "pierce|up", new Vector2(725f, 1f), 5, CurrencyType.KillEssence, 7, 1.38f, "spear_pierce", false,
                    TreeEffect(UpgradeEffectType.TowerPierceFalloffPercent, -5f, "spear_thrower")),
                TreeNode("spear_big_game", "Big-Game Hunters", $"Special: {balanceTuning.towers.spearBigGameMult:0.#}x damage against heavy enemies: Orc Brutes and the boss.", "biggame", new Vector2(472f, -223f), 1, CurrencyType.ChallengeToken, 3, 1.2f, "spear_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerHeavyDamagePercent, Mathf.Max(0f, (balanceTuning.towers.spearBigGameMult - balanceTuning.towers.spearBaseHeavyMult) * 100f), "spear_thrower")),
                TreeNode("spear_big_game_damage", "Hunter's Eye", "Big-Game Hunters: +25% more against heavy enemies.", "biggame|up", new Vector2(361f, -273f), 5, CurrencyType.KillEssence, 12, 1.53f, "spear_big_game", false,
                    TreeEffect(UpgradeEffectType.TowerHeavyDamagePercent, 25f, "spear_thrower")),
                RankCosts(TreeNode("spear_big_game_weight", "Heavier Spears", "Big-Game Hunters: spears deal 40% more damage to armour (+5% per rank, up to 60%).", "spear|up", new Vector2(531f, -306f), 5, CurrencyType.KillEssence, 12, 1.2f, "spear_big_game", false,
                    new UpgradeEffect { type = UpgradeEffectType.TowerArmorDamagePercent, targetId = "spear_thrower", firstRankValue = 40f, value = 5f }),
                    12, 22, 32, 42, 52),
                WithExtraCost(TreeNode("mammoth_unlock", "Tamed Mammoth", "A mammoth that charges into the horde, trampling and throwing goblins aside. Costs a Victory Sigil and 4 Challenge Sigils.", "mammoth", new Vector2(484f, 129f), 1, CurrencyType.VictorySigil, 1, 1.2f, "volley_core", true,
                    TreeEffect(UpgradeEffectType.UnlockTower, 1f, "mammoth")), CurrencyType.ChallengeToken, 4),
                TreeNode("mammoth_damage", "Heavy Tread", "The mammoth tramples harder while charging (does not affect fighting after the charge).", "mammoth|damage", new Vector2(662f, 193f), 10, CurrencyType.KillEssence, 8, 1.22f, "mammoth_unlock", false,
                    TreeEffect(UpgradeEffectType.TowerDamagePercent, 19f, "mammoth")),
                TreeNode("mammoth_health", "Thick Fur", "The mammoth has 6 more health.", "mammoth|health", new Vector2(298f, 224f), 8, CurrencyType.KillEssence, 5, 1.2f, "mammoth_unlock", false,
                    TreeEffect(UpgradeEffectType.TowerHealthFlat, 6f, "mammoth")),
                TreeNode("mammoth_herd", "Bigger Herd", "The next mammoth is ready sooner.", "mammoth|cooldown", new Vector2(490f, 277f), 5, CurrencyType.KillEssence, 9, 1.4f, "mammoth_unlock", false,
                    TreeEffect(UpgradeEffectType.TowerFireRatePercent, 8f, "mammoth")),
                TreeNode("mammoth_extra_pen", "Second Pen", "Build one more Mammoth pen.", "mammoth|plus", new Vector2(545f, 35f), 1, CurrencyType.KillEssence, 180, 1.2f, "mammoth_unlock", false,
                    TreeEffect(UpgradeEffectType.PerTypeTowerLimitFlat, 1f, "mammoth")),
                RankCosts(TreeNode("mammoth_melee_damage", "Heavy Tusks", "The mammoth hits 12% harder when fighting after its charge (does not affect trampling).", "mammoth|damage", new Vector2(685f, 268f), 8, CurrencyType.KillEssence, 6, 1.36f, "mammoth_unlock", false,
                    TreeEffect(UpgradeEffectType.TowerBeastMeleeDamagePercent, 12f, "mammoth")),
                    6, 10, 14, 20, 26, 34, 42, 52),
                TreeNode("mammoth_herd_second", "Two in the Field", "Each Mammoth pen can have 2 mammoths out at once; the next mammoth starts preparing as soon as one leaves the pen.", "mammoth|plus", new Vector2(505f, 445f), 1, CurrencyType.KillEssence, 168, 1.2f, "mammoth_herd", false,
                    TreeEffect(UpgradeEffectType.TowerBeastMaxActiveFlat, 1f, "mammoth")),
                TreeNode("mammoth_herd_third", "Three in the Field", "Each Mammoth pen can have up to 3 mammoths out at once.", "mammoth|plus", new Vector2(505f, 540f), 1, CurrencyType.KillEssence, 412, 1.2f, "mammoth_herd_second", false,
                    TreeEffect(UpgradeEffectType.TowerBeastMaxActiveFlat, 1f, "mammoth")),
                TreeNode("mammoth_rage", "Rage", "Special: below 30% health the mammoth scoops 20% faster and harder.", "rage", new Vector2(640f, 78f), 1, CurrencyType.ChallengeToken, 2, 1.2f, "mammoth_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerBeastRagePercent, 20f, "mammoth"), TreeEffect(UpgradeEffectType.TowerBeastRageThresholdPercent, 30f, "mammoth")),
                TreeNode("mammoth_rage_power", "Blind Fury", "Rage: +6% faster and harder.", "rage|up", new Vector2(766f, 91f), 5, CurrencyType.KillEssence, 6, 1.3f, "mammoth_rage", false,
                    TreeEffect(UpgradeEffectType.TowerBeastRagePercent, 6f, "mammoth")),
                TreeNode("mammoth_rage_early", "Short Temper", "Rage: starts 5% of its health sooner (up to 55%).", "rage|fast", new Vector2(762f, 181f), 5, CurrencyType.KillEssence, 6, 1.4f, "mammoth_rage", false,
                    TreeEffect(UpgradeEffectType.TowerBeastRageThresholdPercent, 5f, "mammoth")),
                TreeNode("mammoth_riders", "Slingers on its Back", "Special: 2 slingers ride the mammoth and pelt the goblins ahead while it charges and fights: each stone hits the goblin it strikes and 1 more beside it (2 damage).", "riders", new Vector2(395f, 250f), 1, CurrencyType.ChallengeToken, 2, 1.2f, "mammoth_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerBeastRidersFlat, 2f, "mammoth"), TreeEffect(UpgradeEffectType.TowerBeastRiderDamageFlat, 2f, "mammoth")),
                TreeNode("mammoth_riders_damage", "Riders' Stones", "Slingers on its Back: stones deal 0.8 more damage.", "riders|up", new Vector2(305f, 322f), 5, CurrencyType.KillEssence, 6, 1.25f, "mammoth_riders", false,
                    TreeEffect(UpgradeEffectType.TowerBeastRiderDamageFlat, 0.8f, "mammoth")),
                // Armour 2 Sigils: 20 base armour; all armour bonuses apply only while armour holds.
                TreeNode("mammoth_armor", "Armoured Mammoth", "Special: 20 armour; while armour holds, takes 20% less damage and crowds slow its charge 25% less.", "armor", new Vector2(592f, 285f), 1, CurrencyType.ChallengeToken, 2, 1.2f, "mammoth_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerBeastArmorFlat, 20f, "mammoth"), TreeEffect(UpgradeEffectType.TowerUnitDamageReductionPercent, 20f, "mammoth"), TreeEffect(UpgradeEffectType.TowerBeastCrowdPercent, 25f, "mammoth")),
                TreeNode("mammoth_armor_reduce", "Armour Plating", "Armoured Mammoth: takes 1% less damage while armoured (up to 30%).", "armor|up", new Vector2(580f, 385f), 10, CurrencyType.KillEssence, 6, 1.15f, "mammoth_armor", false,
                    TreeEffect(UpgradeEffectType.TowerUnitDamageReductionPercent, 1f, "mammoth")),
                TreeNode("mammoth_armor_thick", "Thicker Hide", "Armoured Mammoth: 10 more armour (up to +50).", "armor|up", new Vector2(705f, 343f), 5, CurrencyType.KillEssence, 6, 1.3f, "mammoth_armor", false,
                    TreeEffect(UpgradeEffectType.TowerBeastArmorFlat, 10f, "mammoth")),
                TreeNode("mammoth_armor_ram", "Battering Ram", "Armoured Mammoth: crowds slow its charge 10% less.", "armor|fast", new Vector2(440f, 356f), 5, CurrencyType.KillEssence, 6, 1.3f, "mammoth_armor", false,
                    TreeEffect(UpgradeEffectType.TowerBeastCrowdPercent, 10f, "mammoth")),
                // Brute Tosser is the base mammoth now (user, 2026-12-02): every mammoth throws Orc
                // Brutes. Rearing Slam took its place: as a charge ends it rears up and slams down
                // on the goblins ahead. Numbers by power per sigil (calculator), TEMPORARY.
                TreeNode("mammoth_slam", "Rearing Slam", "Special: as its charge ends the mammoth rears up and slams down on up to 14 goblins within 2 m ahead for 2 times its damage, knocking survivors back along the road and stunning them for 0.2 s (heavily slows Orc Brutes).", "slam", new Vector2(368f, 140f), 1, CurrencyType.ChallengeToken, 3, 1.2f, "mammoth_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerBeastSlamTargetsFlat, 14f, "mammoth"), TreeEffect(UpgradeEffectType.TowerBeastSlamRadiusFlat, 2f, "mammoth"), TreeEffect(UpgradeEffectType.TowerBeastSlamStunSecondsFlat, 0.2f, "mammoth")),
                TreeNode("mammoth_slam_more", "Crushing Slam", "Rearing Slam: hits 4 more goblins.", "slam|up", new Vector2(268f, 126f), 5, CurrencyType.KillEssence, 6, 1.25f, "mammoth_slam", false,
                    TreeEffect(UpgradeEffectType.TowerBeastSlamTargetsFlat, 4f, "mammoth")),
                TreeNode("mammoth_slam_wide", "Wide Slam", "Rearing Slam: reaches 0.5 m further.", "slam|wide", new Vector2(222f, 195f), 4, CurrencyType.KillEssence, 6, 1.25f, "mammoth_slam", false,
                    TreeEffect(UpgradeEffectType.TowerBeastSlamRadiusFlat, 0.5f, "mammoth")),
                TreeNode("mammoth_slam_stun", "Stunning Slam", "Rearing Slam: stuns for 0.16 s longer (up to 1 s).", "slam|stun", new Vector2(246f, 65f), 5, CurrencyType.KillEssence, 6, 1.25f, "mammoth_slam", false,
                    TreeEffect(UpgradeEffectType.TowerBeastSlamStunSecondsFlat, 0.16f, "mammoth")),
                TreeNode("cave_unlock", "Cave", "Cavemen with bones come out and hold the goblins back on the road. Costs a Victory Sigil.", "cave", new Vector2(-473f, -136f), 1, CurrencyType.VictorySigil, 1, 1.2f, "volley_core", true,
                    TreeEffect(UpgradeEffectType.UnlockTower, 1f, "cave")),
                // Bigger Bones and Tough Hides 8% a rank (user, 2026-11-27; were 10%).
                RankCosts(TreeNode("cave_damage", "Bigger Bones", "Cavemen hit harder.", "cave|damage", new Vector2(-295f, -227f), 10, CurrencyType.KillEssence, 5, 1.25f, "cave_unlock", false,
                    TreeEffect(UpgradeEffectType.BarracksUnitDamagePercent, 4f, "cave")), 5, 7, 9, 11, 14, 17, 21, 26, 32, 41),
                RankCosts(TreeNode("cave_health", "Tough Hides", "Cavemen have more health.", "cave|health", new Vector2(-617f, -190f), 10, CurrencyType.KillEssence, 5, 1.25f, "cave_unlock", false,
                    TreeEffect(UpgradeEffectType.BarracksUnitHealthPercent, 4f, "cave")), 5, 7, 9, 11, 14, 17, 21, 26, 32, 41),
                // 16, 32, 64, 128 Kill Essence: each twice the one before (user, 2026-11-27; was 8 x1.5).
                TreeNode("cave_capacity", "Bigger Tribe", "One more caveman can be out at once (up to 5).", "cave|crew", new Vector2(-401f, 25f), 4, CurrencyType.KillEssence, 16, 2f, "cave_unlock", false,
                    TreeEffect(UpgradeEffectType.BarracksUnitCapacityFlat, 1f, "cave")),
                // A second cave for 168 and a third for 412 Kill Essence (user, 2026-11-27).
                RankCosts(TreeNode("cave_more", "More Caves", "One more Cave can be built (up to 3).", "cave|plus", new Vector2(-330f, -30f), 2, CurrencyType.KillEssence, 168, 1f, "cave_unlock", false,
                    TreeEffect(UpgradeEffectType.PerTypeTowerLimitFlat, 1f, "cave")), 168, 412),
                // How many goblins each caveman holds, and how soon a new one comes (user, 2026-11-27): 6 KE, x1.5 a rank. TEMPORARY numbers.
                TreeNode("cave_hold", "Stand Firm", "Each caveman holds 1 more goblin back.", "cave|up", new Vector2(-555f, -55f), 5, CurrencyType.KillEssence, 6, 1.5f, "cave_unlock", false,
                    TreeEffect(UpgradeEffectType.BarracksUnitBlockFlat, 1f, "cave")),
                TreeNode("cave_respawn", "Quick Tribe", "A new caveman comes out 10% sooner.", "cave|cooldown", new Vector2(-780f, -260f), 5, CurrencyType.KillEssence, 6, 1.5f, "cave_health", false,
                    TreeEffect(UpgradeEffectType.BarracksRespawnCooldownPercent, 10f, "cave")),
                TreeNode("cave_shields", "Shields", "Special: the cavemen carry shields and take 15% less damage.", "shield", new Vector2(-627f, -87f), 1, CurrencyType.ChallengeToken, 2, 1.2f, "cave_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerUnitDamageReductionPercent, 15f, "cave")),
                TreeNode("cave_shields_strong", "Stronger Shields", "Shields: 3% less damage taken.", "shield|up", new Vector2(-767f, -75f), 5, CurrencyType.KillEssence, 8, 1.4f, "cave_shields", false,
                    TreeEffect(UpgradeEffectType.TowerUnitDamageReductionPercent, 3f, "cave")),
                // Spiked shields (user, 2026-11-27; was Hide Armour, 0.5 less damage a blow): 10% of each
                // blow a rank goes back to the one who struck. TEMPORARY numbers.
                TreeNode("cave_shields_hide", "Spiked Shields", "Shields: 10% of each blow goes back to the attacker.", "shield|plus", new Vector2(-725f, -165f), 5, CurrencyType.KillEssence, 8, 1.4f, "cave_shields", false,
                    TreeEffect(UpgradeEffectType.TowerUnitThornsPercent, 10f, "cave")),
                TreeNode("cave_chief", "Chief", "Special: the chief always comes out first: 75 health, 10% harder blows that hit 2 goblins at once, holds 2.5 times as many goblins, and cavemen near him hit 10% harder.", "chief", new Vector2(-403f, -296f), 1, CurrencyType.ChallengeToken, 3, 1.2f, "cave_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerChiefAuraPercent, 10f, "cave")),
                TreeNode("cave_chief_aura", "War Cry", "Chief: the cavemen near him hit 10% harder.", "chief|up", new Vector2(-275f, -345f), 5, CurrencyType.KillEssence, 6, 1.6f, "cave_chief", false,
                    TreeEffect(UpgradeEffectType.TowerChiefAuraPercent, 10f, "cave")),
                TreeNode("cave_chief_health", "Old Warrior", "Chief: 8% more health.", "chief|health", new Vector2(-199f, -283f), 10, CurrencyType.KillEssence, 12, 1.19f, "cave_chief", false,
                    TreeEffect(UpgradeEffectType.TowerChiefHealthPercent, 8f, "cave")),
                TreeNode("cave_torches", "Torches", "Special: each blow of a caveman sets up to 6 goblins around burning, 2.5 damage a second for 3 s.", "torch", new Vector2(-533f, -259f), 1, CurrencyType.ChallengeToken, 3, 1.2f, "cave_unlock", true,
                    TreeEffect(UpgradeEffectType.TowerTorchBurnDamagePerSecondFlat, 2.5f, "cave"), TreeEffect(UpgradeEffectType.TowerTorchBurnSecondsFlat, 3f, "cave"),
                    TreeEffect(UpgradeEffectType.TowerTorchTargetsFlat, 6f, "cave")), // a group (user, 2026-11-28)
                TreeNode("cave_torches_hot", "Hot Embers", "Torches: +0.25 burn damage a second (up to 5.0).", "torch|up", new Vector2(-632f, -325f), 10, CurrencyType.KillEssence, 12, 1.4f, "cave_torches", false,
                    TreeEffect(UpgradeEffectType.TowerTorchBurnDamagePerSecondFlat, 0.25f, "cave")),
                TreeNode("cave_torches_long", "Pitch", "Torches: the burn lasts 0.5 s longer.", "torch|time", new Vector2(-499f, -356f), 5, CurrencyType.KillEssence, 10, 1.8f, "cave_torches", false,
                    TreeEffect(UpgradeEffectType.TowerTorchBurnSecondsFlat, 0.5f, "cave")),
                // A rank of spear speed is 6% (user, 2026-11-18; it was 5%).
                TreeNode("rock_damage", "Sharper Flint", "The spear hits harder.", "javelin|damage", new Vector2(-46f, 146f), 10, CurrencyType.KillEssence, 2, 1.2f, "volley_core", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponDamagePercent, 10f)),
                // The spear throws itself (user, 2026-11-19): a click turns it on and off, and it throws
                // at the pointer whenever it is ready. 2 Challenge Sigils, above Sharper Flint.
                TreeNode("spear_auto", "Auto Throw", "Special: click once and the spear throws itself at the pointer whenever it is ready; click again to stop.", "auto", new Vector2(-88f, 277f), 1, CurrencyType.ChallengeToken, 1, 1f, "rock_damage", true,
                    TreeEffect(UpgradeEffectType.ActiveWeaponAutoFireUnlock, 1f)),
                TreeNode("rock_cooldown", "Quick Hands", "The next spear is ready sooner.", "javelin|cooldown", new Vector2(-109f, -98f), 8, CurrencyType.KillEssence, 3, 1.2f, "volley_core", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponCooldownPercent, 6f)),
                // Spear upgrades (user, 2026-11-12), all prices and numbers TEMPORARY. The heavy spear and
                // the volley are specials too (user, 2026-11-18), bought with Challenge Sigils like the
                // precise strike, which has two upgrades of its own. They sit where the rock's upgrades were.
                // Sigils only unlock them (user, 2026-11-19). Their further ranks are upgrades of their own
                // beside them, like the precise strike's, for 40, 80 and 160 Kill Essence (user, 2026-11-24:
                // cheap ranks won Double Horde too easily).
                // The heavy spear (user, 2026-11-27; was 2 Sigils, 0.7 m, 40% for up to 24 goblins):
                // 4 Sigils, 0.5 m, 30%, 6 goblins. Its upgrades reach 1.5 m, 40% and 18 goblins;
                // each starts at 20 Kill Essence (user, 2026-11-27; was 40). TEMPORARY prices.
                TreeNode("spear_heavy", "Heavy Spear", "Special: the spear's blow shakes the ground: up to 6 goblins within 0.5 m of its target take 6% of its damage.", "heavyspear", new Vector2(115f, -118f), 1, CurrencyType.ChallengeToken, 4, 1.5f, "volley_core", true,
                    TreeEffect(UpgradeEffectType.ActiveWeaponSplashRadiusFlat, 0.5f), TreeEffect(UpgradeEffectType.ActiveWeaponSplashDamagePercent, 6f), // 6% (calculator, 2026-12-02)
                    TreeEffect(UpgradeEffectType.ActiveWeaponSplashTargetsFlat, 6f)),
                TreeNode("spear_heavy_reach", "Wider Shake", "Heavy Spear: the blow reaches 0.3 m further (up to 2.0 m).", "heavyspear|plus", new Vector2(200f, -215f), 5, CurrencyType.KillEssence, 20, 1.85f, "spear_heavy", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponSplashRadiusFlat, 0.3f)),
                TreeNode("spear_heavy_power", "Harder Shake", "Heavy Spear: the shake deals 4% more of the spear's damage (up to 26%).", "heavyspear|up", new Vector2(285f, -300f), 5, CurrencyType.KillEssence, 20, 1.85f, "spear_heavy_reach", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponSplashDamagePercent, 4f)),
                TreeNode("spear_heavy_targets", "Rolling Quake", "Heavy Spear: the shake reaches 2 more goblins (up to 18).", "heavyspear|plus", new Vector2(205f, -120f), 6, CurrencyType.KillEssence, 18, 1.75f, "spear_heavy", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponSplashTargetsFlat, 2f)),
                TreeNode("spear_volley", "Volley", "Special: about every 8th spear (12% cadence) throws one extra spear at a nearby goblin.", "volley", new Vector2(75f, 108f), 1, CurrencyType.ChallengeToken, 4, 1.5f, "volley_core", true,
                    TreeEffect(UpgradeEffectType.ActiveWeaponExtraSpearsFlat, 1f), TreeEffect(UpgradeEffectType.ActiveWeaponExtraSpearsChancePercent, 12f)),
                TreeNode("spear_volley_more", "More Spears", "Volley: one more spear flies when the volley triggers.", "volley|plus", new Vector2(140f, 230f), 3, CurrencyType.KillEssence, 40, 2f, "spear_volley", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponExtraSpearsFlat, 1f)),
                TreeNode("spear_volley_chance", "Ready Hands", "Volley: +5% cadence per rank (up to 37%).", "volley|up", new Vector2(10f, 230f), 5, CurrencyType.KillEssence, 6, 1.25f, "spear_volley", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponExtraSpearsChancePercent, 5f)),
                // A second window once Ready Hands is full: up to 95%, dearer.
                NeedsPrerequisiteMaxed(TreeNode("spear_volley_chance_more", "Steady Hands", "Volley: +5% cadence per rank (up to 62%). Opens when Ready Hands is full.", "volley|up", new Vector2(10f, 345f), 5, CurrencyType.KillEssence, 18, 1.25f, "spear_volley_chance", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponExtraSpearsChancePercent, 5f))),
                TreeNode("spear_precise", "Precise Strike", "Special: each spear has a 6% chance to deal 3 times its damage and pass on through 2 goblins around at full damage.", "crit", new Vector2(-142f, 117f), 1, CurrencyType.ChallengeToken, 2, 1.2f, "volley_core", true,
                    TreeEffect(UpgradeEffectType.ActiveWeaponCritChancePercent, 6f),
                    TreeEffect(UpgradeEffectType.ActiveWeaponCritPierceFlat, 2f)), // 6% and 3 pierce (calculator, 2026-12-02)
                // Keen Eye 2% a rank, 10 ranks, same price growth (user, 2026-11-27; was 5% x5).
                TreeNode("spear_precise_chance", "Keen Eye", "Precise Strike: 2% more chance.", "crit|plus", new Vector2(-195f, 233f), 10, CurrencyType.KillEssence, 6, 1.25f, "spear_precise", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponCritChancePercent, 2f)),
                TreeNode("spear_precise_damage", "Deep Wound", "Precise Strike: +25% critical damage per rank (up to 5.5x).", "crit|up", new Vector2(-243f, 112f), 10, CurrencyType.KillEssence, 8, 1.22f, "spear_precise", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponCritMultiplierFlat, 0.25f)), // +25% x10 (8 -> 48 KE)
            };
            SkillTreeJsonOverride.ApplyTo(tree);

            // The former Level 1 road (before 2026-11-17), kept only for the tests built on it.
            var levelOneTestLevel = ScriptableObject.CreateInstance<LevelDefinition>();
            levelOneTestLevel.id = "level_01_test_road";
            levelOneTestLevel.displayName = "Former Level 1 Road";
            levelOneTestLevel.startingLives = 10;
            levelOneTestLevel.wave = wave;
            levelOneTestLevel.pathWaypoints = new[]
            {
                new Vector3(-32f, 0f, 9.5f),
                new Vector3(-20.5f, 0f, 9.5f),
                new Vector3(-13.2f, 0f, 9.2f),
                new Vector3(-13.2f, 0f, -7.8f),
                new Vector3(3.8f, 0f, -7.8f),
                new Vector3(3.8f, 0f, 10.2f),
                new Vector3(15.6f, 0f, 10.2f),
                new Vector3(26.5f, 0f, 10.2f)
            };
            levelOneTestLevel.groundCenter = new Vector3(0f, -0.08f, 1.5f);
            levelOneTestLevel.groundSize = new Vector3(82f, 0.1f, 50f);

            return new SampleContent
            {
                Level = level,
                LevelOneTestLevel = levelOneTestLevel,
                LevelOneTestWave = wave,
                PrehistoricBoss = prehistoricBoss,
                Levels = new[] { level, stoneGorge, levelTwo, levelTwoPointOne, levelThree, levelFour, levelFive, levelSix, levelSeven },
                SkillTree = tree,
                Towers = new[] { archer, ballista, bell, catapult, barrier, knightBarracks, archerBarracks, paladinBarracks, slingers, spearThrower, mammoth, cave }
            };
        }

        // Level 1 (user, 2026-11-17): from the left edge to the right, two right-angle turns where
        // the goblins run on and pile up. It starts and ends past the screen's edges; a goblin walks
        // the 50 m from the left edge to the wall at the right edge in about 12.5 s (1.5x speed).
        private static Vector3[] CreateLevelOnePath()
        {
            return new[]
            {
                // Layout A (user, 2026-11-18): four right-angle turns, up and then down, so it is
                // our own map and the horde piles up at four corners. About a quarter longer.
                new Vector3(-27f, 0f, -2f),
                new Vector3(-12f, 0f, -2f),
                new Vector3(-12f, 0f, 6f),
                new Vector3(0f, 0f, 6f),
                new Vector3(0f, 0f, -5f),
                new Vector3(24f, 0f, -5f)
            };
        }

        // Level 2, the stone gorge (Handoff 2026-11-22). The left entrance's road (primary) is
        // 4 m longer than the right one's, so the two streams arrive in waves. Both go on along the
        // same road from where they merge: 24 m straight down, right through a 2 m gap 6 m long,
        // down 8 m, then 18 m right to the wall (81 m from the left entrance, 77 from the right).
        // Both entrances and the road's end are past the screen's edges, as on level 1.
        private static Vector3[] CreateStoneGorgePath(bool left)
        {
            var arm = left
                ? new[] { new Vector3(-10f, 0f, 23f), new Vector3(-10f, 0f, 12f) }
                : new[] { new Vector3(6f, 0f, 23f), new Vector3(6f, 0f, 12f) };
            var shared = new[]
            {
                new Vector3(0f, 0f, 12f),
                new Vector3(0f, 0f, -12f),
                new Vector3(1.75f, 0f, -12f),
                new Vector3(2.25f, 0f, -12f),
                new Vector3(7.75f, 0f, -12f),
                new Vector3(8.25f, 0f, -12f),
                new Vector3(10f, 0f, -12f),
                new Vector3(10f, 0f, -20f),
                new Vector3(40.5f, 0f, -20f)
            };
            var points = new Vector3[arm.Length + shared.Length];
            arm.CopyTo(points, 0);
            shared.CopyTo(points, arm.Length);
            return points;
        }

        private static Vector3[] CreateStoneGorgeSmoothPath(bool left)
        {
            var raw = left
                ? new[]
                {
                    new Vector3(-10f, 0f, 23f),
                    new Vector3(-10f, 0f, 12f),
                    new Vector3(0f, 0f, 12f),
                    new Vector3(0f, 0f, -12f),
                    new Vector3(10f, 0f, -12f),
                    new Vector3(10f, 0f, -20f),
                    new Vector3(40.5f, 0f, -20f)
                }
                : new[]
                {
                    new Vector3(6f, 0f, 23f),
                    new Vector3(6f, 0f, 12f),
                    new Vector3(0f, 0f, 12f),
                    new Vector3(0f, 0f, -12f),
                    new Vector3(10f, 0f, -12f),
                    new Vector3(10f, 0f, -20f),
                    new Vector3(40.5f, 0f, -20f)
                };
            return SmoothPolylineCorners(raw, 3.2f, 5);
        }

        private static Vector3[] SmoothPolylineCorners(Vector3[] corners, float radius, int arcSegments)
        {
            if (corners == null || corners.Length < 3)
            {
                return corners;
            }

            var result = new List<Vector3> { corners[0] };
            for (var i = 1; i < corners.Length - 1; i++)
            {
                var a = corners[i - 1];
                var b = corners[i];
                var c = corners[i + 1];
                var inVec = b - a;
                var outVec = c - b;
                var inLen = inVec.magnitude;
                var outLen = outVec.magnitude;
                if (inLen < 0.01f || outLen < 0.01f)
                {
                    result.Add(b);
                    continue;
                }

                var d = Mathf.Min(radius, inLen * 0.45f, outLen * 0.45f);
                var p1 = b - (inVec / inLen) * d;
                var p2 = b + (outVec / outLen) * d;
                for (var s = 0; s <= arcSegments; s++)
                {
                    var t = s / (float)arcSegments;
                    var u = 1f - t;
                    var p = (u * u) * p1 + (2f * u * t) * b + (t * t) * p2;
                    if ((p - result[result.Count - 1]).sqrMagnitude > 0.0001f)
                    {
                        result.Add(p);
                    }
                }
            }

            result.Add(corners[corners.Length - 1]);
            return result.ToArray();
        }

        // +240 goblins and +40 brutes (user, 2026-11-27: still too easy; were 460 and 36), then 30%
        // fewer, tougher brutes (76 to 53) the same day, then +300 goblins and +10 brutes.
        // 800 goblins and 20 fewer brutes (user, 2026-12-02; were 1000 and 63).
        private const int StoneGorgeRunners = 450;
        private const int StoneGorgeBrutes = 52;

        // 460 goblins and 36 brutes over about 26 s (user, 2026-11-23): about 1.4 brutes a second,
        // but scattered, sometimes two close together and sometimes a longer gap. The places are
        // fixed by a seed, so every run of the level is the same wave.
        // 70% of Orc Brutes spawn with 30% of Goblins first, then the remaining 30% of Brutes
        // spawn with the remaining 70% of fast Goblins so Goblins catch up and finish together.
        private static WaveEntry[] BuildStoneGorgeWaveEntries(EnemyDefinition runner, EnemyDefinition brute, int totalRunners = StoneGorgeRunners, int totalBrutes = StoneGorgeBrutes)
        {
            var entries = new List<WaveEntry>();
            var random = new System.Random(2602);
            var firstBrutes = Mathf.RoundToInt(totalBrutes * 0.7f);
            var firstRunners = Mathf.RoundToInt(totalRunners * 0.3f);
            AppendStoneGorgePhase(entries, runner, brute, firstRunners, firstBrutes, random);
            AppendStoneGorgePhase(entries, runner, brute, totalRunners - firstRunners, totalBrutes - firstBrutes, random);
            return entries.ToArray();
        }

        private static void AppendStoneGorgePhase(List<WaveEntry> entries, EnemyDefinition runner, EnemyDefinition brute,
            int runnerCount, int bruteCount, System.Random random)
        {
            var total = runnerCount + bruteCount;
            if (total <= 0)
            {
                return;
            }

            if (bruteCount <= 0)
            {
                entries.Add(new WaveEntry { enemy = runner, count = runnerCount });
                return;
            }

            var spacing = total / (float)bruteCount;
            var brutePlaces = new SortedSet<int>();
            for (var i = 0; i < bruteCount; i++)
            {
                var place = Mathf.RoundToInt((i + 0.5f + ((float)random.NextDouble() * 1.8f - 0.9f)) * spacing);
                place = Mathf.Clamp(place, 0, total - 1);
                while (brutePlaces.Contains(place))
                {
                    place = (place + 1) % total;
                }

                brutePlaces.Add(place);
            }

            var runnersInRow = 0;
            for (var place = 0; place < total; place++)
            {
                if (!brutePlaces.Contains(place))
                {
                    runnersInRow++;
                    continue;
                }

                if (runnersInRow > 0)
                {
                    entries.Add(new WaveEntry { enemy = runner, count = runnersInRow });
                    runnersInRow = 0;
                }

                entries.Add(new WaveEntry { enemy = brute, count = 1 });
            }

            if (runnersInRow > 0)
            {
                entries.Add(new WaveEntry { enemy = runner, count = runnersInRow });
            }
        }

        // 4 m everywhere but the gap, which is 2 m (one caveman holds part of it, 3 to 5 close it).
        private static float[] CreateStoneGorgeWidths()
        {
            // The gap 1 m wide (user, 2026-12-02; was 2 m): a real narrow passage, about 15 goblins a
            // second through it, two abreast at most (calculator: the 10 weakest builds then win in
            // about 30 tries; one in single file made the level trivial).
            return new[] { 4f, 4f, 4f, 4f, 4f, 2f, 2f, 4f, 4f, 4f, 4f };
        }

        private static Vector3[] CreateLevelTwoPath()
        {
            return new[]
            {
                new Vector3(-56f, 0f, 0f),
                new Vector3(-44f, 0f, 0f),
                new Vector3(-34f, 0f, 0f),
                new Vector3(-22f, 0f, 0f),
                new Vector3(-8f, 0f, 0f),
                new Vector3(8f, 0f, 0f),
                new Vector3(22f, 0f, 0f),
                new Vector3(34f, 0f, 0f),
                new Vector3(44f, 0f, 0f),
                new Vector3(56f, 0f, 0f)
            };
        }

        private static Vector3[] CreateLevelTwoUpperPath()
        {
            return new[]
            {
                new Vector3(-56f, 0f, 0f),
                new Vector3(-44f, 0f, 0f),
                new Vector3(-34f, 0f, 12f),
                new Vector3(-22f, 0f, 19f),
                new Vector3(-8f, 0f, 22f),
                new Vector3(8f, 0f, 22f),
                new Vector3(22f, 0f, 19f),
                new Vector3(34f, 0f, 12f),
                new Vector3(44f, 0f, 0f),
                new Vector3(56f, 0f, 0f)
            };
        }

        private static Vector3[] CreateLevelTwoLowerPath()
        {
            return new[]
            {
                new Vector3(-56f, 0f, 0f),
                new Vector3(-44f, 0f, 0f),
                new Vector3(-34f, 0f, -12f),
                new Vector3(-22f, 0f, -19f),
                new Vector3(-8f, 0f, -22f),
                new Vector3(8f, 0f, -22f),
                new Vector3(22f, 0f, -19f),
                new Vector3(34f, 0f, -12f),
                new Vector3(44f, 0f, 0f),
                new Vector3(56f, 0f, 0f)
            };
        }

        private static float[] CreateLevelTwoPathWidths()
        {
            return new[]
            {
                30f, 18f, 3f, 3f, 3f, 3f, 3f, 3f, 3f, 3f
            };
        }

        // Level 3 — Split Valley (double hourglass with central cauldron, split around the high
        // central plateau, and a short southern ambush chute):
        //   Primary (Entrance A -> Cauldron -> narrow 2.4 m North Shortcut -> Final Neck): ~93.2 m
        //   Secondary (Entrance B -> Cauldron -> wide 4.2 m South Bend -> Final Neck): ~104.9 m
        //   Tertiary (Entrance C Ambush -> South Bend -> Final Neck): ~52 m to the wall
        private static Vector3[] CreateLevelThreePath()
        {
            return new[]
            {
                new Vector3(-39f, 0f, 12f),
                new Vector3(-22f, 0f, 12f),
                new Vector3(-14f, 0f, 2f),
                new Vector3(4f, 0f, 2f),
                new Vector3(8f, 0f, 8f),
                new Vector3(17f, 0f, 8f),
                new Vector3(21f, 0f, 2f),
                new Vector3(29.5f, 0f, 2f),
                new Vector3(35.0f, 0f, 8.5f),
                new Vector3(41.5f, 0f, 14.5f),
                new Vector3(47.5f, 0f, 19.2f)
            };
        }

        private static float[] CreateLevelThreePrimaryWidths()
        {
            return new[] { 4.0f, 4.0f, 5.0f, 5.0f, 2.4f, 2.4f, 4.0f, 4.0f, 4.0f, 4.0f, 4.0f };
        }

        private static float[] CreateLevelThreeSurprisePrimaryWidths()
        {
            return new[] { 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f };
        }

        private static Vector3[] CreateLevelThreeSecondaryPath()
        {
            return new[]
            {
                new Vector3(-42f, 0f, -10f),
                new Vector3(-24f, 0f, -10f),
                new Vector3(-20f, 0f, -6f),
                new Vector3(-14f, 0f, 2f),
                new Vector3(4f, 0f, 2f),
                new Vector3(8f, 0f, -8f),
                new Vector3(18f, 0f, -8f),
                new Vector3(21f, 0f, 2f),
                new Vector3(29.5f, 0f, 2f),
                new Vector3(34.5f, 0f, 2f),
                new Vector3(37.8f, 0f, 0.9f),
                new Vector3(40.0f, 0f, -1.5f),
                new Vector3(40.8f, 0f, -4.8f),
                new Vector3(40.8f, 0f, -15.0f)
            };
        }

        private static float[] CreateLevelThreeSecondaryWidths()
        {
            return new[] { 4.0f, 4.0f, 4.0f, 5.0f, 5.0f, 4.2f, 4.2f, 4.0f, 4.0f, 4.0f, 4.0f, 4.0f, 4.0f, 4.0f };
        }

        private static float[] CreateLevelThreeSurpriseSecondaryWidths()
        {
            return new[] { 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f };
        }

        private static Vector3[] CreateLevelThreeAmbushPath()
        {
            return new[]
            {
                new Vector3(10f, 0f, -24.5f),
                new Vector3(10f, 0f, -15f),
                new Vector3(13f, 0f, -8f),
                new Vector3(18f, 0f, -8f),
                new Vector3(21f, 0f, 2f),
                new Vector3(29.5f, 0f, 2f),
                new Vector3(34.5f, 0f, 2f),
                new Vector3(37.8f, 0f, 0.9f),
                new Vector3(40.0f, 0f, -1.5f),
                new Vector3(40.8f, 0f, -4.8f),
                new Vector3(40.8f, 0f, -15.0f)
            };
        }

        private static float[] CreateLevelThreeAmbushWidths()
        {
            return new[] { 3.6f, 3.6f, 4.2f, 4.2f, 4.0f, 4.0f, 4.0f, 4.0f, 4.0f, 4.0f, 4.0f };
        }

        private static float[] CreateLevelThreeSurpriseAmbushWidths()
        {
            return new[] { 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f, 7.0f };
        }

        // Narrow northern goat-track bypass (2 m wide, matching Level 2's narrow gap) for the Level 3
        // Hard challenge ("Surprise"): branches off the western cauldron, arcs above the plateau and
        // upper tower sites, and rejoins the upper exit right in front of the top wall.
        private static Vector3[] CreateLevelThreeSurpriseBypassPath()
        {
            return new[]
            {
                new Vector3(-11.0f, 0f, 2.0f),
                new Vector3(-5.5f, 0f, 7.8f),
                new Vector3(2.0f, 0f, 13.0f),
                new Vector3(11.5f, 0f, 16.5f),
                new Vector3(21.5f, 0f, 18.0f),
                new Vector3(31.5f, 0f, 17.5f),
                new Vector3(39.5f, 0f, 15.8f),
                new Vector3(42.0f, 0f, 15.0f)
            };
        }

        private static float[] CreateLevelThreeSurpriseBypassWidths()
        {
            return new[] { 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f };
        }

        // Level 3 wave (38 s spawn):
        //   Entrance A (top left, continuous 0-38 s): 520 Runners, 44 Brutes, 18 Shamans
        //   Entrance B (bottom left, continuous 0-38 s): 520 Runners, 44 Brutes, 18 Shamans
        //   Entrance C (southern ambush, starts after 22 s): 320 Runners, 22 Brutes, 12 Shamans
        //   Total: 1360 Runners + 110 Brutes + 48 Shamans = 1518 enemies.
        private static WaveEntry[] BuildSplitValleyWaveEntries(
            EnemyDefinition runner,
            EnemyDefinition brute,
            EnemyDefinition shaman)
        {
            return new[]
            {
                // Entrance A (top left): continuous stream with zero pauses across 0-38 s.
                new WaveEntry { enemy = runner, count = 520, entrance = 1, startTime = 0.0f,  duration = 38.0f },
                new WaveEntry { enemy = brute,  count = 44,  entrance = 1, startTime = 1.5f,  duration = 28.5f },
                new WaveEntry { enemy = shaman, count = 18,  entrance = 1, startTime = 5.0f,  duration = 31.0f },

                // Entrance B (bottom left): identical continuous stream with zero pauses across 0-38 s.
                new WaveEntry { enemy = runner, count = 520, entrance = 2, startTime = 0.0f,  duration = 38.0f },
                new WaveEntry { enemy = brute,  count = 44,  entrance = 2, startTime = 1.5f,  duration = 28.5f },
                new WaveEntry { enemy = shaman, count = 18,  entrance = 2, startTime = 5.0f,  duration = 31.0f },

                // Entrance C (southern ambush chute): unleashes after the 22nd second (22-38 s).
                new WaveEntry { enemy = runner, count = 320, entrance = 3, startTime = 22.0f, duration = 16.0f },
                new WaveEntry { enemy = brute,  count = 22,  entrance = 3, startTime = 22.2f, duration = 11.8f },
                new WaveEntry { enemy = shaman, count = 12,  entrance = 3, startTime = 22.8f, duration = 13.7f }
            };
        }

        // Level 3 Easy challenge ("Triple Ambush"): southern ambush starts from 0 s with 3x its normal count.
        //   Total: 2000 Runners + 154 Brutes + 72 Shamans = 2226 enemies across 38 s.
        private static WaveEntry[] BuildSplitValleyTripleAmbushWaveEntries(
            EnemyDefinition runner,
            EnemyDefinition brute,
            EnemyDefinition shaman)
        {
            return new[]
            {
                // Entrance A (top left): standard Level 3 stream.
                new WaveEntry { enemy = runner, count = 520, entrance = 1, startTime = 0.0f, duration = 38.0f },
                new WaveEntry { enemy = brute,  count = 44,  entrance = 1, startTime = 1.5f, duration = 28.5f },
                new WaveEntry { enemy = shaman, count = 18,  entrance = 1, startTime = 5.0f, duration = 31.0f },

                // Entrance B (bottom left): standard Level 3 stream.
                new WaveEntry { enemy = runner, count = 520, entrance = 2, startTime = 0.0f, duration = 38.0f },
                new WaveEntry { enemy = brute,  count = 44,  entrance = 2, startTime = 1.5f, duration = 28.5f },
                new WaveEntry { enemy = shaman, count = 18,  entrance = 2, startTime = 5.0f, duration = 31.0f },

                // Entrance C (southern ambush): active from the start with 3x normal count (960/66/36).
                new WaveEntry { enemy = runner, count = 960, entrance = 3, startTime = 0.0f, duration = 38.0f },
                new WaveEntry { enemy = brute,  count = 66,  entrance = 3, startTime = 1.5f, duration = 28.5f },
                new WaveEntry { enemy = shaman, count = 36,  entrance = 3, startTime = 5.0f, duration = 31.0f }
            };
        }

        // Level 3 Hard challenge ("Surprise"): ~3x total enemies (goblin-heavy) across 30 s.
        //   0-10 s: normal Level 3 pace on western entrances A & B; entrance C stays silent.
        //   10-30 s: floodgate bursts on A & B with a massive rush.
        //   22-30 s (last 8 s): hidden southern entrance C suddenly gushes out.
        //   Total: 3120 Runners + 180 Brutes + 76 Shamans = 3376 enemies.
        private static WaveEntry[] BuildSplitValleySurpriseWaveEntries(
            EnemyDefinition runner,
            EnemyDefinition brute,
            EnemyDefinition shaman)
        {
            return new[]
            {
                // Phase 1 (0-14 s): all western brutes spawn in the first 14 s (normal speed) with
                // lighter goblins & shamans mixed in, so they finish reaching the walls together
                // with the last goblins (~68-70 s).
                new WaveEntry { enemy = runner, count = 108, entrance = 1, startTime = 0.0f,  duration = 10.0f },
                new WaveEntry { enemy = brute,  count = 74,  entrance = 1, startTime = 0.5f,  duration = 13.5f },
                new WaveEntry { enemy = shaman, count = 3,   entrance = 1, startTime = 5.0f,  duration = 5.0f  },

                new WaveEntry { enemy = runner, count = 108, entrance = 2, startTime = 0.0f,  duration = 10.0f },
                new WaveEntry { enemy = brute,  count = 74,  entrance = 2, startTime = 0.5f,  duration = 13.5f },
                new WaveEntry { enemy = shaman, count = 3,   entrance = 2, startTime = 5.0f,  duration = 5.0f  },

                // Phase 2 (10-40 s): goblins & shamans pour from western entrances A & B.
                new WaveEntry { enemy = runner, count = 1100, entrance = 1, startTime = 10.0f, duration = 30.0f },
                new WaveEntry { enemy = shaman, count = 27,   entrance = 1, startTime = 10.0f, duration = 26.0f },

                new WaveEntry { enemy = runner, count = 1100, entrance = 2, startTime = 10.0f, duration = 30.0f },
                new WaveEntry { enemy = shaman, count = 27,   entrance = 2, startTime = 10.0f, duration = 26.0f },

                // Phase 3: southern ambush (shorter route) — brutes lead 22-26 s, goblins follow 24-40 s
                // so they reach the lower wall together (~55 s).
                new WaveEntry { enemy = runner, count = 704, entrance = 3, startTime = 24.0f, duration = 16.0f },
                new WaveEntry { enemy = brute,  count = 32,  entrance = 3, startTime = 22.0f, duration = 4.0f  },
                new WaveEntry { enemy = shaman, count = 16,  entrance = 3, startTime = 24.0f, duration = 13.0f }
            };
        }

        private static Vector3[] CreateLevelFourPath()
        {
            return new[]
            {
                new Vector3(-104f, 0f, 30f),
                new Vector3(-82f, 0f, 30f),
                new Vector3(-64f, 0f, 20f),
                new Vector3(-52f, 0f, 2f),
                new Vector3(-66f, 0f, -22f),
                new Vector3(-42f, 0f, -42f),
                new Vector3(-10f, 0f, -48f),
                new Vector3(18f, 0f, -34f),
                new Vector3(1f, 0f, -10f),
                new Vector3(-18f, 0f, 8f),
                new Vector3(2f, 0f, 31f),
                new Vector3(36f, 0f, 44f),
                new Vector3(70f, 0f, 36f),
                new Vector3(88f, 0f, 14f),
                new Vector3(70f, 0f, -8f),
                new Vector3(42f, 0f, -12f),
                new Vector3(54f, 0f, -38f),
                new Vector3(86f, 0f, -42f),
                new Vector3(106f, 0f, -22f)
            };
        }

        private static Vector3[] CreateLevelFivePath()
        {
            return new[]
            {
                new Vector3(-180f, 0f, 150f),
                new Vector3(-110f, 0f, 150f),
                new Vector3(0f, 0f, 145f),
                new Vector3(110f, 0f, 150f),
                new Vector3(180f, 0f, 125f),
                new Vector3(180f, 0f, 78f),
                new Vector3(110f, 0f, 50f),
                new Vector3(0f, 0f, 55f),
                new Vector3(-110f, 0f, 50f),
                new Vector3(-180f, 0f, 25f),
                new Vector3(-180f, 0f, -28f),
                new Vector3(-110f, 0f, -50f),
                new Vector3(0f, 0f, -45f),
                new Vector3(110f, 0f, -50f),
                new Vector3(180f, 0f, -78f),
                new Vector3(180f, 0f, -128f),
                new Vector3(110f, 0f, -150f),
                new Vector3(0f, 0f, -145f),
                new Vector3(-110f, 0f, -150f),
                new Vector3(-180f, 0f, -150f)
            };
        }

        private static Vector3[] CreateLevelSixPath()
        {
            return new[]
            {
                new Vector3(-72f, 0f, 30f),
                new Vector3(-36.5f, 0f, 30f),
                new Vector3(-36f, 0f, 30f),
                new Vector3(-36f, 0f, 5f),
                new Vector3(12f, 0f, 5f),
                new Vector3(12f, 0f, -11f),
                new Vector3(-18f, 0f, -11f),
                new Vector3(-18f, 0f, -30f),
                new Vector3(72f, 0f, -30f)
            };
        }

        private static float[] CreateLevelSixPathWidths()
        {
            var widths = new float[9];
            for (var i = 0; i < widths.Length; i++)
            {
                widths[i] = i < 2 ? 6f : 3f;
            }

            return widths;
        }

        private static Vector3[] CreateLevelSevenPath()
        {
            return new[]
            {
                Vector3.zero,
                Vector3.zero
            };
        }

        private static Vector3[] CreateLevelTwoThreeExitUpperPath()
        {
            return new[]
            {
                new Vector3(-56f, 0f, 0f),
                new Vector3(-44f, 0f, 0f),
                new Vector3(-34f, 0f, 12f),
                new Vector3(-22f, 0f, 19f),
                new Vector3(-8f, 0f, 22f),
                new Vector3(8f, 0f, 22f),
                new Vector3(22f, 0f, 19f),
                new Vector3(34f, 0f, 12f),
                new Vector3(44f, 0f, 12f),
                new Vector3(56f, 0f, 12f)
            };
        }

        private static Vector3[] CreateLevelTwoThreeExitLowerPath()
        {
            return new[]
            {
                new Vector3(-56f, 0f, 0f),
                new Vector3(-44f, 0f, 0f),
                new Vector3(-34f, 0f, -12f),
                new Vector3(-22f, 0f, -19f),
                new Vector3(-8f, 0f, -22f),
                new Vector3(8f, 0f, -22f),
                new Vector3(22f, 0f, -19f),
                new Vector3(34f, 0f, -12f),
                new Vector3(44f, 0f, -12f),
                new Vector3(56f, 0f, -12f)
            };
        }

        private static EnemyDefinition CreateEnemy(string id, string name, EnemyRole role, string shortDescription, string weaknessDescription, float hp, float speed, int lifeDamage, int killReward, Color color, float scale)
        {
            var enemy = ScriptableObject.CreateInstance<EnemyDefinition>();
            enemy.id = id;
            enemy.displayName = name;
            enemy.shortDescription = shortDescription;
            enemy.weaknessDescription = weaknessDescription;
            enemy.role = role;
            enemy.maxHealth = hp;
            enemy.speed = speed;
            enemy.lifeDamage = lifeDamage;
            enemy.killReward = killReward;
            enemy.color = color;
            enemy.visualScale = scale;
            return enemy;
        }

        private static WaveEntry[] BuildLevelOneWaveEntries(EnemyDefinition runner, EnemyDefinition brute)
        {
            var entries = new List<WaveEntry>();
            var remainingRunners = 170;
            var remainingBrutes = 45;
            while (remainingRunners > 0 || remainingBrutes > 0)
            {
                if (remainingRunners > 0)
                {
                    var runnerCount = Mathf.Min(7, remainingRunners);
                    entries.Add(new WaveEntry { enemy = runner, count = runnerCount });
                    remainingRunners -= runnerCount;
                }

                if (remainingBrutes > 0)
                {
                    var bruteCount = Mathf.Min(2, remainingBrutes);
                    entries.Add(new WaveEntry { enemy = brute, count = bruteCount });
                    remainingBrutes -= bruteCount;
                }
            }

            return entries.ToArray();
        }

        private static WaveEntry[] BuildLevelThreeWaveEntries(
            EnemyDefinition runner,
            EnemyDefinition brute,
            EnemyDefinition shaman,
            EnemyDefinition vampire,
            EnemyDefinition harpy,
            EnemyDefinition zombie)
        {
            var entries = new List<WaveEntry>();
            AddWaveEntries(entries, runner, 360, 18);
            AddWaveEntries(entries, zombie, 230, 11);
            AddWaveEntries(entries, runner, 270, 17);
            AddWaveEntries(entries, brute, 120, 5);
            AddWaveEntries(entries, shaman, 45, 2);
            AddWaveEntries(entries, runner, 330, 20);
            AddWaveEntries(entries, harpy, 135, 7);
            AddWaveEntries(entries, zombie, 210, 10);
            AddWaveEntries(entries, vampire, 55, 2);
            AddWaveEntries(entries, brute, 135, 6);
            AddWaveEntries(entries, runner, 150, 18);
            return entries.ToArray();
        }

        private static WaveEntry[] BuildLevelFourStressWaveEntries(
            EnemyDefinition runner,
            EnemyDefinition brute,
            EnemyDefinition shaman,
            EnemyDefinition vampire,
            EnemyDefinition harpy,
            EnemyDefinition zombie)
        {
            var entries = new List<WaveEntry>();
            AddWaveEntries(entries, runner, 10000, 50);
            return entries.ToArray();
        }

        private static void AddWaveEntries(List<WaveEntry> entries, EnemyDefinition enemy, int totalCount, int chunkSize)
        {
            var remaining = totalCount;
            while (remaining > 0)
            {
                var count = Mathf.Min(Mathf.Max(1, chunkSize), remaining);
                entries.Add(new WaveEntry { enemy = enemy, count = count });
                remaining -= count;
            }
        }

        // The rock's own upgrades: its roll and its three specials (quake, fire, shatter), each with
        // two Kill Essence upgrades. Out of the tree while the thrown spear is the first weapon
        // (user, 2026-11-12: "hide the rock's upgrades for now"); the rock comes back later.
        internal static SkillNodeDefinition[] RockNodesForLater()
        {
            return new[]
            {
                TreeNode("rock_roll", "Longer Roll", "The rock rolls 2 m further.", "roll", new Vector2(115f, -118f), 5, CurrencyType.KillEssence, 4, 1.25f, "volley_core", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponRollDistanceFlat, 2f)),
                TreeNode("rock_quake", "Quake", "Special: where the rock lands, goblins within 3.5 m are stunned for 0.8 s.", "quake", new Vector2(-142f, 117f), 1, CurrencyType.ChallengeToken, 2, 1.2f, "volley_core", true,
                    TreeEffect(UpgradeEffectType.ActiveWeaponQuakeRadiusFlat, 3.5f), TreeEffect(UpgradeEffectType.ActiveWeaponQuakeSecondsFlat, 0.8f)),
                TreeNode("rock_quake_radius", "Wide Quake", "Quake: reaches 0.5 m further.", "quake|plus", new Vector2(-195f, 233f), 5, CurrencyType.KillEssence, 6, 1.25f, "rock_quake", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponQuakeRadiusFlat, 0.5f)),
                TreeNode("rock_quake_time", "Deep Quake", "Quake: the stun lasts 0.2 s longer.", "quake|time", new Vector2(-243f, 112f), 5, CurrencyType.KillEssence, 6, 1.25f, "rock_quake", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponQuakeSecondsFlat, 0.2f)),
                TreeNode("rock_fire", "Fire Rock", "Special: the rock burns and leaves a burning trail where it rolls.", "fire", new Vector2(75f, 108f), 1, CurrencyType.ChallengeToken, 3, 1.2f, "volley_core", true,
                    TreeEffect(UpgradeEffectType.ActiveWeaponFireTrailUnlock, 1f)),
                TreeNode("rock_fire_damage", "Hotter Fire", "Fire Rock: each burn tick deals 20% more.", "fire|up", new Vector2(181f, 158f), 5, CurrencyType.KillEssence, 6, 1.25f, "rock_fire", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponFireDamagePercent, 20f)),
                TreeNode("rock_fire_rate", "Fierce Fire", "Fire Rock: burns 0.5 more times per second.", "fire|fast", new Vector2(103f, 238f), 5, CurrencyType.KillEssence, 6, 1.25f, "rock_fire", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponFireTicksPerSecondFlat, 0.5f)),
                TreeNode("rock_shatter", "Shatter", "Special: at the end of its roll the rock bursts into 5 shards, each hitting where it lands for 40% of the rock's damage.", "shatter", new Vector2(25f, -171f), 1, CurrencyType.ChallengeToken, 4, 1.2f, "volley_core", true,
                    TreeEffect(UpgradeEffectType.ActiveWeaponShatterShardsFlat, 5f), TreeEffect(UpgradeEffectType.ActiveWeaponShatterDamagePercent, 40f)),
                TreeNode("rock_shatter_shards", "More Shards", "Shatter: 2 more shards.", "shatter|plus", new Vector2(-41f, -263f), 5, CurrencyType.KillEssence, 6, 1.25f, "rock_shatter", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponShatterShardsFlat, 2f)),
                TreeNode("rock_shatter_damage", "Sharp Shards", "Shatter: each shard deals 10% more of the rock's damage.", "shatter|up", new Vector2(104f, -261f), 5, CurrencyType.KillEssence, 6, 1.25f, "rock_shatter", false,
                    TreeEffect(UpgradeEffectType.ActiveWeaponShatterDamagePercent, 10f)),
            };
        }

        private static SkillNodeDefinition LaterRanks(SkillNodeDefinition node, int killEssence, float growth = 1.25f)
        {
            node.laterRankCost = new CurrencyAmount(CurrencyType.KillEssence, killEssence);
            node.laterRankGrowth = growth;
            return node;
        }

        private static SkillNodeDefinition NeedsPrerequisiteMaxed(SkillNodeDefinition node)
        {
            node.needsPrerequisitesMaxed = true;
            return node;
        }

        private static SkillNodeDefinition MinLevel(int minLevelIndex, SkillNodeDefinition node)
        {
            node.minLevelIndex = minLevelIndex;
            return node;
        }

        private static SkillNodeDefinition RankExtraCosts(SkillNodeDefinition node, params int[] costs)
        {
            node.rankExtraCosts = costs;
            return node;
        }

        private static SkillNodeDefinition RankCosts(SkillNodeDefinition node, params int[] costs)
        {
            node.rankCosts = costs;
            return node;
        }

        private static SkillNodeDefinition TreeNode(string id, string displayName, string description, string iconKey, Vector2 position,
            int maxRanks, CurrencyType currency, int cost, float costGrowth, string prerequisite, bool isMajor,
            params UpgradeEffect[] effects)
        {
            return new SkillNodeDefinition
            {
                id = id,
                displayName = displayName,
                description = description,
                iconKey = iconKey,
                radialPosition = position,
                maxRanks = maxRanks,
                costGrowthMultiplier = costGrowth,
                costs = new[] { new CurrencyAmount(currency, cost) },
                prerequisiteNodeIds = new[] { prerequisite },
                isMajorUnlock = isMajor,
                effects = effects
            };
        }

        // A node that costs a second currency too. The mammoth is stronger than the other towers,
        // so it costs a Victory Sigil and 3 Challenge Sigils (user, 2026-11-12) and can still be
        // bought before the boss. TEMPORARY price.
        private static SkillNodeDefinition WithExtraCost(SkillNodeDefinition node, CurrencyType currency, int amount)
        {
            node.costs = new[] { node.costs[0], new CurrencyAmount(currency, amount) };
            return node;
        }

        private static UpgradeEffect TreeEffect(UpgradeEffectType type, float value, string targetId = null)
        {
            return new UpgradeEffect { type = type, value = value, targetId = targetId };
        }

        private static TowerDefinition CreateTower(
            string id,
            string name,
            TowerRole role,
            string shortDescription,
            string weaknessDescription,
            int era,
            int limit,
            float range,
            float damage,
            float fireInterval,
            float projectileSpeed,
            Color color,
            ProjectilePattern projectilePattern = ProjectilePattern.Direct,
            float splashRadius = 0f,
            float knockbackDistance = 0f,
            float arcFlightTimeMultiplier = 1f)
        {
            var tower = ScriptableObject.CreateInstance<TowerDefinition>();
            tower.id = id;
            tower.displayName = name;
            tower.shortDescription = shortDescription;
            tower.weaknessDescription = weaknessDescription;
            tower.role = role;
            tower.eraIndex = era;
            tower.perTypeLimit = limit;
            tower.range = range;
            tower.damage = damage;
            tower.fireInterval = fireInterval;
            tower.projectileSpeed = projectileSpeed;
            tower.projectilePattern = projectilePattern;
            tower.splashRadius = splashRadius;
            tower.knockbackDistance = knockbackDistance;
            tower.arcFlightTimeMultiplier = arcFlightTimeMultiplier;
            tower.color = color;
            return tower;
        }
    }
}
