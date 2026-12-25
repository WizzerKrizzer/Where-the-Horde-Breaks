using System;
using System.Collections.Generic;
using System.Diagnostics;
using TowerDefense.Data;
using TowerDefense.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace TowerDefense.Runtime
{
    [DefaultExecutionOrder(100)]
    public sealed class HordeEnemyManager : MonoBehaviour
    {
        private const int InstanceBatchSize = 1023;
        private const float RoadHalfWidth = 2.65f;
        private const float VisualRadius = 0.34f;
        private const float MaximumVisualRadius = VisualRadius * 1.45f;
        private const float SpatialCellSize = 1.2f;
        // The normalized enemy meshes use state.scale as their visible radius.
        // Keep contact only slightly outside the silhouette to avoid visible gaps.
        private const float CollisionDiameter = 0.58f;
        private const float FlowCellSize = 0.62f;
        private const int MinimumSpawnsPerWindow = 14;
        private const int MaximumSpawnsPerWindow = 16;
        // A family of enemies should share an authored base speed, but no crowd
        // should begin every stride and reach every corner at the same instant.
        // Large variation makes every rear runner constantly catch, brake and
        // re-catch the runner ahead. Animation phase already breaks the visual
        // grid, so ordinary horde members need nearly one shared convoy speed.
        private const float MinimumPersonalSpeedFactor = 0.97f;
        private const float MaximumPersonalSpeedFactor = 1.03f;

        [SerializeField, Tooltip("Diagnostic only: draw the cyan navigation boundary when a wave starts.")]
        private bool showNavigationBoundary;

        [NonSerialized] private readonly List<EnemyDefinition> spawnSequence = new();
        [NonSerialized] private readonly List<int> spawnEntrances = new();
        [NonSerialized] private readonly List<float> scheduledSpawnTimes = new();
        [NonSerialized] private bool hasScheduledSpawns;
        [NonSerialized] private readonly Matrix4x4[] matrixBatch = new Matrix4x4[InstanceBatchSize];
        [NonSerialized] private readonly Dictionary<Vector2Int, List<int>> spatialBuckets = new();
        [NonSerialized] private readonly List<int> nearbyIndices = new(192);
        [NonSerialized] private readonly List<Vector3> spawnBatchPositions = new(64);
        [NonSerialized] private Vector3[] positions;
        [NonSerialized] private Vector3[] previousPositions;
        [NonSerialized] private float[] pathDistances;
        [NonSerialized] private Vector3[] velocities;
        [NonSerialized] private float[] crowdSpeedFactors;
        [NonSerialized] private float[] visualScales;
        [NonSerialized] private float[] visualPulsePhases;
        [NonSerialized] private float[] visualPulseSpeeds;
        [NonSerialized] private float[] speeds;
        [NonSerialized] private float[] slowMultipliers;
        [NonSerialized] private float[] slowTimers;
        [NonSerialized] private float[] attackTimers;
        [NonSerialized] private float[] spawnTimes;
        [NonSerialized] private float[] spawnLateralOffsets;
        [NonSerialized] private float[] health;
        [NonSerialized] private float[] reservedDamage;
        [NonSerialized] private int[] pendingLethalFrame;
        [NonSerialized] private float[] burnDamagePerSecond;
        [NonSerialized] private float[] burnTimers;
        [NonSerialized] private Vector3[] knockbackVelocities;
        [NonSerialized] private EnemyDefinition[] definitions;
        [NonSerialized] private bool[] alive;
        [NonSerialized] private Vector4[] gpuControls;
        [NonSerialized] private Vector2[] gpuImpulses;
        [NonSerialized] private GpuHordeSimulation.AgentState[] gpuSpawnStates;
        [NonSerialized] private GpuHordeSimulation gpuSimulation;
        [NonSerialized] private IReadOnlyList<ICombatTarget> combatTargets;
        // Mass hit by area effects that asked for a report, by report id, until taken.
        [NonSerialized] private readonly Dictionary<int, float> areaReports = new();
        // Area damage whose real amount comes back from the GPU later (event 11), by report id, and
        // the next id (above any a tower uses for its own reports).
        [NonSerialized] private readonly Dictionary<int, Action<float>> damageReports = new();
        [NonSerialized] private readonly Dictionary<uint, Action<float>> projectileDamageReports = new();
        [NonSerialized] private readonly Queue<uint> projectileDamageOrder = new();
        [NonSerialized] private readonly Dictionary<uint, Action<float>> burnDamageReports = new();
        [NonSerialized] private readonly Dictionary<(object target, System.Reflection.MethodInfo method), uint> burnSourceIds = new();
        [NonSerialized] private uint nextBurnSourceId = 1u;
        [NonSerialized] private int nextDamageReportId = 1 << 24;
        // Living Shamans (agent indices) and the time to each one's next heal.
        [NonSerialized] private readonly List<int> healers = new();
        [NonSerialized] private readonly List<float> healerTimers = new();
        [NonSerialized] private readonly Dictionary<int, ShamanVisual> shamanVisuals = new();
        [NonSerialized] private readonly Dictionary<int, (Vector3 impulse, float rise)> pendingShamanDeaths = new();
        [NonSerialized] private readonly GpuHordeSimulation.ShamanSnapshot[] shamanSnapshotBuffer = new GpuHordeSimulation.ShamanSnapshot[256];
        [NonSerialized] private readonly EnemyRunStats runStats = new();
        [NonSerialized] private EnemyDefinition primaryHealerDefinition;
        [NonSerialized] private float[] maxHealths;
        [NonSerialized] private float pendingShamanPulseHealTotal;
        [NonSerialized] private GpuHordeSimulation.AgentState[] debugGpuStates;
        // Mass of the bodies such effects could not push, by report id, until taken.
        [NonSerialized] private readonly Dictionary<int, float> blockedReports = new();
        [NonSerialized] private WaveDefinition wave;
        [NonSerialized] private CrowdSolverProfile activeCrowdSolverProfile;
        [NonSerialized] private PathRoute path;
        [NonSerialized] private HordeFlowField flowField;
        [NonSerialized] private Mesh mesh;
        [NonSerialized] private Material material;
        [NonSerialized] private Material slowedMaterial;
        [NonSerialized] private MaterialPropertyBlock properties;
        [NonSerialized] private GameObject boundaryDebugObject;
        [NonSerialized] private Mesh boundaryDebugMesh;
        private float elapsed;
        // Seconds the horde has simulated since the wave began (the game's own clock for it).
        public float SimulatedSeconds => elapsed;
        private float spawnElapsed;
        [NonSerialized] private int spawnLaneCursor;
        [NonSerialized] private Vector3[] spawnLanePositions;
        [NonSerialized] private float[] spawnLaneBlockedUntil;
        [NonSerialized] private int[] spawnLaneLastSpawnFrame;
        private uint openFieldSpawnSequence;
        [NonSerialized] private int lastSpawnOccupancyFrame;
        [NonSerialized] private int spawnWindowRemaining;
        [NonSerialized] private float nextSpawnWindowTime;
        private int totalSpawned;
        private bool preparingWave;
        private int activeCount;
        private int totalResolved;
        private float lastSpawnMs;
        private float lastSimMs;
        private float lastBucketMs;
        private float lastDrawMs;
        private float lastStatusMs;
        private float lastTierMs;
        private float lastCombatMs;
        private float lastMovementMs;
        private float lastSegmentMs;
        private float lastCrowdMs;
        private float lastKnockbackMs;
        private float lastSampleMs;
        private int lastVisibleDrawn;
        private int lastFullFidelityCount;
        private int lastCheapFidelityCount;
        private int lastNearCombatCount;
        private bool running;
        private float activeRoadHalfWidth = RoadHalfWidth;
        private float activeEnemyScaleMultiplier = 1f;
        private float activeEnemyMassMultiplier = 1f;
        private float activeMaximumVisualRadius = MaximumVisualRadius;
        private float activeNavigationWallInset = MaximumVisualRadius;
        private float activeSolverCollisionDiameter = CollisionDiameter;
        private bool usesOpenFieldNavigation;
        private float activeFixedSimulationStep = 1f / 60f;
        private float gpuSimulationAccumulator;
        private int gpuStepsThisFrame = 1;
        internal int SimulationTicksLastFrame { get; private set; }

        public int TotalSpawned => totalSpawned;
        public int ActiveCount => activeCount;
        public int TotalResolved => totalResolved;
        public bool IsRunning => running;

        // SPAWN before the battle (user, 2026-11-26): the prepared wave's horde is woken up and its
        // places are filled one by one on request, with whatever enemy was asked for, instead of on
        // the wave's clock. Starting the battle builds the wave afresh.
        private bool sandbox;
        private int sandboxQueued;

        public bool InSandbox => sandbox;

        // Packed attacker direction & heavy flag from the latest GPU dynamic-target hit event
        // (HordeSimulation.compute ResolveDynamicTargetDamage -> HordeEvent.padding):
        //   >= 50f: no attacker
        //   > 5f:   heavy attacker (mass >= 2.5), blow angle = meta - 10f (radians, attacker -> target)
        //   <= 5f:  normal attacker, blow angle = meta (radians, attacker -> target)
        public static float LastDynamicTargetHitMeta { get; private set; } = 100f;

        public static bool TryDecodeDynamicTargetHitMeta(float meta, out Vector3 blowDirection, out bool isHeavy)
        {
            if (meta >= 50f)
            {
                blowDirection = Vector3.zero;
                isHeavy = false;
                return false;
            }

            isHeavy = meta > 5f;
            var angle = isHeavy ? meta - 10f : meta;
            blowDirection = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            return true;
        }

        public bool TrySpawnSandbox(EnemyDefinition definition)
        {
            if (definition == null || gpuSimulation == null || wave == null || path == null || (running && !sandbox))
            {
                return false;
            }

            var next = totalSpawned + sandboxQueued;
            if (next >= spawnSequence.Count)
            {
                return false;
            }

            sandbox = true;
            running = true;
            spawnSequence[next] = definition;
            spawnTimes[next] = 0f;
            sandboxQueued++;
            return true;
        }

        public float TakeAreaReport(int reportId)
        {
            if (!areaReports.TryGetValue(reportId, out var mass))
            {
                return 0f;
            }

            areaReports.Remove(reportId);
            return mass;
        }

        public float TakeBlockedReport(int reportId)
        {
            if (!blockedReports.TryGetValue(reportId, out var mass))
            {
                return 0f;
            }

            blockedReports.Remove(reportId);
            return mass;
        }
        public bool IsComplete => running && totalSpawned >= spawnSequence.Count && activeCount == 0;
        public event Action<EnemyDefinition> EnemySpawned;
        public event Action<EnemyDefinition> EnemyKilled;
        public event Action<EnemyDefinition> EnemyEscaped;
        public HordePerformanceSnapshot Performance => new(
            lastSpawnMs,
            lastSimMs,
            lastBucketMs,
            lastDrawMs,
            lastStatusMs,
            lastTierMs,
            lastCombatMs,
            lastMovementMs,
            lastSegmentMs,
            lastCrowdMs,
            lastKnockbackMs,
            lastSampleMs,
            lastVisibleDrawn,
            lastFullFidelityCount,
            lastCheapFidelityCount,
            lastNearCombatCount,
            gpuSimulation?.OverflowCellCount ?? 0u,
            gpuSimulation?.DroppedAgentCount ?? 0u,
            gpuSimulation?.MaximumCellOccupancy ?? 0u,
            gpuSimulation?.OverlapPairCount ?? 0u,
            gpuSimulation?.MaximumOverlapFraction ?? 0f,
            gpuSimulation?.OrdinaryBackwardStepCount ?? 0u,
            gpuSimulation?.MaximumOrdinaryBacktrack ?? 0f,
            gpuSimulation?.NormalizedNeighborSpacing ?? 0f,
            gpuSimulation?.ActiveContactPairCount ?? 0u,
            gpuSimulation?.ShallowContactPairCount ?? 0u,
            gpuSimulation?.DeepOverlapPairCount ?? 0u,
            gpuSimulation?.PersistentDeepContactBodyCount ?? 0u,
            gpuSimulation?.DeepContactDurationSeconds ?? 0f,
            gpuSimulation?.GridCapacityFailureCount ?? 0u,
            gpuSimulation != null
                ? "GPU Compute / HordeIndirect"
                : material != null && material.shader != null ? material.shader.name : "none");

        public void SetCombatTargets(IReadOnlyList<ICombatTarget> targets)
        {
            combatTargets = targets;
        }

        public void BeginWave(WaveDefinition waveDefinition, PathRoute route)
        {
            if (!running && gpuSimulation != null && wave == waveDefinition && path == route &&
                totalSpawned == 0 && activeCount == 0)
            {
                running = true;
                if (!preparingWave)
                {
                    GameAudio.PlayWaveStart();
                }
                return;
            }

            Clear();
            wave = waveDefinition;
            path = route;
            BuildSpawnSequence();
            if (wave == null || path == null || !path.HasUsableRoute || spawnSequence.Count == 0)
            {
                running = false;
                return;
            }

            var count = spawnSequence.Count;
            healers.Clear();
            healerTimers.Clear();
            ShamanVisual.ClearAll();
            shamanVisuals.Clear();
            pendingShamanDeaths.Clear();
            runStats.Reset();
            primaryHealerDefinition = null;
            pendingShamanPulseHealTotal = 0f;
            CombatDebugOverlay.Bind(this);
            CombatDebugOverlay.ClearNumbers();
            TotalHealed = 0f;
            HeavyHits = 0;
            positions = new Vector3[count];
            previousPositions = new Vector3[count];
            pathDistances = new float[count];
            velocities = new Vector3[count];
            crowdSpeedFactors = new float[count];
            visualScales = new float[count];
            visualPulsePhases = new float[count];
            visualPulseSpeeds = new float[count];
            speeds = new float[count];
            slowMultipliers = new float[count];
            slowTimers = new float[count];
            attackTimers = new float[count];
            spawnTimes = new float[count];
            if (hasScheduledSpawns)
            {
                for (var i = 0; i < count && i < scheduledSpawnTimes.Count; i++)
                {
                    spawnTimes[i] = scheduledSpawnTimes[i];
                }
            }
            spawnLateralOffsets = new float[count];
            health = new float[count];
            maxHealths = new float[count];
            reservedDamage = new float[count];
            pendingLethalFrame = new int[count];
            Array.Fill(pendingLethalFrame, -10);
            burnDamagePerSecond = new float[count];
            burnTimers = new float[count];
            knockbackVelocities = new Vector3[count];
            definitions = new EnemyDefinition[count];
            alive = new bool[count];
            gpuControls = new Vector4[count];
            gpuImpulses = new Vector2[count];
            gpuSpawnStates = new GpuHordeSimulation.AgentState[count];
            activeEnemyScaleMultiplier = Mathf.Clamp(wave.enemyScaleMultiplier, 0.1f, 2f);
            activeEnemyMassMultiplier = Mathf.Clamp(wave.enemyMassMultiplier, 0.5f, 3f);
            activeMaximumVisualRadius = EstimateMaximumVisualRadius(spawnSequence) * 1.04f;
            // Every horde shares one fixed solver contract. Wave assets retain
            // their gameplay/spawn tuning, but cannot trade contact quality for
            // a level-specific physics profile.
            activeCrowdSolverProfile = CrowdSolverProfile.Default;
            activeSolverCollisionDiameter = activeCrowdSolverProfile.bodyDiameterPerEnemyScale *
                activeEnemyScaleMultiplier * activeCrowdSolverProfile.bodyRadiusPerVisualScale;
            activeNavigationWallInset = GetNavigationWallInset();
            usesOpenFieldNavigation = wave.hordeNavigationMode == HordeNavigationMode.OpenField &&
                wave.openFieldSize.x > 0.1f && wave.openFieldSize.y > 0.1f;
            activeFixedSimulationStep = activeCrowdSolverProfile.FixedStep;
            activeRoadHalfWidth = usesOpenFieldNavigation
                ? Mathf.Max(activeNavigationWallInset, wave.openFieldGateHalfWidth)
                : wave.roadHalfWidth > VisualRadius * activeEnemyScaleMultiplier
                    ? wave.roadHalfWidth
                    : RoadHalfWidth;
            if (usesOpenFieldNavigation)
            {
                flowField = HordeFlowField.CreateOpenField(
                    wave.openFieldCenter,
                    wave.openFieldSize,
                    path.StartPoint,
                    path.EndPoint,
                    activeRoadHalfWidth,
                    FlowCellSize);
            }
            else
            {
                var contractedPrimaryWidths = ContractWaypointWidths(path.WaypointHalfWidths);
                var contractedSecondaryWidths = ContractWaypointWidths(path.SecondaryWaypointHalfWidths);
                var contractedTertiaryWidths = ContractWaypointWidths(path.TertiaryWaypointHalfWidths);
                var contractedQuaternaryWidths = ContractWaypointWidths(path.QuaternaryWaypointHalfWidths);
                flowField = new HordeFlowField(
                    path.Waypoints,
                    path.SecondaryWaypoints,
                    activeRoadHalfWidth - activeNavigationWallInset,
                    ResolveFlowCellSize(contractedPrimaryWidths, contractedSecondaryWidths, contractedTertiaryWidths, contractedQuaternaryWidths),
                    contractedPrimaryWidths,
                    contractedSecondaryWidths,
                    path.TertiaryWaypoints,
                    contractedTertiaryWidths,
                    path.UseSquareCorners,
                    path.QuaternaryWaypoints,
                    contractedQuaternaryWidths);
            }
            CreateBoundaryDebugVisual();
            if (!wave.enforceSpawnClearance && !hasScheduledSpawns)
            {
                var cursor = 0f;
                var windowDuration = Mathf.Max(0.01f, wave.spawnInterval);
                var packedSpawnSpan = Mathf.Max(0.02f, windowDuration * 0.42f);
                var packedSpawnStep = Mathf.Max(0.02f, windowDuration * 0.58f);
                var minBurst = Mathf.Max(1, wave.randomSpawnBurstMin);
                var maxBurst = Mathf.Max(minBurst, wave.randomSpawnBurstMax);
                var burstIndex = 0;
                while (burstIndex < count)
                {
                    var burst = Mathf.Min(count - burstIndex, UnityEngine.Random.Range(minBurst, maxBurst + 1));
                    var lateralPhase = UnityEngine.Random.value;
                    for (var i = 0; i < burst; i++)
                    {
                        spawnTimes[burstIndex + i] = cursor + UnityEngine.Random.Range(0f, packedSpawnSpan);
                        // Cover the complete entrance cross-section in every burst.
                        // A random phase and sub-stratum jitter avoid visible rows while
                        // preventing pure random sampling from leaving large empty bands.
                        var lateral01 = Mathf.Repeat(
                            lateralPhase + (i + 0.5f + UnityEngine.Random.Range(-0.22f, 0.22f)) / burst,
                            1f);
                        spawnLateralOffsets[burstIndex + i] = Mathf.Lerp(
                            -activeRoadHalfWidth + activeNavigationWallInset,
                            activeRoadHalfWidth - activeNavigationWallInset,
                            lateral01);
                    }

                    Array.Sort(spawnTimes, burstIndex, burst);
                    burstIndex += burst;
                    cursor += packedSpawnStep;
                }
            }

            mesh = EnemyManager.GetLowEnemyMesh();
            material = BootstrapMaterials.Get(PlaceholderPalette.Grey(.538f, 1f));
            material.enableInstancing = true;
            slowedMaterial = BootstrapMaterials.Get(PlaceholderPalette.Grey(.455f, 1f));
            slowedMaterial.enableInstancing = true;
            properties ??= new MaterialPropertyBlock();
            if (!GpuHordeSimulation.TryCreate(count, flowField, mesh, out gpuSimulation))
            {
                running = false;
                return;
            }
            gpuSimulation.SetVisualScaleMultiplier(1f);
            gpuSimulation.SetCollisionDiameter(activeSolverCollisionDiameter);
            // Scale sizes the render card. The solver profile converts it to
            // the painted torso's contact radius, excluding transparent padding.
            gpuSimulation.SetXpbdPerBodyRadius(true);
            gpuSimulation.SetCrowdSolverProfile(activeCrowdSolverProfile);
            gpuSimulation.SetStationaryArena(
                wave.stationaryArena,
                wave.randomArenaMovement,
                wave.centerSeekingArena,
                path.StartPoint);
            gpuSimulation.SetSpeedColorMode(wave.colorEnemiesBySpeed);
            // Back to the middle once it has walked along an edge (user, 2026-11-17): the middle
            // part is 70% of the half-width away from the edge. TEMPORARY number.
            gpuSimulation.SetEdgeWalk(wave.edgeWalkBeforeCentre, wave.roadHalfWidth * 0.7f);
            spawnLanePositions = wave.enforceSpawnClearance
                ? CreateEntranceSpawnProbes()
                : null;
            spawnLaneBlockedUntil = wave.enforceSpawnClearance
                ? new float[spawnLanePositions.Length]
                : null;
            spawnLaneLastSpawnFrame = wave.enforceSpawnClearance
                ? new int[spawnLaneBlockedUntil.Length]
                : null;
            elapsed = 0f;
            spawnElapsed = 0f;
            spawnLaneCursor = 0;
            openFieldSpawnSequence = 0u;
            lastSpawnOccupancyFrame = 0;
            spawnWindowRemaining = 0;
            nextSpawnWindowTime = 0f;
            spawnBatchPositions.Clear();
            totalSpawned = 0;
            activeCount = 0;
            totalResolved = 0;
            gpuSimulationAccumulator = 0f;
            running = true;
            if (!preparingWave)
            {
                GameAudio.PlayWaveStart();
            }
        }

        public void PrepareWave(WaveDefinition waveDefinition, PathRoute route)
        {
            if (running || (gpuSimulation != null && wave == waveDefinition && path == route))
            {
                return;
            }

            preparingWave = true;
            BeginWave(waveDefinition, route);
            preparingWave = false;
            running = false;
        }

        public void StopWave()
        {
            GameAudio.SetHordeDensity(0f);
            Clear();
        }

        private void OnDestroy()
        {
            gpuSimulation?.Dispose();
            gpuSimulation = null;
        }

        private void OnDisable()
        {
            Clear();
        }

        private void Clear()
        {
            ShamanVisual.ClearAll();
            shamanVisuals.Clear();
            pendingShamanDeaths.Clear();
            gpuSimulation?.Dispose();
            gpuSimulation = null;
            running = false;
            sandbox = false;
            sandboxQueued = 0;
            wave = null;
            spawnSequence.Clear();
            spawnEntrances.Clear();
            scheduledSpawnTimes.Clear();
            hasScheduledSpawns = false;
            material = null;
            slowedMaterial = null;
            positions = null;
            previousPositions = null;
            pathDistances = null;
            velocities = null;
            crowdSpeedFactors = null;
            visualScales = null;
            visualPulsePhases = null;
            visualPulseSpeeds = null;
            speeds = null;
            slowMultipliers = null;
            slowTimers = null;
            attackTimers = null;
            spawnTimes = null;
            spawnLateralOffsets = null;
            spawnLanePositions = null;
            spawnLaneBlockedUntil = null;
            spawnLaneLastSpawnFrame = null;
            openFieldSpawnSequence = 0u;
            lastSpawnOccupancyFrame = 0;
            spawnWindowRemaining = 0;
            nextSpawnWindowTime = 0f;
            spawnBatchPositions.Clear();
            damageReports.Clear();
            projectileDamageReports.Clear();
            projectileDamageOrder.Clear();
            areaReports.Clear();
            blockedReports.Clear();
            health = null;
            reservedDamage = null;
            pendingLethalFrame = null;
            burnDamagePerSecond = null;
            burnTimers = null;
            knockbackVelocities = null;
            definitions = null;
            alive = null;
            gpuControls = null;
            gpuImpulses = null;
            gpuSpawnStates = null;
            flowField = null;
            if (boundaryDebugObject != null)
            {
                Destroy(boundaryDebugObject);
                boundaryDebugObject = null;
            }
            if (boundaryDebugMesh != null)
            {
                Destroy(boundaryDebugMesh);
                boundaryDebugMesh = null;
            }
            spatialBuckets.Clear();
            nearbyIndices.Clear();
            elapsed = 0f;
            totalSpawned = 0;
            activeCount = 0;
            totalResolved = 0;
            activeRoadHalfWidth = RoadHalfWidth;
            activeEnemyScaleMultiplier = 1f;
            activeEnemyMassMultiplier = 1f;
            activeMaximumVisualRadius = MaximumVisualRadius;
            activeNavigationWallInset = MaximumVisualRadius;
            activeSolverCollisionDiameter = CollisionDiameter;
            activeCrowdSolverProfile = null;
            usesOpenFieldNavigation = false;
            activeFixedSimulationStep = 1f / 60f;
            gpuSimulationAccumulator = 0f;
            spawnElapsed = 0f;
        }

        /// <summary>Health the Shamans gave back to the horde in this wave.</summary>
        public float TotalHealed { get; private set; }
        public EnemyRunStats RunStats => runStats;

        public bool TryGetDebugHealthBar(int index, out Vector3 worldPos, out float hp, out float maxHp, out bool isHeavy)
        {
            if (index < 0 || index >= totalSpawned || alive == null || !alive[index] || health == null || positions == null)
            {
                worldPos = Vector3.zero;
                hp = 0f;
                maxHp = 1f;
                isHeavy = false;
                return false;
            }

            var def = definitions != null && index < definitions.Length ? definitions[index] : null;
            isHeavy = def != null && (def.role == EnemyRole.Heavy || def.cannotBePushed);
            var heightOffset = isHeavy ? 1.85f : (def != null && def.healsEnemies ? 1.55f : 1.15f);
            worldPos = positions[index] + Vector3.up * heightOffset;
            hp = Mathf.Max(0f, health[index]);
            maxHp = maxHealths != null && index < maxHealths.Length && maxHealths[index] > 0.01f
                ? maxHealths[index]
                : (def != null ? Mathf.Max(1f, def.maxHealth) : 1f);
            return true;
        }
        // Hits on heavy goblins that the big-game hunters made stronger.
        public int HeavyHits { get; private set; }

        // Every living Shaman heals the goblins around it, but not itself, every healInterval
        // seconds (docs/Handoff.md: it only heals).
        private void UpdateHealers(float step)
        {
            if (gpuSimulation == null)
            {
                return;
            }

            for (var i = healers.Count - 1; i >= 0; i--)
            {
                var index = healers[i];
                if (index < 0 || index >= totalSpawned || !alive[index])
                {
                    healers.RemoveAt(i);
                    healerTimers.RemoveAt(i);
                    continue;
                }

                healerTimers[i] -= step;
                if (healerTimers[i] > 0f)
                {
                    continue;
                }

                var definition = definitions[index];
                healerTimers[i] += Mathf.Max(0.25f, definition.healInterval);
                gpuSimulation.QueueAreaEffect(positions[index], definition.healRadius, 0f, 0f, 18, 0f, 0f, 1,
                    heal: definition.healAmount, skipAgent: index);
            }
        }

        private void Update()
        {
            SimulationTicksLastFrame = 0;
            if (!running || wave == null || path == null)
            {
                return;
            }

            var spawnTicks = 0L;
            var simulationTicks = 0L;
            var fixedGpuStep = activeFixedSimulationStep;
            var maximumStepsPerFrame = Mathf.Max(4, Mathf.CeilToInt(4f * Mathf.Max(1f, Time.timeScale)));
            // Retain any excess fixed-tick debt up to one frame budget so speed changes
            // stay proportional and reducing speed does not replay a huge backlog.
            gpuSimulationAccumulator += Mathf.Max(0f, Time.deltaTime);
            var pendingFixedSteps = Mathf.FloorToInt(
                (gpuSimulationAccumulator + 0.000001f) / fixedGpuStep);
            if (pendingFixedSteps <= 0)
            {
                lastSpawnMs = TicksToMilliseconds(spawnTicks);
                return;
            }

            var stepCount = Mathf.Min(maximumStepsPerFrame, pendingFixedSteps);
            var simulationStep = fixedGpuStep;
            gpuStepsThisFrame = Mathf.Max(1, stepCount);
            SimulationTicksLastFrame = stepCount;
            for (var step = 0; step < stepCount; step++)
            {
                elapsed += simulationStep;
                spawnElapsed += simulationStep;
                var sectionStart = Stopwatch.GetTimestamp();
                SpawnDueEnemies();
                UpdateHealers(simulationStep);
                spawnTicks += Stopwatch.GetTimestamp() - sectionStart;
                sectionStart = Stopwatch.GetTimestamp();
                Simulate(simulationStep, step == stepCount - 1);
                simulationTicks += Stopwatch.GetTimestamp() - sectionStart;
                gpuSimulationAccumulator -= simulationStep;
            }
            if (EffectsQuality.SkipAnimations)
            {
                SyncGpuShadow();
            }
            gpuSimulationAccumulator = Mathf.Clamp(gpuSimulationAccumulator, 0f, fixedGpuStep * maximumStepsPerFrame);

            lastSpawnMs = TicksToMilliseconds(spawnTicks);
            lastSimMs = Mathf.Max(0f, TicksToMilliseconds(simulationTicks) - lastBucketMs);
            GameAudio.SetHordeDensity(activeCount / 120f);
        }

        private void LateUpdate()
        {
            if (!running || mesh == null || positions == null)
            {
                return;
            }

            var drawStart = Stopwatch.GetTimestamp();
            if (gpuSimulation != null)
            {
                // Debt may be larger than one tick while catch-up is bounded;
                // presentation may interpolate the latest resolved states but
                // must never extrapolate into unsimulated time.
                gpuSimulation.SetPresentationInterpolation(Mathf.Clamp01(
                    gpuSimulationAccumulator / activeFixedSimulationStep));
                // This component runs after TopDownCameraController's LateUpdate.
                // Rebuild visibility from the final camera pose, not the pose from
                // the preceding simulation tick.
                gpuSimulation.RefreshVisibilityForRendering();
                SyncShamanVisuals();
                gpuSimulation.Draw(mesh, gameObject.layer);
                lastVisibleDrawn = (int)gpuSimulation.VisibleAgentCount;
            }
            else if (material != null)
            {
                DrawInstances();
            }
            lastDrawMs = TicksToMilliseconds(Stopwatch.GetTimestamp() - drawStart);
        }

        private void SpawnDueEnemies()
        {
            if (totalSpawned >= spawnSequence.Count) return;
            if (sandbox)
            {
                if (sandboxQueued <= 0)
                {
                    return;
                }
            }
            else if (hasScheduledSpawns)
            {
                // Scheduled waves (e.g. Level 3 phased waves + ambushes) release each enemy at its
                // authored spawnTimes[i] rather than through a uniform continuous rate.
            }
            else if (wave.enforceSpawnClearance && wave.continuousSpawnRate > 0f)
            {
                // A random gap before each one (exponential, as in a Poisson stream), capped at three
                // times the average so the stream never stops for long. Clumps and short gaps come
                // by chance, so no rhythm shows.
                var meanGap = 1f / wave.continuousSpawnRate;
                var due = 0;
                while (spawnElapsed + 0.0001f >= nextSpawnWindowTime && due < 64)
                {
                    spawnWindowRemaining++;
                    due++;
                    var gap = -Mathf.Log(1f - UnityEngine.Random.Range(0f, 0.999f)) * meanGap;
                    nextSpawnWindowTime += Mathf.Min(gap, meanGap * 3f);
                }
            }
            else if (wave.enforceSpawnClearance && spawnWindowRemaining <= 0)
            {
                if (spawnElapsed + 0.0001f < nextSpawnWindowTime)
                {
                    return;
                }

                var windowDuration = Mathf.Max(0.01f, wave.spawnInterval);
                var dueWindowCount = Mathf.Clamp(
                    Mathf.FloorToInt((spawnElapsed - nextSpawnWindowTime) / windowDuration) + 1,
                    1,
                    32);
                for (var window = 0; window < dueWindowCount; window++)
                {
                    var minimumBurst = wave.randomSpawnBurstMin > 0
                        ? wave.randomSpawnBurstMin
                        : MinimumSpawnsPerWindow;
                    var maximumBurst = wave.randomSpawnBurstMax >= minimumBurst
                        ? wave.randomSpawnBurstMax
                        : Mathf.Max(minimumBurst, MaximumSpawnsPerWindow);
                    spawnWindowRemaining += UnityEngine.Random.Range(
                        minimumBurst,
                        maximumBurst + 1);
                }
                nextSpawnWindowTime += windowDuration * dueWindowCount;
            }

            var batchStart = totalSpawned;
            var entranceWasEmpty = activeCount == 0;
            // The first batch is checked against itself below. Every later batch
            // checks the live GPU crowd even during fast-forward; skipping that
            // query at Time.timeScale > 1 created exact duplicate spawn positions.
            var bypassGpuSpawnClearance = entranceWasEmpty;
            var occupancyFrameAtBatchStart = lastSpawnOccupancyFrame;
            var spawnWindowTarget = sandbox
                ? sandboxQueued
                : (wave.enforceSpawnClearance && !hasScheduledSpawns)
                    ? spawnWindowRemaining
                    : int.MaxValue;
            var spawnDiameter = GetSpawnClearanceDiameter();
            spawnBatchPositions.Clear();
            while (totalSpawned < spawnSequence.Count &&
                   spawnElapsed >= spawnTimes[totalSpawned] &&
                   spawnBatchPositions.Count < spawnWindowTarget)
            {
                var definition = spawnSequence[totalSpawned];
                var spawnSpeed = (definition != null ? definition.speed : 4.8f) *
                    Mathf.Max(0.1f, wave.enemySpeedMultiplier);
                if (wave.randomEnemySpeedMin > 0f &&
                    wave.randomEnemySpeedMax >= wave.randomEnemySpeedMin)
                {
                    spawnSpeed = UnityEngine.Random.Range(
                        wave.randomEnemySpeedMin,
                        wave.randomEnemySpeedMax);
                }
                var hasAuthoredSpeedRange = wave.randomEnemySpeedMin > 0f &&
                    wave.randomEnemySpeedMax >= wave.randomEnemySpeedMin;
                var personalSpeedFactor = hasAuthoredSpeedRange
                    ? 1f
                    : GetPersonalSpeedFactor(totalSpawned);
                var isHeavyRole = definition != null && definition.role == EnemyRole.Heavy;
                var speedSpread = hasAuthoredSpeedRange ? 1f : (isHeavyRole ? UnityEngine.Random.Range(0.88f, 1.12f) : UnityEngine.Random.Range(0.94f, 1.06f));
                var individualSpeed = spawnSpeed * personalSpeedFactor * speedSpread;
                var spawnLane = -1;
                Vector3 position;
                var requestedEntrance = totalSpawned < spawnEntrances.Count ? spawnEntrances[totalSpawned] : 0;
                if (wave.stationaryArena && wave.centerSeekingArena && wave.enforceSpawnClearance)
                {
                    if (!TryFindFreeSpawnPosition(
                            spawnDiameter,
                            bypassGpuSpawnClearance,
                            occupancyFrameAtBatchStart,
                            out spawnLane,
                            out position))
                    {
                        break;
                    }
                }
                else if (wave.stationaryArena && wave.centerSeekingArena)
                {
                    var spawnAngle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                    var spawnRadius = Mathf.Max(
                        1f,
                        activeRoadHalfWidth - activeMaximumVisualRadius - UnityEngine.Random.Range(0.4f, 1.2f));
                    position = path.StartPoint + new Vector3(
                        Mathf.Cos(spawnAngle) * spawnRadius,
                        0f,
                        Mathf.Sin(spawnAngle) * spawnRadius);
                }
                else if (wave.stationaryArena)
                {
                    position = path.StartPoint;
                }
                else if (wave.enforceSpawnClearance)
                {
                    if (!TryFindFreeSpawnPosition(
                            spawnDiameter,
                            bypassGpuSpawnClearance,
                            occupancyFrameAtBatchStart,
                            out spawnLane,
                            out position,
                            requestedEntrance))
                    {
                        break;
                    }
                }
                else
                {
                    var lateral = spawnLateralOffsets != null && totalSpawned < spawnLateralOffsets.Length
                        ? spawnLateralOffsets[totalSpawned]
                        : UnityEngine.Random.Range(
                            -activeRoadHalfWidth + activeNavigationWallInset,
                            activeRoadHalfWidth - activeNavigationWallInset);
                    var entrance = flowField.GetSpawnPoint(lateral);
                    position = entrance + flowField.GetDirection(entrance) * UnityEngine.Random.Range(-0.35f, 0.15f);
                    position = flowField.ConstrainMove(entrance, position);
                }

                definitions[totalSpawned] = definition;
                health[totalSpawned] = Mathf.Max(1f, definition != null ? definition.maxHealth : 1f);
                if (definition != null && definition.role == EnemyRole.Runner &&
                    wave.runnerHealthMin > 0f && wave.runnerHealthMax >= wave.runnerHealthMin)
                {
                    health[totalSpawned] = UnityEngine.Random.Range(wave.runnerHealthMin, wave.runnerHealthMax);
                }
                else if (definition != null && definition.randomHealthMin > 0f && definition.randomHealthMax >= definition.randomHealthMin)
                {
                    health[totalSpawned] = UnityEngine.Random.Range(definition.randomHealthMin, definition.randomHealthMax);
                }
                if (definition != null && definition.healsEnemies && definition.healAmount > 0f)
                {
                    healers.Add(totalSpawned);
                    healerTimers.Add(Mathf.Max(0.25f, definition.healInterval));
                    primaryHealerDefinition ??= definition;
                    if (gpuSimulation != null && gpuSimulation.HasShamanVisual)
                    {
                        var visual = ShamanVisual.TryCreate(totalSpawned, position);
                        if (visual != null)
                        {
                            shamanVisuals[totalSpawned] = visual;
                        }
                    }
                }
                maxHealths[totalSpawned] = health[totalSpawned];
                runStats.RecordSpawn(definition, health[totalSpawned]);
                crowdSpeedFactors[totalSpawned] = personalSpeedFactor;
                pathDistances[totalSpawned] = 0f;
                speeds[totalSpawned] = individualSpeed;
                // Keep members of one enemy family visually related. Broad scale
                // variation made ordinary runners read as separate enemy classes.
                visualScales[totalSpawned] = (definition != null ? definition.visualScale : 0.45f) *
                    (isHeavyRole ? UnityEngine.Random.Range(0.91f, 1.09f) : UnityEngine.Random.Range(0.94f, 1.06f));
                visualPulsePhases[totalSpawned] = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                visualPulseSpeeds[totalSpawned] = UnityEngine.Random.Range(1.7f, 3.8f);
                slowMultipliers[totalSpawned] = 1f;
                slowTimers[totalSpawned] = 0f;
                attackTimers[totalSpawned] = 0f;
                knockbackVelocities[totalSpawned] = Vector3.zero;
                positions[totalSpawned] = position;
                previousPositions[totalSpawned] = position;
                var arenaMovementAngle = wave.randomArenaMovement
                    ? UnityEngine.Random.Range(0f, Mathf.PI * 2f)
                    : 0f;
                var arenaMovementDirection = new Vector3(
                    Mathf.Cos(arenaMovementAngle),
                    0f,
                    Mathf.Sin(arenaMovementAngle));
                var centerDirection = (path.StartPoint - position).normalized;
                velocities[totalSpawned] = wave.centerSeekingArena
                    ? centerDirection * speeds[totalSpawned]
                    : wave.randomArenaMovement
                    ? arenaMovementDirection * speeds[totalSpawned]
                    : wave.stationaryArena
                        ? Vector3.zero
                        : flowField.GetDirection(position) * speeds[totalSpawned];
                alive[totalSpawned] = true;
                var speedColor = wave.colorEnemiesBySpeed ? GetSpeedColorIndex(individualSpeed) : 0f;
                gpuControls[totalSpawned] = new Vector4(
                    wave.stationaryArena && !wave.randomArenaMovement && !wave.centerSeekingArena
                        ? 0f
                        : speeds[totalSpawned],
                    1f,
                    speedColor,
                    arenaMovementAngle);
                var spawnMass = (definition != null ? definition.mass : 1f) * activeEnemyMassMultiplier;
                if (wave.randomEnemySpeedMax > wave.randomEnemySpeedMin)
                {
                    var speedWeight = Mathf.InverseLerp(
                        wave.randomEnemySpeedMin,
                        wave.randomEnemySpeedMax,
                        individualSpeed);
                    spawnMass *= Mathf.Lerp(1f, 1.65f, speedWeight);
                }
                gpuSpawnStates[totalSpawned] = GpuHordeSimulation.CreateAgentState(
                    totalSpawned,
                    position,
                    velocities[totalSpawned],
                    GetVisualRadius(totalSpawned),
                    speedColor,
                    health[totalSpawned],
                    -flowField.GetDistanceToExit(position),
                    definition != null && definition.isFlying,
                    spawnMass,
                    definition);
                EnemySpawned?.Invoke(definition);
                if (definition != null && definition.role == EnemyRole.Boss)
                {
                    GameAudio.PlayBossSpawn(position);
                }
                if (wave.enforceSpawnClearance)
                {
                    spawnBatchPositions.Add(position);
                    if (spawnLane >= 0 && spawnLane < spawnLanePositions.Length)
                    {
                        spawnLanePositions[spawnLane] = CreateRandomEntranceSpawnPosition();
                        spawnLaneBlockedUntil[spawnLane] = spawnElapsed;
                        spawnLaneLastSpawnFrame[spawnLane] = Time.frameCount;
                        spawnLaneCursor = (spawnLane + UnityEngine.Random.Range(
                            1,
                            spawnLaneBlockedUntil.Length + 1)) % spawnLaneBlockedUntil.Length;
                    }
                }
                totalSpawned++;
                activeCount++;
            }

            var batchCount = totalSpawned - batchStart;
            if (sandbox)
            {
                sandboxQueued = Mathf.Max(0, sandboxQueued - batchCount);
            }

            if (batchCount > 0)
            {
                gpuSimulation?.SpawnBatch(gpuSpawnStates, gpuControls, batchStart, batchCount);
                if (wave.enforceSpawnClearance && !sandbox)
                {
                    lastSpawnOccupancyFrame = Time.frameCount;
                    spawnWindowRemaining = Mathf.Max(0, spawnWindowRemaining - batchCount);
                }
            }
        }

        private int GetSpawnLaneCount()
        {
            var spawnDiameter = GetSpawnClearanceDiameter();
            var usableEntranceWidth = Mathf.Max(spawnDiameter,
                (activeRoadHalfWidth - activeNavigationWallInset) * 2f);
            return Mathf.Max(1, Mathf.FloorToInt(usableEntranceWidth / spawnDiameter) + 1);
        }

        internal static float GetPersonalSpeedFactor(int spawnIndex)
        {
            // A tiny integer hash gives each body a repeatable locomotion identity
            // without perturbing Unity's global random sequence (which also drives
            // spawn lanes, visuals, and reproducible balance runs).
            unchecked
            {
                var value = (uint)(spawnIndex + 1);
                value ^= value >> 16;
                value *= 0x7feb352du;
                value ^= value >> 15;
                value *= 0x846ca68bu;
                value ^= value >> 16;
                var normalized = (value & 0x00ffffffu) / 16777215f;
                return Mathf.Lerp(MinimumPersonalSpeedFactor, MaximumPersonalSpeedFactor, normalized);
            }
        }

        private Vector3[] CreateEntranceSpawnProbes()
        {
            var probeCount = Mathf.Clamp(GetSpawnLaneCount() * 8, 24, 128);
            var probes = new Vector3[probeCount];
            for (var i = 0; i < probes.Length; i++)
            {
                probes[i] = CreateRandomEntranceSpawnPosition();
            }

            return probes;
        }

        private Vector3 CreateRandomEntranceSpawnPosition(int requestedEntrance = 0)
        {
            if (wave != null && wave.stationaryArena && wave.centerSeekingArena)
            {
                var spawnAngle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                var spawnRadius = Mathf.Max(
                    1f,
                    activeRoadHalfWidth - activeMaximumVisualRadius - UnityEngine.Random.Range(0.4f, 1.2f));
                return path.StartPoint + new Vector3(
                    Mathf.Cos(spawnAngle) * spawnRadius,
                    0f,
                    Mathf.Sin(spawnAngle) * spawnRadius);
            }

            var usableHalfWidth = Mathf.Max(0f, activeRoadHalfWidth - activeNavigationWallInset);
            if (usesOpenFieldNavigation)
            {
                // A low-discrepancy stream distributes probes across the gate
                // without a marching grid. GPU clearance is still authoritative,
                // so this is a blue-noise-like proposal pattern rather than a
                // source of physical overlap.
                var sample = openFieldSpawnSequence++;
                var lateral01 = Mathf.Repeat((sample + 0.5f) * 0.61803398875f, 1f);
                var depth01 = Hash01(sample, 0x68bc21ebu);
                var sideJitter = Hash01(sample, 0x02e5be93u) - 0.5f;
                var entrance = flowField.GetSpawnPoint(Mathf.Lerp(-usableHalfWidth, usableHalfWidth, lateral01));
                var direction = flowField.GetDirection(entrance).normalized;
                var side = Vector3.Cross(Vector3.up, direction);
                var candidate = entrance - direction * Mathf.Lerp(
                    GetSpawnClearanceDiameter() * 0.16f,
                    GetSpawnClearanceDiameter() * 2.4f,
                    depth01) + side * sideJitter * GetSpawnClearanceDiameter() * 0.16f;
                return flowField.IsWalkable(candidate)
                    ? candidate
                    : flowField.ConstrainMove(entrance, candidate);
            }

            var entranceDepth = usesOpenFieldNavigation
                ? GetSpawnClearanceDiameter() * 2.4f
                : Mathf.Max(GetSpawnClearanceDiameter() * 1.6f, activeRoadHalfWidth * 0.75f);
            // With multiple entrances: requestedEntrance > 0 picks a specific 1-based entrance,
            // -1 picks randomly between A and B only, and 0 picks randomly across all entrances.
            int entranceIndex;
            if (requestedEntrance > 0)
            {
                entranceIndex = Mathf.Clamp(requestedEntrance - 1, 0, Mathf.Max(0, flowField.EntranceCount - 1));
            }
            else if (requestedEntrance < 0)
            {
                var abCount = Mathf.Min(2, flowField.EntranceCount);
                entranceIndex = abCount > 1 ? UnityEngine.Random.Range(0, abCount) : 0;
            }
            else
            {
                entranceIndex = flowField.EntranceCount > 1 ? UnityEngine.Random.Range(0, flowField.EntranceCount) : 0;
            }
            for (var attempt = 0; attempt < 16; attempt++)
            {
                var entrance = flowField.GetSpawnPoint(
                    UnityEngine.Random.Range(-usableHalfWidth, usableHalfWidth), entranceIndex);
                var candidate = entrance - flowField.GetDirection(entrance).normalized *
                    UnityEngine.Random.Range(0f, entranceDepth);
                if (flowField.IsWalkable(candidate))
                {
                    return candidate;
                }
            }

            return flowField.GetSpawnPoint(UnityEngine.Random.Range(-usableHalfWidth, usableHalfWidth), entranceIndex);
        }

        private static float Hash01(uint value, uint salt)
        {
            value ^= salt;
            value ^= value >> 16;
            value *= 0x7feb352du;
            value ^= value >> 15;
            value *= 0x846ca68bu;
            value ^= value >> 16;
            return (value & 0x00ffffffu) / 16777215f;
        }

        private float GetSpawnClearanceDiameter()
        {
            // The GPU solver uses this minimum pair diameter for the compact
            // horde sprite. The former generic visual radius included transparent
            // card padding, so every spawn was deliberately born too far apart.
            // Keep a tiny physical clearance at birth. The render card is scaled
            // past this envelope, so the visible silhouettes still touch while
            // the contact solver avoids a large corrective push on the first tick.
            var baseDiameter = GetSpriteContactDiameter() * 1.04f;
            return baseDiameter * Mathf.Clamp(wave != null ? wave.spawnPackingMultiplier : 1f, 1f, 2f);
        }

        private float GetSpriteContactDiameter() => activeSolverCollisionDiameter;

        private float GetNavigationWallInset()
        {
            // Navigation is contracted by the largest authored physical disk,
            // never by transparent atlas padding or a level-specific art preset.
            var physicalRadius = Mathf.Max(
                GetSpriteContactDiameter() * 0.5f,
                activeMaximumVisualRadius * activeCrowdSolverProfile.bodyRadiusPerVisualScale);
            return physicalRadius + 0.018f;
        }

        private static float GetSpeedColorIndex(float speed)
        {
            if (speed < 5.6f)
            {
                return 0f;
            }

            if (speed < 6.1f)
            {
                return 1f;
            }

            return speed < 6.6f ? 2f : 3f;
        }

        private bool TryFindFreeSpawnPosition(
            float spawnDiameter,
            bool skipGpuClearance,
            int newerThanFrame,
            out int laneIndex,
            out Vector3 position,
            int requestedEntrance = 0)
        {
            laneIndex = -1;
            position = Vector3.zero;
            if (requestedEntrance != 0)
            {
                // Spawn directly at the requested entrance (used for phased waves & ambushes).
                var fallback = CreateRandomEntranceSpawnPosition(requestedEntrance);
                for (var attempt = 0; attempt < 12; attempt++)
                {
                    var candidate = attempt == 0 ? fallback : CreateRandomEntranceSpawnPosition(requestedEntrance);
                    var overlapsBatch = false;
                    for (var i = 0; i < spawnBatchPositions.Count; i++)
                    {
                        if ((spawnBatchPositions[i] - candidate).sqrMagnitude < spawnDiameter * spawnDiameter)
                        {
                            overlapsBatch = true;
                            break;
                        }
                    }

                    if (!overlapsBatch)
                    {
                        position = candidate;
                        return true;
                    }
                }

                position = fallback;
                return true;
            }

            if (spawnLanePositions == null || spawnLaneBlockedUntil == null ||
                spawnLanePositions.Length == 0 || spawnLaneBlockedUntil.Length == 0)
            {
                return false;
            }

            var laneCount = spawnLaneBlockedUntil.Length;
            for (var offset = 0; offset < laneCount; offset++)
            {
                var candidateLane = (spawnLaneCursor + offset) % laneCount;
                if (spawnElapsed + 0.0001f < spawnLaneBlockedUntil[candidateLane])
                {
                    continue;
                }

                var candidate = spawnLanePositions[candidateLane];
                var overlapsBatch = false;
                for (var i = 0; i < spawnBatchPositions.Count; i++)
                {
                    if ((spawnBatchPositions[i] - candidate).sqrMagnitude < spawnDiameter * spawnDiameter)
                    {
                        overlapsBatch = true;
                        break;
                    }
                }

                if (overlapsBatch)
                {
                    continue;
                }

                var isClear = true;
                if (!skipGpuClearance && activeCount > 0 &&
                    !gpuSimulation.TryGetSpawnClearance(
                        candidate,
                        spawnDiameter * 1.02f,
                        Mathf.Max(newerThanFrame, spawnLaneLastSpawnFrame[candidateLane]),
                        out isClear,
                        GetSpriteContactDiameter()))
                {
                    continue;
                }

                if (!skipGpuClearance && activeCount > 0 && !isClear)
                {
                    spawnLanePositions[candidateLane] = CreateRandomEntranceSpawnPosition();
                    spawnLaneLastSpawnFrame[candidateLane] = Time.frameCount;
                    continue;
                }

                if (laneIndex < 0)
                {
                    laneIndex = candidateLane;
                    position = candidate;
                }
            }

            return laneIndex >= 0;
        }

        private void Simulate(float deltaTime, bool updatePresentation = true)
        {
            if (activeCount <= 0)
            {
                // The last ones killed still fly, fall and raise dust: keep their clock going
                // even with nobody left alive to simulate.
                gpuSimulation?.AdvanceCorpseClock(deltaTime);
                lastBucketMs = 0f;
                lastFullFidelityCount = 0;
                lastCheapFidelityCount = 0;
                lastNearCombatCount = 0;
                ClearDetailedPerformance();
                return;
            }

            if (gpuSimulation == null)
            {
                running = false;
                UnityEngine.Debug.LogError("The horde requires the GPU-authoritative compute backend; no legacy CPU simulation is available.");
                return;
            }

            SyncGpuShadow();
            SimulateGpuFast(deltaTime, updatePresentation);
            return;

        }

        private void SimulateGpuFast(float deltaTime, bool updatePresentation)
        {
            ClearDetailedPerformance();
            lastBucketMs = 0f;
            lastNearCombatCount = 0;
            lastFullFidelityCount = (int)(gpuSimulation?.VisibleAgentCount ?? 0u);
            lastCheapFidelityCount = Mathf.Max(0, activeCount - lastFullFidelityCount);
            var movementStart = Stopwatch.GetTimestamp();
            gpuSimulation.SynchronizeDynamicTargets(combatTargets);
            var openingSpeedMultiplier = wave != null && elapsed < wave.openingSpeedDuration
                ? Mathf.Max(1f, wave.openingSpeedMultiplier)
                : 1f;
            if (wave != null && wave.walkAtFullSpeed)
            {
                openingSpeedMultiplier *= gpuSimulation.FullSpeedFactor;
            }

            gpuSimulation.SetMovementSpeedMultiplier(openingSpeedMultiplier);
            gpuSimulation.DispatchFixedTick(
                null,
                null,
                requestReadback: updatePresentation,
                updatePresentation: updatePresentation,
                updateVisibility: false);
            lastMovementMs = TicksToMilliseconds(Stopwatch.GetTimestamp() - movementStart);
        }

        public bool TryGetLeadAimPoint(float radius, out Vector3 aimPoint)
        {
            aimPoint = Vector3.zero;
            var index = FindBestTarget(Vector3.zero, float.PositiveInfinity, true, TowerTargetingMode.First);
            if (index < 0)
            {
                return false;
            }

            var lookBackDistance = Mathf.Max(0.2f, radius * 0.55f);
            var speedLead = Mathf.Clamp(speeds[index] * 0.22f, 0f, radius * 0.28f);
            aimPoint = positions[index] + velocities[index].normalized * Mathf.Max(0f, speedLead - lookBackDistance);
            return true;
        }

        public bool TryGetSmartAimPoint(
            float radius,
            bool preferHeavy,
            bool preferCluster,
            float minRemainingHealth,
            out Vector3 aimPoint,
            out Vector3 rollDirection)
        {
            aimPoint = Vector3.zero;
            rollDirection = Vector3.zero;
            var leadIndex = FindBestTarget(Vector3.zero, float.PositiveInfinity, true, TowerTargetingMode.First);
            if (leadIndex < 0)
            {
                return false;
            }

            var chosenIndex = leadIndex;
            var heavyIndex = FindBestTarget(Vector3.zero, float.PositiveInfinity, true, TowerTargetingMode.Heaviest);
            var hasHeavyTarget = heavyIndex >= 0 &&
                                 heavyIndex < definitions.Length &&
                                 definitions[heavyIndex] != null &&
                                 (definitions[heavyIndex].role == EnemyRole.Heavy || definitions[heavyIndex].role == EnemyRole.Boss);

            // Check if the front-most enemy is almost dead so we don't waste an active throw on it.
            var leadRemainingHp = health[leadIndex] - reservedDamage[leadIndex];
            var leadAlmostDead = minRemainingHealth > 0f && leadRemainingHp <= minRemainingHealth;

            if (preferHeavy && hasHeavyTarget)
            {
                chosenIndex = heavyIndex;
            }
            else if (leadAlmostDead)
            {
                if (hasHeavyTarget)
                {
                    chosenIndex = heavyIndex;
                }
                else if (TryGetSecondaryTargetSnapshot(
                    Vector3.zero,
                    float.PositiveInfinity,
                    true,
                    TowerTargetingMode.First,
                    out var secondaryIndex,
                    out _,
                    out _) && secondaryIndex >= 0)
                {
                    chosenIndex = secondaryIndex;
                }
            }
            else if (preferCluster && hasHeavyTarget && (positions[heavyIndex] - positions[leadIndex]).sqrMagnitude <= 64f)
            {
                // Brutes near the front of the pack act as dense anchors for splash/volley/rock throws.
                chosenIndex = heavyIndex;
            }

            var velocity = velocities[chosenIndex];
            velocity.y = 0f;
            var forward = velocity.sqrMagnitude > 0.0001f ? velocity.normalized : Vector3.zero;
            if (forward.sqrMagnitude < 0.0001f && path != null && path.TotalLength > 0.1f)
            {
                path.GetNearestRoadPoint(positions[chosenIndex], out var tangent);
                tangent.y = 0f;
                if (tangent.sqrMagnitude > 0.0001f)
                {
                    forward = tangent.normalized;
                }
            }

            // For splash/volley/rock, aim slightly deeper into the oncoming pack behind the target.
            if (preferCluster && forward.sqrMagnitude > 0.0001f)
            {
                var clusterShift = Mathf.Clamp(Mathf.Max(0.45f, radius * 0.65f), 0.35f, 2.2f);
                aimPoint = positions[chosenIndex] - forward * clusterShift;
            }
            else
            {
                var speedLead = Mathf.Clamp(speeds[chosenIndex] * 0.18f, 0f, 0.85f);
                aimPoint = positions[chosenIndex] + forward * speedLead;
            }

            // Roll rocks backward against the oncoming column along the road.
            rollDirection = forward.sqrMagnitude > 0.0001f ? -forward : Vector3.zero;
            return true;
        }

        public bool TryGetTargetPosition(Vector3 position, float range, bool canHitFlying, TowerTargetingMode targetingMode, out Vector3 targetPosition)
        {
            targetPosition = Vector3.zero;
            var index = FindBestTarget(position, range, canHitFlying, targetingMode);
            if (index < 0)
            {
                return false;
            }

            targetPosition = positions[index];
            return true;
        }

        public bool TryGetTargetSnapshot(Vector3 position, float range, bool canHitFlying, TowerTargetingMode targetingMode, out int targetIndex, out Vector3 targetPosition, out Vector3 targetVelocity, int excludedIndex = -1)
        {
            targetPosition = Vector3.zero;
            targetVelocity = Vector3.zero;
            targetIndex = FindBestTarget(position, range, canHitFlying, targetingMode, excludedIndex);
            if (targetIndex < 0)
            {
                return false;
            }

            targetPosition = positions[targetIndex];
            targetVelocity = velocities[targetIndex];
            return true;
        }

        public bool TryGetNearestTargetExcept(Vector3 position, float range, bool canHitFlying, int excludedIndex, out int targetIndex, out Vector3 targetPosition, out Vector3 targetVelocity)
        {
            targetPosition = Vector3.zero;
            targetVelocity = Vector3.zero;
            targetIndex = FindBestTarget(position, range, canHitFlying, TowerTargetingMode.Closest, excludedIndex);
            if (targetIndex < 0)
            {
                return false;
            }

            targetPosition = positions[targetIndex];
            targetVelocity = velocities[targetIndex];
            return true;
        }

        public bool TryGetSecondaryTargetSnapshot(Vector3 position, float range, bool canHitFlying, TowerTargetingMode targetingMode, out int targetIndex, out Vector3 targetPosition, out Vector3 targetVelocity)
        {
            targetIndex = -1;
            targetPosition = Vector3.zero;
            targetVelocity = Vector3.zero;
            if (gpuSimulation == null || !gpuSimulation.TryGetCachedSecondaryTarget(
                    position,
                    range,
                    canHitFlying,
                    targetingMode,
                    out targetIndex,
                    out targetPosition,
                    out targetVelocity))
            {
                return false;
            }

            if (!CanTarget(targetIndex))
            {
                gpuSimulation.InvalidateTargetCacheKey(position, range, canHitFlying, targetingMode, -1);
                return false;
            }

            positions[targetIndex] = targetPosition;
            velocities[targetIndex] = targetVelocity;
            return true;
        }

        public bool TryReserveDamage(int targetIndex, float damage)
        {
            if (!CanTarget(targetIndex) || damage <= 0f)
            {
                return false;
            }

            var effectiveDamage = GetEffectivePhysicalDamage(targetIndex, damage);
            if (health[targetIndex] - reservedDamage[targetIndex] <= 0.001f)
            {
                return false;
            }

            reservedDamage[targetIndex] += effectiveDamage;
            gpuControls[targetIndex].w = reservedDamage[targetIndex];
            return true;
        }

        // `from`: where the blow came from, so a kill falls away from it.
        public float ResolveReservedDamage(int targetIndex, float damage, Vector3? from = null, float knockback = 0f, float lift = 0f)
        {
            ReleaseReservedDamage(targetIndex, damage);
            return ApplyDamage(targetIndex, damage, from, false, knockback, lift);
        }

        public void ReleaseReservedDamage(int targetIndex, float damage)
        {
            if (targetIndex < 0 || targetIndex >= totalSpawned || reservedDamage == null)
            {
                return;
            }

            reservedDamage[targetIndex] = Mathf.Max(0f, reservedDamage[targetIndex] - GetEffectivePhysicalDamage(targetIndex, damage));
            gpuControls[targetIndex].w = reservedDamage[targetIndex];
        }

        public float DamageTarget(Vector3 position, float range, bool canHitFlying, TowerTargetingMode targetingMode, float damage, out Vector3 targetPosition)
        {
            targetPosition = Vector3.zero;
            var index = FindBestTarget(position, range, canHitFlying, targetingMode);
            if (index < 0)
            {
                return 0f;
            }

            targetPosition = positions[index];
            return ApplyDamage(index, damage);
        }

        public bool TryGetAgentPosition(int targetIndex, out Vector3 position)
        {
            position = Vector3.zero;
            if (!CanTarget(targetIndex))
            {
                return false;
            }

            position = positions[targetIndex];
            return true;
        }

        public float DamageTarget(int targetIndex, float damage, Vector3? from = null, bool ignoreArmor = false, float knockback = 0f, float lift = 0f)
        {
            return ApplyDamage(targetIndex, damage, from, ignoreArmor, knockback, lift);
        }

        public bool QueueProjectile(
            Vector3 start,
            Vector3 end,
            float radius,
            float damage,
            float knockback,
            int maxHits,
            bool canHitFlying,
            bool splash,
            float burnDamagePerSecond = 0f,
            float burnDuration = 0f,
            int maxBurnStacks = 1,
            uint projectileId = 0u,
            bool resetHitCount = true,
            float hitDamageKeep = 1f,
            float heavyDamageMultiplier = 1f,
            bool poison = false,
            float armorDamageBonus = 0f,
            Action<float> onDealt = null,
            float poisonSlowFraction = 0f,
            float poisonDamageReductionFraction = 0f)
        {
            if (onDealt != null && projectileId != 0u)
            {
                var isNew = !projectileDamageReports.ContainsKey(projectileId);
                projectileDamageReports[projectileId] = onDealt;
                if (isNew)
                {
                    projectileDamageOrder.Enqueue(projectileId);
                    while (projectileDamageOrder.Count > 1024)
                    {
                        projectileDamageReports.Remove(projectileDamageOrder.Dequeue());
                    }
                }
            }

            return gpuSimulation != null && gpuSimulation.QueueProjectile(
                start,
                end,
                radius,
                damage,
                knockback,
                maxHits,
                canHitFlying,
                splash,
                burnDamagePerSecond,
                burnDuration,
                maxBurnStacks,
                projectileId,
                resetHitCount,
                hitDamageKeep,
                heavyDamageMultiplier,
                poison,
                armorDamageBonus,
                burnSourceId: RegisterBurnSource(burnDamagePerSecond > 0f ? onDealt : null),
                poisonSlowMultiplier: poison && poisonSlowFraction > 0f ? Mathf.Clamp(1f - poisonSlowFraction, 0.2f, 1f) : 1f,
                poisonWeakness: poison ? Mathf.Clamp01(poisonDamageReductionFraction) : 0f);
        }

        private uint RegisterBurnSource(Action<float> onBurnDamage)
        {
            if (onBurnDamage == null)
            {
                return 0u;
            }

            var key = (onBurnDamage.Target, onBurnDamage.Method);
            if (burnSourceIds.TryGetValue(key, out var id))
            {
                return id;
            }

            id = nextBurnSourceId++;
            if (nextBurnSourceId == 0u)
            {
                nextBurnSourceId = 1u;
            }

            burnSourceIds[key] = id;
            burnDamageReports[id] = onBurnDamage;
            return id;
        }

        public uint CreateProjectileId()
        {
            return gpuSimulation != null ? gpuSimulation.CreateProjectileId() : 0u;
        }

        /// <summary>
        /// Damage to the goblins in the circle. On the GPU the result is not known at once: with
        /// <paramref name="onDealt"/> it returns 0 and calls it a few frames later with the damage
        /// really done, only when some was (user, 2026-11-18: a spear in empty ground counted its
        /// full damage). Without it, it returns the most it could have done, as before.
        /// </summary>
        public float DamageInRadius(Vector3 center, float radius, float damage, int maxTargets, out int hitCount, int skipIndex = -1, Action<float> onDealt = null, bool ignoreArmor = false)
        {
            hitCount = 0;
            if (damage <= 0f || radius <= 0f || activeCount <= 0)
            {
                return 0f;
            }

            var reportId = 0;
            if (onDealt != null && gpuSimulation != null)
            {
                reportId = nextDamageReportId++;
                if (nextDamageReportId >= int.MaxValue - 1)
                {
                    nextDamageReportId = 1 << 24;
                }
            }

            if (gpuSimulation != null && gpuSimulation.QueueAreaEffect(center, radius, damage, 0f, maxTargets, 0f, 0f, 0, skipAgent: skipIndex, reportId: reportId, ignoreArmor: ignoreArmor))
            {
                if (reportId != 0)
                {
                    damageReports[reportId] = onDealt;
                    return 0f;
                }

                hitCount = maxTargets > 0 ? Mathf.Min(maxTargets, activeCount) : activeCount;
                return damage * hitCount;
            }

            var radiusSq = radius * radius;
            var appliedDamage = 0f;
            var targetLimit = Mathf.Max(0, maxTargets);
            CollectNearbyIndices(center, radius, nearbyIndices, targetLimit > 0 ? targetLimit * 3 : 0);
            for (var candidate = 0; candidate < nearbyIndices.Count; candidate++)
            {
                var i = nearbyIndices[candidate];
                if (!alive[i] || i == skipIndex)
                {
                    continue;
                }

                var offset = positions[i] - center;
                if (offset.x * offset.x + offset.z * offset.z > radiusSq)
                {
                    continue;
                }

                appliedDamage += ApplyDamage(i, damage);
                hitCount++;
                if (targetLimit > 0 && hitCount >= targetLimit)
                {
                    break;
                }
            }

            if (appliedDamage > 0f)
            {
                onDealt?.Invoke(appliedDamage);
            }

            return appliedDamage;
        }

        public void ApplySlowAura(Vector3 center, float radius, float slowPercent, float capacity)
        {
            if (slowPercent <= 0f || capacity <= 0f || activeCount <= 0)
            {
                return;
            }

            var multiplier = Mathf.Clamp01(1f - slowPercent);
            var slowDuration = Mathf.Max(0.35f, Time.deltaTime * 1.25f);
            if (gpuSimulation != null && gpuSimulation.QueueAreaEffect(
                    center,
                    radius,
                    0f,
                    0f,
                    0,
                    0f,
                    0f,
                    0,
                    multiplier,
                    slowDuration,
                    capacity))
            {
                return;
            }

            var radiusSq = radius * radius;
            var usedCapacity = 0f;
            CollectNearbyIndices(center, radius, nearbyIndices, 160);
            for (var candidate = 0; candidate < nearbyIndices.Count; candidate++)
            {
                var i = nearbyIndices[candidate];
                if (!alive[i])
                {
                    continue;
                }

                var offset = positions[i] - center;
                if (offset.x * offset.x + offset.z * offset.z > radiusSq)
                {
                    continue;
                }

                var cost = Mathf.Max(0.1f,
                    (definitions[i] != null ? definitions[i].mass : 1f) * activeEnemyMassMultiplier);
                if (usedCapacity + cost > capacity)
                {
                    continue;
                }

                slowMultipliers[i] = Mathf.Min(slowMultipliers[i], multiplier);
                slowTimers[i] = Mathf.Max(slowTimers[i], slowDuration);
                gpuSimulation?.QueueStatus(i, multiplier, slowDuration, 0f, 0f, 0);
                usedCapacity += cost;
            }
        }

        // A stun is a near-total slow for its duration (the GPU clamps slows at 5% speed).
        private const float StunSpeedMultiplier = 0.05f;
        private const float HeavyTargetMass = 2.5f;
        private const float SlamHeavySlowMultiplier = 0.40f;
        private const float SlamHeavySlowDurationFactor = 1.5f;

        /// <summary>Stuns every goblin within radius of center for seconds (the rock's quake, mammoth slam).</summary>
        public void StunInRadius(Vector3 center, float radius, float seconds, bool heavySlowInsteadOfStun = false)
        {
            if (radius <= 0f || seconds <= 0f || activeCount <= 0)
            {
                return;
            }

            if (gpuSimulation != null && gpuSimulation.QueueAreaEffect(
                    center, radius, 0f, 0f, 0, 0f, 0f, 0, StunSpeedMultiplier, seconds, float.MaxValue,
                    heavySlowInsteadOfStun: heavySlowInsteadOfStun))
            {
                return;
            }

            var radiusSq = radius * radius;
            CollectNearbyIndices(center, radius, nearbyIndices, 0);
            for (var candidate = 0; candidate < nearbyIndices.Count; candidate++)
            {
                var i = nearbyIndices[candidate];
                var offset = positions[i] - center;
                if (alive[i] && offset.x * offset.x + offset.z * offset.z <= radiusSq)
                {
                    var mass = (definitions[i] != null ? definitions[i].mass : 1f) * activeEnemyMassMultiplier;
                    if (heavySlowInsteadOfStun && mass >= HeavyTargetMass)
                    {
                        var heavyDuration = seconds * SlamHeavySlowDurationFactor;
                        if (slowMultipliers[i] <= 0.06f && slowTimers[i] > 0f)
                        {
                            if (heavyDuration > slowTimers[i])
                            {
                                slowMultipliers[i] = SlamHeavySlowMultiplier;
                                slowTimers[i] = heavyDuration;
                            }
                        }
                        else
                        {
                            slowMultipliers[i] = Mathf.Min(slowMultipliers[i], SlamHeavySlowMultiplier);
                            slowTimers[i] = Mathf.Max(slowTimers[i], heavyDuration);
                        }
                        gpuSimulation?.QueueStatus(i, SlamHeavySlowMultiplier, heavyDuration, 0f, 0f, 0);
                    }
                    else
                    {
                        StunTarget(i, seconds);
                    }
                }
            }
        }

        /// <summary>Stuns up to maxTargets goblins within radius of center (Stunning Stones, 2026-11-28). GPU horde only.</summary>
        public void StunAround(Vector3 center, float radius, float seconds, int maxTargets)
        {
            if (radius <= 0f || seconds <= 0f || maxTargets <= 0 || activeCount <= 0)
            {
                return;
            }

            gpuSimulation?.QueueAreaEffect(center, radius, 0f, 0f, maxTargets, 0f, 0f, 0, StunSpeedMultiplier, seconds, float.MaxValue);
        }

        /// <summary>Sets up to maxTargets goblins within radius of center burning, or poisoned (2026-11-28). GPU horde only.</summary>
        public void BurnAround(Vector3 center, float radius, float damagePerSecond, float seconds, int maxTargets, int maxStacks, bool poison, Action<float> onBurnDamage = null, float poisonSlowFraction = 0f, float poisonDamageReductionFraction = 0f)
        {
            if (radius <= 0f || damagePerSecond <= 0f || seconds <= 0f || maxTargets <= 0 || activeCount <= 0)
            {
                return;
            }

            var poisonSlowMult = poison && poisonSlowFraction > 0f ? Mathf.Clamp(1f - poisonSlowFraction, 0.2f, 1f) : 1f;
            var poisonWeak = poison ? Mathf.Clamp01(poisonDamageReductionFraction) : 0f;
            gpuSimulation?.QueueAreaEffect(center, radius, 0f, 0f, maxTargets, damagePerSecond, seconds, maxStacks,
                slowMultiplier: poisonSlowMult,
                slowDuration: poison && poisonSlowFraction > 0f ? seconds : 0f,
                slowCapacity: poison && poisonSlowFraction > 0f ? float.MaxValue : 0f,
                poison: poison, burnSourceId: RegisterBurnSource(onBurnDamage),
                poisonWeakness: poisonWeak);
        }

        /// <summary>Stuns one goblin for seconds (the slingers' stunning stone).</summary>
        public void StunTarget(int index, float seconds)
        {
            if (index < 0 || index >= totalSpawned || !alive[index] || seconds <= 0f)
            {
                return;
            }

            slowMultipliers[index] = Mathf.Min(slowMultipliers[index], StunSpeedMultiplier);
            slowTimers[index] = Mathf.Max(slowTimers[index], seconds);
            gpuSimulation?.QueueStatus(index, StunSpeedMultiplier, seconds, 0f, 0f, 0);
        }

        // Throws every body within radius off the line through center along axis: mostly sideways,
        // a little forward (the rolling rock). GPU horde only.
        /// <summary>A bomb: a deadly core and a wave of falling damage and push (GpuHordeSimulation.QueueBomb).</summary>
        public bool Bomb(Vector3 center, float coreRadius, float reach, float coreDamage, float edgeDamage,
            float coreKnockback, float waveKnockback, float coreLaunch, float waveLaunch)
        {
            return gpuSimulation != null && activeCount > 0 &&
                   gpuSimulation.QueueBomb(center, coreRadius, reach, coreDamage, edgeDamage, coreKnockback,
                       waveKnockback, coreLaunch, waveLaunch);
        }

        public bool ThrowOffLine(Vector3 center, float radius, float knockback, float launch, Vector3 axis,
            float forward = 1f, float maxPushMass = 0f)
        {
            return gpuSimulation != null && activeCount > 0 &&
                   gpuSimulation.QueueAreaEffect(center, radius, 0f, knockback, 0, 0f, 0f, 1, launch: launch,
                       maxPushMass: maxPushMass, pushAxis: axis, pushForward: forward);
        }

        public float DamageAndKnockbackInRadius(
            Vector3 center,
            float radius,
            float damage,
            float knockbackDistance,
            int maxTargets,
            out int hitCount,
            float burnDamagePerTick = 0f,
            float burnTicksPerSecond = 0f,
            float burnDuration = 0f,
            int maxBurnStacks = 0,
            float knockbackPropagationRadius = 0f,
            float launch = 0f,
            int reportId = 0,
            float maxPushMass = 0f,
            bool ignoreArmor = false,
            Action<float> onBurnDamage = null,
            Vector3? pushAxis = null,
            float pushForward = 1f,
            bool canHitFlying = true,
            Action<float> onDealt = null)
        {
            hitCount = 0;
            // A burn on its own counts too (the fire rock's trail).
            if ((damage <= 0f && knockbackDistance <= 0f && (burnDamagePerTick <= 0f || burnDuration <= 0f)) ||
                radius <= 0f || activeCount <= 0)
            {
                return 0f;
            }

            var effectiveReportId = reportId;
            if (onDealt != null && gpuSimulation != null && effectiveReportId == 0)
            {
                effectiveReportId = nextDamageReportId++;
                if (nextDamageReportId >= int.MaxValue - 1)
                {
                    nextDamageReportId = 1 << 24;
                }
            }

            var burnDamagePerSecond = burnDamagePerTick * burnTicksPerSecond;
            if (gpuSimulation != null && gpuSimulation.QueueAreaEffect(
                    center,
                    radius,
                    damage,
                    knockbackDistance,
                    maxTargets,
                    burnDamagePerSecond,
                    burnDuration,
                    maxBurnStacks,
                    knockbackPropagationRadius: knockbackPropagationRadius,
                    launch: launch,
                    reportId: effectiveReportId,
                    maxPushMass: maxPushMass,
                    pushAxis: pushAxis.GetValueOrDefault(),
                    pushForward: pushForward,
                    ignoreArmor: ignoreArmor,
                    burnSourceId: RegisterBurnSource(burnDamagePerSecond > 0f ? onBurnDamage : null),
                    canHitFlying: canHitFlying))
            {
                if (onDealt != null && effectiveReportId != 0)
                {
                    damageReports[effectiveReportId] = onDealt;
                    return 0f;
                }

                hitCount = maxTargets > 0 ? Mathf.Min(maxTargets, activeCount) : activeCount;
                return damage * hitCount;
            }

            var radiusSq = radius * radius;
            var appliedDamage = 0f;
            var targetLimit = Mathf.Max(0, maxTargets);
            CollectNearbyIndices(center, radius, nearbyIndices, targetLimit > 0 ? targetLimit * 3 : 0);
            for (var candidate = 0; candidate < nearbyIndices.Count; candidate++)
            {
                var i = nearbyIndices[candidate];
                if (!alive[i])
                {
                    continue;
                }

                var offset = positions[i] - center;
                var distanceSq = offset.x * offset.x + offset.z * offset.z;
                if (distanceSq > radiusSq)
                {
                    continue;
                }

                if (knockbackDistance > 0f)
                {
                    var direction = distanceSq > 0.0001f
                        ? offset.normalized
                        : new Vector3(
                            Mathf.Cos((i + 1) * 2.3999632f),
                            0f,
                            Mathf.Sin((i + 1) * 2.3999632f));
                    var falloff = 1f - Mathf.Clamp01(Mathf.Sqrt(distanceSq) / radius);
                    var impulse = direction * knockbackDistance * Mathf.Lerp(2.5f, 8f, falloff);
                    if (gpuSimulation != null)
                    {
                        gpuImpulses[i] += new Vector2(impulse.x, impulse.z);
                    }
                    else
                    {
                        knockbackVelocities[i] += impulse;
                    }
                }

                if (damage > 0f)
                {
                    appliedDamage += ApplyDamage(i, damage);
                }

                ApplyBurn(i, burnDamagePerTick, burnTicksPerSecond, burnDuration, maxBurnStacks);

                hitCount++;
                if (targetLimit > 0 && hitCount >= targetLimit)
                {
                    break;
                }
            }

            return appliedDamage;
        }

        private void ApplyBurn(int index, float damagePerTick, float ticksPerSecond, float duration, int maxStacks)
        {
            if (index < 0 || index >= totalSpawned || !alive[index] || damagePerTick <= 0f || ticksPerSecond <= 0f || duration <= 0f)
            {
                return;
            }

            var stackCap = Mathf.Max(1, maxStacks);
            var stackDamagePerSecond = damagePerTick * ticksPerSecond;
            if (gpuSimulation != null)
            {
                gpuSimulation.QueueStatus(index, 1f, 0f, stackDamagePerSecond, duration, stackCap);
                return;
            }

            var currentStacks = burnDamagePerSecond[index] > 0f
                ? Mathf.RoundToInt(burnDamagePerSecond[index] / Mathf.Max(0.0001f, stackDamagePerSecond))
                : 0;
            var nextStacks = Mathf.Clamp(currentStacks + 1, 1, stackCap);
            burnDamagePerSecond[index] = stackDamagePerSecond * nextStacks;
            burnTimers[index] = Mathf.Max(burnTimers[index], duration);
            slowTimers[index] = Mathf.Max(slowTimers[index], 0.2f);
        }

        private int FindBestTarget(Vector3 position, float range, bool canHitFlying, TowerTargetingMode targetingMode, int excludedIndex = -1)
        {
            if (activeCount <= 0)
            {
                return -1;
            }

            if (gpuSimulation != null)
            {
                if (gpuSimulation.TryGetCachedTarget(
                        position,
                        range,
                        canHitFlying,
                        targetingMode,
                        out var gpuIndex,
                        out var gpuPosition,
                        out var gpuVelocity,
                        excludedIndex))
                {
                    if (gpuIndex >= 0 && gpuIndex < totalSpawned)
                    {
                        previousPositions[gpuIndex] = positions[gpuIndex];
                        positions[gpuIndex] = gpuPosition;
                        velocities[gpuIndex] = gpuVelocity;
                    }

                    if (CanTarget(gpuIndex) && gpuIndex != excludedIndex)
                    {
                        return gpuIndex;
                    }

                    if (excludedIndex < 0 && gpuSimulation.TryGetCachedSecondaryTarget(
                            position,
                            range,
                            canHitFlying,
                            targetingMode,
                            out var secondaryIndex,
                            out var secondaryPosition,
                            out var secondaryVelocity) &&
                        CanTarget(secondaryIndex))
                    {
                        previousPositions[secondaryIndex] = positions[secondaryIndex];
                        positions[secondaryIndex] = secondaryPosition;
                        velocities[secondaryIndex] = secondaryVelocity;
                        return secondaryIndex;
                    }
                }

                if (EffectsQuality.SkipAnimations)
                {
                    if (gpuSimulation.TryQueryTargetImmediate(
                            position,
                            range,
                            canHitFlying,
                            targetingMode,
                            out var freshIndex,
                            out var freshPosition,
                            out var freshVelocity,
                            excludedIndex))
                    {
                        if (freshIndex >= 0 && freshIndex < totalSpawned)
                        {
                            previousPositions[freshIndex] = positions[freshIndex];
                            positions[freshIndex] = freshPosition;
                            velocities[freshIndex] = freshVelocity;
                        }

                        if (CanTarget(freshIndex) && freshIndex != excludedIndex)
                        {
                            return freshIndex;
                        }

                        if (excludedIndex < 0 && gpuSimulation.TryGetCachedSecondaryTarget(
                                position,
                                range,
                                canHitFlying,
                                targetingMode,
                                out var freshSecondaryIndex,
                                out var freshSecondaryPosition,
                                out var freshSecondaryVelocity) &&
                            CanTarget(freshSecondaryIndex))
                        {
                            previousPositions[freshSecondaryIndex] = positions[freshSecondaryIndex];
                            positions[freshSecondaryIndex] = freshSecondaryPosition;
                            velocities[freshSecondaryIndex] = freshSecondaryVelocity;
                            return freshSecondaryIndex;
                        }
                    }

                    return -1;
                }

                gpuSimulation.InvalidateTargetCacheKey(position, range, canHitFlying, targetingMode, excludedIndex);
                return -1;
            }

            var rangeSq = range * range;
            var bestIndex = -1;
            var bestDistanceSq = float.PositiveInfinity;
            var bestScore = float.MinValue;
            for (var i = 0; i < totalSpawned; i++)
            {
                if (i == excludedIndex || !CanTarget(i) || (definitions[i].isFlying && !canHitFlying))
                {
                    continue;
                }

                var distanceSq = (positions[i] - position).sqrMagnitude;
                if (distanceSq > rangeSq)
                {
                    continue;
                }

                var score = -distanceSq;
                switch (targetingMode)
                {
                    case TowerTargetingMode.First:
                        score = pathDistances[i];
                        break;
                    case TowerTargetingMode.Last:
                        score = -pathDistances[i];
                        break;
                    case TowerTargetingMode.HighestHealth:
                        score = health[i];
                        break;
                    case TowerTargetingMode.Heaviest:
                        score = definitions[i].mass * 100000f + pathDistances[i];
                        break;
                }

                if (bestIndex < 0 || score > bestScore || (Mathf.Approximately(score, bestScore) && distanceSq < bestDistanceSq))
                {
                    bestIndex = i;
                    bestScore = score;
                    bestDistanceSq = distanceSq;
                }
            }

            return bestIndex;
        }

        private float ApplyDamage(int index, float damage, Vector3? from = null, bool ignoreArmor = false, float knockback = 0f, float lift = 0f)
        {
            if (index < 0 || index >= totalSpawned || !alive[index] || (gpuSimulation == null && health[index] <= 0f) || damage <= 0f)
            {
                return 0f;
            }

            if (gpuSimulation != null)
            {
                var effective = ignoreArmor
                    ? damage * (1f - Mathf.Clamp01(definitions[index] != null ? definitions[index].physicalResistance : 0f))
                    : GetEffectivePhysicalDamage(index, damage);
                var gpuAppliedDamage = Mathf.Min(health[index], effective);
                var predictedRemaining = health[index] - effective;
                if (predictedRemaining <= 0.001f && pendingLethalFrame != null)
                {
                    pendingLethalFrame[index] = Time.frameCount;
                }
                health[index] = Mathf.Max(0.01f, predictedRemaining);
                var gpuDamage = ignoreArmor && definitions[index] != null ? damage + Mathf.Max(0f, definitions[index].armor) : damage;
                gpuSimulation.QueueDamage(index, gpuDamage, from, knockback, lift);
                return gpuAppliedDamage;
            }

            var appliedDamage = Mathf.Min(health[index], damage);
            health[index] -= damage;

            if (health[index] <= 0f)
            {
                alive[index] = false;
                if (gpuControls != null)
                {
                    gpuControls[index] = Vector4.zero;
                }
                activeCount--;
                totalResolved++;
            }

            return appliedDamage;
        }

        private bool CanTarget(int index)
        {
            if (index < 0 || index >= totalSpawned || !alive[index] || definitions[index] == null)
            {
                return false;
            }

            if (pendingLethalFrame != null && Time.frameCount - pendingLethalFrame[index] <= 1)
            {
                return false;
            }

            var reserved = reservedDamage != null ? reservedDamage[index] : 0f;
            return gpuSimulation != null
                ? reserved <= 0.001f || health[index] - reserved > 0.001f
                : health[index] - reserved > 0.001f;
        }

        private float GetEffectivePhysicalDamage(int index, float damage)
        {
            var definition = index >= 0 && index < totalSpawned ? definitions[index] : null;
            return Mathf.Max(0f, damage - (definition != null ? definition.armor : 0f)) *
                   (1f - Mathf.Clamp01(definition != null ? definition.physicalResistance : 0f));
        }

        private void SyncGpuShadow()
        {
            if (gpuSimulation == null)
            {
                return;
            }

            SyncDebugAgentStatesFromGpu();

            while (gpuSimulation.TryDequeueEvent(
                out var eventIndex,
                out var eventType,
                out var eventValue,
                out var generation,
                out var sourceIndex,
                out var eventPadding))
            {
                if (eventType == 14u)
                {
                    // Live Shaman position reported by GPU when a heal pulse actually healed allies.
                    var healPos = new Vector3(eventValue, 0f, sourceIndex * 0.01f);
                    var healRadius = 4.025f;
                    if (eventIndex >= 0 && eventIndex < totalSpawned)
                    {
                        positions[eventIndex] = healPos;
                        if (definitions[eventIndex] != null && definitions[eventIndex].healRadius > 0f)
                        {
                            healRadius = definitions[eventIndex].healRadius;
                        }
                    }
                    if (shamanVisuals.TryGetValue(eventIndex, out var healVisual) && healVisual != null)
                    {
                        healVisual.TriggerHeal(healPos, healRadius);
                    }
                    else
                    {
                        SpecialEffectVisuals.SpawnHealPulse(healPos, healRadius);
                    }
                    if (pendingShamanPulseHealTotal > 0.5f)
                    {
                        CombatDebugOverlay.SpawnShamanPulseTotal(healPos, pendingShamanPulseHealTotal);
                    }
                    pendingShamanPulseHealTotal = 0f;
                    continue;
                }

                if (eventType == 15u)
                {
                    // Shaman ranged staff attack: fire thin light-blue laser from crystal tip to target.
                    var targetPos = new Vector3(eventValue, 0.72f, sourceIndex * 0.01f);
                    if (shamanVisuals.TryGetValue(eventIndex, out var atkVisual) && atkVisual != null)
                    {
                        atkVisual.TriggerAttack(targetPos);
                    }
                    else if (eventIndex >= 0 && eventIndex < totalSpawned)
                    {
                        SpecialEffectVisuals.SpawnShamanLaser(positions[eventIndex] + Vector3.up * 1.25f, targetPos);
                    }
                    continue;
                }

                if (eventType == 16u)
                {
                    // Shaman death impulse (velocity + upward rise) for directional death & staff drop.
                    var impulse = new Vector3(eventValue, 0f, sourceIndex * 0.01f);
                    var rise = generation * 0.01f;
                    if (shamanVisuals.Remove(eventIndex, out var deadVisual) && deadVisual != null)
                    {
                        deadVisual.TriggerDeath(impulse, rise);
                    }
                    else
                    {
                        pendingShamanDeaths[eventIndex] = (impulse, rise);
                    }
                    continue;
                }

                if (eventType == 13u)
                {
                    if (burnDamageReports.TryGetValue((uint)eventIndex, out var onBurnDealt) && eventValue > 0f)
                    {
                        onBurnDealt(eventValue);
                        if (onBurnDealt.Target is TowerActor burnTower)
                        {
                            var enemyDef = generation < (uint)totalSpawned ? definitions[(int)generation] : null;
                            if (sourceIndex == 2)
                            {
                                burnTower.RecordDamageBreakdown(0f, 0f, 0f, eventValue, enemyDef);
                            }
                            else
                            {
                                burnTower.RecordDamageBreakdown(0f, 0f, eventValue, 0f, enemyDef);
                            }
                        }
                    }

                    continue;
                }

                if (eventType == 12u)
                {
                    if (projectileDamageReports.TryGetValue((uint)eventIndex, out var onDealt) && eventValue > 0f)
                    {
                        onDealt(eventValue);
                        if (onDealt.Target is TowerActor projTower)
                        {
                            var armorDmg = sourceIndex > 0 ? Mathf.Min(eventValue, sourceIndex * 0.01f) : 0f;
                            var hpDmg = Mathf.Max(0f, eventValue - armorDmg);
                            var enemyDef = generation < (uint)totalSpawned ? definitions[(int)generation] : null;
                            projTower.RecordDamageBreakdown(hpDmg, armorDmg, 0f, 0f, enemyDef);
                        }
                    }

                    continue;
                }

                if (eventType == 11u)
                {
                    // The damage an area effect really did (DamageInRadius with a report).
                    if (damageReports.Remove(eventIndex, out var report) && eventValue > 0f)
                    {
                        report(eventValue);
                    }

                    continue;
                }

                if (eventType == 7u && damageReports.ContainsKey(eventIndex))
                {
                    continue;
                }

                if (eventType == 7u)
                {
                    // An area effect's report: the mass of grounded bodies it hit.
                    areaReports.TryGetValue(eventIndex, out var reported);
                    areaReports[eventIndex] = reported + eventValue;
                    continue;
                }

                if (eventType == 8u)
                {
                    // A body an area effect with a report could not push.
                    blockedReports.TryGetValue(eventIndex, out var blocked);
                    blockedReports[eventIndex] = blocked + eventValue;
                    continue;
                }

                if (eventType == 1u || eventType == 2u)
                {
                    ResolveGpuAgent(eventIndex, eventType == 1u);
                    continue;
                }

                if (eventType == 5u && eventIndex >= 0 && eventIndex < totalSpawned && alive[eventIndex])
                {
                    var dmg = Mathf.Max(0f, eventValue);
                    health[eventIndex] = Mathf.Max(0f, health[eventIndex] - dmg);
                    if (dmg >= 0.5f)
                    {
                        CombatDebugOverlay.SpawnEnemyDamageTaken(positions[eventIndex], dmg);
                    }
                    continue;
                }

                if (eventType == 9u && eventIndex >= 0 && eventIndex < totalSpawned && alive[eventIndex])
                {
                    // A Shaman healed it.
                    var healed = Mathf.Max(0f, eventValue);
                    var maximum = maxHealths != null && eventIndex < maxHealths.Length && maxHealths[eventIndex] > 0.01f
                        ? maxHealths[eventIndex]
                        : Mathf.Max(1f, definitions[eventIndex] != null ? definitions[eventIndex].maxHealth : 1f);
                    health[eventIndex] = Mathf.Min(maximum, health[eventIndex] + healed);
                    if (pendingLethalFrame != null && health[eventIndex] > 0.001f)
                    {
                        pendingLethalFrame[eventIndex] = -10;
                    }
                    TotalHealed += healed;
                    pendingShamanPulseHealTotal += healed;
                    runStats.RecordHeal(primaryHealerDefinition, definitions[eventIndex], healed);
                    CombatDebugOverlay.SpawnIndividualHeal(positions[eventIndex], healed);
                    continue;
                }

                if (eventType == 6u)
                {
                    HordeProjectileVisual.CompleteProjectile((uint)eventIndex);
                    continue;
                }

                if (eventType == 10u && eventIndex >= 0 && eventIndex < totalSpawned)
                {
                    // A big-game hit on a heavy goblin (Spear Throwers' special).
                    HeavyHits++;
                    SpearVisuals.SpawnHeavyHitFlash(positions[eventIndex]);
                    continue;
                }

                if ((eventType == 3u || eventType == 4u) &&
                    gpuSimulation.TryGetDynamicTarget(eventIndex, generation, out var target))
                {
                    var sourceDefinition = sourceIndex >= 0 && sourceIndex < definitions.Length
                        ? definitions[sourceIndex]
                        : null;
                    var beforeHealth = target.CurrentHealth;
                    var wasAlive = target.IsAlive;
                    LastDynamicTargetHitMeta = eventPadding;
                    target.ApplyGpuCombatState(eventValue, eventType == 4u, sourceDefinition);
                    if (sourceDefinition != null)
                    {
                        var dealt = Mathf.Max(0f, beforeHealth - target.CurrentHealth);
                        var killedTarget = wasAlive && !target.IsAlive;
                        if (dealt > 0.0001f || killedTarget)
                        {
                            runStats.RecordTargetHit(sourceDefinition, target.TargetKind, dealt, killedTarget);
                            if (sourceDefinition.role == EnemyRole.Boss)
                            {
                                GameAudio.PlayBossSlam(target.Position);
                            }
                            if (dealt >= 0.5f)
                            {
                                CombatDebugOverlay.SpawnEnemyDamageDealt(target.Position, dealt);
                            }
                        }
                    }
                }
            }
        }

        private void SyncDebugAgentStatesFromGpu()
        {
            if (gpuSimulation == null || totalSpawned <= 0 || positions == null || health == null || alive == null)
            {
                return;
            }

            if (!CombatDebugOverlay.ShowEnemyHealthBars &&
                !CombatDebugOverlay.ShowEnemyDamageTaken &&
                !CombatDebugOverlay.ShowShamanHealing)
            {
                return;
            }

            if (debugGpuStates == null || debugGpuStates.Length < totalSpawned)
            {
                debugGpuStates = new GpuHordeSimulation.AgentState[Mathf.Max(totalSpawned, positions.Length)];
            }

            gpuSimulation.ReadStatesSynchronous(debugGpuStates, totalSpawned);
            for (var i = 0; i < totalSpawned; i++)
            {
                if (!alive[i])
                {
                    continue;
                }

                var s = debugGpuStates[i];
                positions[i] = new Vector3(s.Position.x, 0f, s.Position.y);
                health[i] = Mathf.Max(0f, s.Health);
                if (maxHealths != null && i < maxHealths.Length && s.MaxHealth > 0.01f)
                {
                    maxHealths[i] = s.MaxHealth;
                }
            }
        }

        private void SyncShamanVisuals()
        {
            if (gpuSimulation == null || !gpuSimulation.HasShamanVisual || shamanVisuals.Count == 0)
            {
                return;
            }

            var count = gpuSimulation.CopyShamanSnapshots(shamanSnapshotBuffer);
            for (var i = 0; i < count; i++)
            {
                var snap = shamanSnapshotBuffer[i];
                var idx = (int)snap.AgentIndex;
                var worldPos = new Vector3(snap.Position.x, 0f, snap.Position.y);
                if (positions != null && idx >= 0 && idx < positions.Length)
                {
                    positions[idx] = worldPos;
                }
                if (shamanVisuals.TryGetValue(idx, out var visual) && visual != null)
                {
                    visual.SyncFromGpu(worldPos, snap.Facing, snap.AirHeight, snap.LocomotionSpeed, snap.HealCastTimer, snap.StatusFlags);
                }
            }
        }

        private void ResolveGpuAgent(int index, bool killed)
        {
            if (index < 0 || index >= totalSpawned || !alive[index])
            {
                return;
            }

            if (shamanVisuals.Remove(index, out var visual) && visual != null)
            {
                if (killed)
                {
                    if (pendingShamanDeaths.Remove(index, out var deathInfo))
                    {
                        visual.TriggerDeath(deathInfo.impulse, deathInfo.rise);
                    }
                    else
                    {
                        visual.TriggerDeath(Vector3.zero, 0f);
                    }
                }
                else
                {
                    Destroy(visual.gameObject);
                }
            }
            else
            {
                pendingShamanDeaths.Remove(index);
            }

            var definition = definitions[index];
            alive[index] = false;
            health[index] = 0f;
            reservedDamage[index] = 0f;
            gpuControls[index] = Vector4.zero;
            activeCount--;
            totalResolved++;
            if (killed)
            {
                runStats.RecordKilled(definition);
                EnemyKilled?.Invoke(definition);
                var killPos = positions != null && index >= 0 && index < positions.Length
                    ? positions[index]
                    : (Vector3?)null;
                if (definition != null && definition.role == EnemyRole.Boss)
                {
                    GameAudio.PlayBossDeath(killPos);
                }

                if (running && totalSpawned >= spawnSequence.Count && activeCount == 0)
                {
                    GameAudio.PlayWaveClear();
                }
            }
            else
            {
                runStats.RecordEscaped(definition);
                EnemyEscaped?.Invoke(definition);
            }
        }

        private void RebuildSpatialBuckets()
        {
            foreach (var bucket in spatialBuckets.Values)
            {
                bucket.Clear();
            }

            if (positions == null)
            {
                return;
            }

            for (var i = 0; i < totalSpawned; i++)
            {
                if (!alive[i])
                {
                    continue;
                }

                var key = GetSpatialKey(positions[i]);
                if (!spatialBuckets.TryGetValue(key, out var bucket))
                {
                    bucket = new List<int>(16);
                    spatialBuckets.Add(key, bucket);
                }

                bucket.Add(i);
            }
        }

        private void CollectNearbyIndices(Vector3 center, float radius, List<int> results, int maxResults)
        {
            results.Clear();
            if (spatialBuckets.Count == 0)
            {
                var fallbackLimit = maxResults > 0 ? maxResults : totalSpawned;
                for (var i = 0; i < totalSpawned && results.Count < fallbackLimit; i++)
                {
                    if (alive[i])
                    {
                        results.Add(i);
                    }
                }

                return;
            }

            var min = GetSpatialKey(center - new Vector3(radius, 0f, radius));
            var max = GetSpatialKey(center + new Vector3(radius, 0f, radius));
            for (var x = min.x; x <= max.x; x++)
            {
                for (var y = min.y; y <= max.y; y++)
                {
                    if (!spatialBuckets.TryGetValue(new Vector2Int(x, y), out var bucket))
                    {
                        continue;
                    }

                    for (var i = 0; i < bucket.Count; i++)
                    {
                        results.Add(bucket[i]);
                        if (maxResults > 0 && results.Count >= maxResults)
                        {
                            return;
                        }
                    }
                }
            }
        }

        private static Vector2Int GetSpatialKey(Vector3 position)
        {
            return new Vector2Int(Mathf.FloorToInt(position.x / SpatialCellSize), Mathf.FloorToInt(position.z / SpatialCellSize));
        }

        private void DrawInstances()
        {
            var camera = Camera.main;
            lastVisibleDrawn = 0;
            DrawInstancesForMaterial(camera, material, HordeDrawMode.Normal);
            if (slowedMaterial != null)
            {
                DrawInstancesForMaterial(camera, slowedMaterial, HordeDrawMode.Slowed);
            }

        }

        private void DrawInstancesForMaterial(Camera camera, Material drawMaterial, HordeDrawMode mode)
        {
            var batchCount = 0;
            var drawTime = Time.time;
            for (var i = 0; i < totalSpawned; i++)
            {
                if (!alive[i])
                {
                    continue;
                }

                var isSlowed = slowTimers != null && slowTimers[i] > 0f && slowMultipliers[i] < 0.995f;
                if (mode == HordeDrawMode.Normal && isSlowed)
                {
                    continue;
                }

                if (mode == HordeDrawMode.Slowed && !isSlowed)
                {
                    continue;
                }

                if (camera != null && !IsVisible(camera, positions[i], 0.08f))
                {
                    continue;
                }

                var scale = Vector3.one * GetVisualRadius(i);
                if (visualPulsePhases != null && visualPulseSpeeds != null)
                {
                    var pulse = 1f + Mathf.Sin(drawTime * visualPulseSpeeds[i] + visualPulsePhases[i]) * 0.045f;
                    scale *= pulse;
                }

                matrixBatch[batchCount++] = Matrix4x4.TRS(positions[i], Quaternion.identity, scale);
                lastVisibleDrawn++;
                if (batchCount >= InstanceBatchSize)
                {
                    FlushBatch(drawMaterial, batchCount);
                    batchCount = 0;
                }
            }

            if (batchCount > 0)
            {
                FlushBatch(drawMaterial, batchCount);
            }
        }

        private static bool IsVisible(Camera camera, Vector3 position, float margin)
        {
            var viewport = camera.WorldToViewportPoint(position);
            return viewport.z > 0f && viewport.x > -margin && viewport.x < 1f + margin && viewport.y > -margin && viewport.y < 1f + margin;
        }

        private static Vector3 GetCameraGroundFocus(Camera camera)
        {
            var ray = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            var plane = new Plane(Vector3.up, Vector3.zero);
            return plane.Raycast(ray, out var enter) ? ray.GetPoint(enter) : camera.transform.position;
        }

        private static float GetHighFidelityRadius(Camera camera)
        {
            return Mathf.Clamp(camera.transform.position.y * 0.42f, 12f, 42f);
        }

        private static bool IsNearCameraFocus(Vector3 position, Vector3 focus, float radiusSq)
        {
            var offset = position - focus;
            return offset.x * offset.x + offset.z * offset.z <= radiusSq;
        }

        private void FlushBatch(Material drawMaterial, int count)
        {
            Graphics.DrawMeshInstanced(mesh, 0, drawMaterial, matrixBatch, count, properties, ShadowCastingMode.Off, false, gameObject.layer);
        }

        private float GetVisualRadius(int index)
        {
            if (visualScales == null || index < 0 || index >= visualScales.Length)
            {
                return VisualRadius * activeEnemyScaleMultiplier;
            }

            return Mathf.Clamp(visualScales[index] * 0.78f, VisualRadius * 0.82f, VisualRadius * 1.45f) *
                   activeEnemyScaleMultiplier;
        }

        private float EstimateMaximumVisualRadius(IReadOnlyList<EnemyDefinition> definitionsToSpawn)
        {
            var maximumRadius = VisualRadius * 0.82f;
            if (definitionsToSpawn == null)
            {
                return maximumRadius * activeEnemyScaleMultiplier;
            }

            for (var i = 0; i < definitionsToSpawn.Count; i++)
            {
                var definitionScale = definitionsToSpawn[i] != null
                    ? definitionsToSpawn[i].visualScale
                    : 0.45f;
                var radius = Mathf.Clamp(
                    definitionScale * 0.78f,
                    VisualRadius * 0.82f,
                    VisualRadius * 1.45f);
                maximumRadius = Mathf.Max(maximumRadius, radius);
            }

            return maximumRadius * activeEnemyScaleMultiplier;
        }

        private float[] ContractWaypointWidths(IReadOnlyList<float> halfWidths)
        {
            if (halfWidths == null || halfWidths.Count == 0)
            {
                return null;
            }

            var contracted = new float[halfWidths.Count];
            for (var i = 0; i < halfWidths.Count; i++)
            {
                contracted[i] = Mathf.Max(activeNavigationWallInset, halfWidths[i] - activeNavigationWallInset);
            }

            return contracted;
        }

        private static float ResolveFlowCellSize(
            IReadOnlyList<float> primaryWidths,
            IReadOnlyList<float> secondaryWidths,
            IReadOnlyList<float> tertiaryWidths,
            IReadOnlyList<float> quaternaryWidths = null)
        {
            var minimumWidth = float.PositiveInfinity;
            FindMinimum(primaryWidths);
            FindMinimum(secondaryWidths);
            FindMinimum(tertiaryWidths);
            FindMinimum(quaternaryWidths);
            if (minimumWidth <= 0.6f)
            {
                return 0.25f;
            }

            return minimumWidth <= 1.25f ? 0.4f : FlowCellSize;

            void FindMinimum(IReadOnlyList<float> widths)
            {
                if (widths == null)
                {
                    return;
                }

                for (var i = 0; i < widths.Count; i++)
                {
                    minimumWidth = Mathf.Min(minimumWidth, widths[i]);
                }
            }
        }

        private void CreateBoundaryDebugVisual()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!showNavigationBoundary || flowField == null)
            {
                return;
            }

            var segments = new List<HordeFlowField.BoundarySegment>();
            flowField.GetBoundarySegments(segments, activeNavigationWallInset);
            if (segments.Count == 0)
            {
                return;
            }

            var vertices = new Vector3[segments.Count * 4];
            var triangles = new int[segments.Count * 6];
            const float halfThickness = 0.07f;
            for (var i = 0; i < segments.Count; i++)
            {
                var from = segments[i].From + Vector3.up * 0.32f;
                var to = segments[i].To + Vector3.up * 0.32f;
                var direction = (to - from).normalized;
                var side = Vector3.Cross(Vector3.up, direction) * halfThickness;
                var vertex = i * 4;
                vertices[vertex] = from + side;
                vertices[vertex + 1] = from - side;
                vertices[vertex + 2] = to + side;
                vertices[vertex + 3] = to - side;
                var triangle = i * 6;
                triangles[triangle] = vertex;
                triangles[triangle + 1] = vertex + 1;
                triangles[triangle + 2] = vertex + 2;
                triangles[triangle + 3] = vertex + 1;
                triangles[triangle + 4] = vertex + 3;
                triangles[triangle + 5] = vertex + 2;
            }

            boundaryDebugMesh = new Mesh { name = "HordeWalkableBoundaryDebugMesh" };
            boundaryDebugMesh.indexFormat = IndexFormat.UInt32;
            boundaryDebugMesh.vertices = vertices;
            boundaryDebugMesh.triangles = triangles;
            boundaryDebugMesh.RecalculateBounds();
            boundaryDebugObject = new GameObject("HordeWalkableBoundaryDebug");
            boundaryDebugObject.transform.SetParent(transform, false);
            boundaryDebugObject.AddComponent<MeshFilter>().sharedMesh = boundaryDebugMesh;
            var renderer = boundaryDebugObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = BootstrapMaterials.GetUnlit(PlaceholderPalette.Grey(.687f, 1f));
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
#endif
        }

        private static float TicksToMilliseconds(long ticks)
        {
            return ticks * 1000f / Stopwatch.Frequency;
        }

        private void ClearDetailedPerformance()
        {
            lastStatusMs = 0f;
            lastTierMs = 0f;
            lastCombatMs = 0f;
            lastMovementMs = 0f;
            lastSegmentMs = 0f;
            lastCrowdMs = 0f;
            lastKnockbackMs = 0f;
            lastSampleMs = 0f;
        }

        private void BuildSpawnSequence()
        {
            spawnSequence.Clear();
            spawnEntrances.Clear();
            scheduledSpawnTimes.Clear();
            hasScheduledSpawns = false;
            if (wave?.entries == null)
            {
                return;
            }

            for (var i = 0; i < wave.entries.Length; i++)
            {
                if (wave.entries[i].startTime > 0f || wave.entries[i].duration > 0f)
                {
                    hasScheduledSpawns = true;
                    break;
                }
            }

            if (hasScheduledSpawns)
            {
                var items = new List<(EnemyDefinition enemy, int entrance, float time)>(Mathf.Max(16, wave.totalEnemyCount));
                for (var i = 0; i < wave.entries.Length && items.Count < wave.totalEnemyCount; i++)
                {
                    var entry = wave.entries[i];
                    if (entry.enemy == null || entry.count <= 0)
                    {
                        continue;
                    }

                    var remaining = wave.totalEnemyCount - items.Count;
                    var count = Mathf.Min(entry.count, remaining);
                    var span = Mathf.Max(0f, entry.duration);
                    for (var j = 0; j < count; j++)
                    {
                        var fraction = count > 1 ? (j + UnityEngine.Random.Range(0.15f, 0.85f)) / count : 0f;
                        var t = Mathf.Max(0f, entry.startTime + span * fraction);
                        items.Add((entry.enemy, entry.entrance, t));
                    }
                }

                items.Sort((a, b) => a.time.CompareTo(b.time));
                for (var i = 0; i < items.Count; i++)
                {
                    spawnSequence.Add(items[i].enemy);
                    spawnEntrances.Add(items[i].entrance);
                    scheduledSpawnTimes.Add(items[i].time);
                }

                return;
            }

            for (var i = 0; i < wave.entries.Length && spawnSequence.Count < wave.totalEnemyCount; i++)
            {
                var entry = wave.entries[i];
                if (entry.enemy == null || entry.count <= 0)
                {
                    continue;
                }

                var remaining = wave.totalEnemyCount - spawnSequence.Count;
                var count = Mathf.Min(entry.count, remaining);
                for (var j = 0; j < count; j++)
                {
                    spawnSequence.Add(entry.enemy);
                    spawnEntrances.Add(entry.entrance);
                }
            }
        }

        private enum HordeDrawMode
        {
            Normal,
            Slowed
        }

        public readonly struct HordePerformanceSnapshot
        {
            public readonly float SpawnMs;
            public readonly float SimMs;
            public readonly float BucketMs;
            public readonly float DrawMs;
            public readonly float StatusMs;
            public readonly float TierMs;
            public readonly float CombatMs;
            public readonly float MovementMs;
            public readonly float SegmentMs;
            public readonly float CrowdMs;
            public readonly float KnockbackMs;
            public readonly float SampleMs;
            public readonly int VisibleDrawn;
            public readonly int FullFidelity;
            public readonly int CheapFidelity;
            public readonly int NearCombat;
            public readonly uint OverflowCells;
            public readonly uint DroppedAgents;
            public readonly uint MaxCellOccupancy;
            public readonly uint OverlapPairs;
            public readonly float MaximumOverlapFraction;
            public readonly uint OrdinaryBackwardSteps;
            public readonly float MaximumOrdinaryBacktrack;
            public readonly float NormalizedNeighborSpacing;
            public readonly uint ActiveContactPairs;
            public readonly uint ShallowContactPairs;
            public readonly uint DeepOverlapPairs;
            public readonly uint PersistentDeepContactBodies;
            public readonly float DeepContactDurationSeconds;
            public readonly uint GridCapacityFailures;
            public readonly string ShaderName;

            public HordePerformanceSnapshot(
                float spawnMs,
                float simMs,
                float bucketMs,
                float drawMs,
                float statusMs,
                float tierMs,
                float combatMs,
                float movementMs,
                float segmentMs,
                float crowdMs,
                float knockbackMs,
                float sampleMs,
                int visibleDrawn,
                int fullFidelity,
                int cheapFidelity,
                int nearCombat,
                uint overflowCells,
                uint droppedAgents,
                uint maxCellOccupancy,
                uint overlapPairs,
                float maximumOverlapFraction,
                uint ordinaryBackwardSteps,
                float maximumOrdinaryBacktrack,
                float normalizedNeighborSpacing,
                uint activeContactPairs,
                uint shallowContactPairs,
                uint deepOverlapPairs,
                uint persistentDeepContactBodies,
                float deepContactDurationSeconds,
                uint gridCapacityFailures,
                string shaderName)
            {
                SpawnMs = spawnMs;
                SimMs = simMs;
                BucketMs = bucketMs;
                DrawMs = drawMs;
                StatusMs = statusMs;
                TierMs = tierMs;
                CombatMs = combatMs;
                MovementMs = movementMs;
                SegmentMs = segmentMs;
                CrowdMs = crowdMs;
                KnockbackMs = knockbackMs;
                SampleMs = sampleMs;
                VisibleDrawn = visibleDrawn;
                FullFidelity = fullFidelity;
                CheapFidelity = cheapFidelity;
                NearCombat = nearCombat;
                OverflowCells = overflowCells;
                DroppedAgents = droppedAgents;
                MaxCellOccupancy = maxCellOccupancy;
                OverlapPairs = overlapPairs;
                MaximumOverlapFraction = maximumOverlapFraction;
                OrdinaryBackwardSteps = ordinaryBackwardSteps;
                MaximumOrdinaryBacktrack = maximumOrdinaryBacktrack;
                NormalizedNeighborSpacing = normalizedNeighborSpacing;
                ActiveContactPairs = activeContactPairs;
                ShallowContactPairs = shallowContactPairs;
                DeepOverlapPairs = deepOverlapPairs;
                PersistentDeepContactBodies = persistentDeepContactBodies;
                DeepContactDurationSeconds = deepContactDurationSeconds;
                GridCapacityFailures = gridCapacityFailures;
                ShaderName = shaderName;
            }
        }
    }
}
