using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using TowerDefense.Data;
using TowerDefense.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace TowerDefense.Runtime
{
    /// <summary>
    /// GPU-authoritative horde movement and rendering. CPU receives a throttled shadow
    /// copy for gameplay queries; it never integrates movement while this backend is active.
    /// </summary>
    internal sealed class GpuHordeSimulation : IDisposable
    {
        internal const float ShockwavePropagationSpeed = 20f;
        private const int ThreadGroupSize = 64;
        private const int CellCapacity = 96;
        private const int MaxTargetQueries = 512;
        private const int MaxAreaCommands = 1024;
        private const int MaxProjectileCommands = 1024;
        private const int TrackedProjectileCapacity = 2048;
        private const int MaxDynamicTargets = 256;
        private const int DynamicTargetCellCapacity = 8;
        private const int MaxDynamicTargetCommands = MaxDynamicTargets * 2;
        private const int ExtraCombatEventCapacity = 1048576;
        private const float ReadbackInterval = 0.08f;
        public const int DiagnosticsCount = 19;
        private const int XpbdPairsPerBody = 48;
        private const int XpbdScanGroupSize = 256;
        // All grid-clearing kernels use 64-thread one-dimensional dispatches.
        private const int MaximumGridCells = 65535 * ThreadGroupSize;

        [Serializable, StructLayout(LayoutKind.Sequential)]
        internal struct AgentState
        {
            public Vector2 Position;
            public Vector2 Velocity;
            public Vector2 KnockbackVelocity;
            public float Scale;
            public float Tint;
            public uint Status;
            public float Padding;
            public float Health;
            public float Progress;
            public uint Flags;
            public float Padding2;
            public float SlowMultiplier;
            public float SlowTimer;
            public float BurnDamagePerSecond;
            public float BurnTimer;
            public float Mass;
            public float ShockwaveExposure;
            public Vector2 ShockwaveCenter;
            public float ShockwaveOutwardTimer;
            public float ShockwaveReturnTimer;
            public float MaxHealth;
            public float Armor;
            public float PhysicalResistance;
            public float FireResistance;
            public float SlowResistance;
            public float AttackDamage;
            public float AttackInterval;
            public float WallDamageMultiplier;
            public float AlliedDamageMultiplier;
            public float AttackTimer;
            public uint CombatFlags;
            public uint DefinitionIndex;
            // Resolved travel drives gait; a separate clock keeps braced bodies alive.
            public float AnimationDistance;
            public Vector2 Facing;
            public Vector2 StepStartPosition;
            public float LocomotionSpeed;
            public float PresentationTime;
            // Thrown by a blast (HordeSimulation.compute LaunchIntoAir).
            public float AirHeight;
            public float AirSpeed;
            public float LandingTimer;
            // Metres walked pressed to a road edge (HordeSimulation.compute IntegrateXpbdBody).
            public float EdgeWalk;
            // Prevents infinite stun-lock (HordeSimulation.compute).
            public float StunImmunityTimer;
            public float CurrentArmor;
            public float ArmorBreakTimer;
            public uint BurnSourceId;
            public float HealCooldownTimer;
            public float PoisonWeakness;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XpbdPair
        {
            public uint First;
            public uint Second;
            public float Lambda;
            public float Padding;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TargetQuery
        {
            public Vector2 Position;
            public float Range;
            public uint Mode;
            public uint CanHitFlying;
            public int ExcludedIndex;
            public Vector2 Padding;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TargetResult
        {
            public Vector2 Position;
            public Vector2 Velocity;
            public int Index;
            public float Score;
            public Vector2 SecondPosition;
            public Vector2 SecondVelocity;
            public int SecondIndex;
            public float SecondScore;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DamageCommand
        {
            public uint Index;
            public float Damage;
            public Vector2 Padding;
            public float Knockback;
            public float Lift;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HordeEvent
        {
            public uint Index;
            public uint Type;
            public float Value;
            public uint Generation;
            public int SourceIndex;
            public float Padding;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DynamicTargetState
        {
            public Vector2 Position;
            public float Health;
            public float MaxHealth;
            public float Radius;
            public Vector2 Axis;
            public float SegmentHalfLength;
            public float HalfDepth;
            public float BlockCapacity;
            public float Armor;
            public float PhysicalResistance;
            public float FireResistance;
            public float SlowResistance;
            public float ThornsDamage;
            public float ThornsFraction;
            public float SlowMultiplier;
            public float SlowTimer;
            public float BurnDamagePerSecond;
            public float BurnTimer;
            public uint Generation;
            public uint Status;
            public uint Kind;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DynamicTargetCommand
        {
            public uint Slot;
            public uint Generation;
            public uint Operation;
            public uint Kind;
            public Vector2 Position;
            public float Health;
            public float MaxHealth;
            public float Radius;
            public Vector2 Axis;
            public float SegmentHalfLength;
            public float HalfDepth;
            public float BlockCapacity;
            public float Armor;
            public float PhysicalResistance;
            public float FireResistance;
            public float SlowResistance;
            public float ThornsDamage;
            public float ThornsFraction;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct StatusCommand
        {
            public uint Index;
            public float SlowMultiplier;
            public float SlowDuration;
            public float BurnDamagePerSecond;
            public float BurnDuration;
            public uint MaxBurnStacks;
            public uint BurnApplications;
            public uint BurnSourceId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AreaEffectCommand
        {
            public Vector2 Center;
            public float Radius;
            public float Damage;
            public float Knockback;
            public uint MaxTargets;
            public float BurnDamagePerSecond;
            public float BurnDuration;
            public uint MaxBurnStacks;
            public float SlowMultiplier;
            public float SlowDuration;
            public float SlowCapacity;
            public float InnerRadius;
            public float Launch;
            public uint ReportId;
            public float MaxPushMass;
            public float Heal;
            public uint SkipAgent;
            // Zero, or the line bodies are thrown sideways off (see AxisThrowDirection).
            public Vector2 PushAxis;
            // Not zero: a bomb's wave ring (QueueBomb). Damage, push and death throw fall from full
            // at this distance from the centre to nothing at FalloffEnd (its reach), and each body
            // is hit once.
            public float FalloffStart;
            public float FalloffEnd;
            // Bit 0: the burn is poison, drawn green (the poison cloud, 2026-11-28).
            public uint MarkFlags;
            public uint BurnSourceId;
            public float PoisonWeakness;
        }

        private struct PendingBombWave
        {
            public Vector2 Center;
            public float CoreRadius;
            public float CurrentRadius;
            public float Reach;
            public float EdgeDamage;
            public float Knockback;
            public float Launch;
        }

        private struct PendingShockwave
        {
            public Vector2 Center;
            public float BaseRadius;
            public float CurrentRadius;
            public float MaximumRadius;
            public float Knockback;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProjectileCommand
        {
            public Vector2 Start;
            public Vector2 End;
            public float Radius;
            public float Damage;
            public float Knockback;
            public uint MaxHits;
            public uint CanHitFlying;
            public uint Mode;
            public float BurnDamagePerSecond;
            public float BurnDuration;
            public uint MaxBurnStacks;
            public uint ProjectileId;
            public uint ResetHitCount;
            public Vector2 Padding;
            // Bit 0: the burn it sets is poison (drawn green).
            public uint MarkFlags;
            public float ArmorDamageBonus;
            public uint BurnSourceId;
            public float PoisonSlowMultiplier;
            public float PoisonWeakness;
        }

        private readonly struct TargetQueryKey : IEquatable<TargetQueryKey>
        {
            private readonly int x;
            private readonly int y;
            private readonly int range;
            private readonly byte mode;
            private readonly byte canHitFlying;
            private readonly int excludedIndex;
            private readonly bool exact;

            public TargetQueryKey(Vector3 position, float queryRange, TowerTargetingMode targetingMode, bool hitsFlying, int excludedTarget, bool exact = false)
            {
                this.exact = exact;
                x = exact ? BitConverter.SingleToInt32Bits(position.x) : Mathf.RoundToInt(position.x * 4f);
                y = exact ? BitConverter.SingleToInt32Bits(position.z) : Mathf.RoundToInt(position.z * 4f);
                range = exact ? BitConverter.SingleToInt32Bits(queryRange) : Mathf.RoundToInt(queryRange * 4f);
                mode = (byte)targetingMode;
                canHitFlying = hitsFlying ? (byte)1 : (byte)0;
                excludedIndex = excludedTarget;
            }

            public bool Equals(TargetQueryKey other) =>
                x == other.x && y == other.y && range == other.range && mode == other.mode &&
                canHitFlying == other.canHitFlying && excludedIndex == other.excludedIndex && exact == other.exact;

            public override bool Equals(object obj) => obj is TargetQueryKey other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(x, y, range, mode, canHitFlying, excludedIndex, exact);
        }

        private readonly struct CachedTarget
        {
            public readonly int Index;
            public readonly int Frame;
            public readonly float UnscaledTime;
            public readonly Vector2 Position;
            public readonly Vector2 Velocity;
            public readonly int SecondIndex;
            public readonly Vector2 SecondPosition;
            public readonly Vector2 SecondVelocity;
            public readonly double TravelBudget;

            public CachedTarget(int index, int frame, float unscaledTime, Vector2 position, Vector2 velocity, int secondIndex, Vector2 secondPosition, Vector2 secondVelocity, double travelBudget)
            {
                Index = index;
                Frame = frame;
                UnscaledTime = unscaledTime;
                Position = position;
                Velocity = velocity;
                SecondIndex = secondIndex;
                SecondPosition = secondPosition;
                SecondVelocity = secondVelocity;
                TravelBudget = travelBudget;
            }
        }

        private readonly struct PendingTargetQuery
        {
            public readonly TargetQueryKey Key;
            public readonly TargetQuery Query;

            public PendingTargetQuery(TargetQueryKey key, TargetQuery query)
            {
                Key = key;
                Query = query;
            }
        }

        private readonly int capacity;
        private readonly int eventCapacity;
        private readonly int cellCount;
        private readonly ComputeShader compute;
        private readonly int clearKernel;
        private readonly int spawnKernel;
        private readonly GraphicsBuffer spawnStates;
        private readonly GraphicsBuffer spawnControls;
        private readonly int clearDiagnosticsKernel;
        private readonly int gridKernel;
        private readonly int simulateKernel;
        private bool stationaryArena;
        private float maximumDesiredSpeed = 0.25f;
        private float maximumMotionDistance;
        private double motionTravelBudget;
        private float MaximumPairDiameter => collisionDiameter * 1.55f;
        private const float FarLodVisibilityScale = 1f;
        // Above this height players can read the authored limb animation. Below it,
        // the compact LOD communicates only collective direction and travel. Measured on a 1080-pixel
        // screen whatever the window, so a small editor view shows the same model as full screen.
        // 48 (was 96, user 2026-11-18: from about 14 m the goblins looked low-detail): the full
        // model now shows up to about 23 m away. TEMPORARY, watch the frame rate of big hordes.
        private const float SimplifiedGoblinLodMaxHeightPixels = 48f;
        // Below this (same measure as above) the tiny level is drawn (optimization, 2026-11-16: at
        // 100 m the far level's vertices took most of the frame). 20 (was 48): beyond about 56 m.
        private const float TinyGoblinLodMaxHeightPixels = 20f;
        private const float LodReferenceScreenPixels = 1080f;
        // Small hordes (levels 1 to about 4, 2026-11-22: 200 to 400 enemies) always draw the full
        // model, from any height: the player asked for good-looking enemies while there are few of
        // them. The cheaper levels come back for the big hordes (about 1000 and more).
        // 900 (user, 2026-11-27: level 2's 753 enemies dropped to the cheap levels and looked bad;
        // was 600). TEMPORARY, watch the frame rate.
        private const int FullModelOnlyMaxAgents = 1100; // 1100 for level 2's 1063 (2026-11-27)
        private bool FullModelOnly => capacity <= FullModelOnlyMaxAgents;
        // For side-by-side clips only: draw without the tiny level (GoblinShowcaseCaptureTests, HORDE_NO_TINY).
        internal static bool TinyLevelOffForTests;
        private const float GoblinOutlineMetres = 0.022f;
        // Full width from this many metres from the camera out, thinner closer in (HordeIndirect
        // OutlineWidthAt).
        private const float OutlineFullAt = 6f;
        // How long the brute's wind-up takes before its blow lands, and the rest after it (both
        // inside one attack interval, 0.9 s).
        // How much nearer the camera the brute's club is drawn, metres (visual only).
        private const float BruteHeldDepthPull = 0.6f;
        // Slow and clumsy (user, 2026-11-16: the blows came too sharply, one straight after
        // another): the blow held 0.5 s, then it stands 0.4 s, then a 0.9 s wind-up (interval 1.8 s).
        private const float BruteWindUpSeconds = 0.9f;
        private const float BruteAfterBlowSeconds = 0.5f;
        // The horde scale the brute model was built at (build_brute.py HORDE_SCALE, the brute's visualScale).
        private const float BruteBaseScale = 0.4875f;
        // Where a brute's war paint goes (HordeGoblinLooks.cginc _PaintBands): its head is the top
        // sixth of it, the cheeks just under the eyes.
        private static readonly Vector4 BrutePaintBands = new(0.93f, 0.87f, 0.92f, 0f);
        private readonly int targetQueryKernel;
        private readonly int damageKernel;
        private readonly int statusKernel;
        private readonly int areaEffectKernel;
        private readonly int unlimitedAreaEffectsKernel;
        private readonly int clearVisibilityKernel;
        private readonly int cullVisibleKernel;
        private readonly int collectShamanSnapshotsKernel;
        private readonly int finalizeActiveKernel;
        private readonly int applyDynamicTargetCommandsKernel;
        private readonly int clearDynamicTargetGridKernel;
        private readonly int buildDynamicTargetGridKernel;
        private readonly int resolveDynamicTargetDamageKernel;
        private readonly int projectileKernel;
        private readonly int clearXpbdGridKernel;
        private readonly int countXpbdGridKernel;
        private readonly int scanXpbdGridBlocksKernel;
        private readonly int scanXpbdGridBlockTotalsKernel;
        private readonly int addXpbdGridBlockOffsetsKernel;
        private readonly int finalizeXpbdGridKernel;
        private readonly int scatterXpbdGridKernel;
        private readonly int clearXpbdPairsKernel;
        private readonly int buildXpbdPairsKernel;
        private readonly int finalizeXpbdPairDispatchKernel;
        private readonly int clearXpbdCorrectionsKernel;
        private readonly int solveXpbdPairsKernel;
        private readonly int applyXpbdCorrectionsKernel;
        private readonly int prepareXpbdBodiesKernel;
        private readonly int measureXpbdGridDiagnosticsKernel;
        private readonly int measureXpbdPairDiagnosticsKernel;
        private readonly int measureXpbdBodyDiagnosticsKernel;
        private readonly int finalizeXpbdPersistentContactsKernel;
        private readonly GraphicsBuffer stateA;
        private readonly GraphicsBuffer stateB;
        private readonly GraphicsBuffer spatialStates;
        private readonly GraphicsBuffer controls;
        private readonly GraphicsBuffer impulses;
        private readonly GraphicsBuffer flowVectors;
        private readonly GraphicsBuffer flowData;
        private readonly GraphicsBuffer cellCounts;
        private readonly GraphicsBuffer cellAgents;
        private readonly GraphicsBuffer indirectArgs;
        private readonly GraphicsBuffer diagnostics;
        private readonly GraphicsBuffer targetQueries;
        private readonly GraphicsBuffer targetResults;
        private readonly GraphicsBuffer damageCommands;
        private readonly GraphicsBuffer statusCommands;
        private readonly GraphicsBuffer areaEffectCommands;
        private readonly GraphicsBuffer projectileCommands;
        private readonly GraphicsBuffer projectileHitCounts;
        private readonly GraphicsBuffer agentLastProjectileIds;
        private readonly GraphicsBuffer hordeEvents;
        private readonly GraphicsBuffer eventCount;
        private readonly GraphicsBuffer dynamicTargets;
        private readonly GraphicsBuffer dynamicTargetCommands;
        private readonly GraphicsBuffer dynamicTargetCellCounts;
        private readonly GraphicsBuffer dynamicTargetCellIndices;
        private readonly GraphicsBuffer dynamicTargetActiveIndices;
        private readonly GraphicsBuffer dynamicTargetActiveCount;
        private readonly GraphicsBuffer dynamicTargetBlockedMass;
        private readonly GraphicsBuffer dynamicTargetDamage;
        private readonly GraphicsBuffer dynamicTargetLastAttacker;
        private readonly GraphicsBuffer visibleIndices;
        private readonly GraphicsBuffer lodIndirectArgs;
        private readonly GraphicsBuffer variantIndirectArgs;
        private readonly GraphicsBuffer variantLodIndirectArgs;
        // The third, tiny level of detail, goblins then brutes (optimization, 2026-11-16).
        private readonly GraphicsBuffer tinyIndirectArgs;
        private readonly GraphicsBuffer variantTinyIndirectArgs;
        private readonly GraphicsBuffer activeIndices;
        private readonly GraphicsBuffer activeDispatchArgs;
        private readonly GraphicsBuffer xpbdCellCounts;
        private readonly GraphicsBuffer xpbdCellOffsets;
        private readonly GraphicsBuffer xpbdCellCursors;
        private readonly GraphicsBuffer xpbdCellAgents;
        private readonly GraphicsBuffer xpbdBlockSums;
        private readonly GraphicsBuffer xpbdBlockOffsets;
        private readonly GraphicsBuffer xpbdPairs;
        private readonly GraphicsBuffer xpbdPairCount;
        private readonly GraphicsBuffer xpbdPairDispatchArgs;
        private readonly GraphicsBuffer auxiliary;
        private readonly GraphicsBuffer corpseArgs;
        // Corpse culling (optimization, 2026-11-16): the slots on screen, far model then tiny, and
        // the tiny model's draw arguments; null without the goblin model (every slot is drawn).
        private readonly GraphicsBuffer corpseVisible;
        private readonly GraphicsBuffer corpseTinyArgs;
        private readonly Mesh corpseTinyMesh;
        private readonly MaterialPropertyBlock corpseFarProperties = new();
        private readonly MaterialPropertyBlock corpseTinyProperties = new();
        // Fresh bodies near the camera keep the full model, then crossfade to the low one (user,
        // 2026-11-23; HordeSimulation.compute CORPSE_NEAR_HOLD): their list follows the tiny one.
        private readonly GraphicsBuffer corpseNearArgs;
        private readonly Mesh corpseNearMesh;
        private readonly MaterialPropertyBlock corpseNearProperties = new();
        // The brutes' ring culled the same way: far list then near list.
        private readonly GraphicsBuffer bruteCorpseVisible;
        private readonly GraphicsBuffer bruteCorpseNearArgs;
        private readonly Mesh bruteCorpseNearMesh;
        private readonly MaterialPropertyBlock bruteCorpseFarProperties = new();
        private readonly MaterialPropertyBlock bruteCorpseNearProperties = new();
        private readonly int clearCorpseVisibilityKernel;
        private readonly int cullCorpsesKernel;
        private readonly int cullBruteCorpsesKernel;
        private readonly Material corpseMaterial;
        private readonly Material bruteCorpseMaterial;
        private readonly Mesh bruteCorpseMesh;
        private readonly GraphicsBuffer bruteCorpseArgs;
        private readonly bool hasBruteModel;
        // Dust thrown bodies raise as they leave the ground and land (HordeDust.shader): DustPuffs
        // quads a corpse record, drawn as many times as there are corpses.
        private const int DustPuffs = 7;
        private readonly GraphicsBuffer dustArgs;
        private readonly Material dustMaterial;
        private readonly Mesh dustMesh;
        // Stars over stunned goblins (HordeStatusMark.shader): one small ring per horde slot.
        private readonly GraphicsBuffer stunMarkArgs;
        private readonly Material stunMarkMaterial;
        private readonly Mesh stunMarkMesh;
        // Shadows of goblins thrown into the air (HordeAirShadow.shader).
        private readonly Material airShadowMaterial;
        private Mesh corpseMesh;
        // Seconds of simulation since this horde began; corpses play their fall on this clock,
        // so they freeze while the game is paused. Starts above 0 because 0 marks an empty slot.
        private float corpseClock = 1f;
        // The stunned-goblin counter the last step wrote (0 to 2); its count is complete when drawn.
        private int stunCountSlot;
        private readonly uint[] corpseDrawArgs = new uint[5];
        private readonly GraphicsBuffer xpbdCorrectionX;
        // What the pair solve needs of each body, packed once a tick (PrepareXpbdBodies).
        private readonly GraphicsBuffer xpbdBodyA;
        private readonly GraphicsBuffer xpbdBodyB;
        private readonly GraphicsBuffer xpbdBodyC;
        private readonly GraphicsBuffer xpbdCorrectionY;
        private readonly GraphicsBuffer xpbdCorrectionCounts;
        private readonly GraphicsBuffer xpbdWallLambdas;
        private readonly GraphicsBuffer xpbdGridFailures;
        private readonly GraphicsBuffer xpbdDeepContactMarked;
        private readonly GraphicsBuffer xpbdDeepContactTicks;
        private readonly int xpbdPairCapacity;
        private readonly int xpbdBlockCount;
        private readonly Material material;
        private readonly MaterialPropertyBlock properties = new();
        private readonly MaterialPropertyBlock lodProperties = new();
        private readonly MaterialPropertyBlock variantProperties = new();
        private readonly MaterialPropertyBlock variantLodProperties = new();
        private readonly MaterialPropertyBlock tinyProperties = new();
        private readonly MaterialPropertyBlock variantTinyProperties = new();
        private readonly Mesh tinyRenderMesh;
        private readonly Mesh variantTinyRenderMesh;
        // The tiny goblins' and brutes' shadows, from the fourth level (GoblinModel.Shadow). Their
        // draw arguments follow the tiny ones in the same buffers (from TinyShadowArgsOffset), the
        // visible count written to both by CullVisible.
        private readonly Mesh tinyShadowMesh;
        private readonly Mesh variantTinyShadowMesh;
        private const int TinyShadowArgsOffset = 5 * sizeof(uint);
        private readonly MaterialPropertyBlock tinyShadowProperties = new();
        private readonly MaterialPropertyBlock variantTinyShadowProperties = new();
        private readonly Mesh lowDetailMesh;
        private readonly bool hasGoblinModel;
        private readonly Mesh stableRenderMesh;
        private readonly Mesh variantRenderMesh;
        private readonly Mesh variantLodRenderMesh;
        private readonly Bounds drawBounds;
        private readonly uint[] drawArgs = new uint[5];
        private readonly uint[] lodDrawArgs = new uint[5];
        private readonly uint[] variantDrawArgs = new uint[5];
        private readonly uint[] variantLodDrawArgs = new uint[5];
        private readonly uint[] tinyDrawArgs = new uint[10];
        private readonly uint[] variantTinyDrawArgs = new uint[10];
        private readonly AgentState[] singleStateUpload = new AgentState[1];
        private readonly Vector4[] singleControlUpload = new Vector4[1];
        private readonly List<PendingTargetQuery> pendingTargetQueries = new(MaxTargetQueries);
        private readonly HashSet<TargetQueryKey> queuedTargetKeys = new();
        private readonly Dictionary<TargetQueryKey, CachedTarget> cachedTargets = new();
        private readonly TargetQuery[] targetQueryUpload = new TargetQuery[MaxTargetQueries];
        private readonly TargetQueryKey[] inFlightTargetKeys = new TargetQueryKey[MaxTargetQueries];
        private readonly TargetResult[] targetResultSyncBuffer = new TargetResult[MaxTargetQueries];
        private readonly TargetResult[] singleTargetResultSync = new TargetResult[1];
        private readonly uint[] eventCountSyncBuffer = new uint[1];
        private HordeEvent[] eventDataSyncBuffer = new HordeEvent[1024];
        private readonly Dictionary<int, float> queuedDamage = new();
        // Where each queued blow came from (x, z), so a kill falls away from it.
        private readonly Dictionary<int, Vector2> queuedDamageFrom = new();
        // Optional per-target (knockback, lift) impulse for DamageCommand (e.g. Caveman/Chief strikes).
        private readonly Dictionary<int, Vector2> queuedDamageImpulse = new();
        // HordeSimulation.compute NO_HIT_SOURCE: a blow from nowhere in particular.
        private static readonly Vector2 NoHitSource = new(1e9f, 1e9f);
        private readonly Dictionary<int, StatusCommand> queuedStatus = new();
        private readonly DamageCommand[] damageUpload;
        private readonly StatusCommand[] statusUpload;
        private readonly List<AreaEffectCommand> queuedAreaEffects = new(MaxAreaCommands);
        private readonly List<PendingShockwave> pendingShockwaves = new(32);
        private readonly List<PendingBombWave> pendingBombWaves = new(16);
        // How fast a bomb's wave spreads out from its core. TEMPORARY (user, 2026-11-14).
        internal const float BombWaveSpeed = 25f;
        private readonly AreaEffectCommand[] areaEffectUpload = new AreaEffectCommand[MaxAreaCommands];
        private readonly List<ProjectileCommand> queuedProjectiles = new(MaxProjectileCommands);
        private readonly ProjectileCommand[] projectileUpload = new ProjectileCommand[MaxProjectileCommands];
        private readonly Queue<HordeEvent> receivedEvents = new();
        private readonly Dictionary<ICombatTarget, int> dynamicTargetSlots = new();
        private readonly ICombatTarget[] dynamicTargetOwners = new ICombatTarget[MaxDynamicTargets];
        private readonly uint[] dynamicTargetGenerations = new uint[MaxDynamicTargets];
        private readonly Queue<int> freeDynamicTargetSlots = new();
        private readonly List<ICombatTarget> staleDynamicTargets = new(MaxDynamicTargets);
        private readonly HashSet<ICombatTarget> seenDynamicTargets = new();
        private readonly DynamicTargetCommand[] dynamicTargetCommandUpload = new DynamicTargetCommand[MaxDynamicTargetCommands];
        private int dynamicTargetCommandCount;
        private readonly Vector2 gridCenter;
        private readonly float gridDiagonal;
        private readonly float gridCellSize;
        private readonly int gridWidth;
        private readonly int gridHeight;
        private float collisionDiameter;
        private bool xpbdUsesPerBodyRadius;
        private GraphicsBuffer readStates;
        private GraphicsBuffer writeStates;
        private bool disposed;
        private bool diagnosticsReadbackPending;
        private bool targetReadbackPending;
        private bool eventCountReadbackPending;
        private bool eventDataReadbackPending;
        private const int ShamanSnapshotCapacity = 256;
        private readonly GraphicsBuffer shamanSnapshots;
        private readonly GraphicsBuffer shamanSnapshotCount;
        private readonly bool shamanVisualEnabled;
        private readonly ShamanSnapshot[] latestShamanSnapshots = new ShamanSnapshot[ShamanSnapshotCapacity];
        private int latestShamanSnapshotCount;
        private bool shamanCountReadbackPending;
        private bool shamanDataReadbackPending;

        [StructLayout(LayoutKind.Sequential)]
        public struct ShamanSnapshot
        {
            public uint AgentIndex;
            public Vector2 Position;
            public Vector2 Facing;
            public float AirHeight;
            public float LocomotionSpeed;
            public float HealCastTimer;
            public uint StatusFlags;
            public Vector2 Velocity;
            public float Scale;
        }

        public bool HasShamanVisual => shamanVisualEnabled;

        public int CopyShamanSnapshots(ShamanSnapshot[] destination)
        {
            if (destination == null || latestShamanSnapshotCount <= 0)
            {
                return 0;
            }
            var count = Math.Min(latestShamanSnapshotCount, destination.Length);
            Array.Copy(latestShamanSnapshots, destination, count);
            return count;
        }
        private uint processedEventCount;
        private float nextDiagnosticsReadbackTime;
        private int activeHighWaterMark;
        private float presentationAlpha = 1f;
        private float lastSimulationDelta;
        private uint simulationFrameIndex;
        private uint nextProjectileId = 1u;
        private bool centerSeekingArena;
        private float movementSpeedMultiplier = 1f;
        private CrowdSolverProfile solverProfile;
        private double simulationSeconds;
        private double lastDiagnosticsSimulationSeconds;

        public uint OverflowCellCount { get; private set; }
        public uint DroppedAgentCount { get; private set; }
        public uint MaximumCellOccupancy { get; private set; }
        public uint GpuActiveCount { get; private set; }
        public uint VisibleAgentCount { get; private set; }
        public uint OverlapPairCount { get; private set; }
        public float MaximumOverlapFraction { get; private set; }
        public uint OrdinaryBackwardStepCount { get; private set; }
        public float MaximumOrdinaryBacktrack { get; private set; }
        public float NormalizedNeighborSpacing { get; private set; }
        public uint ActiveContactPairCount { get; private set; }
        public uint ShallowContactPairCount { get; private set; }
        public uint DeepOverlapPairCount { get; private set; }
        public uint PersistentDeepContactBodyCount { get; private set; }
        public uint DeepDiskContactPairCount { get; private set; }
        public uint DeepBlockerContactCount { get; private set; }
        public uint DeepWallContactCount { get; private set; }
        public float DeepContactDurationSeconds { get; private set; }
        public uint GridCapacityFailureCount { get; private set; }
        public CrowdSolverDiagnostics SolverDiagnostics => new(
            ShallowContactPairCount,
            DeepOverlapPairCount,
            PersistentDeepContactBodyCount,
            MaximumOverlapFraction,
            DeepContactDurationSeconds,
            ActiveContactPairCount,
            MaximumCellOccupancy,
            GridCapacityFailureCount,
            DeepDiskContactPairCount,
            DeepBlockerContactCount,
            DeepWallContactCount);
        internal float FixedStep => solverProfile != null ? solverProfile.FixedStep : 1f / 60f;
        internal bool SupportsXpbdGrid => cellCount <= MaximumGridCells;
        internal int LastContactIterationCount { get; private set; }
        public void SetMovementSpeedMultiplier(float multiplier)
        {
            movementSpeedMultiplier = Mathf.Max(0f, multiplier);
        }

        /// <summary>
        /// The factor that makes a lone body's steady walking speed equal its authored speed: each
        /// tick moves the velocity a share a of the way to the desired one and then damps it by
        /// 1 + k dt, so it settles at a / (a + k dt) of the desired speed.
        /// </summary>
        public float FullSpeedFactor
        {
            get
            {
                var profile = solverProfile != null ? solverProfile : CrowdSolverProfile.Default;
                var step = profile.FixedStep;
                var share = 1f - Mathf.Exp(-Mathf.Max(0.1f, profile.propulsionAcceleration) * step);
                return (share + Mathf.Max(0.01f, profile.velocityDamping) * step) / share;
            }
        }

        /// <summary>
        /// Edge walking: a body pressed to a road edge keeps to it for <paramref name="metres"/>
        /// and then steers back until it is <paramref name="centreDistance"/> from the edge. 0 is off.
        /// </summary>
        public void SetEdgeWalk(float metres, float centreDistance)
        {
            compute.SetFloat("_EdgeWalkBeforeCentre", Mathf.Max(0f, metres));
            compute.SetFloat("_EdgeCentreDistance", Mathf.Max(0f, centreDistance));
        }

        /// <summary>Applies the one fixed-step crowd contract used by every level.</summary>
        public void SetCrowdSolverProfile(CrowdSolverProfile profile)
        {
            solverProfile = profile != null ? profile : CrowdSolverProfile.Default;
            compute.SetFloat("_XpbdContactCompliance", Mathf.Max(0f, solverProfile.contactCompliance));
            compute.SetFloat("_XpbdWallCompliance", Mathf.Max(0f, solverProfile.wallCompliance));
            compute.SetFloat("_XpbdMaximumSpeed", Mathf.Max(0.1f, solverProfile.maximumSpeed));
            compute.SetFloat("_XpbdMaximumTravel", Mathf.Max(0.005f, solverProfile.maximumTravelPerTick));
            compute.SetFloat("_XpbdBodyRadiusPerVisualScale", Mathf.Clamp(solverProfile.bodyRadiusPerVisualScale, 0.1f, 1f));
            compute.SetFloat("_FlowAcceleration", Mathf.Max(0.1f, solverProfile.propulsionAcceleration));
            compute.SetFloat("_VelocityDamping", Mathf.Max(0.01f, solverProfile.velocityDamping));
            compute.SetFloat("_KnockbackDamping", KnockbackDamping);
            compute.SetFloat("_ImpulseTransfer", ImpulseTransfer);
        }

        /// <summary>Decay rate (1/s) of the single knockback channel.</summary>
        public const float KnockbackDamping = 1.8f;

        /// <summary>Neighbour impulse exchange; 0 keeps knockback body-local until the pair pass uses it.</summary>
        public const float ImpulseTransfer = 0f;

        /// <summary>Ring-buffer size of the GPU corpse layer.</summary>
        public const int CorpseCapacity = 16384;
        /// <summary>CombatFlags bit of a body drawn with the brute model (HordeSimulation.compute
        /// CullVisible and RecordCorpse).</summary>
        internal const uint BruteBodyFlag = 16u;
        /// <summary>CombatFlags bit of a Shaman healer/ranged support enemy.</summary>
        internal const uint ShamanFlag = 32u;
        /// <summary>CombatFlags bits 16-23: a brute's splash damage in tenths (0 = 40% of the blow).</summary>
        internal const int SplashDamageShift = 16;

        internal static uint SplashDamageBits(EnemyDefinition definition)
        {
            if (definition == null || definition.splashDamage <= 0f)
            {
                return 0u;
            }

            return (uint)Mathf.Clamp(Mathf.RoundToInt(definition.splashDamage * 10f), 1, 255) << SplashDamageShift;
        }
        /// <summary>The brutes' own corpse ring: few of them die, and their corpses use their model.</summary>
        public const int BruteCorpseCapacity = 256;

        /// <summary>How many times longer a brute's fall takes than a goblin's (0.3 to 0.85 s; user 2026-11-23: faster, with weight). TEMPORARY.</summary>
        internal const float BruteFallSlow = 1.3f;

        /// <summary>Values per corpse slot; must match CORPSE_STRIDE in HordeSimulation.compute.</summary>
        public const int CorpseStride = 14;

        /// <summary>At most this many stunned goblins show stars; must match MAX_STUN_STARS.</summary>
        public const int MaxStunStars = 64;

        /// <summary>
        /// Advances one exact simulation tick. Tests use this instead of a render
        /// cadence so scheduling cannot alter contact behavior.
        /// </summary>
        internal void DispatchFixedTick(
            Vector4[] controlData,
            Vector2[] impulseData,
            bool requestReadback = true,
            bool updatePresentation = true,
            bool updateVisibility = true)
        {
            Dispatch(FixedStep, controlData, impulseData, requestReadback, 1f, updatePresentation, updateVisibility);
        }

        private GpuHordeSimulation(int agentCapacity, HordeFlowField field, Mesh mesh)
        {
            capacity = agentCapacity;
            eventCapacity = capacity + ExtraCombatEventCapacity;
            cellCount = field.Width * field.Height;
            if (cellCount > MaximumGridCells)
            {
                throw new InvalidOperationException(
                    $"XPBD compact grid has {cellCount} cells; one-dimensional dispatch supports at most " +
                    $"{MaximumGridCells}. Refusing to fall back to an incomplete solver.");
            }
            gridCellSize = field.CellSize;
            gridWidth = field.Width;
            gridHeight = field.Height;
            var sourceCompute = Resources.Load<ComputeShader>("HordeSimulation");
            var shader = Resources.Load<Shader>("HordeIndirect");
            if (sourceCompute == null || shader == null)
            {
                throw new InvalidOperationException("GPU horde resources were not found.");
            }

            compute = UnityEngine.Object.Instantiate(sourceCompute);
            material = new Material(shader) { enableInstancing = true };
            var airShadowShader = Resources.Load<Shader>("HordeAirShadow");
            if (airShadowShader != null)
            {
                airShadowMaterial = new Material(airShadowShader) { enableInstancing = true };
            }

            lowDetailMesh = EnemyManager.GetLowEnemyMesh();
            stableRenderMesh = lowDetailMesh;
            // The Meshy goblin with its baked walk, when its local files are there (user, 2026-11-13).
            hasGoblinModel = GoblinModel.TryGet(out var goblin);
            if (hasGoblinModel)
            {
                stableRenderMesh = goblin.Near.Mesh;
                lowDetailMesh = goblin.Far.Mesh;
                tinyRenderMesh = goblin.Tiny.Mesh;
                tinyShadowMesh = goblin.Shadow.Mesh;
            }
            // The Orc Brute's own model (user, 2026-11-14), drawn in the second pair of lists.
            GoblinModel brute = null;
            hasBruteModel = hasGoblinModel && GoblinModel.TryGetBrute(out brute);
            if (hasBruteModel)
            {
                variantRenderMesh = brute.Near.Mesh;
                variantLodRenderMesh = brute.Far.Mesh;
                variantTinyRenderMesh = brute.Tiny.Mesh;
                variantTinyShadowMesh = brute.Shadow.Mesh;
            }
            // Greybox placeholders: the horde reads as one neutral value; slow,
            // rare and speed bands differ only in brightness.
            material.SetColor("_BaseColor", PlaceholderPalette.Enemy);
            material.SetColor("_SlowColor", PlaceholderPalette.Grey(0.80f));
            material.SetColor("_RareColor", PlaceholderPalette.Accent);
            material.SetColor("_SpeedColor0", PlaceholderPalette.Grey(0.30f));
            material.SetColor("_SpeedColor1", PlaceholderPalette.Grey(0.42f));
            material.SetColor("_SpeedColor2", PlaceholderPalette.Grey(0.55f));
            material.SetColor("_SpeedColor3", PlaceholderPalette.Grey(0.68f));
            material.SetFloat("_UseSpeedColors", 0f);
            properties.SetFloat("_LightingVariation", 1f);
            lodProperties.SetFloat("_LightingVariation", 1f);
            variantProperties.SetFloat("_LightingVariation", 1f);
            variantLodProperties.SetFloat("_LightingVariation", 1f);
            tinyProperties.SetFloat("_LightingVariation", 1f);
            tinyShadowProperties.SetFloat("_LightingVariation", 1f);
            variantTinyProperties.SetFloat("_LightingVariation", 1f);
            variantTinyShadowProperties.SetFloat("_LightingVariation", 1f);
            properties.SetFloat("_VisualScaleMultiplier", 1f);
            // The low-poly model takes fewer pixels at distance. A modest visual
            // compensation preserves a readable crowd without increasing physics
            // radii or rendering the full mesh for every distant agent.
            lodProperties.SetFloat("_VisualScaleMultiplier", FarLodVisibilityScale);
            variantProperties.SetFloat("_VisualScaleMultiplier", 1f);
            variantLodProperties.SetFloat("_VisualScaleMultiplier", 1f);
            tinyProperties.SetFloat("_VisualScaleMultiplier", FarLodVisibilityScale);
            tinyShadowProperties.SetFloat("_VisualScaleMultiplier", FarLodVisibilityScale);
            variantTinyProperties.SetFloat("_VisualScaleMultiplier", 1f);
            variantTinyShadowProperties.SetFloat("_VisualScaleMultiplier", 1f);
            if (hasGoblinModel)
            {
                material.SetFloat("_ModelEnabled", 1f);
                material.SetTexture("_MainTex", goblin.Texture);
                // The model is its own silhouette; the placeholder spheres were widened to fill gaps.
                material.SetFloat("_PackingScale", 1f);
                material.SetFloat("_WalkPoses", GoblinModel.WalkPoses);
                material.SetFloat("_StrideMetres", goblin.StrideMetres);
                // Hoods, skull caps, mantles and war paint (HordeGoblinLooks.cginc), goblins only.
                material.SetFloat("_GoblinLooks", 1f);
                // The outline stays a thin edge up close (HordeIndirect OutlineWidthAt).
                material.SetFloat("_OutlineFullAt", OutlineFullAt);
                material.SetFloat("_GoblinHeight", goblin.Near.Mesh.bounds.max.y);
                // A dark edge round each near goblin; the far level of detail goes without.
                properties.SetFloat("_OutlineWidth", GoblinOutlineMetres);
                variantProperties.SetFloat("_OutlineWidth", GoblinOutlineMetres);
                lodProperties.SetFloat("_OutlineWidth", 0f);
                variantLodProperties.SetFloat("_OutlineWidth", 0f);
                tinyProperties.SetFloat("_OutlineWidth", 0f);
                tinyShadowProperties.SetFloat("_OutlineWidth", 0f);
                variantTinyProperties.SetFloat("_OutlineWidth", 0f);
                variantTinyShadowProperties.SetFloat("_OutlineWidth", 0f);
                if (airShadowMaterial != null)
                {
                    airShadowMaterial.SetFloat("_ModelEnabled", 1f);
                    airShadowMaterial.SetFloat("_PackingScale", 1f);
                    airShadowMaterial.SetFloat("_WalkPoses", GoblinModel.WalkPoses);
                    airShadowMaterial.SetFloat("_StrideMetres", goblin.StrideMetres);
                    airShadowMaterial.SetFloat("_GoblinLooks", 1f);
                }
                properties.SetTexture("_PoseTex", goblin.Near.Poses);
                lodProperties.SetTexture("_PoseTex", goblin.Far.Poses);
                variantProperties.SetTexture("_PoseTex", goblin.Near.Poses);
                variantLodProperties.SetTexture("_PoseTex", goblin.Far.Poses);
                tinyProperties.SetTexture("_PoseTex", goblin.Tiny.Poses);
                tinyShadowProperties.SetTexture("_PoseTex", goblin.Shadow.Poses);
                variantTinyProperties.SetTexture("_PoseTex", goblin.Tiny.Poses);
                variantTinyShadowProperties.SetTexture("_PoseTex", goblin.Shadow.Poses);
            }
            if (hasBruteModel)
            {
                foreach (var block in new[] { variantProperties, variantLodProperties, variantTinyProperties })
                {
                    block.SetTexture("_MainTex", brute.Texture);
                    block.SetFloat("_StrideMetres", brute.StrideMetres);
                    block.SetFloat("_ModelBaseScale", BruteBaseScale);
                    // Always its club (user, 2026-11-15: many kinds made a crowd harder to read);
                    // its hair and faint paint differ a little, as the goblins'.
                    block.SetFloat("_HeldFixed", 1f);
                    // Its club drawn this much nearer the camera, over the goblins round it instead
                    // of through them (user, 2026-11-15). HordeIndirect.shader _HeldDepthPull.
                    block.SetFloat("_HeldDepthPull", BruteHeldDepthPull);
                    block.SetFloat("_GoblinLooks", 1f);
                    block.SetFloat("_GoblinHeight", brute.Near.Mesh.bounds.max.y);
                    block.SetVector("_PaintBands", BrutePaintBands);
                    // The blow's own rows follow the walk, still, raised, struck and the four dead
                    // poses with their normals; the last three are the blow landing, held and coming
                    // back (build_brute.py).
                    block.SetFloat("_WalkPoses", brute.WalkPoseCount);
                    var blowRow = brute.WalkPoseCount + 11;
                    // Several blows, each the same number of rows, one after another (w how many).
                    var blowRows = (Mathf.Min(brute.Near.PoseCount, brute.Far.PoseCount) - blowRow) / brute.BlowCount;
                    block.SetVector("_AttackRows", blowRows > 3 ? new Vector4(blowRow, blowRows, blowRows - 3, brute.BlowCount) : Vector4.zero);
                    block.SetVector("_AttackTimes", new Vector4(BruteWindUpSeconds, BruteAfterBlowSeconds, 0f, 0f));
                }
                variantProperties.SetTexture("_PoseTex", brute.Near.Poses);
                variantLodProperties.SetTexture("_PoseTex", brute.Far.Poses);
                variantLodProperties.SetFloat("_VisualScaleMultiplier", FarLodVisibilityScale);
                variantTinyProperties.SetTexture("_PoseTex", brute.Tiny.Poses);
                variantTinyShadowProperties.SetTexture("_PoseTex", brute.Shadow.Poses);
                variantTinyProperties.SetFloat("_VisualScaleMultiplier", FarLodVisibilityScale);
                variantTinyShadowProperties.SetFloat("_VisualScaleMultiplier", FarLodVisibilityScale);
            }
            clearKernel = compute.FindKernel("ClearGrid");
            spawnKernel = compute.FindKernel("ApplySpawns");
            spawnStates = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, Marshal.SizeOf<AgentState>());
            spawnControls = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(float) * 4);
            clearDiagnosticsKernel = compute.FindKernel("ClearDiagnostics");
            gridKernel = compute.FindKernel("BuildGrid");
            simulateKernel = compute.FindKernel("Simulate");
            targetQueryKernel = compute.FindKernel("QueryTargets");
            damageKernel = compute.FindKernel("ApplyDamageCommands");
            statusKernel = compute.FindKernel("ApplyStatusCommands");
            areaEffectKernel = compute.FindKernel("ApplyAreaEffect");
            unlimitedAreaEffectsKernel = compute.FindKernel("ApplyUnlimitedAreaEffects");
            clearVisibilityKernel = compute.FindKernel("ClearVisibility");
            cullVisibleKernel = compute.FindKernel("CullVisible");
            collectShamanSnapshotsKernel = compute.FindKernel("CollectShamanSnapshots");
            clearCorpseVisibilityKernel = compute.FindKernel("ClearCorpseVisibility");
            cullCorpsesKernel = compute.FindKernel("CullCorpses");
            cullBruteCorpsesKernel = compute.FindKernel("CullBruteCorpses");
            finalizeActiveKernel = compute.FindKernel("FinalizeActiveDispatch");
            applyDynamicTargetCommandsKernel = compute.FindKernel("ApplyDynamicTargetCommands");
            clearDynamicTargetGridKernel = compute.FindKernel("ClearDynamicTargetGrid");
            buildDynamicTargetGridKernel = compute.FindKernel("BuildDynamicTargetGrid");
            resolveDynamicTargetDamageKernel = compute.FindKernel("ResolveDynamicTargetDamage");
            projectileKernel = compute.FindKernel("ApplyProjectile");
            clearXpbdGridKernel = compute.FindKernel("ClearXpbdGrid");
            countXpbdGridKernel = compute.FindKernel("CountXpbdGrid");
            scanXpbdGridBlocksKernel = compute.FindKernel("ScanXpbdGridBlocks");
            scanXpbdGridBlockTotalsKernel = compute.FindKernel("ScanXpbdGridBlockTotals");
            addXpbdGridBlockOffsetsKernel = compute.FindKernel("AddXpbdGridBlockOffsets");
            finalizeXpbdGridKernel = compute.FindKernel("FinalizeXpbdGrid");
            scatterXpbdGridKernel = compute.FindKernel("ScatterXpbdGrid");
            clearXpbdPairsKernel = compute.FindKernel("ClearXpbdPairs");
            buildXpbdPairsKernel = compute.FindKernel("BuildXpbdPairs");
            finalizeXpbdPairDispatchKernel = compute.FindKernel("FinalizeXpbdPairDispatch");
            clearXpbdCorrectionsKernel = compute.FindKernel("ClearXpbdCorrections");
            solveXpbdPairsKernel = compute.FindKernel("SolveXpbdPairs");
            applyXpbdCorrectionsKernel = compute.FindKernel("ApplyXpbdCorrections");
            prepareXpbdBodiesKernel = compute.FindKernel("PrepareXpbdBodies");
            measureXpbdGridDiagnosticsKernel = compute.FindKernel("MeasureXpbdGridDiagnostics");
            measureXpbdPairDiagnosticsKernel = compute.FindKernel("MeasureXpbdPairDiagnostics");
            measureXpbdBodyDiagnosticsKernel = compute.FindKernel("MeasureXpbdBodyDiagnostics");
            finalizeXpbdPersistentContactsKernel = compute.FindKernel("FinalizeXpbdPersistentContacts");

            var stateStride = Marshal.SizeOf<AgentState>();
            stateA = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, stateStride);
            stateB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, stateStride);
            spatialStates = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(float) * 4);
            controls = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(float) * 4);
            impulses = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(float) * 2);
            flowVectors = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cellCount, sizeof(float) * 4);
            flowData = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cellCount, sizeof(float) * 4);
            cellCounts = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cellCount, sizeof(uint));
            cellAgents = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cellCount * CellCapacity, sizeof(uint));
            indirectArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 5, sizeof(uint));
            diagnostics = new GraphicsBuffer(GraphicsBuffer.Target.Structured, DiagnosticsCount, sizeof(uint));
            targetQueries = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxTargetQueries, Marshal.SizeOf<TargetQuery>());
            targetResults = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxTargetQueries, Marshal.SizeOf<TargetResult>());
            damageCommands = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, Marshal.SizeOf<DamageCommand>());
            statusCommands = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, Marshal.SizeOf<StatusCommand>());
            areaEffectCommands = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxAreaCommands, Marshal.SizeOf<AreaEffectCommand>());
            projectileCommands = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxProjectileCommands, Marshal.SizeOf<ProjectileCommand>());
            projectileHitCounts = new GraphicsBuffer(GraphicsBuffer.Target.Structured, TrackedProjectileCapacity, sizeof(uint));
            agentLastProjectileIds = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(uint));
            hordeEvents = new GraphicsBuffer(GraphicsBuffer.Target.Structured, eventCapacity, Marshal.SizeOf<HordeEvent>());
            eventCount = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, sizeof(uint));
            dynamicTargets = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxDynamicTargets, Marshal.SizeOf<DynamicTargetState>());
            dynamicTargetCommands = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxDynamicTargetCommands, Marshal.SizeOf<DynamicTargetCommand>());
            dynamicTargetCellCounts = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cellCount, sizeof(uint));
            dynamicTargetCellIndices = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cellCount * DynamicTargetCellCapacity, sizeof(uint));
            dynamicTargetActiveIndices = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxDynamicTargets, sizeof(uint));
            dynamicTargetActiveCount = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, sizeof(uint));
            dynamicTargetBlockedMass = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxDynamicTargets, sizeof(uint));
            dynamicTargetDamage = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxDynamicTargets, sizeof(uint));
            dynamicTargetLastAttacker = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxDynamicTargets, sizeof(uint));
            // Four packed lists: primary near/far, then secondary near/far. Packing
            // avoids exceeding D3D11's eight-UAV limit in the visibility kernel.
            visibleIndices = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity * 6, sizeof(uint));
            lodIndirectArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 5, sizeof(uint));
            variantIndirectArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 5, sizeof(uint));
            variantLodIndirectArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 5, sizeof(uint));
            tinyIndirectArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 10, sizeof(uint));
            variantTinyIndirectArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 10, sizeof(uint));
            activeIndices = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(uint));
            activeDispatchArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 3, sizeof(uint));
            xpbdBlockCount = DivideRoundUp(cellCount, XpbdScanGroupSize);
            xpbdPairCapacity = checked(capacity * XpbdPairsPerBody);
            xpbdCellCounts = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cellCount, sizeof(uint));
            xpbdCellOffsets = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cellCount + 1, sizeof(uint));
            xpbdCellCursors = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cellCount, sizeof(uint));
            xpbdCellAgents = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(uint));
            xpbdBlockSums = new GraphicsBuffer(GraphicsBuffer.Target.Structured, xpbdBlockCount, sizeof(uint));
            xpbdBlockOffsets = new GraphicsBuffer(GraphicsBuffer.Target.Structured, xpbdBlockCount, sizeof(uint));
            xpbdPairs = new GraphicsBuffer(GraphicsBuffer.Target.Structured, xpbdPairCapacity, Marshal.SizeOf<XpbdPair>());
            xpbdPairCount = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, sizeof(uint));
            xpbdPairDispatchArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 3, sizeof(uint));
            var corpseBase = 1 + capacity * 2;
            // After the corpses: three rotating counters of stunned goblins (see _StunCountBase).
            // Then, per counter, the first MaxStunStars stunned goblins (the star layer's list).
            var stunCountBase = corpseBase + CorpseCapacity * CorpseStride;
            // Then the brutes' corpse ring: its cursor, then its slots.
            var bruteCorpseCursor = stunCountBase + 3 + 3 * MaxStunStars;
            var bruteCorpseBase = bruteCorpseCursor + 1;
            var auxiliarySize = bruteCorpseBase + BruteCorpseCapacity * CorpseStride;
            compute.SetInt("_BruteCorpseCursor", bruteCorpseCursor);
            compute.SetInt("_BruteCorpseBase", bruteCorpseBase);
            compute.SetInt("_BruteCorpseCapacity", hasBruteModel ? BruteCorpseCapacity : 0);
            auxiliary = new GraphicsBuffer(GraphicsBuffer.Target.Structured, auxiliarySize, sizeof(int));
            auxiliary.SetData(new int[auxiliarySize]);
            compute.SetInt("_StunCountBase", stunCountBase);
            var corpseShader = Resources.Load<Shader>("HordeCorpse");
            corpseMesh = lowDetailMesh;
            // The instance count is written by the GPU (FinalizeActiveDispatch): only recorded corpses draw.
            corpseArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 5, sizeof(uint));
            corpseArgs.SetData(corpseDrawArgs);
            if (corpseShader != null && corpseMesh != null)
            {
                corpseMaterial = new Material(corpseShader);
                corpseMaterial.SetBuffer("_Aux", auxiliary);
                corpseMaterial.SetInt("_CorpseBase", corpseBase);
                SetCorpseMesh(corpseMesh);
                if (hasGoblinModel)
                {
                    // The model goes from standing to its baked ways of lying dead (one each), drawn like a
                    // living goblin (texture, facets, outline, shadow).
                    corpseMaterial.SetFloat("_ModelEnabled", 1f);
                    corpseMaterial.SetTexture("_MainTex", goblin.Texture);
                    corpseMaterial.SetTexture("_PoseTex", goblin.Far.Poses);
                    corpseMaterial.SetFloat("_WalkPoses", GoblinModel.WalkPoses);
                    corpseMaterial.SetFloat("_OutlineWidth", GoblinOutlineMetres);
                    corpseMaterial.SetFloat("_PackingScale", 1f);
                    corpseMaterial.SetFloat("_GoblinLooks", 1f);
                    corpseMaterial.SetFloat("_OutlineFullAt", OutlineFullAt);
                    corpseMaterial.SetFloat("_GoblinHeight", goblin.Near.Mesh.bounds.max.y);
                    SetCorpseMesh(corpseMesh, 0f, 1f);
                    // Goblins too fall over from their feet in the step they died in (user, 2026-11-23).
                    corpseMaterial.SetFloat("_FallTurning", 1f);
                    corpseMaterial.SetFloat("_FallProbe", TopVertex(corpseMesh));
                    corpseMaterial.SetFloat("_StrideMetres", goblin.StrideMetres);
                    corpseMaterial.SetFloat("_HeldFixed", 0f);
                    corpseTinyMesh = goblin.Tiny.Mesh;
                    corpseVisible = new GraphicsBuffer(GraphicsBuffer.Target.Structured, CorpseCapacity * 3, sizeof(uint));
                    corpseTinyArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 5, sizeof(uint));
                    corpseTinyArgs.SetData(new[]
                    {
                        corpseTinyMesh.GetIndexCount(0), 0u, corpseTinyMesh.GetIndexStart(0), (uint)corpseTinyMesh.GetBaseVertex(0), 0u
                    });
                    // On the material too, so every draw with it (the brutes' ring) has a buffer bound.
                    corpseMaterial.SetBuffer("_CorpseVisible", corpseVisible);
                    corpseMaterial.SetFloat("_CorpseCulled", 0f);
                    corpseFarProperties.SetBuffer("_CorpseVisible", corpseVisible);
                    corpseFarProperties.SetInt("_CorpseVisibleOffset", 0);
                    corpseFarProperties.SetFloat("_CorpseCulled", 1f);
                    corpseTinyProperties.SetBuffer("_CorpseVisible", corpseVisible);
                    corpseTinyProperties.SetInt("_CorpseVisibleOffset", CorpseCapacity);
                    corpseTinyProperties.SetFloat("_CorpseCulled", 1f);
                    corpseTinyProperties.SetTexture("_PoseTex", goblin.Tiny.Poses);
                    corpseTinyProperties.SetFloat("_OutlineWidth", 0f);
                    corpseTinyProperties.SetFloat("_CorpseFade", 0f);
                    corpseTinyProperties.SetFloat("_FallProbe", TopVertex(corpseTinyMesh));
                    corpseFarProperties.SetFloat("_CorpseFade", 2f);
                    corpseNearMesh = goblin.Near.Mesh;
                    corpseNearArgs = NewCorpseArgs(corpseNearMesh);
                    corpseNearProperties.SetBuffer("_CorpseVisible", corpseVisible);
                    corpseNearProperties.SetInt("_CorpseVisibleOffset", CorpseCapacity * 2);
                    corpseNearProperties.SetFloat("_CorpseCulled", 1f);
                    corpseNearProperties.SetFloat("_CorpseFade", 1f);
                    corpseNearProperties.SetTexture("_PoseTex", goblin.Near.Poses);
                    corpseNearProperties.SetFloat("_FallProbe", TopVertex(corpseNearMesh));
                    // Bound even without the brute model, for the kernel that clears the lists.
                    bruteCorpseVisible = new GraphicsBuffer(GraphicsBuffer.Target.Structured, BruteCorpseCapacity * 2, sizeof(uint));
                }

                if (hasBruteModel)
                {
                    // The brutes' corpses: the same shader on their own ring and model. The ring is
                    // small, so it draws every slot; an empty one (no birth time) is hidden.
                    bruteCorpseMesh = brute.Far.Mesh;
                    bruteCorpseMaterial = new Material(corpseMaterial);
                    bruteCorpseMaterial.SetInt("_CorpseBase", bruteCorpseBase);
                    bruteCorpseMaterial.SetFloat("_GoblinLooks", 1f);
                    bruteCorpseMaterial.SetFloat("_GoblinHeight", brute.Near.Mesh.bounds.max.y);
                    bruteCorpseMaterial.SetVector("_PaintBands", BrutePaintBands);
                    bruteCorpseMaterial.SetTexture("_MainTex", brute.Texture);
                    bruteCorpseMaterial.SetTexture("_PoseTex", brute.Far.Poses);
                    bruteCorpseMaterial.SetFloat("_WalkPoses", brute.WalkPoseCount);
                    var bounds = bruteCorpseMesh.bounds;
                    bruteCorpseMaterial.SetFloat("_BodyHeight", Mathf.Max(0.01f, bounds.max.y));
                    bruteCorpseMaterial.SetFloat("_BodyRadius", Mathf.Max(0.01f, Mathf.Max(bounds.extents.x, bounds.extents.z)));
                    // It falls by turning over from its feet, more slowly than a goblin (user,
                    // 2026-11-23: it flattened at once). Its top vertex tells the shader where the head lies.
                    bruteCorpseMaterial.SetFloat("_FallTurning", 1f);
                    bruteCorpseMaterial.SetFloat("_FallProbe", TopVertex(bruteCorpseMesh));
                    bruteCorpseMaterial.SetFloat("_FallSlow", BruteFallSlow);
                    bruteCorpseMaterial.SetFloat("_StrideMetres", brute.StrideMetres);
                    bruteCorpseMaterial.SetFloat("_ModelBaseScale", BruteBaseScale);
                    bruteCorpseMaterial.SetFloat("_HeldFixed", 1f);
                    // Culled like the goblins' (CullBruteCorpses): the GPU writes the instance counts.
                    bruteCorpseArgs = NewCorpseArgs(bruteCorpseMesh);
                    bruteCorpseFarProperties.SetBuffer("_CorpseVisible", bruteCorpseVisible);
                    bruteCorpseFarProperties.SetInt("_CorpseVisibleOffset", 0);
                    bruteCorpseFarProperties.SetFloat("_CorpseCulled", 1f);
                    bruteCorpseFarProperties.SetFloat("_CorpseFade", 2f);
                    bruteCorpseNearMesh = brute.Near.Mesh;
                    bruteCorpseNearArgs = NewCorpseArgs(bruteCorpseNearMesh);
                    bruteCorpseNearProperties.SetBuffer("_CorpseVisible", bruteCorpseVisible);
                    bruteCorpseNearProperties.SetInt("_CorpseVisibleOffset", BruteCorpseCapacity);
                    bruteCorpseNearProperties.SetFloat("_CorpseCulled", 1f);
                    bruteCorpseNearProperties.SetFloat("_CorpseFade", 1f);
                    bruteCorpseNearProperties.SetTexture("_PoseTex", brute.Near.Poses);
                    bruteCorpseNearProperties.SetFloat("_FallProbe", TopVertex(bruteCorpseNearMesh));
                    bruteCorpseNearProperties.SetFloat("_BodyHeight", Mathf.Max(0.01f, bruteCorpseNearMesh.bounds.max.y));
                }
            }
            dustArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 5, sizeof(uint));
            var dustShader = Resources.Load<Shader>("HordeDust");
            if (dustShader != null)
            {
                dustMesh = CreateDustMesh();
                dustArgs.SetData(new uint[] { dustMesh.GetIndexCount(0), 0u, 0u, 0u, 0u });
                dustMaterial = new Material(dustShader) { mainTexture = MammothVisual.SoftPuff() };
                dustMaterial.SetBuffer("_Aux", auxiliary);
                dustMaterial.SetInt("_CorpseBase", corpseBase);
            }
            else
            {
                dustArgs.SetData(new uint[5]);
            }

            var stunMarkShader = Resources.Load<Shader>("HordeStatusMark");
            if (stunMarkShader != null)
            {
                stunMarkMesh = CreateStunStarsMesh();
                stunMarkMaterial = new Material(stunMarkShader);
                stunMarkMaterial.SetInt("_AgentCapacity", capacity);
                stunMarkMaterial.SetBuffer("_Aux", auxiliary);
                stunMarkMaterial.SetInt("_StunCountBase", stunCountBase);
                stunMarkMaterial.SetFloat("_HeadHeight", lowDetailMesh != null ? lowDetailMesh.bounds.max.y : 2f);
                stunMarkArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 5, sizeof(uint));
                stunMarkArgs.SetData(new[]
                {
                    stunMarkMesh.GetIndexCount(0), (uint)MaxStunStars, stunMarkMesh.GetIndexStart(0),
                    (uint)stunMarkMesh.GetBaseVertex(0), 0u
                });
            }

            compute.SetInt("_CorpseCapacity", CorpseCapacity);
            compute.SetInt("_CorpseBase", corpseBase);
            shamanVisualEnabled = !GoblinModel.UsePlaceholderBodies && !EffectsQuality.SkipAnimations && ShamanVisual.IsAvailable;
            shamanSnapshots = new GraphicsBuffer(GraphicsBuffer.Target.Structured, ShamanSnapshotCapacity, Marshal.SizeOf<ShamanSnapshot>());
            shamanSnapshotCount = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, sizeof(uint));
            shamanSnapshotCount.SetData(new uint[1]);
            xpbdCorrectionX = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(int));
            xpbdBodyA = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(float) * 4);
            xpbdBodyB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(float) * 4);
            xpbdBodyC = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(float) * 4);
            xpbdCorrectionY = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(int));
            xpbdCorrectionCounts = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(uint));
            xpbdWallLambdas = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(float));
            xpbdGridFailures = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, sizeof(uint));
            xpbdDeepContactMarked = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(uint));
            xpbdDeepContactTicks = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(uint));
            damageUpload = new DamageCommand[capacity];
            statusUpload = new StatusCommand[capacity];
            readStates = stateA;
            writeStates = stateB;

            var emptyStates = new AgentState[capacity];
            UploadInChunks(stateA, emptyStates, 0, 0, capacity);
            UploadInChunks(stateB, emptyStates, 0, 0, capacity);
            projectileHitCounts.SetData(new uint[TrackedProjectileCapacity]);
            agentLastProjectileIds.SetData(new uint[capacity]);
            controls.SetData(new Vector4[capacity]);
            impulses.SetData(new Vector2[capacity]);
            eventCount.SetData(new uint[1]);
            dynamicTargets.SetData(new DynamicTargetState[MaxDynamicTargets]);
            dynamicTargetActiveCount.SetData(new uint[1]);
            xpbdDeepContactTicks.SetData(new uint[capacity]);
            // A new GPU buffer holds whatever the memory held before, often a destroyed buffer's data
            // (measured 2026-11-17: 39 times in 40). These are read before the first tick writes
            // them: a wave begun between Update and LateUpdate (a test's coroutine, a button) culls in
            // LateUpdate with activeDispatchArgs, and stale group counts in it hung the graphics card
            // ("d3d12: failed to wait for fence", a driver reset).
            activeDispatchArgs.SetData(new uint[] { 0u, 1u, 1u });
            xpbdPairDispatchArgs.SetData(new uint[] { 0u, 1u, 1u });
            diagnostics.SetData(new uint[DiagnosticsCount]);
            activeIndices.SetData(new uint[capacity]);
            for (var slot = 0; slot < MaxDynamicTargets; slot++)
            {
                freeDynamicTargetSlots.Enqueue(slot);
            }
            field.BuildGpuData(out var vectorData, out var scalarData);
            flowVectors.SetData(vectorData);
            flowData.SetData(scalarData);
            drawArgs[0] = stableRenderMesh.GetIndexCount(0);
            drawArgs[1] = 0u;
            drawArgs[2] = stableRenderMesh.GetIndexStart(0);
            drawArgs[3] = (uint)stableRenderMesh.GetBaseVertex(0);
            indirectArgs.SetData(drawArgs);
            lodDrawArgs[0] = lowDetailMesh.GetIndexCount(0);
            lodDrawArgs[1] = 0u;
            lodDrawArgs[2] = lowDetailMesh.GetIndexStart(0);
            lodDrawArgs[3] = (uint)lowDetailMesh.GetBaseVertex(0);
            lodIndirectArgs.SetData(lodDrawArgs);
            if (variantRenderMesh != null)
            {
                variantDrawArgs[0] = variantRenderMesh.GetIndexCount(0);
                variantDrawArgs[2] = variantRenderMesh.GetIndexStart(0);
                variantDrawArgs[3] = (uint)variantRenderMesh.GetBaseVertex(0);
            }
            if (variantLodRenderMesh != null)
            {
                variantLodDrawArgs[0] = variantLodRenderMesh.GetIndexCount(0);
                variantLodDrawArgs[2] = variantLodRenderMesh.GetIndexStart(0);
                variantLodDrawArgs[3] = (uint)variantLodRenderMesh.GetBaseVertex(0);
            }
            variantIndirectArgs.SetData(variantDrawArgs);
            variantLodIndirectArgs.SetData(variantLodDrawArgs);
            if (tinyRenderMesh != null)
            {
                tinyDrawArgs[0] = tinyRenderMesh.GetIndexCount(0);
                tinyDrawArgs[2] = tinyRenderMesh.GetIndexStart(0);
                tinyDrawArgs[3] = (uint)tinyRenderMesh.GetBaseVertex(0);
                var shadow = tinyShadowMesh != null ? tinyShadowMesh : tinyRenderMesh;
                tinyDrawArgs[5] = shadow.GetIndexCount(0);
                tinyDrawArgs[7] = shadow.GetIndexStart(0);
                tinyDrawArgs[8] = (uint)shadow.GetBaseVertex(0);
            }
            if (variantTinyRenderMesh != null)
            {
                variantTinyDrawArgs[0] = variantTinyRenderMesh.GetIndexCount(0);
                variantTinyDrawArgs[2] = variantTinyRenderMesh.GetIndexStart(0);
                variantTinyDrawArgs[3] = (uint)variantTinyRenderMesh.GetBaseVertex(0);
                var shadow = variantTinyShadowMesh != null ? variantTinyShadowMesh : variantTinyRenderMesh;
                variantTinyDrawArgs[5] = shadow.GetIndexCount(0);
                variantTinyDrawArgs[7] = shadow.GetIndexStart(0);
                variantTinyDrawArgs[8] = (uint)shadow.GetBaseVertex(0);
            }
            tinyIndirectArgs.SetData(tinyDrawArgs);
            variantTinyIndirectArgs.SetData(variantTinyDrawArgs);

            var center = field.Origin + new Vector3(field.Width * field.CellSize * 0.5f, 0f, field.Height * field.CellSize * 0.5f);
            drawBounds = new Bounds(center, new Vector3(field.Width * field.CellSize + 4f, 20f, field.Height * field.CellSize + 4f));
            gridCenter = new Vector2(center.x, center.z);
            gridDiagonal = new Vector2(field.Width * field.CellSize, field.Height * field.CellSize).magnitude;

            compute.SetInt("_AgentCount", 0);
            compute.SetInt("_CellCount", cellCount);
            compute.SetInt("_CellCapacity", CellCapacity);
            compute.SetInts("_GridSize", field.Width, field.Height);
            compute.SetVector("_GridOrigin", new Vector4(field.Origin.x, field.Origin.z, 0f, 0f));
            compute.SetFloat("_CellSize", field.CellSize);
            SetCollisionDiameter(0.72f);
            // With the model, far goblins switch to its simpler level by their size on screen.
            compute.SetInt("_AnimatedGoblin", hasGoblinModel ? 1 : 0);
            compute.SetInt("_ShamanVisualEnabled", shamanVisualEnabled ? 1 : 0);
            compute.SetInt("_ShamanSnapshotCapacity", ShamanSnapshotCapacity);
            compute.SetInt("_SpriteCardRendering", 0);
            compute.SetInt("_StationaryHorde", 0);
            compute.SetInt("_RandomArenaMovement", 0);
            compute.SetInt("_CenterSeekingArena", 0);
            compute.SetVector("_ArenaCenter", Vector4.zero);
            compute.SetInt("_ExitEnabled", 1);
            compute.SetInt("_EventCapacity", eventCapacity);
            compute.SetInt("_DynamicTargetCapacity", MaxDynamicTargets);
            compute.SetInt("_DynamicTargetCellCapacity", DynamicTargetCellCapacity);
            compute.SetBuffer(clearKernel, "_CellCounts", cellCounts);
            compute.SetBuffer(clearDiagnosticsKernel, "_Diagnostics", diagnostics);
            compute.SetBuffer(gridKernel, "_Controls", controls);
            compute.SetBuffer(gridKernel, "_CellCounts", cellCounts);
            compute.SetBuffer(gridKernel, "_CellAgents", cellAgents);
            compute.SetBuffer(gridKernel, "_Diagnostics", diagnostics);
            compute.SetBuffer(gridKernel, "_ActiveIndices", activeIndices);
            compute.SetBuffer(gridKernel, "_SpatialStates", spatialStates);
            compute.SetBuffer(finalizeActiveKernel, "_Diagnostics", diagnostics);
            compute.SetBuffer(finalizeActiveKernel, "_ActiveDispatchArgs", activeDispatchArgs);
            compute.SetBuffer(finalizeActiveKernel, "_CorpseDrawArgs", corpseArgs);
            compute.SetInt("_CorpseCulling", corpseVisible != null ? 1 : 0);
            if (corpseVisible != null)
            {
                compute.SetBuffer(clearCorpseVisibilityKernel, "_CorpseDrawArgs", corpseArgs);
                compute.SetBuffer(clearCorpseVisibilityKernel, "_CorpseTinyDrawArgs", corpseTinyArgs);
                compute.SetBuffer(cullCorpsesKernel, "_CorpseDrawArgs", corpseArgs);
                compute.SetBuffer(cullCorpsesKernel, "_CorpseTinyDrawArgs", corpseTinyArgs);
                compute.SetBuffer(cullCorpsesKernel, "_CorpseVisible", corpseVisible);
                compute.SetBuffer(cullCorpsesKernel, "_Aux", auxiliary);
                compute.SetBuffer(cullCorpsesKernel, "_CorpseNearDrawArgs", corpseNearArgs);
                compute.SetInt("_CorpseNearEnabled", 1);
                // The brutes' lists; without the brute model the goblins' near arguments stand in
                // (CullBruteCorpses then does nothing, and the clear only zeroes counts).
                var bruteFar = bruteCorpseArgs ?? corpseNearArgs;
                var bruteNear = bruteCorpseNearArgs ?? corpseNearArgs;
                compute.SetBuffer(clearCorpseVisibilityKernel, "_CorpseNearDrawArgs", corpseNearArgs);
                compute.SetBuffer(clearCorpseVisibilityKernel, "_BruteCorpseDrawArgs", bruteFar);
                compute.SetBuffer(clearCorpseVisibilityKernel, "_BruteCorpseNearDrawArgs", bruteNear);
                compute.SetBuffer(cullBruteCorpsesKernel, "_Aux", auxiliary);
                compute.SetBuffer(cullBruteCorpsesKernel, "_BruteCorpseVisible", bruteCorpseVisible);
                compute.SetBuffer(cullBruteCorpsesKernel, "_BruteCorpseDrawArgs", bruteFar);
                compute.SetBuffer(cullBruteCorpsesKernel, "_BruteCorpseNearDrawArgs", bruteNear);
            }
            compute.SetBuffer(finalizeActiveKernel, "_DustDrawArgs", dustArgs);
            compute.SetBuffer(finalizeActiveKernel, "_Aux", auxiliary);
            compute.SetBuffer(simulateKernel, "_Controls", controls);
            // The pair solve reads each body's speed, to let a faster one go round a slower one.
            compute.SetBuffer(solveXpbdPairsKernel, "_Controls", controls);
            compute.SetBuffer(prepareXpbdBodiesKernel, "_Controls", controls);
            compute.SetBuffer(simulateKernel, "_Impulses", impulses);
            foreach (var kernel in new[] { simulateKernel, projectileKernel, unlimitedAreaEffectsKernel, solveXpbdPairsKernel,
                         damageKernel, areaEffectKernel })
            {
                compute.SetBuffer(kernel, "_Aux", auxiliary);
            }

            // Every kernel that can kill records a corpse, and a corpse's skid is kept on the road.
            foreach (var kernel in new[] { projectileKernel, damageKernel, areaEffectKernel })
            {
                compute.SetBuffer(kernel, "_FlowData", flowData);
            }
            compute.SetBuffer(simulateKernel, "_FlowVectors", flowVectors);
            compute.SetBuffer(simulateKernel, "_FlowData", flowData);
            compute.SetBuffer(simulateKernel, "_CellCountsRead", cellCounts);
            compute.SetBuffer(simulateKernel, "_CellAgentsRead", cellAgents);
            compute.SetBuffer(simulateKernel, "_ActiveIndicesRead", activeIndices);
            compute.SetBuffer(simulateKernel, "_DiagnosticsRead", diagnostics);
            compute.SetBuffer(simulateKernel, "_SpatialStatesRead", spatialStates);
            compute.SetBuffer(targetQueryKernel, "_CellCountsRead", cellCounts);
            compute.SetBuffer(targetQueryKernel, "_CellAgentsRead", cellAgents);
            compute.SetBuffer(targetQueryKernel, "_TargetQueries", targetQueries);
            compute.SetBuffer(targetQueryKernel, "_TargetResults", targetResults);
            compute.SetBuffer(targetQueryKernel, "_Controls", controls);
            // "First" and "Last" go by the distance left along the road (the flow field).
            compute.SetBuffer(targetQueryKernel, "_FlowData", flowData);
            compute.SetBuffer(damageKernel, "_DamageCommands", damageCommands);
            compute.SetBuffer(damageKernel, "_HordeEvents", hordeEvents);
            compute.SetBuffer(damageKernel, "_EventCount", eventCount);
            compute.SetBuffer(statusKernel, "_StatusCommands", statusCommands);
            compute.SetBuffer(areaEffectKernel, "_AreaEffectCommands", areaEffectCommands);
            compute.SetBuffer(areaEffectKernel, "_CellCountsRead", cellCounts);
            compute.SetBuffer(areaEffectKernel, "_CellAgentsRead", cellAgents);
            compute.SetBuffer(areaEffectKernel, "_HordeEvents", hordeEvents);
            compute.SetBuffer(areaEffectKernel, "_EventCount", eventCount);
            compute.SetBuffer(unlimitedAreaEffectsKernel, "_AreaEffectCommands", areaEffectCommands);
            compute.SetBuffer(unlimitedAreaEffectsKernel, "_ActiveIndicesRead", activeIndices);
            compute.SetBuffer(unlimitedAreaEffectsKernel, "_DiagnosticsRead", diagnostics);
            compute.SetBuffer(unlimitedAreaEffectsKernel, "_CellCountsRead", cellCounts);
            compute.SetBuffer(unlimitedAreaEffectsKernel, "_FlowData", flowData);
            compute.SetBuffer(unlimitedAreaEffectsKernel, "_HordeEvents", hordeEvents);
            compute.SetBuffer(unlimitedAreaEffectsKernel, "_EventCount", eventCount);
            compute.SetBuffer(projectileKernel, "_ProjectileCommands", projectileCommands);
            compute.SetBuffer(projectileKernel, "_ProjectileHitCounts", projectileHitCounts);
            compute.SetBuffer(projectileKernel, "_AgentLastProjectileIds", agentLastProjectileIds);
            compute.SetBuffer(projectileKernel, "_CellCountsRead", cellCounts);
            compute.SetBuffer(projectileKernel, "_CellAgentsRead", cellAgents);
            compute.SetBuffer(projectileKernel, "_HordeEvents", hordeEvents);
            compute.SetBuffer(projectileKernel, "_EventCount", eventCount);
            compute.SetBuffer(simulateKernel, "_HordeEvents", hordeEvents);
            compute.SetBuffer(simulateKernel, "_EventCount", eventCount);
            compute.SetBuffer(applyDynamicTargetCommandsKernel, "_DynamicTargetCommands", dynamicTargetCommands);
            compute.SetBuffer(applyDynamicTargetCommandsKernel, "_DynamicTargets", dynamicTargets);
            compute.SetBuffer(clearDynamicTargetGridKernel, "_DynamicTargetCellCounts", dynamicTargetCellCounts);
            compute.SetBuffer(clearDynamicTargetGridKernel, "_DynamicTargetActiveCount", dynamicTargetActiveCount);
            compute.SetBuffer(clearDynamicTargetGridKernel, "_DynamicTargetBlockedMass", dynamicTargetBlockedMass);
            compute.SetBuffer(clearDynamicTargetGridKernel, "_DynamicTargetDamage", dynamicTargetDamage);
            compute.SetBuffer(clearDynamicTargetGridKernel, "_DynamicTargetLastAttacker", dynamicTargetLastAttacker);
            compute.SetBuffer(buildDynamicTargetGridKernel, "_DynamicTargetsRead", dynamicTargets);
            compute.SetBuffer(buildDynamicTargetGridKernel, "_DynamicTargetCellCounts", dynamicTargetCellCounts);
            compute.SetBuffer(buildDynamicTargetGridKernel, "_DynamicTargetCellIndices", dynamicTargetCellIndices);
            compute.SetBuffer(buildDynamicTargetGridKernel, "_DynamicTargetActiveIndices", dynamicTargetActiveIndices);
            compute.SetBuffer(buildDynamicTargetGridKernel, "_DynamicTargetActiveCount", dynamicTargetActiveCount);
            compute.SetBuffer(simulateKernel, "_DynamicTargetsRead", dynamicTargets);
            compute.SetBuffer(simulateKernel, "_DynamicTargetActiveIndicesRead", dynamicTargetActiveIndices);
            compute.SetBuffer(simulateKernel, "_DynamicTargetActiveCountRead", dynamicTargetActiveCount);
            compute.SetBuffer(simulateKernel, "_DynamicTargetCellCountsRead", dynamicTargetCellCounts);
            compute.SetBuffer(simulateKernel, "_DynamicTargetCellIndicesRead", dynamicTargetCellIndices);
            compute.SetBuffer(simulateKernel, "_DynamicTargetBlockedMass", dynamicTargetBlockedMass);
            compute.SetBuffer(simulateKernel, "_DynamicTargetDamage", dynamicTargetDamage);
            compute.SetBuffer(simulateKernel, "_DynamicTargetLastAttacker", dynamicTargetLastAttacker);
            compute.SetBuffer(resolveDynamicTargetDamageKernel, "_DynamicTargets", dynamicTargets);
            compute.SetBuffer(resolveDynamicTargetDamageKernel, "_StatesInput", writeStates);
            compute.SetBuffer(resolveDynamicTargetDamageKernel, "_DynamicTargetDamage", dynamicTargetDamage);
            compute.SetBuffer(resolveDynamicTargetDamageKernel, "_DynamicTargetLastAttacker", dynamicTargetLastAttacker);
            compute.SetBuffer(resolveDynamicTargetDamageKernel, "_HordeEvents", hordeEvents);
            compute.SetBuffer(resolveDynamicTargetDamageKernel, "_EventCount", eventCount);
            compute.SetBuffer(clearVisibilityKernel, "_IndirectArgs", indirectArgs);
            compute.SetBuffer(clearVisibilityKernel, "_LodIndirectArgs", lodIndirectArgs);
            compute.SetBuffer(clearVisibilityKernel, "_VariantIndirectArgs", variantIndirectArgs);
            compute.SetBuffer(clearVisibilityKernel, "_VariantLodIndirectArgs", variantLodIndirectArgs);
            compute.SetBuffer(clearVisibilityKernel, "_TinyIndirectArgs", tinyIndirectArgs);
            compute.SetBuffer(clearVisibilityKernel, "_VariantTinyIndirectArgs", variantTinyIndirectArgs);
            compute.SetBuffer(clearVisibilityKernel, "_ShamanSnapshotCount", shamanSnapshotCount);
            compute.SetBuffer(cullVisibleKernel, "_IndirectArgs", indirectArgs);
            compute.SetBuffer(cullVisibleKernel, "_VisibleIndices", visibleIndices);
            compute.SetBuffer(cullVisibleKernel, "_LodIndirectArgs", lodIndirectArgs);
            compute.SetBuffer(cullVisibleKernel, "_VariantIndirectArgs", variantIndirectArgs);
            compute.SetBuffer(cullVisibleKernel, "_VariantLodIndirectArgs", variantLodIndirectArgs);
            compute.SetBuffer(cullVisibleKernel, "_TinyIndirectArgs", tinyIndirectArgs);
            compute.SetBuffer(cullVisibleKernel, "_VariantTinyIndirectArgs", variantTinyIndirectArgs);
            compute.SetBuffer(collectShamanSnapshotsKernel, "_ShamanSnapshots", shamanSnapshots);
            compute.SetBuffer(collectShamanSnapshotsKernel, "_ShamanSnapshotCount", shamanSnapshotCount);
            compute.SetBuffer(collectShamanSnapshotsKernel, "_ActiveIndicesRead", activeIndices);
            compute.SetBuffer(collectShamanSnapshotsKernel, "_DiagnosticsRead", diagnostics);
            // The tiny level only when every model drawn has one (or brutes would vanish).
            compute.SetFloat("_TinyLodMaxHeightPixels",
                !TinyLevelOffForTests && tinyRenderMesh != null && (!hasBruteModel || variantTinyRenderMesh != null)
                    && !FullModelOnly ? TinyGoblinLodMaxHeightPixels : 0f);
            // 1: brutes (BruteBodyFlag) go to the second pair of lists, drawn with their own model.
            compute.SetInt("_GoblinVariantCulling", hasBruteModel ? 1 : 0);
            compute.SetInt("_VisibleListCapacity", capacity);
            properties.SetInt("_VisibleIndexOffset", 0);
            lodProperties.SetInt("_VisibleIndexOffset", capacity);
            variantProperties.SetInt("_VisibleIndexOffset", capacity * 2);
            variantLodProperties.SetInt("_VisibleIndexOffset", capacity * 3);
            tinyProperties.SetInt("_VisibleIndexOffset", capacity * 4);
            tinyShadowProperties.SetInt("_VisibleIndexOffset", capacity * 4);
            variantTinyProperties.SetInt("_VisibleIndexOffset", capacity * 5);
            variantTinyShadowProperties.SetInt("_VisibleIndexOffset", capacity * 5);
            compute.SetBuffer(cullVisibleKernel, "_Diagnostics", diagnostics);
            compute.SetBuffer(cullVisibleKernel, "_ActiveIndicesRead", activeIndices);
            compute.SetBuffer(cullVisibleKernel, "_DiagnosticsRead", diagnostics);

            compute.SetInt("_XpbdPairCapacity", xpbdPairCapacity);
            compute.SetInt("_XpbdBlockCount", xpbdBlockCount);
            SetCrowdSolverProfile(CrowdSolverProfile.Default);
            compute.SetInt("_XpbdUsePerBodyRadius", 0);
            foreach (var kernel in new[] { countXpbdGridKernel, scatterXpbdGridKernel, buildXpbdPairsKernel,
                         clearXpbdCorrectionsKernel, applyXpbdCorrectionsKernel, prepareXpbdBodiesKernel })
            {
                compute.SetBuffer(kernel, "_ActiveIndicesRead", activeIndices);
                compute.SetBuffer(kernel, "_DiagnosticsRead", diagnostics);
            }
            foreach (var kernel in new[] { prepareXpbdBodiesKernel, applyXpbdCorrectionsKernel })
            {
                compute.SetBuffer(kernel, "_XpbdBodyA", xpbdBodyA);
                compute.SetBuffer(kernel, "_XpbdBodyB", xpbdBodyB);
                compute.SetBuffer(kernel, "_XpbdBodyC", xpbdBodyC);
            }
            compute.SetBuffer(solveXpbdPairsKernel, "_XpbdBodyARead", xpbdBodyA);
            compute.SetBuffer(solveXpbdPairsKernel, "_XpbdBodyBRead", xpbdBodyB);
            compute.SetBuffer(solveXpbdPairsKernel, "_XpbdBodyCRead", xpbdBodyC);
            foreach (var kernel in new[] { clearXpbdGridKernel, countXpbdGridKernel, scanXpbdGridBlocksKernel,
                         scanXpbdGridBlockTotalsKernel, addXpbdGridBlockOffsetsKernel, finalizeXpbdGridKernel,
                         scatterXpbdGridKernel, buildXpbdPairsKernel })
            {
                compute.SetBuffer(kernel, "_XpbdCellCounts", xpbdCellCounts);
                compute.SetBuffer(kernel, "_XpbdCellOffsets", xpbdCellOffsets);
                compute.SetBuffer(kernel, "_XpbdCellCursors", xpbdCellCursors);
            }
            foreach (var kernel in new[] { scanXpbdGridBlocksKernel, scanXpbdGridBlockTotalsKernel,
                         addXpbdGridBlockOffsetsKernel })
            {
                compute.SetBuffer(kernel, "_XpbdBlockSums", xpbdBlockSums);
                compute.SetBuffer(kernel, "_XpbdBlockOffsets", xpbdBlockOffsets);
            }
            foreach (var kernel in new[] { scatterXpbdGridKernel, buildXpbdPairsKernel })
            {
                compute.SetBuffer(kernel, "_XpbdCellAgents", xpbdCellAgents);
            }
            foreach (var kernel in new[] { clearXpbdPairsKernel, buildXpbdPairsKernel,
                         finalizeXpbdPairDispatchKernel, solveXpbdPairsKernel })
            {
                compute.SetBuffer(kernel, "_XpbdPairs", xpbdPairs);
                compute.SetBuffer(kernel, "_XpbdPairCount", xpbdPairCount);
            }
            foreach (var kernel in new[] { clearXpbdPairsKernel, finalizeXpbdPairDispatchKernel })
            {
                compute.SetBuffer(kernel, "_XpbdPairDispatchArgs", xpbdPairDispatchArgs);
            }
            foreach (var kernel in new[] { clearXpbdCorrectionsKernel, solveXpbdPairsKernel,
                         applyXpbdCorrectionsKernel })
            {
                compute.SetBuffer(kernel, "_XpbdCorrectionX", xpbdCorrectionX);
                compute.SetBuffer(kernel, "_XpbdCorrectionY", xpbdCorrectionY);
                compute.SetBuffer(kernel, "_XpbdCorrectionCounts", xpbdCorrectionCounts);
                compute.SetBuffer(kernel, "_XpbdWallLambdas", xpbdWallLambdas);
            }
            compute.SetBuffer(clearXpbdCorrectionsKernel, "_XpbdDeepContactMarked", xpbdDeepContactMarked);
            foreach (var kernel in new[] { clearXpbdGridKernel, scatterXpbdGridKernel,
                         measureXpbdGridDiagnosticsKernel })
            {
                compute.SetBuffer(kernel, "_XpbdGridFailures", xpbdGridFailures);
            }
            compute.SetBuffer(buildXpbdPairsKernel, "_Diagnostics", diagnostics);
            compute.SetBuffer(buildXpbdPairsKernel, "_DynamicTargetsRead", dynamicTargets);
            compute.SetBuffer(buildXpbdPairsKernel, "_DynamicTargetActiveIndices", dynamicTargetActiveIndices);
            compute.SetBuffer(buildXpbdPairsKernel, "_DynamicTargetActiveCount", dynamicTargetActiveCount);
            compute.SetBuffer(solveXpbdPairsKernel, "_StatesRead", readStates);
            compute.SetBuffer(solveXpbdPairsKernel, "_DynamicTargetsRead", dynamicTargets);
            compute.SetBuffer(applyXpbdCorrectionsKernel, "_StatesRead", readStates);
            compute.SetBuffer(applyXpbdCorrectionsKernel, "_StatesWrite", writeStates);
            compute.SetBuffer(applyXpbdCorrectionsKernel, "_FlowData", flowData);
            compute.SetBuffer(applyXpbdCorrectionsKernel, "_Controls", controls);
            compute.SetBuffer(applyXpbdCorrectionsKernel, "_FlowVectors", flowVectors);
            compute.SetBuffer(measureXpbdGridDiagnosticsKernel, "_XpbdCellCounts", xpbdCellCounts);
            compute.SetBuffer(measureXpbdGridDiagnosticsKernel, "_Diagnostics", diagnostics);
            compute.SetBuffer(measureXpbdPairDiagnosticsKernel, "_XpbdPairs", xpbdPairs);
            compute.SetBuffer(measureXpbdPairDiagnosticsKernel, "_XpbdPairCount", xpbdPairCount);
            compute.SetBuffer(measureXpbdPairDiagnosticsKernel, "_StatesRead", readStates);
            compute.SetBuffer(measureXpbdPairDiagnosticsKernel, "_DynamicTargetsRead", dynamicTargets);
            compute.SetBuffer(measureXpbdPairDiagnosticsKernel, "_XpbdDeepContactMarked", xpbdDeepContactMarked);
            compute.SetBuffer(measureXpbdPairDiagnosticsKernel, "_Diagnostics", diagnostics);
            compute.SetBuffer(measureXpbdBodyDiagnosticsKernel, "_ActiveIndicesRead", activeIndices);
            compute.SetBuffer(measureXpbdBodyDiagnosticsKernel, "_StatesRead", readStates);
            compute.SetBuffer(measureXpbdBodyDiagnosticsKernel, "_FlowData", flowData);
            compute.SetBuffer(measureXpbdBodyDiagnosticsKernel, "_FlowVectors", flowVectors);
            compute.SetBuffer(measureXpbdBodyDiagnosticsKernel, "_XpbdDeepContactMarked", xpbdDeepContactMarked);
            compute.SetBuffer(measureXpbdBodyDiagnosticsKernel, "_Diagnostics", diagnostics);
            compute.SetBuffer(finalizeXpbdPersistentContactsKernel, "_ActiveIndicesRead", activeIndices);
            compute.SetBuffer(finalizeXpbdPersistentContactsKernel, "_XpbdDeepContactMarked", xpbdDeepContactMarked);
            compute.SetBuffer(finalizeXpbdPersistentContactsKernel, "_XpbdDeepContactTicks", xpbdDeepContactTicks);
            compute.SetBuffer(solveXpbdPairsKernel, "_XpbdDeepContactTicks", xpbdDeepContactTicks);
            compute.SetBuffer(finalizeXpbdPersistentContactsKernel, "_Diagnostics", diagnostics);
        }

        private static readonly List<GpuHordeSimulation> LiveSimulations = new List<GpuHordeSimulation>();

        /// <summary>
        /// Disposes simulations that were never released, for example by a test that
        /// failed an assertion before its own Dispose call. Returns how many leaked.
        /// </summary>
        internal static int DisposeLeakedSimulations()
        {
            var leaked = 0;
            for (var i = LiveSimulations.Count - 1; i >= 0; i--)
            {
                var simulation = LiveSimulations[i];
                if (simulation != null && !simulation.disposed)
                {
                    leaked++;
                    simulation.Dispose();
                }
            }

            LiveSimulations.Clear();
            return leaked;
        }

        public static bool TryCreate(int capacity, HordeFlowField field, Mesh mesh, out GpuHordeSimulation simulation)
        {
            simulation = null;
            if (!SystemInfo.supportsComputeShaders || capacity <= 0 || field == null || mesh == null)
            {
                return false;
            }

            try
            {
                simulation = new GpuHordeSimulation(capacity, field, mesh);
                LiveSimulations.Add(simulation);
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogError($"GPU-authoritative horde backend unavailable. The wave cannot run. {exception.Message}");
                simulation?.Dispose();
                simulation = null;
                return false;
            }
        }

        public void Spawn(int index, Vector3 position, Vector3 velocity, float scale, float tint, float health, float progress, bool isFlying, float mass, EnemyDefinition definition)
        {
            if (disposed || index < 0 || index >= capacity)
            {
                return;
            }

            var state = CreateAgentState(index, position, velocity, scale, tint, health, progress, isFlying, mass, definition);
            singleStateUpload[0] = state;
            singleControlUpload[0] = new Vector4(Mathf.Max(0.25f, velocity.magnitude), 1f, 0f, 0f);
            UploadSpawns(singleStateUpload, singleControlUpload, 0, index, 1);
        }

        internal static AgentState CreateAgentState(
            int index,
            Vector3 position,
            Vector3 velocity,
            float scale,
            float tint,
            float health,
            float progress,
            bool isFlying,
            float mass,
            EnemyDefinition definition)
        {
            return new AgentState
            {
                Position = new Vector2(position.x, position.z),
                StepStartPosition = new Vector2(position.x, position.z),
                Facing = new Vector2(velocity.x, velocity.z).normalized,
                LocomotionSpeed = velocity.magnitude,
                Velocity = new Vector2(velocity.x, velocity.z),
                Scale = scale,
                Tint = tint,
                Status = 1,
                Health = health,
                Progress = progress,
                Flags = isFlying ? 1u : 0u,
                SlowMultiplier = 1f,
                Mass = Mathf.Max(0.1f, mass),
                MaxHealth = Mathf.Max(1f, health),
                Armor = Mathf.Max(0f, definition != null ? definition.armor : 0f),
                CurrentArmor = Mathf.Max(0f, definition != null ? definition.armor : 0f),
                ArmorBreakTimer = 0f,
                PhysicalResistance = Mathf.Clamp(definition != null ? definition.physicalResistance : 0f, 0f, 0.95f),
                FireResistance = Mathf.Clamp(definition != null ? definition.fireResistance : 0f, 0f, 0.95f),
                SlowResistance = Mathf.Clamp(definition != null ? definition.slowResistance : 0f, 0f, 0.95f),
                AttackDamage = Mathf.Max(0f, definition != null ? definition.attackDamage : 0f),
                AttackInterval = Mathf.Max(0.15f, definition != null ? definition.attackInterval : 1f),
                WallDamageMultiplier = Mathf.Max(0f, definition != null ? definition.wallDamageMultiplier : 1f),
                AlliedDamageMultiplier = Mathf.Max(0f, definition != null ? definition.alliedDamageMultiplier : 1f),
                CombatFlags = (definition != null && definition.drainsAllies ? 2u : 0u) |
                              (definition != null && definition.cannotBePushed ? 4u : 0u) |
                              (definition != null && definition.passesBlockers ? 8u : 0u) |
                              (definition != null && definition.hordeBody == HordeBody.Brute ? BruteBodyFlag : 0u) |
                              (definition != null && definition.healsEnemies ? ShamanFlag : 0u) |
                              SplashDamageBits(definition),
                DefinitionIndex = (uint)index
            };
        }

        internal void SpawnBatch(AgentState[] states, int count)
        {
            SpawnBatch(states, null, 0, count);
        }

        internal void SpawnBatch(AgentState[] states, Vector4[] controlData, int startIndex, int count)
        {
            if (disposed || states == null)
            {
                return;
            }

            startIndex = Mathf.Clamp(startIndex, 0, capacity);
            if (startIndex >= states.Length)
            {
                return;
            }
            count = Mathf.Clamp(count, 0, Mathf.Min(capacity - startIndex, states.Length - startIndex));
            if (count <= 0)
            {
                return;
            }

            UploadSpawns(states, controlData, startIndex, startIndex, count);
        }

        // D3D12 stages every CPU upload in a 16 MB upload buffer, and a request
        // larger than that removes the device. A 100K crowd needs 17.2 MB of
        // agent state, so large uploads are split below this limit.
        private const int MaximumUploadBytes = 8 * 1024 * 1024;

        private static void UploadInChunks(GraphicsBuffer buffer, AgentState[] data, int source, int destination, int count)
        {
            var perChunk = Mathf.Max(1, MaximumUploadBytes / Marshal.SizeOf<AgentState>());
            for (var offset = 0; offset < count; offset += perChunk)
            {
                buffer.SetData(data, source + offset, destination + offset, Mathf.Min(perChunk, count - offset));
            }
        }

        private void UploadSpawns(AgentState[] states, Vector4[] controlData, int source, int destination, int count)
        {
            var spawnsPerChunk = Mathf.Max(1, MaximumUploadBytes / Marshal.SizeOf<AgentState>());
            if (count > spawnsPerChunk)
            {
                for (var offset = 0; offset < count; offset += spawnsPerChunk)
                {
                    UploadSpawns(states, controlData, source + offset, destination + offset,
                        Mathf.Min(spawnsPerChunk, count - offset));
                }

                return;
            }

            // Upload to read-only staging resources. CPU writes to the live UAVs
            // force the driver to synchronize with movement/contact/draw work.
            spawnStates.SetData(states, source, 0, count);
            var hasControls = controlData != null && controlData.Length >= source + count;
            if (hasControls)
                for (var i = source; i < source + count; i++)
                    maximumDesiredSpeed = Mathf.Max(maximumDesiredSpeed, controlData[i].x);
            if (hasControls) spawnControls.SetData(controlData, source, 0, count);
            compute.SetInt("_SpawnStart", destination);
            compute.SetInt("_SpawnCount", count);
            compute.SetInt("_SpawnHasControls", hasControls ? 1 : 0);
            compute.SetBuffer(spawnKernel, "_SpawnStates", spawnStates);
            compute.SetBuffer(spawnKernel, "_SpawnControls", spawnControls);
            compute.SetBuffer(spawnKernel, "_StatesRead", stateA);
            compute.SetBuffer(spawnKernel, "_StatesWrite", stateB);
            compute.SetBuffer(spawnKernel, "_SpawnControlsWrite", controls);
            compute.Dispatch(spawnKernel, DivideRoundUp(count, ThreadGroupSize), 1, 1);
            activeHighWaterMark = Mathf.Max(activeHighWaterMark, destination + count);
        }

        internal void ReadStatesSynchronous(AgentState[] destination, int count)
        {
            if (disposed || destination == null)
            {
                return;
            }

            count = Mathf.Clamp(count, 0, Mathf.Min(capacity, destination.Length));
            readStates.GetData(destination, 0, 0, count);
        }

        /// <summary>How many corpses have been recorded since this horde began (tests).</summary>
        internal int ReadCorpseCountSynchronous()
        {
            if (disposed || auxiliary == null)
            {
                return 0;
            }

            var cursor = new int[1];
            auxiliary.GetData(cursor, 0, 0, 1);
            return cursor[0];
        }

        internal float CorpseClock => corpseClock;

        /// <summary>Plays corpses on when nothing is left alive to dispatch for.</summary>
        public void AdvanceCorpseClock(float deltaTime)
        {
            if (disposed) return;
            corpseClock += Mathf.Min(Mathf.Max(0f, deltaTime), 0.1f);
            lastSimulationDelta = Mathf.Min(Mathf.Max(0f, deltaTime), 0.1f);
            compute.SetFloat("_CorpseClock", corpseClock);
        }

        /// <summary>Where recorded corpse <paramref name="index"/> comes to rest (tests).</summary>
        internal Vector2 ReadCorpseRestSynchronous(int index)
        {
            if (disposed || auxiliary == null)
            {
                return Vector2.zero;
            }

            var slot = new float[2];
            var raw = new int[2];
            auxiliary.GetData(raw, 0, 1 + capacity * 2 + (index % CorpseCapacity) * CorpseStride + 2, 2);
            slot[0] = System.BitConverter.Int32BitsToSingle(raw[0]);
            slot[1] = System.BitConverter.Int32BitsToSingle(raw[1]);
            return new Vector2(slot[0], slot[1]);
        }

        internal void SynchronizeDiagnostics(uint[] destination)
        {
            if (!disposed && destination != null && destination.Length >= 4)
            {
                diagnostics.GetData(destination, 0, 0, Mathf.Min(DiagnosticsCount, destination.Length));
            }
        }

        internal void ReadDrawArgsSynchronous(uint[] destination)
        {
            if (!disposed && destination != null && destination.Length >= 5)
            {
                indirectArgs.GetData(destination, 0, 0, 5);
            }
        }

        internal void ReadLodDrawArgsSynchronous(uint[] destination)
        {
            if (!disposed && destination != null && destination.Length >= 5)
            {
                lodIndirectArgs.GetData(destination, 0, 0, 5);
            }
        }

        public void SynchronizeDynamicTargets(IReadOnlyList<ICombatTarget> targets)
        {
            if (disposed)
            {
                return;
            }

            seenDynamicTargets.Clear();
            if (targets != null)
            {
                for (var i = 0; i < targets.Count; i++)
                {
                    var target = targets[i];
                    if (!IsLiveTarget(target) || !target.IsAlive || !seenDynamicTargets.Add(target))
                    {
                        continue;
                    }

                    if (!dynamicTargetSlots.TryGetValue(target, out var slot))
                    {
                        if (freeDynamicTargetSlots.Count == 0)
                        {
                            Debug.LogWarning("GPU dynamic target capacity reached; the newest blocker was not registered.");
                            continue;
                        }

                        slot = freeDynamicTargetSlots.Dequeue();
                        var generation = ++dynamicTargetGenerations[slot];
                        if (generation == 0u)
                        {
                            generation = ++dynamicTargetGenerations[slot];
                        }
                        dynamicTargetSlots.Add(target, slot);
                        dynamicTargetOwners[slot] = target;
                        QueueDynamicTargetCommand(target, slot, generation, 1u);
                    }
                    else
                    {
                        QueueDynamicTargetCommand(target, slot, dynamicTargetGenerations[slot], 2u);
                    }
                }
            }

            staleDynamicTargets.Clear();
            foreach (var pair in dynamicTargetSlots)
            {
                if (!seenDynamicTargets.Contains(pair.Key) || !IsLiveTarget(pair.Key) || !pair.Key.IsAlive)
                {
                    staleDynamicTargets.Add(pair.Key);
                }
            }

            for (var i = 0; i < staleDynamicTargets.Count; i++)
            {
                var target = staleDynamicTargets[i];
                if (!dynamicTargetSlots.TryGetValue(target, out var slot))
                {
                    continue;
                }
                QueueDynamicTargetCommand(null, slot, dynamicTargetGenerations[slot], 3u);
                dynamicTargetSlots.Remove(target);
                dynamicTargetOwners[slot] = null;
                freeDynamicTargetSlots.Enqueue(slot);
            }
        }

        private static bool IsLiveTarget(ICombatTarget target)
        {
            return target != null && (!(target is UnityEngine.Object unityObject) || unityObject != null);
        }

        public bool TryGetDynamicTarget(int slot, uint generation, out ICombatTarget target)
        {
            target = null;
            if (slot < 0 || slot >= MaxDynamicTargets || dynamicTargetGenerations[slot] != generation)
            {
                return false;
            }

            target = dynamicTargetOwners[slot];
            return target != null;
        }

        private void QueueDynamicTargetCommand(ICombatTarget target, int slot, uint generation, uint operation)
        {
            if (dynamicTargetCommandCount >= dynamicTargetCommandUpload.Length)
            {
                return;
            }

            if (operation == 3u || !IsLiveTarget(target))
            {
                target = null;
            }
            var position = target != null ? target.Position : Vector3.zero;
            var radius = target != null ? Mathf.Max(0.05f, target.CombatRadius) : 0.05f;
            var axis = Vector2.zero;
            var segmentHalfLength = 0f;
            var halfDepth = radius;
            if (target is IOrientedCombatTarget oriented && oriented.CombatHalfLength > 0f)
            {
                var worldAxis = oriented.CombatAxis;
                axis = new Vector2(worldAxis.x, worldAxis.z);
                if (axis.sqrMagnitude > 0.0001f)
                {
                    axis.Normalize();
                    halfDepth = Mathf.Max(0.05f, oriented.CombatHalfDepth);
                    segmentHalfLength = Mathf.Max(0f, oriented.CombatHalfLength - halfDepth);
                    radius = halfDepth;
                }
            }
            dynamicTargetCommandUpload[dynamicTargetCommandCount++] = new DynamicTargetCommand
            {
                Slot = (uint)slot,
                Generation = generation,
                Operation = operation,
                Kind = target is BeastCharge ? 2u : (target != null ? (uint)target.TargetKind : 0u),
                Position = new Vector2(position.x, position.z),
                Health = target != null ? Mathf.Max(0f, target.CurrentHealth) : 0f,
                MaxHealth = target != null ? Mathf.Max(1f, target.MaximumHealth) : 1f,
                Radius = radius,
                Axis = axis,
                SegmentHalfLength = segmentHalfLength,
                HalfDepth = halfDepth,
                BlockCapacity = target != null ? Mathf.Max(0f, target.BlockCapacity) : 0f,
                Armor = target != null ? Mathf.Max(0f, target.Armor) : 0f,
                PhysicalResistance = target != null ? Mathf.Clamp(target.PhysicalResistance, 0f, 0.95f) : 0f,
                FireResistance = target != null ? Mathf.Clamp(target.FireResistance, 0f, 0.95f) : 0f,
                SlowResistance = target != null ? Mathf.Clamp(target.SlowResistance, 0f, 0.95f) : 0f,
                ThornsDamage = target != null ? Mathf.Max(0f, target.ThornsDamage) : 0f,
                ThornsFraction = target is IThornsFractionTarget thorny ? Mathf.Clamp01(thorny.ThornsFraction) : 0f
            };
        }

        // Tests only: called between the parts of a tick, to time each part on the graphics card.
        internal static Action<string> ProfileMarkForTests;

        public void Dispatch(
            float deltaTime,
            Vector4[] controlData,
            Vector2[] impulseData,
            bool requestReadback = true,
            float contactIterationScale = 1f,
            bool updatePresentation = true,
            bool updateVisibility = true)
        {
            if (disposed)
            {
                return;
            }

            simulationSeconds += Mathf.Max(0f, deltaTime);
            ProfileMarkForTests?.Invoke("before tick");

            var uploadCount = Mathf.Min(activeHighWaterMark, capacity);
            if (controlData != null && uploadCount > 0)
            {
                controls.SetData(controlData, 0, 0, Mathf.Min(uploadCount, controlData.Length));
                for (var i = 0; i < Mathf.Min(uploadCount, controlData.Length); i++)
                    maximumDesiredSpeed = Mathf.Max(maximumDesiredSpeed, controlData[i].x);
            }

            if (impulseData != null && uploadCount > 0)
            {
                impulses.SetData(impulseData, 0, 0, Mathf.Min(uploadCount, impulseData.Length));
            }
            compute.SetInt("_AgentCount", uploadCount);
            compute.SetFloat("_DeltaTime", Mathf.Min(deltaTime, 0.1f));
            corpseClock += Mathf.Min(deltaTime, 0.1f);
            compute.SetFloat("_CorpseClock", corpseClock);
            stunCountSlot = (stunCountSlot + 1) % 3;
            compute.SetInt("_StunCountSlot", stunCountSlot);
            maximumMotionDistance = Mathf.Max(collisionDiameter * 0.4f,
                maximumDesiredSpeed * movementSpeedMultiplier * Mathf.Min(deltaTime, 0.1f) * 1.12f);
            lastSimulationDelta = Mathf.Min(deltaTime, 0.1f);
            compute.SetFloat("_MovementSpeedMultiplier", movementSpeedMultiplier);
            compute.SetFloat("_ShockwavePropagationSpeed", ShockwavePropagationSpeed);
            SetCameraParameters();
            compute.SetBuffer(gridKernel, "_StatesRead", readStates);
            compute.SetBuffer(gridKernel, "_StatesWrite", writeStates);
            DispatchDynamicTargetCommands();
            compute.Dispatch(clearDynamicTargetGridKernel,
                DivideRoundUp(Mathf.Max(cellCount, MaxDynamicTargets), ThreadGroupSize), 1, 1);
            compute.Dispatch(buildDynamicTargetGridKernel, DivideRoundUp(MaxDynamicTargets, ThreadGroupSize), 1, 1);
            DispatchDamageCommands();
            DispatchStatusCommands();
            ProfileMarkForTests?.Invoke("targets, damage, status");
            compute.SetBuffer(simulateKernel, "_StatesInput", readStates);
            compute.SetBuffer(simulateKernel, "_StatesRead", readStates);
            compute.SetBuffer(simulateKernel, "_StatesWrite", writeStates);
            compute.Dispatch(clearKernel, DivideRoundUp(cellCount, ThreadGroupSize), 1, 1);
            compute.Dispatch(clearDiagnosticsKernel, 1, 1, 1);
            compute.Dispatch(gridKernel, Mathf.Max(1, DivideRoundUp(uploadCount, ThreadGroupSize)), 1, 1);
            compute.Dispatch(finalizeActiveKernel, 1, 1, 1);
            ProfileMarkForTests?.Invoke("grid");
            DispatchProjectiles();
            AdvanceShockwaves(Mathf.Min(deltaTime, 0.1f));
            AdvanceBombWaves(Mathf.Min(deltaTime, 0.1f));
            DispatchAreaEffects();
            if (updatePresentation)
            {
                DispatchTargetQueries();
            }
            ProfileMarkForTests?.Invoke("projectiles, area effects, queries");
            // Queries observe the pre-movement state. Bound the cached answer by
            // every fixed-tick displacement before CPU consumption.
            motionTravelBudget += maximumMotionDistance;
            compute.DispatchIndirect(simulateKernel, activeDispatchArgs);
            compute.SetBuffer(resolveDynamicTargetDamageKernel, "_StatesInput", writeStates);
            compute.Dispatch(resolveDynamicTargetDamageKernel, DivideRoundUp(MaxDynamicTargets, ThreadGroupSize), 1, 1);
            ProfileMarkForTests?.Invoke("simulate");
            (readStates, writeStates) = (writeStates, readStates);
            ResolveXpbdContacts(
                uploadCount,
                CrowdSolverProfile.PositionIterations,
                measureOverlaps: true);
            if (updatePresentation)
            {
                if (updateVisibility)
                {
                    RefreshVisibility();
                }
                if (requestReadback)
                {
                    RequestDiagnosticsReadback();
                    RequestEventReadback();
                }
            }
        }

        /// <summary>
        /// Parallel XPBD contact solve. The broad phase uses a compact prefix-sum
        /// grid, so a dense cell cannot silently exclude bodies as the legacy
        /// fixed-capacity grid did. Constraints are generated once per fixed tick;
        /// each Jacobi iteration accumulates integer micro-metre corrections before
        /// applying them, making render-frame batching irrelevant to the result.
        /// </summary>
        private void ResolveXpbdContacts(int uploadCount, int iterationCount, bool measureOverlaps)
        {
            BuildXpbdGrid(uploadCount);
            ProfileMarkForTests?.Invoke("xpbd grid");
            BindXpbdStateBuffers();
            compute.Dispatch(clearXpbdPairsKernel, 1, 1, 1);
            compute.Dispatch(buildXpbdPairsKernel, Mathf.Max(1, DivideRoundUp(uploadCount, ThreadGroupSize)), 1, 1);
            compute.Dispatch(finalizeXpbdPairDispatchKernel, 1, 1, 1);
            compute.DispatchIndirect(prepareXpbdBodiesKernel, activeDispatchArgs);
            ProfileMarkForTests?.Invoke("xpbd pairs");

            LastContactIterationCount = iterationCount;
            for (var iteration = 0; iteration < iterationCount; iteration++)
            {
                // Each Jacobi pass must read the resolved state from the
                // preceding pass. Rebind before the solve rather than before
                // the swap; otherwise every other pass would read stale data.
                BindXpbdStateBuffers();
                compute.SetInt("_XpbdResetLambdas", iteration == 0 ? 1 : 0);
                compute.SetInt("_XpbdFinalizePresentation", iteration == iterationCount - 1 ? 1 : 0);
                // Only the first pass is cleared here: each pass's apply clears for the next, and
                // adds the road edge's correction itself (optimization 2026-11-17).
                if (iteration == 0)
                {
                    compute.DispatchIndirect(clearXpbdCorrectionsKernel, activeDispatchArgs);
                    ProfileMarkForTests?.Invoke("xpbd: clear");
                }
                compute.DispatchIndirect(solveXpbdPairsKernel, xpbdPairDispatchArgs);
                ProfileMarkForTests?.Invoke("xpbd: pairs");
                compute.DispatchIndirect(applyXpbdCorrectionsKernel, activeDispatchArgs);
                ProfileMarkForTests?.Invoke("xpbd: apply");
            }

            ProfileMarkForTests?.Invoke($"xpbd solve x{iterationCount}");
            if (measureOverlaps)
            {
                // Rebuild the capped gameplay-query/render grid, but measure
                // solver correctness from the uncapped compact XPBD buffers.
                RebuildContactGrid(uploadCount);
                BindXpbdStateBuffers();
                compute.Dispatch(measureXpbdGridDiagnosticsKernel,
                    Mathf.Max(1, DivideRoundUp(cellCount, ThreadGroupSize)), 1, 1);
                compute.DispatchIndirect(measureXpbdPairDiagnosticsKernel, xpbdPairDispatchArgs);
                compute.SetBuffer(measureXpbdBodyDiagnosticsKernel, "_StatesRead", readStates);
                compute.DispatchIndirect(measureXpbdBodyDiagnosticsKernel, activeDispatchArgs);
                compute.DispatchIndirect(finalizeXpbdPersistentContactsKernel, activeDispatchArgs);
                ProfileMarkForTests?.Invoke("contact grid, diagnostics");
            }
        }

        private void BuildXpbdGrid(int uploadCount)
        {
            BindXpbdStateBuffers();
            compute.Dispatch(clearXpbdGridKernel, Mathf.Max(1, DivideRoundUp(cellCount, ThreadGroupSize)), 1, 1);
            compute.Dispatch(countXpbdGridKernel, Mathf.Max(1, DivideRoundUp(uploadCount, ThreadGroupSize)), 1, 1);
            compute.Dispatch(scanXpbdGridBlocksKernel, xpbdBlockCount, 1, 1);
            compute.Dispatch(scanXpbdGridBlockTotalsKernel, 1, 1, 1);
            compute.Dispatch(addXpbdGridBlockOffsetsKernel, xpbdBlockCount, 1, 1);
            compute.Dispatch(finalizeXpbdGridKernel, 1, 1, 1);
            compute.Dispatch(scatterXpbdGridKernel, Mathf.Max(1, DivideRoundUp(uploadCount, ThreadGroupSize)), 1, 1);
        }

        private void BindXpbdStateBuffers()
        {
            foreach (var kernel in new[] { countXpbdGridKernel, scatterXpbdGridKernel, buildXpbdPairsKernel,
                         solveXpbdPairsKernel, prepareXpbdBodiesKernel })
            {
                compute.SetBuffer(kernel, "_StatesRead", readStates);
            }
            // The passes correct the states in place (ApplyXpbdCorrections); the other buffer is
            // bound only because the kernel declares _StatesRead.
            compute.SetBuffer(applyXpbdCorrectionsKernel, "_StatesRead", writeStates);
            compute.SetBuffer(applyXpbdCorrectionsKernel, "_StatesWrite", readStates);
            compute.SetBuffer(measureXpbdPairDiagnosticsKernel, "_StatesRead", readStates);
            compute.SetBuffer(measureXpbdPairDiagnosticsKernel, "_DynamicTargetsRead", dynamicTargets);
        }

        private void RebuildContactGrid(int uploadCount)
        {
            compute.SetBuffer(gridKernel, "_StatesRead", readStates);
            compute.SetBuffer(gridKernel, "_StatesWrite", writeStates);
            compute.Dispatch(clearKernel, DivideRoundUp(cellCount, ThreadGroupSize), 1, 1);
            compute.Dispatch(clearDiagnosticsKernel, 1, 1, 1);
            compute.Dispatch(gridKernel, Mathf.Max(1, DivideRoundUp(uploadCount, ThreadGroupSize)), 1, 1);
            compute.Dispatch(finalizeActiveKernel, 1, 1, 1);
        }


        private void DispatchDynamicTargetCommands()
        {
            compute.SetInt("_DynamicTargetCommandCount", dynamicTargetCommandCount);
            if (dynamicTargetCommandCount <= 0)
            {
                return;
            }

            dynamicTargetCommands.SetData(dynamicTargetCommandUpload, 0, 0, dynamicTargetCommandCount);
            compute.Dispatch(applyDynamicTargetCommandsKernel, DivideRoundUp(dynamicTargetCommandCount, ThreadGroupSize), 1, 1);
            dynamicTargetCommandCount = 0;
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
            uint burnSourceId = 0u,
            float poisonSlowMultiplier = 1f,
            float poisonWeakness = 0f)
        {
            if (disposed || queuedProjectiles.Count >= MaxProjectileCommands || damage <= 0f)
            {
                return false;
            }

            if (projectileId == 0u)
            {
                projectileId = CreateProjectileId();
                resetHitCount = true;
            }

            queuedProjectiles.Add(new ProjectileCommand
            {
                Start = new Vector2(start.x, start.z),
                End = new Vector2(end.x, end.z),
                Radius = Mathf.Max(splash ? 0.05f : 0.22f, radius),
                Damage = damage,
                Knockback = Mathf.Max(0f, knockback),
                MaxHits = (uint)Mathf.Max(1, maxHits),
                CanHitFlying = canHitFlying ? 1u : 0u,
                Mode = splash ? 1u : 0u,
                BurnDamagePerSecond = Mathf.Max(0f, burnDamagePerSecond),
                BurnDuration = Mathf.Max(0f, burnDuration),
                MaxBurnStacks = (uint)Mathf.Max(1, maxBurnStacks),
                ProjectileId = projectileId,
                ResetHitCount = resetHitCount ? 1u : 0u,
                // x: share of the damage each next goblin takes; y: multiplier on heavy goblins.
                Padding = new Vector2(Mathf.Clamp(hitDamageKeep, 0.01f, 1f), Mathf.Max(1f, heavyDamageMultiplier)),
                MarkFlags = poison ? 1u : 0u,
                ArmorDamageBonus = Mathf.Max(0f, armorDamageBonus),
                BurnSourceId = burnSourceId,
                PoisonSlowMultiplier = Mathf.Clamp(poisonSlowMultiplier, 0.2f, 1f),
                PoisonWeakness = Mathf.Clamp01(poisonWeakness)
            });
            return true;
        }

        public uint CreateProjectileId()
        {
            var id = nextProjectileId++;
            if (nextProjectileId == 0u)
            {
                nextProjectileId = 1u;
            }
            return id;
        }

        private void DispatchProjectiles()
        {
            var count = queuedProjectiles.Count;
            if (count <= 0)
            {
                compute.SetInt("_ProjectileCommandCount", 0);
                return;
            }

            queuedProjectiles.CopyTo(projectileUpload, 0);
            projectileCommands.SetData(projectileUpload, 0, 0, count);
            compute.SetBuffer(projectileKernel, "_StatesRead", readStates);
            compute.SetInt("_ProjectileCommandCount", count);
            compute.Dispatch(projectileKernel, 1, 1, 1);
            queuedProjectiles.Clear();
        }

        public bool TryGetCachedTarget(Vector3 position, float range, bool canHitFlying, TowerTargetingMode targetingMode, out int index)
        {
            return TryGetCachedTarget(position, range, canHitFlying, targetingMode, out index, out _, out _);
        }

        public bool TryGetSpawnClearance(
            Vector3 position,
            float clearanceRadius,
            int newerThanFrame,
            out bool isClear,
            float requiredSeparation = 0f)
        {
            isClear = false;
            if (disposed)
            {
                return false;
            }

            const bool boundedRoadMotion = false;
            // The answer describes the state before the following predictive tick.
            // Include that bounded travel in the observation disk, while preserving
            // clearanceRadius itself as the actual spawn-to-body separation.
            var queryRange = Mathf.Max(0.05f, clearanceRadius +
                (boundedRoadMotion ? maximumMotionDistance * 1.02f : 0f));
            // A targeting cache's quarter-metre bins are unsafe for occupancy queries.
            var key = new TargetQueryKey(position, queryRange, TowerTargetingMode.Closest, true, -1, true);
            var hasResult = cachedTargets.TryGetValue(key, out var cached);
            var resultAge = hasResult ? Time.unscaledTime - cached.UnscaledTime : float.PositiveInfinity;
            var separation = requiredSeparation > 0 ? requiredSeparation : MaximumPairDiameter;
            var travelSinceQuery = hasResult ? motionTravelBudget - cached.TravelBudget : double.PositiveInfinity;
            var hasFreshResult = hasResult && resultAge <= 0.5f && cached.Frame > newerThanFrame &&
                (!boundedRoadMotion || queryRange - travelSinceQuery >= separation * 1.002f);
            if (!queuedTargetKeys.Contains(key) && pendingTargetQueries.Count < MaxTargetQueries &&
                (!hasFreshResult || resultAge >= 0.05f))
            {
                pendingTargetQueries.Add(new PendingTargetQuery(key, new TargetQuery
                {
                    Position = new Vector2(position.x, position.z),
                    Range = queryRange,
                    Mode = ToGpuTargetingMode(TowerTargetingMode.Closest),
                    CanHitFlying = 1u,
                    ExcludedIndex = -1
                }));
                queuedTargetKeys.Add(key);
            }

            if (!hasFreshResult)
            {
                return false;
            }

            isClear = cached.Index < 0;
            return true;
        }

        public bool TryGetCachedTarget(
            Vector3 position,
            float range,
            bool canHitFlying,
            TowerTargetingMode targetingMode,
            out int index,
            out Vector3 targetPosition,
            out Vector3 targetVelocity,
            int excludedIndex = -1)
        {
            index = -1;
            targetPosition = Vector3.zero;
            targetVelocity = Vector3.zero;
            if (disposed)
            {
                return false;
            }

            var queryRange = float.IsInfinity(range)
                ? gridDiagonal + Vector2.Distance(new Vector2(position.x, position.z), gridCenter)
                : Mathf.Max(0.05f, range);
            var key = new TargetQueryKey(position, queryRange, targetingMode, canHitFlying, excludedIndex);
            var hasFreshResult = cachedTargets.TryGetValue(key, out var cached) && IsFreshTarget(cached);
            var refreshFrameGap = Time.timeScale > 2f ? 1 : 2;
            if (!queuedTargetKeys.Contains(key) && pendingTargetQueries.Count < MaxTargetQueries &&
                (!hasFreshResult || Time.frameCount - cached.Frame >= refreshFrameGap))
            {
                pendingTargetQueries.Add(new PendingTargetQuery(key, new TargetQuery
                {
                    Position = new Vector2(position.x, position.z),
                    Range = queryRange,
                    Mode = ToGpuTargetingMode(targetingMode),
                    CanHitFlying = canHitFlying ? 1u : 0u,
                    ExcludedIndex = excludedIndex
                }));
                queuedTargetKeys.Add(key);
            }

            if (!hasFreshResult)
            {
                return false;
            }

            index = cached.Index;
            targetPosition = new Vector3(cached.Position.x, 0f, cached.Position.y);
            targetVelocity = new Vector3(cached.Velocity.x, 0f, cached.Velocity.y);
            return index >= 0;
        }

        public void InvalidateTargetCache()
        {
            cachedTargets.Clear();
        }

        public void InvalidateTargetCacheKey(
            Vector3 position,
            float range,
            bool canHitFlying,
            TowerTargetingMode targetingMode,
            int excludedIndex = -1)
        {
            if (disposed)
            {
                return;
            }

            var queryRange = float.IsInfinity(range)
                ? gridDiagonal + Vector2.Distance(new Vector2(position.x, position.z), gridCenter)
                : Mathf.Max(0.05f, range);
            var key = new TargetQueryKey(position, queryRange, targetingMode, canHitFlying, excludedIndex);
            cachedTargets.Remove(key);
            if (!queuedTargetKeys.Contains(key) && pendingTargetQueries.Count < MaxTargetQueries)
            {
                pendingTargetQueries.Add(new PendingTargetQuery(key, new TargetQuery
                {
                    Position = new Vector2(position.x, position.z),
                    Range = queryRange,
                    Mode = ToGpuTargetingMode(targetingMode),
                    CanHitFlying = canHitFlying ? 1u : 0u,
                    ExcludedIndex = excludedIndex
                }));
                queuedTargetKeys.Add(key);
            }
        }

        public bool TryQueryTargetImmediate(
            Vector3 position,
            float range,
            bool canHitFlying,
            TowerTargetingMode targetingMode,
            out int index,
            out Vector3 targetPosition,
            out Vector3 targetVelocity,
            int excludedIndex = -1)
        {
            index = -1;
            targetPosition = Vector3.zero;
            targetVelocity = Vector3.zero;
            if (disposed || targetReadbackPending || activeHighWaterMark <= 0)
            {
                return false;
            }

            var queryRange = float.IsInfinity(range)
                ? gridDiagonal + Vector2.Distance(new Vector2(position.x, position.z), gridCenter)
                : Mathf.Max(0.05f, range);
            var key = new TargetQueryKey(position, queryRange, targetingMode, canHitFlying, excludedIndex);
            if (cachedTargets.TryGetValue(key, out var existing) && existing.Frame == Time.frameCount && existing.Index < 0)
            {
                return false;
            }

            if (queuedDamage.Count > 0)
            {
                compute.SetInt("_AgentCount", Mathf.Min(activeHighWaterMark, capacity));
                DispatchDamageCommands();
            }
            targetQueryUpload[0] = new TargetQuery
            {
                Position = new Vector2(position.x, position.z),
                Range = queryRange,
                Mode = ToGpuTargetingMode(targetingMode),
                CanHitFlying = canHitFlying ? 1u : 0u,
                ExcludedIndex = excludedIndex
            };
            targetQueries.SetData(targetQueryUpload, 0, 0, 1);
            compute.SetInt("_QueryCount", 1);
            compute.SetBuffer(targetQueryKernel, "_StatesInput", readStates);
            var queryFrame = Time.frameCount;
            var queryTime = Time.unscaledTime;
            var queryTravelBudget = motionTravelBudget;
            compute.Dispatch(targetQueryKernel, 1, 1, 1);
            targetResults.GetData(singleTargetResultSync, 0, 0, 1);
            var result = singleTargetResultSync[0];
            cachedTargets[key] = new CachedTarget(
                result.Index,
                queryFrame,
                queryTime,
                result.Position,
                result.Velocity,
                result.SecondIndex,
                result.SecondPosition,
                result.SecondVelocity,
                queryTravelBudget);

            index = result.Index;
            targetPosition = new Vector3(result.Position.x, 0f, result.Position.y);
            targetVelocity = new Vector3(result.Velocity.x, 0f, result.Velocity.y);
            return index >= 0;
        }

        public bool TryGetCachedSecondaryTarget(
            Vector3 position,
            float range,
            bool canHitFlying,
            TowerTargetingMode targetingMode,
            out int index,
            out Vector3 targetPosition,
            out Vector3 targetVelocity)
        {
            index = -1;
            targetPosition = Vector3.zero;
            targetVelocity = Vector3.zero;
            var queryRange = float.IsInfinity(range)
                ? gridDiagonal + Vector2.Distance(new Vector2(position.x, position.z), gridCenter)
                : Mathf.Max(0.05f, range);
            var key = new TargetQueryKey(position, queryRange, targetingMode, canHitFlying, -1);
            if (!cachedTargets.TryGetValue(key, out var cached) || !IsFreshTarget(cached) || cached.SecondIndex < 0)
            {
                return false;
            }

            index = cached.SecondIndex;
            targetPosition = new Vector3(cached.SecondPosition.x, 0f, cached.SecondPosition.y);
            targetVelocity = new Vector3(cached.SecondVelocity.x, 0f, cached.SecondVelocity.y);
            return true;
        }

        public void QueueDamage(int index, float damage, Vector3? from = null, float knockback = 0f, float lift = 0f)
        {
            if (disposed || index < 0 || index >= capacity || damage <= 0f)
            {
                return;
            }

            queuedDamage[index] = queuedDamage.TryGetValue(index, out var existing) ? existing + damage : damage;
            if (from.HasValue)
            {
                queuedDamageFrom[index] = new Vector2(from.Value.x, from.Value.z);
            }

            if (knockback > 0f || lift > 0f)
            {
                var prev = queuedDamageImpulse.TryGetValue(index, out var imp) ? imp : Vector2.zero;
                queuedDamageImpulse[index] = new Vector2(Mathf.Max(prev.x, knockback), Mathf.Max(prev.y, lift));
            }
        }

        public void QueueStatus(int index, float slowMultiplier, float slowDuration, float burnDamagePerSecond, float burnDuration, int maxBurnStacks, uint burnSourceId = 0u)
        {
            if (disposed || index < 0 || index >= capacity)
            {
                return;
            }

            queuedStatus.TryGetValue(index, out var command);
            command.Index = (uint)index;
            if (slowDuration > 0f)
            {
                command.SlowMultiplier = command.SlowDuration > 0f
                    ? Mathf.Min(command.SlowMultiplier, Mathf.Clamp(slowMultiplier, 0.05f, 1f))
                    : Mathf.Clamp(slowMultiplier, 0.05f, 1f);
                command.SlowDuration = Mathf.Max(command.SlowDuration, slowDuration);
            }

            if (burnDamagePerSecond > 0f && burnDuration > 0f)
            {
                command.BurnDamagePerSecond = burnDamagePerSecond;
                command.BurnDuration = Mathf.Max(command.BurnDuration, burnDuration);
                command.MaxBurnStacks = (uint)Mathf.Max(1, maxBurnStacks);
                command.BurnApplications++;
                if (burnSourceId != 0u)
                {
                    command.BurnSourceId = burnSourceId;
                }
            }

            queuedStatus[index] = command;
        }

        public bool QueueAreaEffect(
            Vector3 center,
            float radius,
            float damage,
            float knockback,
            int maxTargets,
            float burnDamagePerSecond,
            float burnDuration,
            int maxBurnStacks,
            float slowMultiplier = 1f,
            float slowDuration = 0f,
            float slowCapacity = 0f,
            float knockbackPropagationRadius = 0f,
            float launch = 0f,
            int reportId = 0,
            float maxPushMass = 0f,
            float heal = 0f,
            int skipAgent = -1,
            Vector3 pushAxis = default,
            float pushForward = 1f,
            bool poison = false,
            bool ignoreArmor = false,
            bool heavySlowInsteadOfStun = false,
            uint burnSourceId = 0u,
            float poisonWeakness = 0f,
            bool canHitFlying = true)
        {
            if (disposed || radius <= 0f || queuedAreaEffects.Count >= MaxAreaCommands)
            {
                return false;
            }

            var propagationRadius = Mathf.Max(0f, knockbackPropagationRadius);
            var command = new AreaEffectCommand
            {
                Center = new Vector2(center.x, center.z),
                Radius = radius,
                Damage = Mathf.Max(0f, damage),
                Knockback = Mathf.Max(0f, knockback),
                MaxTargets = (uint)Mathf.Max(0, maxTargets),
                BurnDamagePerSecond = Mathf.Max(0f, burnDamagePerSecond),
                BurnDuration = Mathf.Max(0f, burnDuration),
                MaxBurnStacks = (uint)Mathf.Max(1, maxBurnStacks),
                SlowMultiplier = Mathf.Clamp(slowMultiplier, 0.05f, 1f),
                SlowDuration = Mathf.Max(0f, slowDuration),
                SlowCapacity = Mathf.Max(0f, slowCapacity),
                InnerRadius = 0f,
                Launch = Mathf.Max(0f, launch),
                ReportId = (uint)Mathf.Max(0, reportId),
                MaxPushMass = Mathf.Max(0f, maxPushMass),
                Heal = Mathf.Max(0f, heal),
                SkipAgent = skipAgent >= 0 ? (uint)skipAgent + 1u : 0u,
                PushAxis = new Vector2(pushAxis.x, pushAxis.z).sqrMagnitude > 0.0001f
                    ? new Vector2(pushAxis.x, pushAxis.z).normalized * Mathf.Max(0.1f, pushForward)
                    : Vector2.zero,
                MarkFlags = (poison ? 1u : 0u) | (ignoreArmor ? 2u : 0u) | (heavySlowInsteadOfStun ? 4u : 0u) | (!canHitFlying ? 8u : 0u),
                BurnSourceId = burnSourceId,
                PoisonWeakness = Mathf.Clamp01(poisonWeakness)
            };
            if (propagationRadius > 0f && knockback > 0f && maxTargets == 0)
            {
                var shockwaveKnockback = command.Knockback;
                // The core is a damage-only zone. Surviving enemies outside it are
                // reached by the expanding knockback ring on subsequent frames.
                command.Knockback = 0f;
                command.InnerRadius = -1f;
                pendingShockwaves.Add(new PendingShockwave
                {
                    Center = command.Center,
                    BaseRadius = radius,
                    CurrentRadius = radius,
                    MaximumRadius = radius + propagationRadius,
                    Knockback = shockwaveKnockback
                });
            }

            queuedAreaEffects.Add(command);
            return true;
        }

        public bool TryDequeueEvent(out int index, out uint type)
        {
            return TryDequeueEvent(out index, out type, out _, out _, out _);
        }

        public bool TryDequeueEvent(out int index, out uint type, out float value, out uint generation, out int sourceIndex)
        {
            return TryDequeueEvent(out index, out type, out value, out generation, out sourceIndex, out _);
        }

        public bool TryDequeueEvent(out int index, out uint type, out float value, out uint generation, out int sourceIndex, out float padding)
        {
            if (receivedEvents.Count == 0)
            {
                index = -1;
                type = 0;
                value = 0f;
                generation = 0u;
                sourceIndex = -1;
                padding = 0f;
                return false;
            }

            var hordeEvent = receivedEvents.Dequeue();
            index = (int)hordeEvent.Index;
            type = hordeEvent.Type;
            value = hordeEvent.Value;
            generation = hordeEvent.Generation;
            sourceIndex = hordeEvent.SourceIndex;
            padding = hordeEvent.Padding;
            return true;
        }

        internal void RefreshVisibilityForAudit()
        {
            RefreshVisibility();
        }

        // The player camera pans and zooms in LateUpdate.  Runtime rendering must
        // cull after that movement, otherwise the GPU visibility list describes
        // the previous view and bodies on a distant edge can blink out.
        internal void RefreshVisibilityForRendering()
        {
            RefreshVisibility();
        }

        private void RefreshVisibility()
        {
            SetCameraParameters();
            compute.SetBuffer(cullVisibleKernel, "_StatesInput", readStates);
            compute.Dispatch(clearVisibilityKernel, 1, 1, 1);
            compute.DispatchIndirect(cullVisibleKernel, activeDispatchArgs);
            if (shamanVisualEnabled)
            {
                compute.SetBuffer(collectShamanSnapshotsKernel, "_StatesInput", readStates);
                compute.DispatchIndirect(collectShamanSnapshotsKernel, activeDispatchArgs);
                RequestShamanSnapshotReadback();
            }
            if (corpseVisible != null)
            {
                compute.Dispatch(clearCorpseVisibilityKernel, 1, 1, 1);
                compute.Dispatch(cullCorpsesKernel, DivideRoundUp(CorpseCapacity, ThreadGroupSize), 1, 1);
                compute.Dispatch(cullBruteCorpsesKernel, DivideRoundUp(BruteCorpseCapacity, ThreadGroupSize), 1, 1);
            }
        }

        public void SetPresentationInterpolation(float alpha)
        {
            presentationAlpha = Mathf.Clamp01(alpha);
        }

        public void Draw(Mesh mesh, int layer)
        {
            if (disposed || stableRenderMesh == null || material == null)
            {
                return;
            }

            var skipAnimations = EffectsQuality.SkipAnimations;
            material.SetFloat("_PresentationAlpha", presentationAlpha);
            material.SetFloat("_PresentationLag", (1f - presentationAlpha) * lastSimulationDelta);
            material.SetFloat("_DisableAnimations", skipAnimations ? 1f : 0f);
            if (airShadowMaterial != null)
            {
                airShadowMaterial.SetFloat("_PresentationAlpha", presentationAlpha);
            }
            properties.SetBuffer("_AgentStates", readStates);
            properties.SetBuffer("_VisibleIndices", visibleIndices);
            lodProperties.SetBuffer("_AgentStates", readStates);
            lodProperties.SetBuffer("_VisibleIndices", visibleIndices);
            variantProperties.SetBuffer("_AgentStates", readStates);
            variantProperties.SetBuffer("_VisibleIndices", visibleIndices);
            variantLodProperties.SetBuffer("_AgentStates", readStates);
            variantLodProperties.SetBuffer("_VisibleIndices", visibleIndices);
            tinyProperties.SetBuffer("_AgentStates", readStates);
            tinyShadowProperties.SetBuffer("_AgentStates", readStates);
            tinyProperties.SetBuffer("_VisibleIndices", visibleIndices);
            tinyShadowProperties.SetBuffer("_VisibleIndices", visibleIndices);
            variantTinyProperties.SetBuffer("_AgentStates", readStates);
            variantTinyShadowProperties.SetBuffer("_AgentStates", readStates);
            variantTinyProperties.SetBuffer("_VisibleIndices", visibleIndices);
            variantTinyShadowProperties.SetBuffer("_VisibleIndices", visibleIndices);
            if (!skipAnimations && corpseMaterial != null)
            {
                corpseMaterial.SetFloat("_CorpseClock", corpseClock - (1f - presentationAlpha) * lastSimulationDelta);
                if (stunMarkMaterial != null)
                {
                    stunMarkMaterial.SetBuffer("_AgentStates", readStates);
                    stunMarkMaterial.SetFloat("_PresentationAlpha", presentationAlpha);
                    stunMarkMaterial.SetInt("_StunCountSlot", stunCountSlot);
                    stunMarkMaterial.SetFloat("_StarCap", EffectsQuality.StunStarCap);
                    Graphics.DrawMeshInstancedIndirect(stunMarkMesh, 0, stunMarkMaterial, drawBounds, stunMarkArgs, 0, null,
                        ShadowCastingMode.Off, false, layer);
                }

                Graphics.DrawMeshInstancedIndirect(
                    corpseMesh,
                    0,
                    corpseMaterial,
                    drawBounds,
                    corpseArgs,
                    0,
                    corpseVisible != null ? corpseFarProperties : null,
                    ShadowCastingMode.Off,
                    false,
                    layer);
                if (corpseVisible != null)
                {
                    Graphics.DrawMeshInstancedIndirect(corpseTinyMesh, 0, corpseMaterial, drawBounds, corpseTinyArgs, 0,
                        corpseTinyProperties, ShadowCastingMode.Off, false, layer);
                    Graphics.DrawMeshInstancedIndirect(corpseNearMesh, 0, corpseMaterial, drawBounds, corpseNearArgs, 0,
                        corpseNearProperties, ShadowCastingMode.Off, false, layer);
                }
                if (bruteCorpseMaterial != null)
                {
                    bruteCorpseMaterial.SetFloat("_CorpseClock", corpseClock - (1f - presentationAlpha) * lastSimulationDelta);
                    Graphics.DrawMeshInstancedIndirect(bruteCorpseMesh, 0, bruteCorpseMaterial, drawBounds, bruteCorpseArgs, 0,
                        bruteCorpseFarProperties, ShadowCastingMode.Off, false, layer);
                    Graphics.DrawMeshInstancedIndirect(bruteCorpseNearMesh, 0, bruteCorpseMaterial, drawBounds, bruteCorpseNearArgs, 0,
                        bruteCorpseNearProperties, ShadowCastingMode.Off, false, layer);
                }
                if (dustMaterial != null)
                {
                    dustMaterial.SetFloat("_CorpseClock", corpseClock - (1f - presentationAlpha) * lastSimulationDelta);
                    Graphics.DrawMeshInstancedIndirect(dustMesh, 0, dustMaterial, drawBounds, dustArgs, 0, null,
                        ShadowCastingMode.Off, false, layer);
                }
            }
            Graphics.DrawMeshInstancedIndirect(
                stableRenderMesh,
                0,
                material,
                drawBounds,
                indirectArgs,
                0,
                properties,
                ShadowCastingMode.Off,
                false,
                layer);
            Graphics.DrawMeshInstancedIndirect(
                lowDetailMesh,
                0,
                material,
                drawBounds,
                lodIndirectArgs,
                0,
                lodProperties,
                ShadowCastingMode.Off,
                false,
                layer);
            if (hasBruteModel)
            {
                Graphics.DrawMeshInstancedIndirect(variantRenderMesh, 0, material, drawBounds, variantIndirectArgs, 0,
                    variantProperties, ShadowCastingMode.Off, false, layer);
                Graphics.DrawMeshInstancedIndirect(variantLodRenderMesh, 0, material, drawBounds, variantLodIndirectArgs, 0,
                    variantLodProperties, ShadowCastingMode.Off, false, layer);
            }
            if (tinyRenderMesh != null)
            {
                Graphics.DrawMeshInstancedIndirect(tinyRenderMesh, 0, material, drawBounds, tinyIndirectArgs, 0,
                    tinyProperties, ShadowCastingMode.Off, false, layer);
            }
            if (variantTinyRenderMesh != null)
            {
                Graphics.DrawMeshInstancedIndirect(variantTinyRenderMesh, 0, material, drawBounds, variantTinyIndirectArgs, 0,
                    variantTinyProperties, ShadowCastingMode.Off, false, layer);
            }
            if (airShadowMaterial != null)
            {
                Graphics.DrawMeshInstancedIndirect(stableRenderMesh, 0, airShadowMaterial, drawBounds, indirectArgs, 0, properties,
                    ShadowCastingMode.Off, false, layer);
                Graphics.DrawMeshInstancedIndirect(lowDetailMesh, 0, airShadowMaterial, drawBounds, lodIndirectArgs, 0, lodProperties,
                    ShadowCastingMode.Off, false, layer);
                if (hasBruteModel)
                {
                    Graphics.DrawMeshInstancedIndirect(variantRenderMesh, 0, airShadowMaterial, drawBounds, variantIndirectArgs, 0,
                        variantProperties, ShadowCastingMode.Off, false, layer);
                    Graphics.DrawMeshInstancedIndirect(variantLodRenderMesh, 0, airShadowMaterial, drawBounds, variantLodIndirectArgs, 0,
                        variantLodProperties, ShadowCastingMode.Off, false, layer);
                }
                if (tinyRenderMesh != null)
                {
                    Graphics.DrawMeshInstancedIndirect(tinyShadowMesh != null ? tinyShadowMesh : tinyRenderMesh, 0, airShadowMaterial,
                        drawBounds, tinyIndirectArgs, TinyShadowArgsOffset, tinyShadowProperties, ShadowCastingMode.Off, false, layer);
                }
                if (variantTinyRenderMesh != null)
                {
                    Graphics.DrawMeshInstancedIndirect(variantTinyShadowMesh != null ? variantTinyShadowMesh : variantTinyRenderMesh, 0,
                        airShadowMaterial, drawBounds, variantTinyIndirectArgs, TinyShadowArgsOffset, variantTinyShadowProperties,
                        ShadowCastingMode.Off, false, layer);
                }
            }
        }

        public void SetVisualScaleMultiplier(float multiplier)
        {
            multiplier = Mathf.Clamp(multiplier, 0.1f, 2f);
            properties.SetFloat("_VisualScaleMultiplier", multiplier);
            lodProperties.SetFloat("_VisualScaleMultiplier", multiplier * FarLodVisibilityScale);
            variantProperties.SetFloat("_VisualScaleMultiplier", multiplier);
            variantLodProperties.SetFloat("_VisualScaleMultiplier", multiplier * (hasBruteModel ? FarLodVisibilityScale : 1f));
            tinyProperties.SetFloat("_VisualScaleMultiplier", multiplier * FarLodVisibilityScale);
            tinyShadowProperties.SetFloat("_VisualScaleMultiplier", multiplier * FarLodVisibilityScale);
            variantTinyProperties.SetFloat("_VisualScaleMultiplier", multiplier * (hasBruteModel ? FarLodVisibilityScale : 1f));
            variantTinyShadowProperties.SetFloat("_VisualScaleMultiplier", multiplier * (hasBruteModel ? FarLodVisibilityScale : 1f));
            if (corpseMaterial != null) corpseMaterial.SetFloat("_VisualScaleMultiplier", multiplier);
            if (bruteCorpseMaterial != null) bruteCorpseMaterial.SetFloat("_VisualScaleMultiplier", multiplier);
            if (stunMarkMaterial != null) stunMarkMaterial.SetFloat("_VisualScaleMultiplier", multiplier);
        }

        // Three small four-pointed stars around a unit circle on the ground plane; the shader
        // spins and rocks the ring above a stunned goblin's head.
        // DustPuffs unit quads, all at the origin: HordeDust.shader places and faces each one.
        private static Mesh CreateDustMesh()
        {
            var vertices = new Vector3[DustPuffs * 4];
            var uvs = new Vector2[DustPuffs * 4];
            var indices = new int[DustPuffs * 6];
            for (var puff = 0; puff < DustPuffs; puff++)
            {
                var v = puff * 4;
                uvs[v] = new Vector2(0f, 0f);
                uvs[v + 1] = new Vector2(1f, 0f);
                uvs[v + 2] = new Vector2(1f, 1f);
                uvs[v + 3] = new Vector2(0f, 1f);
                var i = puff * 6;
                indices[i] = v;
                indices[i + 1] = v + 2;
                indices[i + 2] = v + 1;
                indices[i + 3] = v;
                indices[i + 4] = v + 3;
                indices[i + 5] = v + 2;
            }

            var mesh = new Mesh { name = "Horde Dust", vertices = vertices, uv = uvs };
            mesh.SetIndices(indices, MeshTopology.Triangles, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 10000f);
            return mesh;
        }

        private static Mesh CreateStunStarsMesh()
        {
            const int stars = 3;
            const float outer = 0.34f;
            const float inner = 0.12f;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (var star = 0; star < stars; star++)
            {
                var angle = star * Mathf.PI * 2f / stars;
                var center = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var centerIndex = vertices.Count;
                vertices.Add(center);
                for (var point = 0; point < 8; point++)
                {
                    var pointAngle = point * Mathf.PI / 4f + angle;
                    var radius = point % 2 == 0 ? outer : inner;
                    vertices.Add(center + new Vector3(Mathf.Cos(pointAngle), 0f, Mathf.Sin(pointAngle)) * radius);
                }

                for (var point = 0; point < 8; point++)
                {
                    triangles.Add(centerIndex);
                    triangles.Add(centerIndex + 1 + (point + 1) % 8);
                    triangles.Add(centerIndex + 1 + point);
                }
            }

            var mesh = new Mesh { name = "HordeStunStars" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// A corpse draw's arguments for `mesh`, its instance count left to the GPU.
        private static GraphicsBuffer NewCorpseArgs(Mesh mesh)
        {
            var args = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 5, sizeof(uint));
            args.SetData(new[] { mesh.GetIndexCount(0), 0u, mesh.GetIndexStart(0), (uint)mesh.GetBaseVertex(0), 0u });
            return args;
        }

        // The highest vertex of a mesh (the brute's head, for its fall).
        private static int TopVertex(Mesh mesh)
        {
            var vertices = mesh.vertices;
            var top = 0;
            for (var v = 1; v < vertices.Length; v++)
            {
                if (vertices[v].y > vertices[top].y)
                {
                    top = v;
                }
            }

            return top;
        }

        /// The shape a dead goblin is drawn with. Today it is the placeholder body, tipped over
        /// and squashed. When the real goblin model arrives, pass its mesh (or a ready-made
        /// lying pose of it) here: <paramref name="lieAngle"/> is how far the shader tips a
        /// standing mesh over (0 for a mesh that already lies down), <paramref name="flatten"/>
        /// squashes it vertically (1 keeps the model's own shape). The corpse slot also keeps
        /// the goblin kind and how it died (burned, poisoned) for a per-kind or charred look.
        /// </summary>
        public void SetCorpseMesh(Mesh mesh, float lieAngle = 90f, float flatten = 0.55f)
        {
            if (mesh == null || corpseArgs == null || corpseMaterial == null)
            {
                return;
            }

            corpseMesh = mesh;
            corpseDrawArgs[0] = mesh.GetIndexCount(0);
            corpseDrawArgs[2] = mesh.GetIndexStart(0);
            corpseDrawArgs[3] = (uint)mesh.GetBaseVertex(0);
            // Leave the instance count (element 1) to the GPU.
            corpseArgs.SetData(corpseDrawArgs, 0, 0, 1);
            corpseArgs.SetData(corpseDrawArgs, 2, 2, 2);
            corpseMaterial.SetFloat("_LieAngle", lieAngle);
            corpseMaterial.SetFloat("_Flatten", flatten);
            // The shader tips the body over around its middle and rests it on its side.
            var bounds = mesh.bounds;
            corpseMaterial.SetFloat("_BodyHeight", Mathf.Max(0.01f, bounds.max.y));
            corpseMaterial.SetFloat("_BodyRadius", Mathf.Max(0.01f, Mathf.Max(bounds.extents.x, bounds.extents.z)));
        }

        public void SetSpeedColorMode(bool enabled)
        {
            material.SetFloat("_UseSpeedColors", enabled ? 1f : 0f);
        }

        public void SetCollisionDiameter(float diameter)
        {
            collisionDiameter = Mathf.Max(0.1f, diameter);
            compute.SetFloat("_CollisionDiameter", collisionDiameter);
        }

        internal void SetXpbdPerBodyRadius(bool enabled)
        {
            xpbdUsesPerBodyRadius = enabled;
            compute.SetInt("_XpbdUsePerBodyRadius", enabled ? 1 : 0);
        }

        internal float GetPhysicalBodyRadius(AgentState state) => xpbdUsesPerBodyRadius
            ? Mathf.Max(collisionDiameter * 0.5f,
                state.Scale * Mathf.Clamp(solverProfile.bodyRadiusPerVisualScale, 0.1f, 1f))
            : collisionDiameter * 0.5f;

        public void SetStationaryArena(
            bool enabled,
            bool randomMovement = false,
            bool centerSeeking = false,
            Vector3 center = default)
        {
            centerSeekingArena = enabled && centerSeeking;
            stationaryArena = enabled;
            compute.SetInt("_StationaryHorde", enabled ? 1 : 0);
            compute.SetInt("_RandomArenaMovement", enabled && randomMovement ? 1 : 0);
            compute.SetInt("_CenterSeekingArena", enabled && centerSeeking ? 1 : 0);
            compute.SetVector("_ArenaCenter", new Vector4(center.x, center.z, 0f, 0f));
            compute.SetInt("_ExitEnabled", enabled ? 0 : 1);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            LiveSimulations.Remove(this);
            // Domain reload can otherwise release a GraphicsBuffer while one of
            // its callbacks is still copying native data into managed memory.
            AsyncGPUReadback.WaitAllRequests();
            stateA?.Dispose();
            stateB?.Dispose();
            spawnStates?.Dispose();
            spawnControls?.Dispose();
            spatialStates?.Dispose();
            controls?.Dispose();
            impulses?.Dispose();
            flowVectors?.Dispose();
            flowData?.Dispose();
            cellCounts?.Dispose();
            cellAgents?.Dispose();
            indirectArgs?.Dispose();
            diagnostics?.Dispose();
            targetQueries?.Dispose();
            targetResults?.Dispose();
            damageCommands?.Dispose();
            statusCommands?.Dispose();
            areaEffectCommands?.Dispose();
            projectileCommands?.Dispose();
            projectileHitCounts?.Dispose();
            agentLastProjectileIds?.Dispose();
            hordeEvents?.Dispose();
            eventCount?.Dispose();
            dynamicTargets?.Dispose();
            dynamicTargetCommands?.Dispose();
            dynamicTargetCellCounts?.Dispose();
            dynamicTargetCellIndices?.Dispose();
            dynamicTargetActiveIndices?.Dispose();
            dynamicTargetActiveCount?.Dispose();
            dynamicTargetBlockedMass?.Dispose();
            dynamicTargetDamage?.Dispose();
            dynamicTargetLastAttacker?.Dispose();
            visibleIndices?.Dispose();
            shamanSnapshots?.Dispose();
            shamanSnapshotCount?.Dispose();
            lodIndirectArgs?.Dispose();
            variantIndirectArgs?.Dispose();
            variantLodIndirectArgs?.Dispose();
            tinyIndirectArgs?.Dispose();
            variantTinyIndirectArgs?.Dispose();
            activeIndices?.Dispose();
            xpbdCellCounts?.Dispose();
            xpbdCellOffsets?.Dispose();
            xpbdCellCursors?.Dispose();
            xpbdCellAgents?.Dispose();
            xpbdBlockSums?.Dispose();
            xpbdBlockOffsets?.Dispose();
            xpbdPairs?.Dispose();
            xpbdPairCount?.Dispose();
            xpbdPairDispatchArgs?.Dispose();
            auxiliary?.Dispose();
            corpseArgs?.Dispose();
            corpseVisible?.Dispose();
            corpseTinyArgs?.Dispose();
            corpseNearArgs?.Dispose();
            bruteCorpseVisible?.Dispose();
            bruteCorpseNearArgs?.Dispose();
            dustArgs?.Dispose();
            if (dustMaterial != null) UnityEngine.Object.Destroy(dustMaterial);
            if (dustMesh != null) UnityEngine.Object.Destroy(dustMesh);
            stunMarkArgs?.Dispose();
            if (stunMarkMaterial != null) UnityEngine.Object.Destroy(stunMarkMaterial);
            if (stunMarkMesh != null) UnityEngine.Object.Destroy(stunMarkMesh);
            if (corpseMaterial != null) UnityEngine.Object.Destroy(corpseMaterial);
            if (bruteCorpseMaterial != null) UnityEngine.Object.Destroy(bruteCorpseMaterial);
            bruteCorpseArgs?.Dispose();
            if (airShadowMaterial != null) UnityEngine.Object.Destroy(airShadowMaterial);
            xpbdCorrectionX?.Dispose();
            xpbdBodyA?.Dispose();
            xpbdBodyB?.Dispose();
            xpbdBodyC?.Dispose();
            xpbdCorrectionY?.Dispose();
            xpbdCorrectionCounts?.Dispose();
            xpbdWallLambdas?.Dispose();
            xpbdGridFailures?.Dispose();
            xpbdDeepContactMarked?.Dispose();
            xpbdDeepContactTicks?.Dispose();
            activeDispatchArgs?.Dispose();
            if (compute != null)
            {
                UnityEngine.Object.Destroy(compute);
            }

            if (material != null)
            {
                UnityEngine.Object.Destroy(material);
            }
        }

        private void RequestDiagnosticsReadback()
        {
            if (Time.unscaledTime < nextDiagnosticsReadbackTime)
            {
                return;
            }

            nextDiagnosticsReadbackTime = Time.unscaledTime + ReadbackInterval;

            if (!diagnosticsReadbackPending)
            {
                diagnosticsReadbackPending = true;
                var sampleSimulationSeconds = simulationSeconds;
                AsyncGPUReadback.Request(diagnostics, request =>
                {
                    diagnosticsReadbackPending = false;
                    if (disposed || request.hasError)
                    {
                        return;
                    }

                    var data = request.GetData<uint>();
                    if (data.Length >= 4)
                    {
                        OverflowCellCount = data[0];
                        DroppedAgentCount = data[1];
                        MaximumCellOccupancy = data[2];
                        GpuActiveCount = data[3];
                        VisibleAgentCount = data.Length >= 5 ? data[4] : GpuActiveCount;
                        OverlapPairCount = data.Length >= 6 ? data[5] : 0u;
                        MaximumOverlapFraction = data.Length >= 7 ? data[6] / 1000000f : 0f;
                        OrdinaryBackwardStepCount = data.Length >= 8 ? data[7] : 0u;
                        MaximumOrdinaryBacktrack = data.Length >= 9 ? data[8] / 1000000f : 0f;
                        NormalizedNeighborSpacing = data.Length >= 11 && data[10] > 0u
                            ? data[9] / (data[10] * 1000f)
                            : 0f;
                        ActiveContactPairCount = data.Length >= 12 ? data[11] : 0u;
                        ShallowContactPairCount = data.Length >= 13 ? data[12] : 0u;
                        DeepOverlapPairCount = data.Length >= 14 ? data[13] : 0u;
                        GridCapacityFailureCount = data.Length >= 15 ? data[14] : 0u;
                        PersistentDeepContactBodyCount = data.Length >= 16 ? data[15] : 0u;
                        DeepDiskContactPairCount = data.Length >= 17 ? data[16] : 0u;
                        DeepBlockerContactCount = data.Length >= 18 ? data[17] : 0u;
                        DeepWallContactCount = data.Length >= 19 ? data[18] : 0u;
                        var elapsedSimulation = Mathf.Max(0f,
                            (float)(sampleSimulationSeconds - lastDiagnosticsSimulationSeconds));
                        DeepContactDurationSeconds = PersistentDeepContactBodyCount > 0u
                            ? DeepContactDurationSeconds + elapsedSimulation
                            : 0f;
                        lastDiagnosticsSimulationSeconds = sampleSimulationSeconds;
                    }
                });
            }

        }

        private void DispatchDamageCommands()
        {
            if (queuedDamage.Count == 0)
            {
                compute.SetInt("_DamageCommandCount", 0);
                return;
            }

            var count = 0;
            foreach (var pair in queuedDamage)
            {
                var imp = queuedDamageImpulse.TryGetValue(pair.Key, out var queuedImp) ? queuedImp : Vector2.zero;
                damageUpload[count++] = new DamageCommand
                {
                    Index = (uint)pair.Key,
                    Damage = pair.Value,
                    Padding = queuedDamageFrom.TryGetValue(pair.Key, out var from) ? from : NoHitSource,
                    Knockback = imp.x,
                    Lift = imp.y
                };
            }

            queuedDamage.Clear();
            queuedDamageFrom.Clear();
            queuedDamageImpulse.Clear();
            damageCommands.SetData(damageUpload, 0, 0, count);
            compute.SetInt("_DamageCommandCount", count);
            compute.SetBuffer(damageKernel, "_StatesRead", readStates);
            compute.SetBuffer(damageKernel, "_StatesWrite", writeStates);
            compute.Dispatch(damageKernel, DivideRoundUp(count, ThreadGroupSize), 1, 1);
        }

        private void DispatchStatusCommands()
        {
            if (queuedStatus.Count == 0)
            {
                compute.SetInt("_StatusCommandCount", 0);
                return;
            }

            var count = 0;
            foreach (var pair in queuedStatus)
            {
                statusUpload[count++] = pair.Value;
            }

            queuedStatus.Clear();
            statusCommands.SetData(statusUpload, 0, 0, count);
            compute.SetInt("_StatusCommandCount", count);
            compute.SetBuffer(statusKernel, "_StatesRead", readStates);
            compute.Dispatch(statusKernel, DivideRoundUp(count, ThreadGroupSize), 1, 1);
        }

        private void DispatchAreaEffects()
        {
            var count = Mathf.Min(queuedAreaEffects.Count, MaxAreaCommands);
            if (count == 0)
            {
                compute.SetInt("_AreaCommandCount", 0);
                return;
            }

            for (var i = 0; i < count; i++)
            {
                areaEffectUpload[i] = queuedAreaEffects[i];
            }

            queuedAreaEffects.RemoveRange(0, count);
            areaEffectCommands.SetData(areaEffectUpload, 0, 0, count);
            compute.SetBuffer(areaEffectKernel, "_StatesRead", readStates);
            compute.SetBuffer(unlimitedAreaEffectsKernel, "_StatesRead", readStates);
            compute.SetInt("_AreaCommandCount", count);
            compute.Dispatch(areaEffectKernel, 1, 1, 1);
            compute.DispatchIndirect(unlimitedAreaEffectsKernel, activeDispatchArgs);
        }

        /// <summary>
        /// A bomb (user, 2026-11-14): everything within coreRadius takes coreDamage and is thrown as
        /// a blast throws; then a wave spreads out to reach at BombWaveSpeed, and each body it passes
        /// takes damage falling from edgeDamage at the core's edge to nothing at reach, and is
        /// pushed straight out, hardest near the core. The pushed shove the ones behind them.
        /// </summary>
        public bool QueueBomb(Vector3 center, float coreRadius, float reach, float coreDamage, float edgeDamage,
            float coreKnockback, float waveKnockback, float coreLaunch, float waveLaunch)
        {
            if (disposed || coreRadius <= 0f ||
                !QueueAreaEffect(center, coreRadius, coreDamage, coreKnockback, 0, 0f, 0f, 1, launch: coreLaunch))
            {
                return false;
            }

            if (reach > coreRadius)
            {
                pendingBombWaves.Add(new PendingBombWave
                {
                    Center = new Vector2(center.x, center.z),
                    CoreRadius = coreRadius,
                    CurrentRadius = coreRadius,
                    Reach = reach,
                    EdgeDamage = Mathf.Max(0f, edgeDamage),
                    Knockback = Mathf.Max(0f, waveKnockback),
                    Launch = Mathf.Max(0f, waveLaunch)
                });
            }

            return true;
        }

        private void AdvanceBombWaves(float deltaTime)
        {
            for (var i = pendingBombWaves.Count - 1; i >= 0; i--)
            {
                var wave = pendingBombWaves[i];
                var nextRadius = Mathf.Min(wave.Reach, wave.CurrentRadius + BombWaveSpeed * deltaTime);
                if (queuedAreaEffects.Count < MaxAreaCommands)
                {
                    queuedAreaEffects.Add(new AreaEffectCommand
                    {
                        Center = wave.Center,
                        Radius = nextRadius,
                        Damage = wave.EdgeDamage,
                        Knockback = wave.Knockback,
                        MaxTargets = 0u,
                        MaxBurnStacks = 1u,
                        SlowMultiplier = 1f,
                        // A little behind the front too, so a body walking in fast is not skipped;
                        // the kernel hits each body only once.
                        InnerRadius = Mathf.Max(wave.CoreRadius, wave.CurrentRadius - 1f),
                        Launch = wave.Launch,
                        FalloffStart = wave.CoreRadius,
                        FalloffEnd = wave.Reach
                    });
                }

                wave.CurrentRadius = nextRadius;
                if (nextRadius >= wave.Reach - 0.001f)
                {
                    pendingBombWaves.RemoveAt(i);
                }
                else
                {
                    pendingBombWaves[i] = wave;
                }
            }
        }

        private void AdvanceShockwaves(float deltaTime)
        {
            // Level 7 spans 120 world units across. Starting at the 10-unit core,
            // this crosses the remaining 110 units in 5.5 seconds.
            const float catchupMargin = 1.5f;
            for (var i = pendingShockwaves.Count - 1; i >= 0; i--)
            {
                var wave = pendingShockwaves[i];
                var nextRadius = Mathf.Min(
                    wave.MaximumRadius,
                    wave.CurrentRadius + ShockwavePropagationSpeed * deltaTime);
                if (nextRadius > wave.CurrentRadius && queuedAreaEffects.Count < MaxAreaCommands)
                {
                    var progress = Mathf.InverseLerp(wave.BaseRadius, wave.MaximumRadius, nextRadius);
                    queuedAreaEffects.Add(new AreaEffectCommand
                    {
                        Center = wave.Center,
                        Radius = nextRadius,
                        Knockback = wave.Knockback * Mathf.Lerp(0.78f, 0.55f, progress),
                        MaxTargets = 0u,
                        MaxBurnStacks = 1u,
                        SlowMultiplier = 1f,
                        // Fast inward movement can cross a sub-frame-thin ring.
                        // A small trailing overlap guarantees one contact without
                        // changing the visible leading edge or maximum reach.
                        InnerRadius = Mathf.Max(wave.BaseRadius, wave.CurrentRadius - catchupMargin)
                    });
                }

                wave.CurrentRadius = nextRadius;
                if (nextRadius >= wave.MaximumRadius - 0.001f)
                {
                    pendingShockwaves.RemoveAt(i);
                }
                else
                {
                    pendingShockwaves[i] = wave;
                }
            }
        }

        private void RequestShamanSnapshotReadback()
        {
            if (disposed || shamanCountReadbackPending || shamanDataReadbackPending)
            {
                return;
            }

            shamanCountReadbackPending = true;
            AsyncGPUReadback.Request(shamanSnapshotCount, request =>
            {
                shamanCountReadbackPending = false;
                if (disposed || request.hasError)
                {
                    return;
                }

                var countData = request.GetData<uint>();
                if (countData.Length == 0)
                {
                    latestShamanSnapshotCount = 0;
                    return;
                }

                var count = (int)Math.Min(countData[0], (uint)ShamanSnapshotCapacity);
                if (count <= 0)
                {
                    latestShamanSnapshotCount = 0;
                    return;
                }

                shamanDataReadbackPending = true;
                var stride = Marshal.SizeOf<ShamanSnapshot>();
                AsyncGPUReadback.Request(shamanSnapshots, count * stride, 0, dataRequest =>
                {
                    shamanDataReadbackPending = false;
                    if (disposed || dataRequest.hasError)
                    {
                        return;
                    }

                    var data = dataRequest.GetData<ShamanSnapshot>();
                    var n = Math.Min(data.Length, ShamanSnapshotCapacity);
                    for (var i = 0; i < n; i++)
                    {
                        latestShamanSnapshots[i] = data[i];
                    }
                    latestShamanSnapshotCount = n;
                });
            });
        }

        private void RequestEventReadback()
        {
            if (eventCountReadbackPending || eventDataReadbackPending)
            {
                return;
            }

            if (EffectsQuality.SkipAnimations)
            {
                eventCount.GetData(eventCountSyncBuffer, 0, 0, 1);
                var availableCount = Math.Min(eventCountSyncBuffer[0], (uint)eventCapacity);
                if (availableCount <= processedEventCount)
                {
                    return;
                }

                var newCount = (int)(availableCount - processedEventCount);
                if (eventDataSyncBuffer.Length < newCount)
                {
                    eventDataSyncBuffer = new HordeEvent[Math.Max(newCount, eventDataSyncBuffer.Length * 2)];
                }

                hordeEvents.GetData(eventDataSyncBuffer, 0, (int)processedEventCount, newCount);
                for (var i = 0; i < newCount; i++)
                {
                    receivedEvents.Enqueue(eventDataSyncBuffer[i]);
                }

                processedEventCount += (uint)newCount;
                return;
            }

            eventCountReadbackPending = true;
            AsyncGPUReadback.Request(eventCount, request =>
            {
                eventCountReadbackPending = false;
                if (disposed || request.hasError)
                {
                    return;
                }

                var countData = request.GetData<uint>();
                if (countData.Length == 0)
                {
                    return;
                }

                var availableCount = Math.Min(countData[0], (uint)eventCapacity);
                if (availableCount <= processedEventCount)
                {
                    return;
                }

                var newCount = (int)(availableCount - processedEventCount);
                var stride = Marshal.SizeOf<HordeEvent>();
                eventDataReadbackPending = true;
                AsyncGPUReadback.Request(hordeEvents, newCount * stride, (int)processedEventCount * stride, eventRequest =>
                {
                    eventDataReadbackPending = false;
                    if (disposed || eventRequest.hasError)
                    {
                        return;
                    }

                    var events = eventRequest.GetData<HordeEvent>();
                    for (var i = 0; i < events.Length; i++)
                    {
                        receivedEvents.Enqueue(events[i]);
                    }

                    processedEventCount += (uint)events.Length;
                });
            });
        }

        // A target answer is fresh for 8 frames, or for TargetAnswerSeconds when frames are faster
        // than that: the game runs uncapped, and at a thousand frames a second the GPU's answer
        // arrived already 8 frames old, so towers barely found targets (2026-11-09).
        private const float TargetAnswerSeconds = 0.12f;

        private static bool IsFreshTarget(CachedTarget cached)
        {
            return Time.frameCount - cached.Frame <= 8 || Time.unscaledTime - cached.UnscaledTime <= TargetAnswerSeconds;
        }

        private void DispatchTargetQueries()
        {
            if (targetReadbackPending || pendingTargetQueries.Count == 0)
            {
                return;
            }

            var queryCount = Mathf.Min(MaxTargetQueries, pendingTargetQueries.Count);
            for (var i = 0; i < queryCount; i++)
            {
                targetQueryUpload[i] = pendingTargetQueries[i].Query;
                inFlightTargetKeys[i] = pendingTargetQueries[i].Key;
            }

            pendingTargetQueries.RemoveRange(0, queryCount);
            targetQueries.SetData(targetQueryUpload, 0, 0, queryCount);
            compute.SetInt("_QueryCount", queryCount);
            compute.SetBuffer(targetQueryKernel, "_StatesInput", readStates);
            var queryFrame = Time.frameCount;
            var queryTime = Time.unscaledTime;
            var queryTravelBudget = motionTravelBudget;
            compute.Dispatch(targetQueryKernel, DivideRoundUp(queryCount, ThreadGroupSize), 1, 1);
            if (EffectsQuality.SkipAnimations)
            {
                targetResults.GetData(targetResultSyncBuffer, 0, 0, queryCount);
                for (var i = 0; i < queryCount; i++)
                {
                    var key = inFlightTargetKeys[i];
                    cachedTargets[key] = new CachedTarget(
                        targetResultSyncBuffer[i].Index,
                        queryFrame,
                        queryTime,
                        targetResultSyncBuffer[i].Position,
                        targetResultSyncBuffer[i].Velocity,
                        targetResultSyncBuffer[i].SecondIndex,
                        targetResultSyncBuffer[i].SecondPosition,
                        targetResultSyncBuffer[i].SecondVelocity,
                        queryTravelBudget);
                    queuedTargetKeys.Remove(key);
                }

                return;
            }

            targetReadbackPending = true;
            AsyncGPUReadback.Request(targetResults, queryCount * Marshal.SizeOf<TargetResult>(), 0, request =>
            {
                targetReadbackPending = false;
                if (disposed || request.hasError)
                {
                    for (var i = 0; i < queryCount; i++)
                    {
                        queuedTargetKeys.Remove(inFlightTargetKeys[i]);
                    }

                    return;
                }

                var data = request.GetData<TargetResult>();
                var resultCount = Mathf.Min(queryCount, data.Length);
                for (var i = 0; i < resultCount; i++)
                {
                    var key = inFlightTargetKeys[i];
                    cachedTargets[key] = new CachedTarget(
                        data[i].Index,
                        queryFrame,
                        queryTime,
                        data[i].Position,
                        data[i].Velocity,
                        data[i].SecondIndex,
                        data[i].SecondPosition,
                        data[i].SecondVelocity,
                        queryTravelBudget);
                    queuedTargetKeys.Remove(key);
                }
            });
        }

        private static uint ToGpuTargetingMode(TowerTargetingMode mode)
        {
            return mode switch
            {
                TowerTargetingMode.First => 1u,
                TowerTargetingMode.Last => 2u,
                TowerTargetingMode.HighestHealth => 3u,
                TowerTargetingMode.Heaviest => 4u,
                _ => 0u
            };
        }

        private void SetCameraParameters()
        {
            var camera = Camera.main;
            compute.SetInt("_FrameIndex", (int)(simulationFrameIndex++ & 0x7fffffffu));
            if (camera == null)
            {
                compute.SetInt("_CullingEnabled", 0);
                compute.SetVector("_LodCameraPosition", Vector4.zero);
                compute.SetMatrix("_ViewProjection", Matrix4x4.identity);
                return;
            }

            var cameraPosition = camera.transform.position;
            var projection = GL.GetGPUProjectionMatrix(camera.projectionMatrix, false);
            compute.SetInt("_CullingEnabled", 1);
            compute.SetVector("_LodCameraPosition", new Vector4(cameraPosition.x, cameraPosition.z, 0f, 0f));
            compute.SetVector("_LodProjection", new Vector4(cameraPosition.y,
                camera.orthographic ? LodReferenceScreenPixels / (2f * camera.orthographicSize) :
                    LodReferenceScreenPixels / (2f * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f)),
                camera.orthographic ? 1f : 0f, FullModelOnly ? 0f : SimplifiedGoblinLodMaxHeightPixels));
            compute.SetMatrix("_ViewProjection", projection * camera.worldToCameraMatrix);
        }

        private static int DivideRoundUp(int value, int divisor) => (value + divisor - 1) / divisor;
    }
}
