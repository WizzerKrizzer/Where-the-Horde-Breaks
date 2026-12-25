using TowerDefense.Data;
using TowerDefense.Simulation;
using System.Collections.Generic;
using UnityEngine;

namespace TowerDefense.Runtime
{
    public sealed class AlliedUnitActor : MonoBehaviour, ICombatTarget, IThornsFractionTarget
    {
        private static readonly List<AlliedUnitActor> AllUnits = new();
        private EnemyManager enemies;
        private HordeEnemyManager horde;
        private TowerActor owner;
        private TowerDefinition definition;
        private readonly List<EnemyActor> blockers = new();
        private Vector3 rallyPoint;
        private Vector3 formationOffset;
        private bool relocatingPost;
        private float health;
        private float maxHealth;
        private float attackCooldown;
        private float stepDeltaTime;
        private Transform healthFill;
        // Testing only: the recordings give the cavemen this many times their health.
        internal static float TestHealthMultiplier = 1f;
        // Testing only: how many blows the cavemen struck.
        internal static int TestStrikes;

        public Vector3 Position => this != null ? transform.position : Vector3.zero;
        public bool IsAlive => this != null && health > 0f && gameObject.activeSelf;
        public CombatTargetKind TargetKind => CombatTargetKind.AlliedUnit;
        public float CombatRadius => definition != null && definition.barracksUnitType == AlliedUnitType.Paladin ? 0.72f : 0.55f;
        public float BlockCapacity => IsRangedArcher ? 0f : definition != null ? Mathf.Max(0f, definition.alliedUnitBlockCapacity) * (IsChief ? ChiefBlockFactor : 1f) : 0f;
        public float CurrentBlockedMass => GetBlockedMass();
        public float CurrentHealth => health;
        public float MaximumHealth => maxHealth;
        public float Armor => definition != null ? Mathf.Max(0f, definition.alliedUnitDefense + definition.alliedUnitBonusArmor) : 0f;
        // The cave's shields (a special): this share of every blow is stopped.
        public float PhysicalResistance => definition != null ? Mathf.Clamp(definition.alliedUnitDamageReduction, 0f, 0.9f) : 0f;
        // The cave's chief (a special): tougher, hits harder, and the cavemen near him hit harder.
        public bool IsChief { get; private set; }
        // 10% harder blows, starting from 90 base health.
        private const float ChiefDamageMultiplier = 1.1f;
        private const float ChiefBaseHealth = 75f;
        private const float ChiefAttackSpeed = 1.0f;
        private const float ChiefAuraRadius = 4f;
        private const float ChiefScale = 1.3f;
        private const float ChiefBlockFactor = 2.5f;
        public float FireResistance => 0f;
        public float SlowResistance => 0f;
        public float ThornsDamage => 0f;
        // Spiked hides (user, 2026-11-27): this share of each blow goes back to the attacker.
        public float ThornsFraction => definition != null ? Mathf.Clamp01(definition.alliedUnitThornsFraction) : 0f;
        private bool IsRangedArcher => definition != null && definition.barracksUnitType == AlliedUnitType.Archer;

        // Cavemen each hold their own post across the road and fight only what comes into their own
        // sector around it, so they spread out instead of piling onto one goblin (user, 2026-11-11).
        // TEMPORARY distances until balancing.
        private const float CavemanLaneSpacing = 1.5f;
        private const float CavemanSectorRadius = 1.9f;
        private const float CavemanRowSpacing = 1.5f;
        private const float CavemanRoadMargin = 0.45f;
        // On a road too narrow for three across, posts zig-zag down it, left and right in turn.
        private const float CavemanZigZagStep = 1.1f;
        // Posts closer than this to another caveman's post (from any cave) move on down the road.
        private const float CavemanPostClearance = 1.2f;
        // A caveman never strays further than this from his post, and never off the road, even when
        // chasing a goblin at the road's edge (one stood outside it, unreachable, 2026-11-11).
        private const float CavemanLeash = 1.3f;
        // With nothing to fight he strolls back and forth along the road by his post, pausing now and then.
        private const float CavemanPatrolReach = 1.0f;
        // He looks for goblins from a point this far up the road from his post, so he fights the
        // ones coming at him, not those beside or behind him (user, 2026-11-11). TEMPORARY.
        private const float CavemanFrontBias = 0.8f;
        // His health bar over his head, in metres.
        private const float CavemanBarWidth = 0.9f;
        private const float CavemanBarDepth = 0.22f;
        // Goblins straight ahead come first: those within this of a point this far up the road from
        // his post. Only with none there does he turn to one beside him; and a goblin he holds is
        // let go once it is more than ~65 degrees off his front (they still went for those beside
        // them too often, user 2026-11-11). TEMPORARY.
        private const float CavemanFrontReach = 1.1f;
        private const float CavemanFrontRadius = 0.9f;
        private const float CavemanFrontCos = 0.42f;
        // He keeps hitting the goblin he picked for this long before he looks for a better one.
        private const float CavemanRetargetSeconds = 1.2f;
        // He steps slowly while fighting, and speeds up and slows down gently instead of darting.
        private const float CavemanCombatStepSpeed = 1.1f;
        private const float CavemanAcceleration = 3.5f;
        // A chief's blow also hurts goblins this close to the one struck (alliedUnitSplashTargets of them in all).
        private const float CavemanSplashRadius = 0.85f;
        private int trackedHordeIndex = -1;
        private float retargetTimer;
        private Vector3 smoothVelocity;
        private Vector3 skidVelocity;
        private float hitFlashTimer;
        private float hitJoltTimer;
        private bool movedThisFrame;
        private Vector3 caveExit;
        private bool hasCaveExit;

        /// <summary>Born deep inside the cave: he walks out through its mouth before he goes to his post.</summary>
        public void ComeOutThrough(Vector3 mouth)
        {
            caveExit = mouth;
            hasCaveExit = true;
            var outward = mouth - transform.position;
            outward.y = 0f;
            if (outward.sqrMagnitude > 1e-4f)
            {
                transform.rotation = Quaternion.LookRotation(outward.normalized, Vector3.up);
            }
        }
        private const float CavemanPatrolSpeed = 0.7f;
        private Vector3 postAlong = Vector3.forward;
        private int postBranch;
        private float postHalfWidth = 12f;
        private Vector3 patrolTarget;
        private float patrolPause;
        private int patrolSide = 1;
        private bool IsCaveman => definition != null && definition.barracksUnitType == AlliedUnitType.Caveman;
        public int Slot { get; private set; }
        public Vector3 Post => rallyPoint;
        // Up the road, where the horde comes from: where a caveman looks while he waits.
        public Vector3 WatchDirection => -postAlong;

        // What the caveman's model (CavemanVisual) needs to show what it is doing.
        private CavemanVisual visual;
        public bool HasFacingTarget { get; private set; }
        public Vector3 FacingTarget { get; private set; }
        public bool InStrikeRange { get; private set; }
        public float SecondsToNextStrike => attackCooldown;
        public float AttackInterval => definition != null ? Mathf.Max(0.1f, definition.alliedUnitAttackInterval) : 1f;
        public bool HasShield => definition != null && definition.alliedUnitDamageReduction > 0f;
        public bool HasTorch => definition != null && definition.torchBurnDamagePerSecond > 0f && definition.torchBurnSeconds > 0f;
        public float HitFlash => Mathf.Clamp01(hitFlashTimer / 0.09f);
        public float HitJolt => Mathf.Clamp01(hitJoltTimer / 0.14f);
        public Vector3 LastHitDirection { get; private set; }
        public bool LastHitHeavy { get; private set; }

        public void Initialize(TowerActor ownerTower, TowerDefinition towerDefinition, EnemyManager enemyManager, Vector3 position, int formationIndex)
        {
            owner = ownerTower;
            definition = towerDefinition;
            enemies = enemyManager;
            horde = enemyManager != null
                ? (enemyManager.GetComponent<HordeEnemyManager>() ?? FindObjectOfType<HordeEnemyManager>())
                : null;
            maxHealth = Mathf.Max(1f, towerDefinition.alliedUnitHealth);
            if (towerDefinition.barracksUnitType == AlliedUnitType.Caveman)
            {
                maxHealth *= Mathf.Max(0.01f, TestHealthMultiplier);
            }

            health = maxHealth;
            trackedHordeIndex = -1;
            reachedPost = false;
            relocatingPost = false;
            hasCaveExit = false;
            smoothVelocity = Vector3.zero;
            skidVelocity = Vector3.zero;
            hitFlashTimer = 0f;
            hitJoltTimer = 0f;
            LastHitDirection = Vector3.zero;
            LastHitHeavy = false;
            attackCooldown = Random.Range(0f, Mathf.Max(0.1f, towerDefinition.alliedUnitAttackInterval));
            transform.position = position;
            Slot = formationIndex;
            formationOffset = GetFormationOffset(formationIndex, towerDefinition);
            var rallyAnchor = ownerTower != null && ownerTower.HasCustomRallyPoint
                ? ownerTower.RallyPoint
                : position;
            rallyPoint = enemies != null
                ? towerDefinition.barracksUnitType == AlliedUnitType.Archer ? enemies.GetPathSidePosition(rallyAnchor, 1.85f) + formationOffset : enemies.GetNearestPathPosition(rallyAnchor) + formationOffset
                : rallyAnchor;
            if (enemies != null && towerDefinition.barracksUnitType == AlliedUnitType.Caveman)
            {
                formationOffset = Vector3.zero;
                AssignCavemanPost(rallyAnchor, formationIndex);
                patrolPause = Random.Range(0.5f, 2.5f);
                patrolSide = formationIndex % 2 == 0 ? 1 : -1;
            }
            transform.localScale = GetScale(towerDefinition);
            GetComponent<Renderer>().material = BootstrapMaterials.Get(GetColor(towerDefinition));
            EnsureHealthBar();
            UpdateHealthBar();
            // The cave's specials show on the caveman (greybox props until the cavemen's model).
            // A reused unit starts as an ordinary caveman again until it is made chief.
            var horns = transform.Find("ChiefHorns");
            if (horns != null)
            {
                horns.SetParent(null, false);
                Destroy(horns.gameObject);
            }

            // The cavemen's model, when it is installed, replaces the block and its greybox props.
            if (towerDefinition.barracksUnitType == AlliedUnitType.Caveman && visual == null)
            {
                visual = CavemanVisual.TryCreate(this, formationIndex);
            }

            if (visual != null)
            {
                GetComponent<Renderer>().enabled = false;
                PlaceHealthBarAbove(visual.Height);
            }

            if (visual == null && !IsRangedArcher && towerDefinition.torchBurnDamagePerSecond > 0f && towerDefinition.torchBurnSeconds > 0f)
            {
                SpecialEffectVisuals.AttachTorch(transform);
            }

            if (visual == null && !IsRangedArcher && towerDefinition.alliedUnitDamageReduction > 0f)
            {
                SpecialEffectVisuals.AttachShield(transform);
            }

            if (!IsRangedArcher)
            {
                enemies.RegisterCombatTarget(this);
            }
            gameObject.SetActive(true);
            if (!AllUnits.Contains(this))
            {
                AllUnits.Add(this);
            }
        }

        private void OnDestroy()
        {
            AllUnits.Remove(this);
            ReleaseAllBlockers();
            enemies?.UnregisterCombatTarget(this);
        }

        private void Update()
        {
            if (!IsAlive || enemies == null || definition == null)
            {
                return;
            }

            var remaining = Time.deltaTime;
            if (remaining <= 0f)
            {
                return;
            }

            const float maxStep = 0.05f;
            var steps = Mathf.Clamp(Mathf.CeilToInt(remaining / maxStep), 1, 40);
            stepDeltaTime = remaining / steps;
            if (hitFlashTimer > 0f) hitFlashTimer = Mathf.Max(0f, hitFlashTimer - remaining);
            if (hitJoltTimer > 0f) hitJoltTimer = Mathf.Max(0f, hitJoltTimer - remaining);
            for (var i = 0; i < steps; i++)
            {
                if (!IsAlive)
                {
                    return;
                }

                movedThisFrame = false;
                UpdateBehaviour();
                if (IsCaveman && !movedThisFrame)
                {
                    Coast();
                }

                if (skidVelocity.sqrMagnitude > 0.0001f)
                {
                    var nextPos = transform.position + skidVelocity * stepDeltaTime;
                    transform.position = IsCaveman ? HoldOnRoad(nextPos) : nextPos;
                    skidVelocity *= Mathf.Exp(-9f * stepDeltaTime);
                    if (skidVelocity.sqrMagnitude < 0.0025f)
                    {
                        skidVelocity = Vector3.zero;
                    }
                }
            }
        }

        private void UpdateBehaviour()
        {
            attackCooldown -= stepDeltaTime;
            retargetTimer -= stepDeltaTime;
            HasFacingTarget = false;
            InStrikeRange = false;
            if (IsRangedArcher && enemies.TryGetHordeTargetPosition(transform.position, Mathf.Max(definition.alliedUnitAggroRange, definition.alliedUnitRange), definition.alliedUnitCanHitFlying, TowerTargetingMode.Closest, out var hordeTarget))
            {
                UpdateArcherHordeCombat(hordeTarget);
                return;
            }

            // Fresh from deep inside the cave, he first walks out through its mouth.
            if (hasCaveExit)
            {
                if (IsWithinXzRange(caveExit, 0.3f))
                {
                    hasCaveExit = false;
                }
                else
                {
                    MoveToward(caveExit);
                    return;
                }
            }

            if (IsCaveman && !reachedPost)
            {
                if (IsWithinXzRange(KeepNearPost(transform.position), 0.15f))
                {
                    reachedPost = true;
                }
                else
                {
                    MoveToward(rallyPoint);
                    return;
                }
            }

            // A caveman walks out onto the road by his post before he fights: one fresh out of the
            // cave would otherwise stop at its mouth to hit the goblins at the road's edge, and stay.
            if (IsCaveman && !IsWithinXzRange(KeepNearPost(transform.position), 0.15f))
            {
                MoveToward(rallyPoint);
                return;
            }

            // A caveman keeps the goblin he picked while it lives and stays in his sector, and only
            // now and then looks for one further up the road, so he does not swing round every frame.
            if (IsCaveman && trackedHordeIndex >= 0 && retargetTimer > 0f &&
                enemies.TryGetHordeAgentPosition(trackedHordeIndex, out var tracked) &&
                IsWithin(rallyPoint, tracked, CavemanSectorRadius + 0.3f) && IsInFront(tracked))
            {
                UpdateMeleeHordeCombat(trackedHordeIndex, tracked);
                return;
            }

            if (IsCaveman && enemies.TryGetHordeTargetSnapshot(rallyPoint + WatchDirection * CavemanFrontReach, CavemanFrontRadius,
                    definition.alliedUnitCanHitFlying, TowerTargetingMode.Closest, out var frontIndex, out var frontTarget, out _))
            {
                trackedHordeIndex = frontIndex;
                retargetTimer = CavemanRetargetSeconds;
                UpdateMeleeHordeCombat(frontIndex, frontTarget);
                return;
            }

            var searchFrom = IsCaveman ? rallyPoint + WatchDirection * CavemanFrontBias : transform.position;
            var searchRange = IsCaveman ? CavemanSectorRadius : definition.alliedUnitAggroRange;
            if (!IsRangedArcher && enemies.TryGetHordeTargetSnapshot(searchFrom, searchRange, definition.alliedUnitCanHitFlying, TowerTargetingMode.Closest, out var hordeIndex, out hordeTarget, out _))
            {
                if (IsCaveman)
                {
                    trackedHordeIndex = hordeIndex;
                    retargetTimer = CavemanRetargetSeconds;
                }

                UpdateMeleeHordeCombat(hordeIndex, hordeTarget);
                return;
            }

            trackedHordeIndex = -1;

            var target = IsCaveman
                ? enemies.GetNearestEnemy(rallyPoint, CavemanSectorRadius, definition.alliedUnitCanHitFlying)
                : enemies.GetNearestEnemy(transform.position, Mathf.Max(definition.alliedUnitAggroRange, definition.alliedUnitRange), definition.alliedUnitCanHitFlying);
            if (target == null)
            {
                if (IsCaveman)
                {
                    Patrol();
                }
                else
                {
                    MoveToward(rallyPoint);
                }

                return;
            }

            if (IsRangedArcher)
            {
                UpdateArcherCombat(target);
                return;
            }

            var attackRange = Mathf.Max(definition.alliedUnitRange, CombatRadius + target.Definition.visualScale * 0.5f + 0.2f);
            HasFacingTarget = true;
            FacingTarget = target.transform.position;
            InStrikeRange = IsWithinXzRange(target.transform.position, attackRange);
            if (!InStrikeRange)
            {
                MoveToward(target.transform.position + formationOffset * 0.45f);
                return;
            }

            if (attackCooldown > 0f)
            {
                return;
            }

            var appliedDamage = target.ApplyDamage(definition.alliedUnitDamage * GetDamageMultiplier());
            owner?.RecordDamage(appliedDamage);
            var interval = Mathf.Max(0.1f, definition.alliedUnitAttackInterval / (IsChief ? ChiefAttackSpeed : 1f));
            attackCooldown = Mathf.Max(attackCooldown, -interval) + interval;
        }

        public void MakeChief()
        {
            IsChief = true;
            maxHealth = ChiefBaseHealth * (1f + Mathf.Max(0f, definition.chiefHealthBonus)) * Mathf.Max(0.01f, TestHealthMultiplier);
            health = maxHealth;
            transform.localScale *= ChiefScale;
            if (visual != null)
            {
                visual.MakeChief();
                PlaceHealthBarAbove(visual.Height);
            }
            else
            {
                SpecialEffectVisuals.AttachChiefHorns(transform);
            }

            UpdateHealthBar();
        }

        // The chief hits harder himself, and lends the cavemen of his cave near him his strength.
        private float GetDamageMultiplier()
        {
            if (IsChief)
            {
                return ChiefDamageMultiplier;
            }

            if (definition.chiefAuraBonus <= 0f)
            {
                return 1f;
            }

            foreach (var unit in AllUnits)
            {
                if (unit != this && unit != null && unit.IsChief && unit.owner == owner && unit.IsAlive &&
                    (unit.transform.position - transform.position).sqrMagnitude <= ChiefAuraRadius * ChiefAuraRadius)
                {
                    return 1f + definition.chiefAuraBonus;
                }
            }

            return 1f;
        }

        // Torches (a special): the goblin a caveman strikes catches fire.
        private void LightTorchBurn(Vector3 targetPosition)
        {
            if (definition.torchBurnDamagePerSecond <= 0f || definition.torchBurnSeconds <= 0f)
            {
                return;
            }

            // The torch sets the goblins around the one struck alight too (user, 2026-11-28).
            if (definition.torchTargets > 0)
            {
                enemies.BurnAround(targetPosition, 1.5f, definition.torchBurnDamagePerSecond, definition.torchBurnSeconds,
                    definition.torchTargets, 2, poison: false, onBurnDamage: owner != null ? owner.RecordDamage : null);
                return;
            }

            const float ticksPerSecond = 2f;
            enemies.DamageAndKnockbackInRadius(targetPosition, 0.6f, 0f, 0f, out _, owner,
                definition.torchBurnDamagePerSecond / ticksPerSecond, ticksPerSecond, definition.torchBurnSeconds, 2);
        }

        private void UpdateMeleeHordeCombat(int targetIndex, Vector3 targetPosition)
        {
            var attackRange = Mathf.Max(definition.alliedUnitRange, CombatRadius + 0.48f);
            HasFacingTarget = true;
            FacingTarget = targetPosition;
            InStrikeRange = IsWithinXzRange(targetPosition, attackRange);
            if (!InStrikeRange)
            {
                MoveToward(targetPosition + formationOffset * 0.45f);
                return;
            }

            if (attackCooldown > 0f)
            {
                return;
            }

            // Strike the goblin it is already tracking. A fresh target query at the moment of the
            // blow (as before 2026-11-08) was never answered in time: GPU target answers go stale
            // after a few frames, and blows are 0.8 s apart, so the cavemen never hurt anyone.
            var blow = definition.alliedUnitDamage * GetDamageMultiplier();
            if (IsCaveman)
            {
                TestStrikes++;
                GameAudio.PlayCavemanHit(targetPosition);
            }

            var meleeKnockback = IsChief ? 3.2f : 1.6f;
            var meleeLift = IsChief ? 1.4f : 0f;
            var appliedDamage = horde != null && horde.IsRunning
                ? horde.DamageTarget(targetIndex, blow, transform.position, ignoreArmor: true, knockback: meleeKnockback, lift: meleeLift)
                : enemies.DamageHordeTarget(targetIndex, blow, transform.position, ignoreArmor: true);
            // Only the chief's blows hurt the goblins next to the one struck (user, 2026-11-11).
            if (appliedDamage > 0f && IsChief && definition.alliedUnitSplashTargets > 1)
            {
                // Only the damage really done counts (2026-11-18), reported by the horde.
                var chiefOwner = owner;
                enemies.DamageInRadius(targetPosition, CavemanSplashRadius, blow, definition.alliedUnitSplashTargets - 1, out _, targetIndex,
                    amount => chiefOwner?.RecordDamage(amount), ignoreArmor: true);
            }

            owner?.RecordDamage(appliedDamage);
            if (appliedDamage > 0f)
            {
                LightTorchBurn(targetPosition);
            }
            var interval = Mathf.Max(0.1f, definition.alliedUnitAttackInterval / (IsChief ? ChiefAttackSpeed : 1f));
            attackCooldown = Mathf.Max(attackCooldown, -interval) + interval;
        }

        private void UpdateArcherCombat(EnemyActor target)
        {
            MoveToward(rallyPoint);
            if (!IsWithinXzRange(rallyPoint, 0.15f) || !IsWithinXzRange(target.transform.position, definition.alliedUnitRange))
            {
                return;
            }

            if (attackCooldown > 0f)
            {
                return;
            }

            FireArrow(target);
            var interval = Mathf.Max(0.1f, definition.alliedUnitAttackInterval);
            attackCooldown = Mathf.Max(attackCooldown, -interval) + interval;
        }

        private void UpdateArcherHordeCombat(Vector3 targetPosition)
        {
            MoveToward(rallyPoint);
            if (!IsWithinXzRange(rallyPoint, 0.15f) || !IsWithinXzRange(targetPosition, definition.alliedUnitRange))
            {
                return;
            }

            if (attackCooldown > 0f)
            {
                return;
            }

            var queued = enemies.QueueHordeProjectile(
                transform.position + Vector3.up * 0.65f,
                targetPosition,
                0.22f,
                definition.alliedUnitDamage,
                0f,
                1,
                definition.alliedUnitCanHitFlying,
                splash: false);
            if (!queued)
            {
                return;
            }
            owner?.RecordDamage(definition.alliedUnitDamage);
            FireArrowVisual(targetPosition);
            var interval = Mathf.Max(0.1f, definition.alliedUnitAttackInterval);
            attackCooldown = Mathf.Max(attackCooldown, -interval) + interval;
        }

        private void FireArrow(EnemyActor target)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = "AlliedArrow";
            go.transform.position = transform.position + Vector3.up * 0.65f;
            go.transform.localScale = new Vector3(0.08f, 0.08f, 0.34f);
            go.GetComponent<Renderer>().material = BootstrapMaterials.Get(PlaceholderPalette.Grey(.852f, 1f));
            var projectile = go.AddComponent<AlliedArrowProjectile>();
            projectile.Fire(owner, target, definition.alliedUnitDamage, 16f);
        }

        private void FireArrowVisual(Vector3 targetPosition)
        {
            if (EffectsQuality.SkipAnimations)
            {
                return;
            }

            var start = transform.position + Vector3.up * 0.65f;
            var end = targetPosition + Vector3.up * 0.45f;
            var duration = Mathf.Clamp(Vector3.Distance(start, end) / 16f, 0.06f, 0.24f);
            HordeProjectileVisual.Spawn(start, end, PlaceholderPalette.Grey(.852f, 1f), arcProjectile: false, travelDuration: duration, markerRadius: 0.12f);
        }

        public void TakeDamage(float damage, EnemyActor source)
        {
            if (!IsAlive)
            {
                return;
            }

            var appliedDamage = Mathf.Max(0f, damage - Armor) * (1f - PhysicalResistance);
            if (source != null && ThornsFraction > 0f)
            {
                source.ApplyDamage(damage * ThornsFraction);
            }

            health -= appliedDamage;
            var cpuBlowDir = source != null ? (transform.position - source.transform.position) : -transform.forward;
            cpuBlowDir.y = 0f;
            cpuBlowDir = cpuBlowDir.sqrMagnitude > 0.0001f ? cpuBlowDir.normalized : -transform.forward;
            var cpuHeavy = source != null && source.Definition != null && source.Definition.mass >= 2.5f;
            if (appliedDamage > 0.01f)
            {
                hitFlashTimer = 0.09f;
                hitJoltTimer = 0.14f;
                LastHitDirection = cpuBlowDir;
                LastHitHeavy = cpuHeavy;
                if (cpuHeavy && IsCaveman)
                {
                    skidVelocity += cpuBlowDir * 2.8f;
                }
            }
            UpdateHealthBar();
            if (health > 0f)
            {
                return;
            }

            health = 0f;
            visual?.NotifyDeath(cpuBlowDir, cpuHeavy);
            ReleaseAllBlockers();
            if (source != null && source.Definition != null && source.Definition.infectsAllies)
            {
                enemies?.SpawnConvertedEnemy(source.Definition, transform.position);
            }

            enemies?.UnregisterCombatTarget(this);
            owner?.NotifyAlliedUnitLost(this);
            Destroy(gameObject);
        }

        public void ApplyGpuCombatState(float authoritativeHealth, bool destroyed, EnemyDefinition sourceDefinition)
        {
            if (!gameObject.activeSelf)
            {
                return;
            }

            var nextHealth = Mathf.Clamp(authoritativeHealth, 0f, maxHealth);
            var tookDamage = nextHealth < health - 0.01f;
            var hasMeta = HordeEnemyManager.TryDecodeDynamicTargetHitMeta(HordeEnemyManager.LastDynamicTargetHitMeta, out var blowDir, out var isHeavy);
            if (!hasMeta)
            {
                blowDir = -transform.forward;
                isHeavy = sourceDefinition != null && sourceDefinition.mass >= 2.5f;
            }

            if (tookDamage || destroyed)
            {
                hitFlashTimer = 0.09f;
                hitJoltTimer = 0.14f;
                LastHitDirection = blowDir;
                LastHitHeavy = isHeavy;
                if (isHeavy && !destroyed && IsCaveman && blowDir.sqrMagnitude > 0.001f)
                {
                    skidVelocity += blowDir * 2.8f;
                }
            }

            health = nextHealth;
            UpdateHealthBar();
            if (!destroyed || health > 0f)
            {
                return;
            }

            visual?.NotifyDeath(blowDir, isHeavy);
            ReleaseAllBlockers();
            if (sourceDefinition != null && sourceDefinition.infectsAllies)
            {
                enemies?.SpawnConvertedEnemy(sourceDefinition, transform.position);
            }

            enemies?.UnregisterCombatTarget(this);
            owner?.NotifyAlliedUnitLost(this);
            Destroy(gameObject);
        }

        public bool TryAddBlocker(EnemyActor enemy)
        {
            if (enemy == null)
            {
                return false;
            }

            if (blockers.Contains(enemy))
            {
                return true;
            }

            var enemyMass = enemy.Definition != null ? enemy.Definition.mass : 1f;
            if (CurrentBlockedMass + enemyMass > BlockCapacity)
            {
                return false;
            }

            blockers.Add(enemy);
            return true;
        }

        public void RemoveBlocker(EnemyActor enemy)
        {
            blockers.Remove(enemy);
        }

        private void MoveToward(Vector3 destination, float speed = -1f)
        {
            var current = transform.position;
            destination.y = current.y;
            destination += GetSeparationOffset();
            if (IsCaveman)
            {
                destination = HoldOnRoad(destination);
            }

            var maxSpeed = speed > 0f ? speed : definition.alliedUnitMoveSpeed;
            if (IsCaveman)
            {
                // Gentle: speeds up and slows down instead of darting, and steps slowly in a fight.
                if (HasFacingTarget)
                {
                    maxSpeed = Mathf.Min(maxSpeed, CavemanCombatStepSpeed);
                }

                var to = destination - current;
                to.y = 0f;
                var distance = to.magnitude;
                var desired = distance > 0.08f ? to / distance * Mathf.Min(maxSpeed, distance * 2f) : Vector3.zero;
                smoothVelocity = Vector3.MoveTowards(smoothVelocity, desired, CavemanAcceleration * stepDeltaTime);
                transform.position = HoldOnRoad(current + smoothVelocity * stepDeltaTime);
                movedThisFrame = true;
                return;
            }

            if (IsWithinXzRange(destination, 0.08f))
            {
                return;
            }

            transform.position = Vector3.MoveTowards(current, destination, maxSpeed * stepDeltaTime);
        }

        // A caveman who did not walk this frame slows to a stop instead of halting dead.
        private void Coast()
        {
            if (smoothVelocity.sqrMagnitude < 1e-6f)
            {
                smoothVelocity = Vector3.zero;
                return;
            }

            smoothVelocity = Vector3.MoveTowards(smoothVelocity, Vector3.zero, CavemanAcceleration * 1.5f * stepDeltaTime);
            transform.position = HoldOnRoad(transform.position + smoothVelocity * stepDeltaTime);
        }

        // Kept on the road by his post once he has got there; on his way out of the cave he walks free
        // (held from the start, he was put on the road at once, out of nowhere: user, 2026-11-11).
        private Vector3 HoldOnRoad(Vector3 position) => reachedPost ? KeepNearPost(position) : position;
        private bool reachedPost;

        private static bool IsWithin(Vector3 a, Vector3 b, float range)
        {
            var offset = a - b;
            offset.y = 0f;
            return offset.sqrMagnitude <= range * range;
        }

        // Within the leash of his post and on the road.
        private Vector3 KeepNearPost(Vector3 destination)
        {
            var offset = destination - rallyPoint;
            offset.y = 0f;
            if (offset.sqrMagnitude > CavemanLeash * CavemanLeash)
            {
                offset = offset.normalized * CavemanLeash;
            }

            // His whole body on the road: no further from the road's middle line than the post's own
            // room allows, measured from the nearest point of that line (so it holds round bends,
            // and a branch road joining nearby does not count as room).
            var point = rallyPoint + offset;
            var route = enemies != null ? enemies.Route : null;
            if (route != null && route.TotalLength > 0f)
            {
                var middle = route.GetNearestRoadPoint(point, out _);
                middle.y = point.y;
                var out_ = point - middle;
                out_.y = 0f;
                // The road the horde fills is narrower than its corridor in the sums, so the room is
                // also kept to just past the post's own distance from the middle.
                var postMiddle = route.GetNearestRoadPoint(rallyPoint, out _);
                postMiddle.y = rallyPoint.y;
                var room = Mathf.Max(0.1f, Mathf.Min(postHalfWidth - CavemanRoadMargin, Vector3.Distance(rallyPoint, postMiddle) + 0.45f));
                if (out_.sqrMagnitude > room * room)
                {
                    point = middle + out_.normalized * room;
                }
            }

            return new Vector3(point.x, destination.y, point.z);
        }

        // Stroll to a spot a little up or down the road from the post, wait there a moment, then go
        // the other way.
        private void Patrol()
        {
            if (!IsWithinXzRange(patrolTarget, 0.15f))
            {
                // Back from a fight, or on the way: walk at a stroll unless far off.
                var far = !IsWithinXzRange(rallyPoint, CavemanLeash + 0.5f);
                MoveToward(far ? rallyPoint : patrolTarget, far ? -1f : CavemanPatrolSpeed);
                return;
            }

            patrolPause -= stepDeltaTime;
            if (patrolPause > 0f)
            {
                return;
            }

            patrolSide = -patrolSide;
            var reach = CavemanPatrolReach * Random.Range(0.5f, 1f);
            patrolTarget = KeepNearPost(rallyPoint + postAlong * patrolSide * reach);
            patrolPause = Random.Range(1.2f, 3.5f);
        }

        public void BeginRelocatePost()
        {
            relocatingPost = true;
        }

        public void RelocatePost(Vector3 newAnchor)
        {
            if (enemies == null)
            {
                relocatingPost = false;
                return;
            }

            if (IsCaveman)
            {
                AssignCavemanPost(newAnchor, Slot);
                reachedPost = false;
                trackedHordeIndex = -1;
            }
            else
            {
                rallyPoint = newAnchor + formationOffset;
            }

            relocatingPost = false;
        }

        private void AssignCavemanPost(Vector3 anchor, int slot)
        {
            rallyPoint = RoadPost(anchor, slot, out postBranch);
            postAlong = RoadAlong(rallyPoint, postBranch);
            if (enemies.Route != null && enemies.Route.GetBranchLength(postBranch) > 0f)
            {
                var dist = enemies.Route.EstimateBranchDistance(postBranch, rallyPoint, out _);
                var postCenter = enemies.Route.SampleBranch(postBranch, dist);
                postHalfWidth = HalfWidthAt(enemies.Route, postCenter, Vector3.Cross(Vector3.up, postAlong));
            }
            patrolTarget = rallyPoint;
        }

        private static int FindNearestBranch(PathRoute route, Vector3 near, out float bestDistance)
        {
            var bestBranch = 0;
            bestDistance = 0f;
            var bestSq = float.MaxValue;
            for (var b = 0; b < 4; b++)
            {
                if (route.GetBranchLength(b) <= 0f)
                {
                    continue;
                }

                var d = route.EstimateBranchDistance(b, near, out var sq);
                if (sq < bestSq)
                {
                    bestSq = sq;
                    bestBranch = b;
                    bestDistance = d;
                }
            }

            return bestBranch;
        }

        private Vector3 RoadAlong(Vector3 point, int branch)
        {
            var route = enemies != null ? enemies.Route : null;
            if (route == null)
            {
                return Vector3.forward;
            }

            var length = route.GetBranchLength(branch);
            if (length <= 0f)
            {
                return Vector3.forward;
            }

            var distance = route.EstimateBranchDistance(branch, point, out _);
            var along = route.SampleBranch(branch, Mathf.Min(length, distance + 0.5f)) -
                        route.SampleBranch(branch, Mathf.Max(0f, distance - 0.5f));
            along.y = 0f;
            return along.sqrMagnitude < 0.001f ? Vector3.forward : along.normalized;
        }

        // The post for `slot` on the stretch of road nearest `near`. Posts fan out across the road
        // and expand symmetrically around the rally point (row 0, then -1/+1, -2/+2, ...) so
        // cavemen — even from multiple caves sharing one rally point — gather right around the
        // assigned spot instead of drifting far down the road toward the gate.
        private Vector3 RoadPost(Vector3 near, int slot, out int branch)
        {
            var route = enemies.Route;
            if (route == null || route.TotalLength <= 0f)
            {
                branch = 0;
                return enemies.GetNearestPathPosition(near);
            }

            branch = FindNearestBranch(route, near, out var start);
            var branchLength = route.GetBranchLength(branch);
            var basePerRow = LanesPerRow(route, branch, start, out var basePerSide);
            var rowSpacing = basePerSide >= 1 ? CavemanRowSpacing : CavemanZigZagStep;
            var fallback = PostAt(route, branch, start, slot % basePerRow, near.y);

            const int maxRing = 4;
            for (var ring = 0; ring <= maxRing; ring++)
            {
                var rowStart = ring == 0 ? 0 : -ring;
                var rowStep = ring == 0 ? 1 : ring * 2;
                for (var row = rowStart; row <= ring; row += rowStep)
                {
                    var distance = Mathf.Clamp(start + row * rowSpacing, 0f, branchLength);
                    var perRow = LanesPerRow(route, branch, distance, out _);
                    for (var laneTry = 0; laneTry < perRow; laneTry++)
                    {
                        var laneIndex = (slot + laneTry) % perRow;
                        var post = PostAt(route, branch, distance, laneIndex, near.y);
                        if (!IsPostTaken(post))
                        {
                            return post;
                        }
                    }
                }
            }

            return fallback;
        }

        private static int LanesPerRow(PathRoute route, int branch, float distance, out int perSide)
        {
            var length = route.GetBranchLength(branch);
            var along = route.SampleBranch(branch, Mathf.Min(length, distance + 0.5f)) -
                        route.SampleBranch(branch, Mathf.Max(0f, distance - 0.5f));
            along.y = 0f;
            along = along.sqrMagnitude < 0.001f ? Vector3.forward : along.normalized;
            var across = Vector3.Cross(Vector3.up, along);
            var halfWidth = HalfWidthAt(route, route.SampleBranch(branch, distance), across);
            perSide = Mathf.FloorToInt(Mathf.Max(0f, halfWidth - CavemanRoadMargin) / CavemanLaneSpacing);
            return perSide >= 1 ? 1 + 2 * perSide : 2;
        }

        private static Vector3 PostAt(PathRoute route, int branch, float distance, int laneIndex, float height)
        {
            var length = route.GetBranchLength(branch);
            var along = route.SampleBranch(branch, Mathf.Min(length, distance + 0.5f)) -
                        route.SampleBranch(branch, Mathf.Max(0f, distance - 0.5f));
            along.y = 0f;
            along = along.sqrMagnitude < 0.001f ? Vector3.forward : along.normalized;
            var across = Vector3.Cross(Vector3.up, along);
            var center = route.SampleBranch(branch, distance);
            var halfWidth = HalfWidthAt(route, center, across);
            var perSide = Mathf.FloorToInt(Mathf.Max(0f, halfWidth - CavemanRoadMargin) / CavemanLaneSpacing);
            float lane;
            if (perSide >= 1)
            {
                var perRow = 1 + 2 * perSide;
                var place = laneIndex % perRow;
                lane = (place + 1) / 2 * CavemanLaneSpacing * (place % 2 == 1 ? 1f : -1f);
            }
            else
            {
                lane = (laneIndex % 2 == 0 ? -1f : 1f) * Mathf.Max(0f, Mathf.Min(halfWidth * 0.55f, halfWidth - CavemanRoadMargin * 0.6f));
            }

            center.y = height;
            return center + across * lane;
        }

        // How wide the road is at `center`: step out until leaving it, on the narrower side.
        private static float HalfWidthAt(PathRoute route, Vector3 center, Vector3 across)
        {
            var halfWidth = 0f;
            while (halfWidth < 12f && route.IsInsideCorridor(center + across * (halfWidth + 0.1f)) &&
                   route.IsInsideCorridor(center - across * (halfWidth + 0.1f)))
            {
                halfWidth += 0.1f;
            }

            return halfWidth;
        }

        private bool IsPostTaken(Vector3 post)
        {
            foreach (var other in AllUnits)
            {
                if (other == null || other == this || !other.IsAlive || !other.IsCaveman || other.relocatingPost)
                {
                    continue;
                }

                var gap = other.rallyPoint - post;
                gap.y = 0f;
                if (gap.sqrMagnitude < CavemanPostClearance * CavemanPostClearance)
                {
                    return true;
                }
            }

            return false;
        }

        private Vector3 GetSeparationOffset()
        {
            var offset = Vector3.zero;
            // Cavemen with their model are broad, hides and all: they keep further apart than blocks.
            var spacing = visual != null ? 1.05f : 0.72f;
            for (var i = AllUnits.Count - 1; i >= 0; i--)
            {
                var other = AllUnits[i];
                if (other == null || other == this || !other.IsAlive)
                {
                    if (other == null)
                    {
                        AllUnits.RemoveAt(i);
                    }
                    continue;
                }

                var away = transform.position - other.transform.position;
                away.y = 0f;
                var distance = away.magnitude;
                if (distance <= 0.001f || distance > spacing)
                {
                    continue;
                }

                offset += away.normalized * (spacing - distance);
            }

            return Vector3.ClampMagnitude(offset, 0.85f);
        }

        // Ahead of him, up the road where the goblins come from (or right at him).
        private bool IsInFront(Vector3 position)
        {
            var offset = position - transform.position;
            offset.y = 0f;
            var distance = offset.magnitude;
            return distance < 0.4f || Vector3.Dot(offset / distance, WatchDirection) >= CavemanFrontCos;
        }

        private bool IsWithinXzRange(Vector3 position, float range)
        {
            var offset = position - transform.position;
            var distanceSq = offset.x * offset.x + offset.z * offset.z;
            return distanceSq <= range * range;
        }

        private float GetBlockedMass()
        {
            for (var i = blockers.Count - 1; i >= 0; i--)
            {
                if (blockers[i] == null || !blockers[i].IsAlive)
                {
                    blockers.RemoveAt(i);
                }
            }

            var mass = 0f;
            foreach (var enemy in blockers)
            {
                mass += enemy.Definition != null ? enemy.Definition.mass : 1f;
            }

            return mass;
        }

        private void ReleaseAllBlockers()
        {
            blockers.Clear();
        }

        private static Vector3 GetScale(TowerDefinition towerDefinition)
        {
            switch (towerDefinition.barracksUnitType)
            {
                case AlliedUnitType.Archer:
                    return new Vector3(0.24f, 0.52f, 0.24f);
                case AlliedUnitType.Paladin:
                    return new Vector3(0.42f, 0.72f, 0.42f);
                case AlliedUnitType.Caveman:
                    // Stocky, a little wider than a knight (greybox until its model exists).
                    return new Vector3(0.4f, 0.62f, 0.4f);
                default:
                    return new Vector3(0.34f, 0.6f, 0.34f);
            }
        }

        private static Vector3 GetFormationOffset(int index, TowerDefinition towerDefinition)
        {
            var row = index / 3;
            var column = index % 3 - 1;
            var side = towerDefinition.barracksUnitType == AlliedUnitType.Archer ? 0.55f : 0.42f;
            var forward = towerDefinition.barracksUnitType == AlliedUnitType.Archer ? 0.42f : 0.34f;
            return new Vector3(column * side, 0f, row * forward);
        }

        private static Color GetColor(TowerDefinition towerDefinition)
        {
            switch (towerDefinition.barracksUnitType)
            {
                case AlliedUnitType.Archer:
                    return PlaceholderPalette.Grey(.833f);
                case AlliedUnitType.Paladin:
                    return PlaceholderPalette.Grey(.887f);
                default:
                    return PlaceholderPalette.Grey(.716f);
            }
        }

        private void EnsureHealthBar()
        {
            if (healthFill != null)
            {
                return;
            }

            var root = new GameObject("AlliedHealthBar");
            root.transform.SetParent(transform, false);
            root.transform.localPosition = new Vector3(0f, 1.15f, 0f);
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;
            if (IsCaveman)
            {
                // Scaled with the small block it was 0.4 m wide and 5 cm deep: from above it was lost
                // against the body (user, 2026-11-11). Now its own size in metres: 0.9 m by 0.22 m.
                var unitScale = transform.localScale;
                root.transform.localScale = new Vector3(
                    CavemanBarWidth / 1.05f / Mathf.Max(0.01f, unitScale.x),
                    1.6f / Mathf.Max(0.01f, unitScale.y),
                    CavemanBarDepth / 0.14f / Mathf.Max(0.01f, unitScale.z));
            }

            var background = GameObject.CreatePrimitive(PrimitiveType.Cube);
            background.name = "AlliedHealthBarBackground";
            background.transform.SetParent(root.transform, false);
            background.transform.localPosition = Vector3.zero;
            background.transform.localScale = new Vector3(1.05f, 0.075f, 0.12f);
            background.GetComponent<Renderer>().material = BootstrapMaterials.Get(PlaceholderPalette.Grey(.03f, 1f));

            var fill = GameObject.CreatePrimitive(PrimitiveType.Cube);
            fill.name = "AlliedHealthBarFill";
            fill.transform.SetParent(root.transform, false);
            fill.transform.localPosition = new Vector3(-0.525f, 0.011f, 0f);
            fill.transform.localScale = new Vector3(1.05f, 0.085f, 0.14f);
            fill.GetComponent<Renderer>().material = BootstrapMaterials.Get(PlaceholderPalette.Grey(.735f, 1f));
            healthFill = fill.transform;
        }

        // Over the model's head instead of over the block.
        private void PlaceHealthBarAbove(float height)
        {
            var bar = transform.Find("AlliedHealthBar");
            if (bar != null)
            {
                bar.localPosition = new Vector3(0f, (height + 0.25f) / Mathf.Max(0.01f, transform.localScale.y), 0f);
            }
        }

        private void UpdateHealthBar()
        {
            if (healthFill == null)
            {
                return;
            }

            var normalizedHealth = Mathf.Clamp01(health / Mathf.Max(1f, maxHealth));
            healthFill.localScale = new Vector3(1.05f * normalizedHealth, 0.085f, 0.14f);
            healthFill.localPosition = new Vector3(-0.525f + 0.525f * normalizedHealth, 0.011f, 0f);
        }
    }
}
