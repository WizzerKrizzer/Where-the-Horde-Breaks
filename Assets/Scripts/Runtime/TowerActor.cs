using TowerDefense.Data;
using TowerDefense.Simulation;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace TowerDefense.Runtime
{
    public sealed class TowerActor : MonoBehaviour, ICombatTarget, IOrientedCombatTarget
    {
        private EnemyManager enemies;
        private TowerDefinition definition;
        private float damageMultiplier = 1f;
        private float fireRateMultiplier = 1f;
        private float cooldown;
        private float health;
        private float maxHealth;
        private float respawnTimer;
        private readonly List<AlliedUnitActor> alliedUnits = new();
        private readonly List<EnemyActor> blockers = new();
        private GameObject auraDisc;
        private GameObject selectionDisc;
        private GameObject rallyMarker;
        private bool hasCustomRallyPoint;
        private Vector3 rallyPoint;
        private Transform barrierHealthFill;
        private TowerTargetingMode targetingMode = TowerTargetingMode.First;
        // Spear Throwers: the hunters standing on the rock (greybox markers) and whose throw is next.
        private Transform[] crewMarkers;
        private int nextThrower;
        // Mammoths sharing this pen (1 by default, up to 3 with concurrent-spawn upgrades).
        private readonly List<BeastCharge> beastCharges = new();
        private readonly List<int> eligibleBeastBranches = new();
        private float nextBeastReadyTime;
        private int nextBeastBranchCursor;

        public bool HasMultipleBeasts => beastCharges.Count > 1;
        public int BeastCount => beastCharges.Count;

        public TowerDefinition Definition => definition;
        public float DamageMultiplier => damageMultiplier;
        public float FireRateMultiplier => fireRateMultiplier;
        public float DamageDealt { get; private set; }
        public float HealthDamageDealt { get; private set; }
        public float ArmorDamageDealt { get; private set; }
        public float FireDamageDealt { get; private set; }
        public float PoisonDamageDealt { get; private set; }
        public float RunnerDamageDealt { get; private set; }
        public float BruteDamageDealt { get; private set; }
        public float ShamanDamageDealt { get; private set; }
        public Vector3 Position => transform.position;

        /// <summary>Where its range is measured from: the middle of its building (user, 2026-11-18).</summary>
        public Vector3 RangeCenter => crewVisual != null ? crewVisual.Center : transform.position;
        public bool IsAlive => gameObject.activeSelf && (definition == null || definition.behavior != TowerBehavior.Barrier || health > 0f);
        public CombatTargetKind TargetKind => CombatTargetKind.Barrier;
        public float CombatRadius => definition != null && definition.behavior == TowerBehavior.Barrier ? CombatHalfDepth : 0.7f;
        public Vector3 CombatAxis => transform.right;
        public float CombatHalfLength => definition != null && definition.behavior == TowerBehavior.Barrier
            ? Mathf.Max(0.05f, Mathf.Abs(transform.lossyScale.x) * 0.5f)
            : 0f;
        public float CombatHalfDepth => definition != null && definition.behavior == TowerBehavior.Barrier
            ? Mathf.Max(0.05f, Mathf.Abs(transform.lossyScale.z) * 0.5f)
            : CombatRadius;
        public float BlockCapacity => definition != null && definition.behavior == TowerBehavior.Barrier ? 9999f : 0f;
        public float CurrentBlockedMass => GetBlockedMass();
        public float CurrentHealth => health;
        public float MaximumHealth => maxHealth;
        public float Armor => 0f;
        public float PhysicalResistance => 0f;
        public float FireResistance => 0f;
        public float SlowResistance => 0f;
        public float ThornsDamage => definition != null ? Mathf.Max(0f, definition.thornsDamage) : 0f;
        public TowerTargetingMode TargetingMode => targetingMode;
        public bool CanChangeTargeting => definition != null && definition.behavior == TowerBehavior.Projectile;
        public bool CanSetRallyPoint => definition != null && definition.behavior == TowerBehavior.Barracks;
        public bool HasCustomRallyPoint => hasCustomRallyPoint;
        public Vector3 RallyPoint => rallyPoint;

        public void SetDamageMultiplier(float multiplier)
        {
            damageMultiplier = Mathf.Max(0.05f, multiplier);
        }

        public void SetFireRateMultiplier(float multiplier)
        {
            fireRateMultiplier = Mathf.Max(0.05f, multiplier);
        }

        public void SetTargetingMode(TowerTargetingMode mode)
        {
            targetingMode = mode;
        }

        public void Initialize(TowerDefinition towerDefinition, EnemyManager enemyManager, float towerDamageMultiplier = 1f)
        {
            definition = towerDefinition;
            enemies = enemyManager;
            targetingMode = towerDefinition.defaultTargetingMode;
            SetDamageMultiplier(towerDamageMultiplier);
            maxHealth = Mathf.Max(1f, towerDefinition.health);
            health = maxHealth;
            cooldown = Random.Range(0f, towerDefinition.fireInterval);
            respawnTimer = 0f;
            var renderer = GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = BootstrapMaterials.Get(towerDefinition.color);
            }

            if (towerDefinition.behavior == TowerBehavior.Barrier)
            {
                enemies.RegisterCombatTarget(this);
                EnsureBarrierHealthBar();
                UpdateBarrierHealthBar();
            }
            else if (towerDefinition.behavior == TowerBehavior.Barracks)
            {
                hasCustomRallyPoint = false;
                rallyPoint = enemies?.Route != null
                    ? enemies.Route.GetNearestRoadPoint(transform.position, out _)
                    : transform.position;
                rallyPoint.y = transform.position.y;
                CreateCave();
                FillBarracksImmediately();
            }
            else if (towerDefinition.behavior == TowerBehavior.Charge)
            {
                var maxActive = Mathf.Max(1, towerDefinition.beastMaxActive);
                var existing = GetComponents<BeastCharge>();
                beastCharges.Clear();
                nextBeastReadyTime = 0f;
                nextBeastBranchCursor = 0;
                for (var i = 0; i < maxActive; i++)
                {
                    var charge = i < existing.Length ? existing[i] : gameObject.AddComponent<BeastCharge>();
                    charge.Initialize(this, towerDefinition, enemies, ownsPen: i == 0, startInStandby: i > 0, beastIndex: i);
                    beastCharges.Add(charge);
                }
            }

            CreateCrew();
            EnsureCrewMarkers();

            UpdateAuraVisual();
        }

        // The cavemen's cave model, when installed: it replaces the greybox, its mouth to the road, and
        // the cavemen come out of its mouth (user, 2026-11-11).
        private GameObject cave;
        private Vector3 caveMouth;
        private Vector3 caveInside;

        private void CreateCave()
        {
            if (cave != null || definition.barracksUnitType != AlliedUnitType.Caveman)
            {
                return;
            }

            var outward = Vector3.forward;
            var route = enemies != null ? enemies.Route : null;
            if (route != null && route.TotalLength > 0f)
            {
                outward = route.GetNearestRoadPoint(transform.position, out _) - transform.position;
            }

            cave = CaveVisual.TryCreate(transform.parent, transform.position, outward, out caveMouth, out caveInside);
            if (cave != null && GetComponent<Renderer>() != null)
            {
                GetComponent<Renderer>().enabled = false;
            }
        }

        private void OnDestroy()
        {
            if (cave != null)
            {
                Destroy(cave);
            }

            if (crewVisual != null)
            {
                Destroy(crewVisual.gameObject);
            }

            if (definition != null && definition.behavior == TowerBehavior.Barrier)
            {
                enemies?.UnregisterCombatTarget(this);
            }

            if (auraDisc != null)
            {
                Destroy(auraDisc);
            }

            if (selectionDisc != null)
            {
                Destroy(selectionDisc);
            }

            if (rallyMarker != null)
            {
                Destroy(rallyMarker);
            }
        }

        private void Update()
        {
            if (definition == null || enemies == null)
            {
                return;
            }

            switch (definition.behavior)
            {
                case TowerBehavior.Barrier:
                case TowerBehavior.Charge:
                    return;
                case TowerBehavior.Barracks:
                    UpdateBarracks();
                    return;
                case TowerBehavior.SlowAura:
                    UpdateAuraVisual();
                    enemies.ApplySlowAura(RangeCenter, definition.range, definition.slowPercent, definition.slowCapacity);
                    return;
            }

            cooldown -= Time.deltaTime;
            // The horde answers target queries a few frames late and forgets those not asked again,
            // so while a throw is in the air the tower keeps asking, to have its answer at the release.
            if (pendingThrows > 0)
            {
                TryPeekTarget(out _, out _);
            }

            if (cooldown > 0f)
            {
                return;
            }

            var interval = Mathf.Max(0.01f, definition.fireInterval / fireRateMultiplier);
            // Allow multiple shots in a single frame at high Time.timeScale (e.g. 20x) so towers
            // match their 1x fire rate instead of capping at 1 shot per rendered frame.
            const int maxShotsPerFrame = 32;
            var shotsThisFrame = 0;
            while (cooldown <= 0f && shotsThisFrame < maxShotsPerFrame)
            {
                var late = Mathf.Min(-cooldown, Time.deltaTime, interval);

                if (crewVisual != null && !EffectsQuality.SkipAnimations)
                {
                    if (!TryPeekTarget(out var aim, out var aimIndex))
                    {
                        cooldown = 0f;
                        return;
                    }

                    // Faster fire makes the throws themselves quicker (user, 2026-11-18): the crew must
                    // keep up with the tower's interval, each thrower throwing once per crew's turn.
                    if (crewVisual.CycleSeconds > 0f && crewVisual.CrewCount > 0)
                    {
                        // 5% to spare: each is ready a moment before his turn, so the tower never waits.
                        crewVisual.ThrowSpeed = Mathf.Max(1f, 1.05f * crewVisual.CycleSeconds / (crewVisual.CrewCount * interval));
                    }

                    var thrower = crewVisual.StartThrow(aim);
                    if (thrower >= 0)
                    {
                        cooldown += interval;
                        shotsThisFrame++;
                        TestThrowStarts++;
                        StartCoroutine(ReleaseThrow(thrower, crewVisual.ReleaseLead, aimIndex));
                        continue;
                    }

                    // At high time scales (dt > interval), animation slots can saturate within one frame;
                    // fall back to direct fire so high-speed gameplay keeps full DPS.
                    if (shotsThisFrame > 0 || Time.deltaTime > interval)
                    {
                        if (FireOnce())
                        {
                            cooldown += interval;
                            shotsThisFrame++;
                            continue;
                        }

                        cooldown = 0f;
                        return;
                    }

                    // All throwers busy at normal speed: keep the wait time up to one frame.
                    cooldown = -late;
                    return;
                }

                if (FireOnce())
                {
                    cooldown += interval;
                    shotsThisFrame++;
                }
                else
                {
                    cooldown = 0f;
                    return;
                }
            }

            if (cooldown < -interval)
            {
                cooldown = -interval;
            }
        }

        // One shot (two with a double shot) at the tower's target; false when it has none.
        private bool FireOnce()
        {
            if (TryFireAtHordeTarget(out var hordeTargetIndex))
            {
                if (definition.doubleShotChance > 0f && Random.value < definition.doubleShotChance)
                {
                    TryFireAtSecondHordeTarget(hordeTargetIndex);
                }

                return true;
            }

            var target = enemies.GetEnemyByTargetingMode(RangeCenter, definition.range, definition.canHitFlying, targetingMode);
            if (target == null)
            {
                return false;
            }

            Fire(target);
            if (definition.doubleShotChance > 0f && Random.value < definition.doubleShotChance)
            {
                var secondTarget = enemies.GetNearestEnemyExcept(RangeCenter, definition.range, definition.canHitFlying, target) ?? target;
                Fire(secondTarget);
            }

            return true;
        }

        // The Spear Throwers' hunters and the Slingers on their tipi, when their models are installed
        // (user, 2026-11-11): they replace the greybox and throw by hand.
        private TowerCrewVisual crewVisual;
        private bool hasThrowOrigin;
        private Vector3 throwOrigin;
        private Vector3 throwFeet;

        /// <summary>The crew throwing for this tower, if its models are installed.</summary>
        public TowerCrewVisual CrewVisual => crewVisual;

        private void CreateCrew()
        {
            if (crewVisual != null)
            {
                return;
            }

            crewVisual = TowerCrewVisual.TryCreate(this, definition, enemies != null ? enemies.Route : null);
            if (crewVisual != null && GetComponent<Renderer>() != null)
            {
                GetComponent<Renderer>().enabled = false;
            }
        }

        // The goblin the tower would shoot now: its horde index (-1 for a goblin outside the horde).
        private bool TryPeekTarget(out Vector3 aim, out int hordeIndex)
        {
            aim = transform.position;
            hordeIndex = -1;
            if (enemies.TryGetHordeTargetSnapshot(RangeCenter, definition.range, definition.canHitFlying, targetingMode, out hordeIndex, out var position, out _))
            {
                aim = position;
                return true;
            }

            var target = enemies.GetEnemyByTargetingMode(RangeCenter, definition.range, definition.canHitFlying, targetingMode);
            if (target == null)
            {
                return false;
            }

            aim = target.transform.position;
            return true;
        }

        // The thrower keeps his goblin from the start of the throw: he turns after it as it walks, and
        // at the release the shot leaves his hand at it (a fresh pick then could lie behind him, and
        // spears flew the other way, user 2026-11-11). If it died meanwhile, the tower's target of that
        // moment; with none, the throw is wasted.
        private IEnumerator ReleaseThrow(int thrower, float lead, int hordeIndex)
        {
            pendingThrows++;
            var end = Time.time + lead;
            var hasLast = false;
            var last = Vector3.zero;
            var velocity = Vector3.zero;
            while (Time.time < end)
            {
                yield return null;
                if (crewVisual == null || enemies == null || hordeIndex < 0 || !enemies.TryGetHordeAgentPosition(hordeIndex, out var position))
                {
                    continue;
                }

                if (hasLast && Time.deltaTime > 0.004f && Time.timeScale >= 0.5f)
                {
                    var sampleVel = (position - last) / Time.deltaTime;
                    sampleVel.y = 0f;
                    // Guard against async GPU readback / hitstop dt spikes sending lead aim off-road.
                    if (sampleVel.sqrMagnitude > 100f)
                    {
                        sampleVel = sampleVel.normalized * 10f;
                    }
                    velocity = Vector3.Lerp(velocity, sampleVel, 0.3f);
                }

                last = position;
                hasLast = true;
                crewVisual.Aim(thrower, position);
            }

            // A few frames' grace for the target's answer.
            for (var attempt = 0; attempt < ReleaseAttempts; attempt++)
            {
                if (crewVisual == null || definition == null || enemies == null)
                {
                    break;
                }

                throwOrigin = crewVisual.ReleasePoint(thrower);
                throwFeet = crewVisual.Feet(thrower);
                hasThrowOrigin = true;
                bool fired;
                if (hordeIndex >= 0 && enemies.TryGetHordeAgentPosition(hordeIndex, out var position))
                {
                    velocity.y = 0f;
                    fired = FireAtHordeTarget(hordeIndex, position, velocity);
                    if (fired)
                    {
                        var toTarget = position - throwFeet;
                        TestThrows++;
                        TestThrowsOffFacing += Mathf.Abs(Mathf.DeltaAngle(crewVisual.FacingYaw(thrower),
                            Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg)) > 45f ? 1 : 0;
                    }
                    else
                    {
                        fired = FireOnce();
                    }
                }
                else
                {
                    fired = FireOnce();
                }

                hasThrowOrigin = false;
                if (fired)
                {
                    break;
                }

                yield return null;
            }

            pendingThrows--;
        }

        private const int ReleaseAttempts = 6;
        // Testing only: throws at a held goblin, and those more than 45 degrees off the thrower's facing.
        internal static int TestThrows;
        internal static int TestThrowStarts;
        internal static int TestThrowsOffFacing;
        private int pendingThrows;

        // While a tower being placed would overlap this one's border, all of it turns red: its
        // building, its crew, its units and its beast (user, 2026-11-12).
        private static readonly Color OverlapRed = new(1f, 0.12f, 0.1f, 1f);
        private MaterialPropertyBlock overlapBlock;
        private readonly List<Renderer> overlapRenderers = new();

        public bool OverlapTinted { get; private set; }

        public void SetOverlapTint(bool tinted)
        {
            if (OverlapTinted == tinted)
            {
                return;
            }

            OverlapTinted = tinted;
            overlapBlock ??= new MaterialPropertyBlock();
            overlapRenderers.Clear();
            overlapRenderers.AddRange(GetComponentsInChildren<Renderer>(true));
            if (crewVisual != null)
            {
                overlapRenderers.AddRange(crewVisual.GetComponentsInChildren<Renderer>(true));
            }

            if (cave != null)
            {
                overlapRenderers.AddRange(cave.GetComponentsInChildren<Renderer>(true));
            }

            for (var i = 0; i < beastCharges.Count; i++)
            {
                if (beastCharges[i] != null)
                {
                    beastCharges[i].CollectRenderers(overlapRenderers);
                }
            }
            foreach (var renderer in overlapRenderers)
            {
                if (renderer == null)
                {
                    continue;
                }

                if (!tinted)
                {
                    renderer.SetPropertyBlock(null);
                    continue;
                }

                renderer.GetPropertyBlock(overlapBlock);
                overlapBlock.SetColor("_Color", OverlapRed);
                overlapBlock.SetColor("_BaseColor", OverlapRed);
                renderer.SetPropertyBlock(overlapBlock);
            }
        }

        // Where a shot starts: the thrower's hand at the release, or the top of the greybox.
        private Vector3 ShotStart => hasThrowOrigin ? throwOrigin : transform.position + Vector3.up * 0.82f;

        private void Fire(EnemyActor target)
        {
            var projectileColor = definition.appliesFire
                ? PlaceholderPalette.Grey(.493f)
                : definition.projectilePattern == ProjectilePattern.ArcSplash ? PlaceholderPalette.Grey(.369f) : PlaceholderPalette.Grey(.841f);
            ProjectileActor.Spawn(this, definition, target, enemies, definition.damage * damageMultiplier, projectileColor);
        }

        private bool TryFireAtHordeTarget(out int targetIndex)
        {
            targetIndex = -1;
            if (enemies == null || definition == null)
            {
                return false;
            }

            if (!enemies.TryGetHordeTargetSnapshot(
                    RangeCenter,
                    definition.range,
                    definition.canHitFlying,
                    targetingMode,
                    out targetIndex,
                    out var targetPosition,
                    out var targetVelocity))
            {
                return false;
            }

            return FireAtHordeTarget(targetIndex, targetPosition, targetVelocity);
        }

        // A shot at one goblin of the horde, where it is now and how it moves.
        private bool FireAtHordeTarget(int targetIndex, Vector3 targetPosition, Vector3 targetVelocity)
        {
            var damage = definition.damage * damageMultiplier;
            if (definition.projectilePattern == ProjectilePattern.ArcSplash)
            {
                var duration = GetHordeShotDuration(targetPosition);
                GameAudio.PlayBoulderLaunch(ShotStart);
                if (EffectsQuality.SkipAnimations)
                {
                    ApplyHordeSplashNow(targetPosition, damage);
                }
                else
                {
                    GameAudio.PlayFallingWhistle(targetPosition);
                    StartCoroutine(ApplyDelayedHordeSplash(targetPosition, damage, duration));
                    SpawnHordeShotVisual(targetPosition, duration);
                }
                return true;
            }

            if (!enemies.TryReserveHordeDamage(targetIndex, damage))
            {
                return false;
            }

            if (definition.flyThroughShot)
            {
                SpawnHordePiercingShot(targetIndex, targetPosition, targetVelocity, damage);
                return true;
            }

            if (definition.pierce <= 0)
            {
                var duration = GetHordeShotDuration(targetPosition);
                GameAudio.PlaySlingThrow(ShotStart);
                if (EffectsQuality.SkipAnimations)
                {
                    RecordDamage(enemies.ResolveReservedHordeDamage(targetIndex, damage, ShotStart, knockback: 1.1f));
                    ApplyStoneSpecials(targetIndex, damage, targetPosition);
                }
                else
                {
                    var impactPosition = PredictHordeImpactPosition(targetPosition, targetVelocity, duration);
                    StartCoroutine(ApplyDelayedHordeDirectHit(targetIndex, damage, duration, impactPosition, ShotStart));
                    SpawnHordeShotVisual(impactPosition, duration);
                }
                return true;
            }

            var start = ShotStart;
            var queued = enemies.QueueHordeProjectile(
                start,
                targetPosition,
                0.26f,
                damage,
                0f,
                Mathf.Max(1, definition.pierce + 1),
                definition.canHitFlying,
                splash: false);
            if (!queued)
            {
                enemies.ReleaseReservedHordeDamage(targetIndex, damage);
                return false;
            }
            enemies.ReleaseReservedHordeDamage(targetIndex, damage);
            RecordDamage(damage);
            SpawnHordeShotVisual(targetPosition, GetHordeShotDuration(targetPosition));
            return true;
        }

        private bool TryFireAtSecondHordeTarget(int excludedTargetIndex)
        {
            if (enemies == null || definition == null)
            {
                return false;
            }

            if (definition.pierce > 0 || !enemies.TryGetSecondaryHordeTargetSnapshot(
                    RangeCenter,
                    definition.range,
                    definition.canHitFlying,
                    targetingMode,
                    out var targetIndex,
                    out var targetPosition,
                    out var targetVelocity))
            {
                return false;
            }

            var damage = definition.damage * damageMultiplier;
            if (targetIndex == excludedTargetIndex || !enemies.TryReserveHordeDamage(targetIndex, damage))
            {
                return false;
            }
            var duration = GetHordeShotDuration(targetPosition);
            GameAudio.PlaySlingThrow(ShotStart);
            if (EffectsQuality.SkipAnimations)
            {
                RecordDamage(enemies.ResolveReservedHordeDamage(targetIndex, damage, ShotStart, knockback: 1.1f));
                ApplyStoneSpecials(targetIndex, damage, targetPosition);
            }
            else
            {
                var impactPosition = PredictHordeImpactPosition(targetPosition, targetVelocity, duration);
                StartCoroutine(ApplyDelayedHordeDirectHit(targetIndex, damage, duration, impactPosition, ShotStart));
                SpawnHordeShotVisual(impactPosition, duration);
            }
            return true;
        }

        // `from`: where the shot left, so a kill falls away from the tower.
        private IEnumerator ApplyDelayedHordeDirectHit(int targetIndex, float damage, float delay, Vector3 impactPosition, Vector3 from)
        {
            yield return new WaitForSeconds(delay);
            if (enemies == null)
            {
                yield break;
            }

            var dealt = enemies.ResolveReservedHordeDamage(targetIndex, damage, from, knockback: 1.1f);
            RecordDamage(dealt);
            if (dealt > 0f && !EffectsQuality.SkipAnimations)
            {
                var hitDir = impactPosition - from;
                hitDir.y = 0f;
                hitDir = hitDir.sqrMagnitude > 0.001f ? hitDir.normalized : Vector3.forward;
                SpecialEffectVisuals.SpawnDustPuff(impactPosition + Vector3.up * 0.25f, hitDir * 1.4f + Vector3.up * 0.5f, 0.45f, 2);
                SpecialEffectVisuals.SpawnArmorSparks(impactPosition + Vector3.up * 0.4f, -hitDir, 3);
                GameAudio.PlaySlingHit(impactPosition);
            }
            ApplyStoneSpecials(targetIndex, damage, impactPosition);
        }

        // Slinger specials (user, 2026-11-08). TEMPORARY sizes until balancing.
        // Shrapnel: the pebbles fly on past the target and hit inside a circle this far beyond it.
        private const float ShrapnelReach = 1.5f;
        // Each pebble hits one goblin within this of where it lands.
        private const float ShrapnelPebbleRadius = 0.90f;
        private const float ShrapnelSpreadDegrees = 30f;
        // Ricochet: each bounce hops this far on along the shot and hits one goblin near there.
        private const float RicochetHop = 1.6f;
        private const float RicochetRadius = 0.98f;
        // Poisoned spear tips are drawn green.
        private static readonly Color PoisonedSpearColor = new(0.42f, 0.78f, 0.24f, 1f);
        private const float RicochetSeconds = 0.12f;
        // How far around the goblin hit the group specials reach: stun, poison cloud (2026-11-28).
        private const float GroupSpecialRadius = 1.6f;

        private void ApplyStoneSpecials(int targetIndex, float damage, Vector3 impactPosition)
        {
            if (enemies == null || definition == null)
            {
                return;
            }

            if (definition.stunChance > 0f && definition.stunSeconds > 0f && Random.value < definition.stunChance)
            {
                enemies.StunHordeTarget(targetIndex, definition.stunSeconds);
                GameAudio.PlaySlingStun(impactPosition);
                SpecialEffectVisuals.SpawnSpearShock(impactPosition, GroupSpecialRadius);
                // The goblins around it are stunned with it (user, 2026-11-28).
                if (definition.stunTargets > 0)
                {
                    enemies.StunAround(impactPosition, GroupSpecialRadius, definition.stunSeconds, definition.stunTargets + 1);
                    // The shock hurts them a little (user, 2026-11-28: the stun alone did nothing).
                    if (definition.stunShockFraction > 0f)
                    {
                        enemies.DamageInRadius(impactPosition, GroupSpecialRadius, damage * definition.stunShockFraction, definition.stunTargets, out _, targetIndex,
                            RecordDamage);
                    }
                }
            }

            var direction = impactPosition - transform.position;
            direction.y = 0f;
            direction = direction.sqrMagnitude > 0.001f ? direction.normalized : transform.forward;
            var stoneColor = PlaceholderPalette.Grey(.841f);
            var from = impactPosition + Vector3.up * 0.45f;

            if (definition.shrapnelTargets > 0 && definition.shrapnelDamageFraction > 0f && Random.value < definition.shrapnelChance)
            {
                // The stone bursts: a puff where it struck and one pebble per goblin, in a fan. Each
                // pebble hits one goblin for a share of the one before (user, 2026-11-27: 10, 5,
                // 2.5 at 50%). Only the damage really done counts (2026-11-18), reported by the horde.
                SpecialEffectVisuals.SpawnPuff(impactPosition, 0.9f);
                var pebbles = Mathf.Clamp(definition.shrapnelTargets, 1, 6);
                var pebbleDamage = damage;
                for (var i = 0; i < pebbles; i++)
                {
                    var angle = pebbles > 1 ? Mathf.Lerp(-ShrapnelSpreadDegrees, ShrapnelSpreadDegrees, i / (pebbles - 1f)) : 0f;
                    angle += Random.Range(-6f, 6f);
                    var aim = Quaternion.Euler(0f, angle, 0f) * direction;
                    pebbleDamage *= definition.shrapnelDamageFraction;
                    enemies.DamageInRadius(impactPosition + aim * ShrapnelReach, ShrapnelPebbleRadius, pebbleDamage, 1, out _, targetIndex, RecordDamage);
                    var reach = (ShrapnelReach + ShrapnelPebbleRadius) * Random.Range(0.8f, 1.05f);
                    var to = impactPosition + aim * reach;
                    to.y = 0.05f;
                    HordeProjectileVisual.SpawnPebble(from, to, stoneColor, Random.Range(0.18f, 0.26f), Random.Range(0.3f, 0.55f), 0.09f);
                }
            }

            if (definition.ricochetBounces > 0 && definition.ricochetDamageFraction > 0f && Random.value < definition.ricochetChance)
            {
                if (EffectsQuality.SkipAnimations)
                {
                    ApplyRicochetImmediate(impactPosition, direction, damage * definition.ricochetDamageFraction,
                        definition.ricochetBounces, targetIndex);
                }
                else
                {
                    StartCoroutine(Ricochet(impactPosition, direction, damage * definition.ricochetDamageFraction,
                        definition.ricochetBounces, targetIndex));
                }
            }
        }

        private void ApplyRicochetImmediate(Vector3 from, Vector3 direction, float damage, int bounces, int skipIndex)
        {
            for (var bounce = 0; bounce < bounces; bounce++)
            {
                var veer = (bounce % 2 == 0 ? 1f : -1f) * Random.Range(10f, 25f);
                direction = Quaternion.Euler(0f, veer, 0f) * direction;
                var to = from + direction * RicochetHop;
                if (enemies == null)
                {
                    return;
                }

                enemies.DamageInRadius(to, RicochetRadius, damage, 1, out _, skipIndex, RecordDamage);
                from = to;
            }
        }

        private IEnumerator Ricochet(Vector3 from, Vector3 direction, float damage, int bounces, int skipIndex)
        {
            var stoneColor = PlaceholderPalette.Grey(.841f);
            for (var bounce = 0; bounce < bounces; bounce++)
            {
                // Each bounce veers a little to one side, so a chain zigzags through the crowd.
                var veer = (bounce % 2 == 0 ? 1f : -1f) * Random.Range(10f, 25f);
                direction = Quaternion.Euler(0f, veer, 0f) * direction;
                var to = from + direction * RicochetHop;
                // It bounces: a puff where it touches down and a low hop to the next goblin.
                SpecialEffectVisuals.SpawnPuff(from, 0.6f);
                HordeProjectileVisual.SpawnPebble(from + Vector3.up * 0.15f, to + Vector3.up * 0.3f, stoneColor, RicochetSeconds,
                    0.45f, 0.12f);
                yield return new WaitForSeconds(RicochetSeconds);
                if (enemies == null)
                {
                    yield break;
                }

                enemies.DamageInRadius(to, RicochetRadius, damage, 1, out _, skipIndex, RecordDamage);
                from = to;
            }
        }

        // Greybox crew of the Spear Throwers: one small capsule per hunter on top of the rock, spread
        // around its centre. TEMPORARY until the hunters' model.
        private const float CrewSpotRadius = 0.28f;
        private const float CrewMarkerHeight = 0.5f;
        private const float ThrowHandHeight = 0.82f;

        private Vector3 GetCrewSpot(int index)
        {
            var count = Mathf.Max(1, definition.crewSize);
            var angle = (90f + index * 360f / count) * Mathf.Deg2Rad;
            var rockTop = transform.position.y + Mathf.Abs(transform.lossyScale.y) * 0.5f;
            var spot = transform.position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (count > 1 ? CrewSpotRadius : 0f);
            spot.y = rockTop;
            return spot;
        }

        private void EnsureCrewMarkers()
        {
            // The crew's models stand in for the markers.
            var crewSize = definition != null && crewVisual == null ? Mathf.Max(0, definition.crewSize) : 0;
            if (crewMarkers != null && crewMarkers.Length == crewSize)
            {
                return;
            }

            if (crewMarkers != null)
            {
                foreach (var old in crewMarkers)
                {
                    if (old != null)
                    {
                        Destroy(old.gameObject);
                    }
                }
                crewMarkers = null;
            }

            if (crewSize == 0)
            {
                return;
            }

            crewMarkers = new Transform[definition.crewSize];
            for (var i = 0; i < crewMarkers.Length; i++)
            {
                var marker = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                marker.name = $"Hunter_{i + 1}";
                SpearVisuals.RemoveColliders(marker);

                marker.GetComponent<Renderer>().sharedMaterial = BootstrapMaterials.Get(PlaceholderPalette.Grey(.62f));
                marker.transform.SetParent(transform, true);
                marker.transform.position = GetCrewSpot(i) + Vector3.up * CrewMarkerHeight * 0.5f;
                var parentScale = transform.lossyScale;
                marker.transform.localScale = new Vector3(
                    0.16f / Mathf.Max(0.01f, Mathf.Abs(parentScale.x)),
                    CrewMarkerHeight * 0.5f / Mathf.Max(0.01f, Mathf.Abs(parentScale.y)),
                    0.16f / Mathf.Max(0.01f, Mathf.Abs(parentScale.z)));
                crewMarkers[i] = marker.transform;
            }
        }

        // Where the next spear leaves from: the hand of the hunter whose turn it is. The hunters
        // take turns; each throw raises dust around that hunter's feet.
        private Vector3 TakeNextThrow()
        {
            if (hasThrowOrigin)
            {
                if (definition.throwsSpears)
                {
                    SpearVisuals.SpawnThrowDust(throwFeet);
                }

                return throwOrigin;
            }

            if (definition.crewSize <= 0)
            {
                return transform.position + Vector3.up * ThrowHandHeight;
            }

            var thrower = nextThrower % definition.crewSize;
            nextThrower = (thrower + 1) % definition.crewSize;
            var feet = GetCrewSpot(thrower);
            if (definition.throwsSpears)
            {
                SpearVisuals.SpawnThrowDust(feet);
            }

            return new Vector3(feet.x, transform.position.y + ThrowHandHeight, feet.z);
        }

        private void SpawnHordePiercingShot(int reservedTargetIndex, Vector3 targetPosition, Vector3 targetVelocity, float damage)
        {
            var start = TakeNextThrow();
            GameAudio.PlaySpearWhoosh(start);
            var targetDuration = Vector3.Distance(start, targetPosition + Vector3.up * 0.45f) /
                                 Mathf.Max(0.01f, definition.projectileSpeed);
            var predictedTarget = EffectsQuality.SkipAnimations
                ? targetPosition + Vector3.up * 0.45f
                : PredictHordeImpactPosition(targetPosition, targetVelocity, targetDuration) + Vector3.up * 0.45f;
            var flatDirection = predictedTarget - start;
            flatDirection.y = 0f;
            if (flatDirection.sqrMagnitude < 0.001f)
            {
                flatDirection = transform.forward;
            }
            flatDirection.Normalize();

            var targetFlatDistance = Vector3.Distance(
                new Vector3(start.x, 0f, start.z),
                new Vector3(predictedTarget.x, 0f, predictedTarget.z));
            var followThrough = definition.pierce > 0 ? 3.5f : 1.4f;
            var travelDistance = Mathf.Clamp(targetFlatDistance + followThrough, targetFlatDistance + 0.8f, definition.range * 1.25f);
            var end = start + flatDirection * travelDistance;
            end.y = predictedTarget.y;
            var duration = travelDistance / Mathf.Max(0.01f, definition.projectileSpeed);
            var projectileId = enemies.CreateHordeProjectileId();
            var firstSegment = true;
            var poisoned = definition.poisonDamagePerSecond > 0f;
            var shotColor = poisoned ? PoisonedSpearColor : PlaceholderPalette.Grey(.841f);
            System.Action<Vector3, Vector3> onTravel = (segmentStart, segmentEnd) =>
                {
                    enemies.QueueHordeProjectile(
                        segmentStart,
                        segmentEnd,
                        0.2f,
                        damage,
                        // Spears push the goblins they hit on along their flight.
                        definition.knockbackDistance,
                        Mathf.Max(1, definition.pierce + 1),
                        definition.canHitFlying,
                        splash: false,
                        // Poisoned tips poison like a burn, drawn green on the goblins.
                        burnDamagePerSecond: definition.poisonDamagePerSecond,
                        burnDuration: definition.poisonDamagePerSecond > 0f ? definition.poisonSeconds : 0f,
                        maxBurnStacks: 3,
                        projectileId: projectileId,
                        resetHitCount: firstSegment,
                        hitDamageKeep: definition.pierceDamageKeep,
                        heavyDamageMultiplier: definition.heavyDamageMultiplier,
                        poison: poisoned,
                        armorDamageBonus: definition.armorDamageBonus,
                        onDealt: RecordDamage,
                        poisonSlowFraction: poisoned ? definition.poisonSlowFraction : 0f,
                        poisonDamageReductionFraction: poisoned ? definition.poisonDamageReductionFraction : 0f);
                    firstSegment = false;
                };
            if (EffectsQuality.SkipAnimations)
            {
                onTravel(start, end);
                enemies.ReleaseReservedHordeDamage(reservedTargetIndex, damage);
                if (poisoned && definition.poisonCloudTargets > 0)
                {
                    enemies.BurnAround(predictedTarget, GroupSpecialRadius, definition.poisonDamagePerSecond, definition.poisonSeconds,
                        definition.poisonCloudTargets + 1, 3, poison: true, onBurnDamage: RecordDamage,
                        poisonSlowFraction: definition.poisonSlowFraction,
                        poisonDamageReductionFraction: definition.poisonDamageReductionFraction);
                }
                return;
            }

            if (definition.throwsSpears)
            {
                // The spear drops to the ground at the end of its flight, or stops in the last
                // goblin it can pierce, and stays standing there for a few seconds.
                HordeProjectileVisual.SpawnSpear(start, end, shotColor, duration, onTravel, projectileId,
                    (ground, direction) => SpearVisuals.SpawnStuckSpear(ground, direction, shotColor));
            }
            else
            {
                HordeProjectileVisual.Spawn(start, end, shotColor, false, duration, 0.12f, onTravel, projectileId);
            }
            StartCoroutine(ReleaseHordeReservationAfterFlight(reservedTargetIndex, damage, targetDuration + 0.12f));
            if (poisoned && definition.poisonCloudTargets > 0)
            {
                StartCoroutine(PoisonCloudAfterFlight(predictedTarget, targetDuration));
            }
        }

        // Poisoned Tips (user, 2026-11-28): where the spear strikes, a cloud poisons the goblins around.
        private IEnumerator PoisonCloudAfterFlight(Vector3 at, float delay)
        {
            yield return new WaitForSeconds(delay);
            if (enemies == null || definition == null)
            {
                yield break;
            }

            enemies.BurnAround(at, GroupSpecialRadius, definition.poisonDamagePerSecond, definition.poisonSeconds,
                definition.poisonCloudTargets + 1, 3, poison: true, onBurnDamage: RecordDamage,
                poisonSlowFraction: definition.poisonSlowFraction,
                poisonDamageReductionFraction: definition.poisonDamageReductionFraction);
        }

        private IEnumerator ReleaseHordeReservationAfterFlight(int targetIndex, float damage, float delay)
        {
            yield return new WaitForSeconds(delay);
            enemies?.ReleaseReservedHordeDamage(targetIndex, damage);
        }

        private static Vector3 PredictHordeImpactPosition(Vector3 targetPosition, Vector3 targetVelocity, float duration)
        {
            targetVelocity.y = 0f;
            var lead = targetVelocity * Mathf.Max(0f, duration);
            if (lead.sqrMagnitude > 12.25f)
            {
                lead = lead.normalized * 3.5f;
            }
            return targetPosition + lead;
        }

        private IEnumerator ApplyDelayedHordeSplash(Vector3 targetPosition, float damage, float delay)
        {
            yield return new WaitForSeconds(delay);
            ApplyHordeSplashNow(targetPosition, damage);
        }

        private void ApplyHordeSplashNow(Vector3 targetPosition, float damage)
        {
            if (enemies == null || definition == null)
            {
                return;
            }

            var radius = Mathf.Max(0.8f, definition.splashRadius);
            var burnDamage = definition.appliesFire ? definition.fireDamagePerTick : 0f;
            var burnRate = definition.appliesFire ? definition.fireTicksPerSecond : 0f;
            var burnDuration = definition.appliesFire ? definition.fireDuration : 0f;
            var burnStacks = definition.appliesFire ? definition.fireMaxStacks : 0;
            var knockback = Mathf.Max(definition.knockbackDistance, 1.15f) * 3.8f;
            var launch = definition.knockbackLaunch > 0f ? definition.knockbackLaunch : 0.85f;
            enemies.DamageAndKnockbackInRadius(
                targetPosition,
                radius,
                damage,
                knockback,
                out _,
                this,
                burnDamage,
                burnRate,
                burnDuration,
                burnStacks,
                launch: launch,
                canHitFlying: definition.canHitFlying,
                onDealt: RecordDamage);

            if (!EffectsQuality.SkipAnimations)
            {
                RockDebris.Burst(targetPosition + Vector3.up * 0.2f, Mathf.Clamp(radius * 0.35f, 0.35f, 0.75f), null);
                SpecialEffectVisuals.SpawnDustRing(targetPosition, radius, 12);
                SpecialEffectVisuals.SpawnGroundCrater(targetPosition, radius * 0.85f, 9f);
                DynamicLightManager.Flash(
                    targetPosition + Vector3.up * 0.6f,
                    definition.appliesFire ? new Color(1f, 0.55f, 0.18f, 1f) : new Color(0.95f, 0.82f, 0.55f, 1f),
                    radius * 2.2f,
                    1.4f,
                    0.22f);
                GroundTremor.Kick(targetPosition, Vector3.down, 0.28f, 0.016f);
                GameAudio.PlayRockImpact(targetPosition);
            }
        }

        private float GetHordeShotDuration(Vector3 targetPosition)
        {
            var start = ShotStart;
            var end = targetPosition + Vector3.up * (definition.projectilePattern == ProjectilePattern.ArcSplash ? 0.28f : 0.45f);
            var distance = Vector3.Distance(start, end);
            return definition.projectilePattern == ProjectilePattern.ArcSplash
                ? Mathf.Max(0.32f, distance / Mathf.Max(0.01f, definition.projectileSpeed) * Mathf.Max(1f, definition.arcFlightTimeMultiplier))
                : Mathf.Max(0.06f, distance / Mathf.Max(0.01f, definition.projectileSpeed));
        }

        private void SpawnHordeShotVisual(Vector3 targetPosition, float duration)
        {
            var projectileColor = definition.appliesFire
                ? PlaceholderPalette.Grey(.493f)
                : definition.projectilePattern == ProjectilePattern.ArcSplash ? PlaceholderPalette.Grey(.369f) : PlaceholderPalette.Grey(.841f);
            var start = ShotStart;
            var end = targetPosition + Vector3.up * (definition.projectilePattern == ProjectilePattern.ArcSplash ? 0.28f : 0.45f);
            var markerRadius = definition.projectilePattern == ProjectilePattern.ArcSplash
                ? Mathf.Max(0.55f, definition.splashRadius)
                : 0.14f;
            HordeProjectileVisual.Spawn(start, end, projectileColor, definition.projectilePattern == ProjectilePattern.ArcSplash, duration, markerRadius);
        }

        private void UpdateBarracks()
        {
            for (var i = alliedUnits.Count - 1; i >= 0; i--)
            {
                if (alliedUnits[i] == null || !alliedUnits[i].IsAlive)
                {
                    alliedUnits.RemoveAt(i);
                }
            }

            if (GetUsedBarracksSlots() >= definition.barracksCapacity)
            {
                return;
            }

            respawnTimer -= Time.deltaTime;
            var respawnInterval = Mathf.Max(0.5f, definition.barracksRespawnSeconds);
            while (respawnTimer <= 0f && GetUsedBarracksSlots() < definition.barracksCapacity)
            {
                SpawnAlliedUnit(alliedUnits.Count);
                respawnTimer += respawnInterval;
            }
            if (GetUsedBarracksSlots() >= definition.barracksCapacity && respawnTimer < 0f)
            {
                respawnTimer = 0f;
            }
        }

        private int GetUsedBarracksSlots()
        {
            var slotUse = 0;
            foreach (var unit in alliedUnits)
            {
                slotUse += unit != null ? Mathf.Max(1, definition.alliedUnitSlots) : 0;
            }

            return slotUse;
        }

        private void SpawnAlliedUnit(int index)
        {
            // The first free post: a fallen unit's post goes to the one who replaces him.
            index = 0;
            while (alliedUnits.Exists(other => other != null && other.Slot == index))
            {
                index++;
            }

            var go = GameObject.CreatePrimitive(definition.barracksUnitType == AlliedUnitType.Paladin ? PrimitiveType.Capsule : PrimitiveType.Cube);
            go.name = $"Allied_{definition.barracksUnitType}";
            go.transform.SetParent(transform, worldPositionStays: true);
            var angle = index * 75f * Mathf.Deg2Rad;
            var offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 0.9f;
            // From deep inside the cave, when the cave's model stands there: he walks out through its
            // mouth (user, 2026-11-11).
            var spawn = cave != null ? caveInside + offset * 0.2f : transform.position + offset;
            var unit = go.AddComponent<AlliedUnitActor>();
            unit.Initialize(this, definition, enemies, spawn, index);
            if (cave != null)
            {
                unit.ComeOutThrough(caveMouth + offset * 0.3f);
            }

            // With the Chief bought the chief always comes out first, and again first after he falls
            // (user, 2026-11-27; was every fifth caveman), even from a cave of one (user, 2026-11-28).
            if ((definition.chiefAuraBonus > 0f || definition.chiefHealthBonus > 0f) &&
                !alliedUnits.Exists(other => other != null && other.IsAlive && other.IsChief))
            {
                unit.MakeChief();
            }

            alliedUnits.Add(unit);
        }

        private void FillBarracksImmediately()
        {
            while (GetUsedBarracksSlots() < definition.barracksCapacity)
            {
                SpawnAlliedUnit(alliedUnits.Count);
            }

            respawnTimer = Mathf.Max(0.5f, definition.barracksRespawnSeconds);
        }

        public void TakeDamage(float damage, EnemyActor source)
        {
            if (definition == null || definition.behavior != TowerBehavior.Barrier || health <= 0f)
            {
                return;
            }

            health -= damage;
            UpdateBarrierDamageVisual();
            UpdateBarrierHealthBar();
            if (definition.thornsDamage > 0f && source != null && source.IsAlive)
            {
                var thornDamage = source.ApplyDamage(definition.thornsDamage);
                RecordDamage(thornDamage);
            }

            if (health > 0f)
            {
                return;
            }

            health = 0f;
            enemies?.UnregisterCombatTarget(this);
            gameObject.SetActive(false);
        }

        public void ApplyGpuCombatState(float authoritativeHealth, bool destroyed, EnemyDefinition sourceDefinition)
        {
            if (definition == null || definition.behavior != TowerBehavior.Barrier)
            {
                return;
            }

            health = Mathf.Clamp(authoritativeHealth, 0f, maxHealth);
            UpdateBarrierDamageVisual();
            UpdateBarrierHealthBar();
            if (!destroyed || health > 0f)
            {
                return;
            }

            enemies?.UnregisterCombatTarget(this);
            gameObject.SetActive(false);
        }

        public bool TryAddBlocker(EnemyActor enemy)
        {
            if (enemy == null || blockers.Contains(enemy))
            {
                return enemy != null;
            }

            blockers.Add(enemy);
            return true;
        }

        public void RemoveBlocker(EnemyActor enemy)
        {
            blockers.Remove(enemy);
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

        private void UpdateBarrierDamageVisual()
        {
            if (definition == null || definition.behavior != TowerBehavior.Barrier)
            {
                return;
            }

            var renderer = GetComponent<Renderer>();
            if (renderer == null)
            {
                return;
            }

            var healthPercent = Mathf.Clamp01(health / Mathf.Max(1f, maxHealth));
            renderer.material = BootstrapMaterials.Get(Color.Lerp(PlaceholderPalette.Grey(.304f), definition.color, healthPercent));
        }

        private void EnsureBarrierHealthBar()
        {
            if (barrierHealthFill != null)
            {
                return;
            }

            var root = new GameObject("BarrierHealthBar");
            root.transform.SetParent(transform, false);
            root.transform.localPosition = new Vector3(0f, 0.78f, 0f);
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;

            var background = GameObject.CreatePrimitive(PrimitiveType.Cube);
            background.name = "BarrierHealthBarBackground";
            background.transform.SetParent(root.transform, false);
            background.transform.localPosition = Vector3.zero;
            background.transform.localScale = new Vector3(1.28f, 0.08f, 0.12f);
            background.GetComponent<Renderer>().material = BootstrapMaterials.Get(PlaceholderPalette.Grey(.027f, 1f));

            var fill = GameObject.CreatePrimitive(PrimitiveType.Cube);
            fill.name = "BarrierHealthBarFill";
            fill.transform.SetParent(root.transform, false);
            fill.transform.localPosition = new Vector3(-0.64f, 0.012f, 0f);
            fill.transform.localScale = new Vector3(1.28f, 0.09f, 0.14f);
            fill.GetComponent<Renderer>().material = BootstrapMaterials.Get(PlaceholderPalette.Grey(.63f, 1f));
            barrierHealthFill = fill.transform;
        }

        private void UpdateBarrierHealthBar()
        {
            if (barrierHealthFill == null)
            {
                return;
            }

            var normalizedHealth = Mathf.Clamp01(health / Mathf.Max(1f, maxHealth));
            barrierHealthFill.localScale = new Vector3(1.28f * normalizedHealth, 0.09f, 0.14f);
            barrierHealthFill.localPosition = new Vector3(-0.64f + 0.64f * normalizedHealth, 0.012f, 0f);
        }

        public void NotifyAlliedUnitLost(AlliedUnitActor unit)
        {
            alliedUnits.Remove(unit);
        }

        public void SetSelected(bool selected)
        {
            EnsureSelectionVisual();
            selectionDisc.SetActive(selected);
            if (selected)
            {
                selectionDisc.transform.position = RangeCenter + Vector3.up * 0.24f;
                selectionDisc.transform.localScale = new Vector3(definition.range * 2f, 0.035f, definition.range * 2f);
            }

            if (CanSetRallyPoint)
            {
                EnsureRallyMarkerVisual();
                rallyMarker.SetActive(selected);
                if (selected)
                {
                    UpdateRallyMarkerPosition();
                }
            }
            else if (rallyMarker != null)
            {
                rallyMarker.SetActive(false);
            }
        }

        public bool TrySetRallyPoint(Vector3 worldPoint)
        {
            if (!CanSetRallyPoint || enemies?.Route == null)
            {
                return false;
            }

            var range = Mathf.Max(1f, definition.range);
            var delta = worldPoint - RangeCenter;
            delta.y = 0f;
            if (delta.sqrMagnitude > range * range)
            {
                return false;
            }

            var route = enemies.Route;
            var snapped = route.IsInsideCorridor(worldPoint)
                ? worldPoint
                : route.GetNearestRoadPoint(worldPoint, out _);
            snapped.y = transform.position.y;

            // Reject clicks far off the road, or whose snapped road point falls outside the rally zone.
            var clickToRoad = snapped - worldPoint;
            clickToRoad.y = 0f;
            var centerToRoad = snapped - RangeCenter;
            centerToRoad.y = 0f;
            if ((!route.IsInsideCorridor(worldPoint) && clickToRoad.sqrMagnitude > 2.25f) ||
                centerToRoad.sqrMagnitude > range * range)
            {
                return false;
            }

            ApplyRallyPoint(snapped);
            return true;
        }

        public void ApplySavedRallyPoint(Vector3 savedPoint)
        {
            if (!CanSetRallyPoint)
            {
                return;
            }

            savedPoint.y = transform.position.y;
            ApplyRallyPoint(savedPoint);
        }

        private void ApplyRallyPoint(Vector3 point)
        {
            hasCustomRallyPoint = true;
            rallyPoint = point;
            UpdateRallyMarkerPosition();
            for (var i = 0; i < alliedUnits.Count; i++)
            {
                if (alliedUnits[i] != null && alliedUnits[i].IsAlive)
                {
                    alliedUnits[i].BeginRelocatePost();
                }
            }

            for (var i = 0; i < alliedUnits.Count; i++)
            {
                if (alliedUnits[i] != null && alliedUnits[i].IsAlive)
                {
                    alliedUnits[i].RelocatePost(rallyPoint);
                }
            }
        }

        private void UpdateRallyMarkerPosition()
        {
            if (rallyMarker != null)
            {
                rallyMarker.transform.position = rallyPoint + Vector3.up * 0.28f;
            }
        }

        public int PickBranchForBeast(BeastCharge requester, PathRoute route, float chargeLength)
        {
            if (route == null)
            {
                return 0;
            }

            route.CollectEligibleBranches(transform.position, eligibleBeastBranches);
            var count = eligibleBeastBranches.Count;
            if (count == 0)
            {
                return 0;
            }

            if (count == 1)
            {
                return eligibleBeastBranches[0];
            }

            var hasActiveSibling = false;
            var minUsage = int.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var branch = eligibleBeastBranches[i];
                var usage = 0;
                for (var s = 0; s < beastCharges.Count; s++)
                {
                    var sibling = beastCharges[s];
                    if (sibling == null || sibling == requester || !sibling.HasActiveBranch)
                    {
                        continue;
                    }

                    hasActiveSibling = true;
                    if (sibling.ActiveBranchIndex == branch)
                    {
                        usage++;
                    }
                }

                if (usage < minUsage)
                {
                    minUsage = usage;
                }
            }

            var startOffset = nextBeastBranchCursor % count;
            var bestBranch = eligibleBeastBranches[startOffset];
            var bestSeparation = -1f;
            var probeSpan = Mathf.Max(8f, chargeLength);

            for (var step = 0; step < count; step++)
            {
                var branch = eligibleBeastBranches[(startOffset + step) % count];
                var usage = 0;
                for (var s = 0; s < beastCharges.Count; s++)
                {
                    var sibling = beastCharges[s];
                    if (sibling != null && sibling != requester && sibling.HasActiveBranch && sibling.ActiveBranchIndex == branch)
                    {
                        usage++;
                    }
                }

                if (usage != minUsage)
                {
                    continue;
                }

                if (!hasActiveSibling)
                {
                    bestBranch = branch;
                    break;
                }

                var startDist = route.EstimateBranchDistance(branch, transform.position, out _);
                var pHalf = route.SampleBranch(branch, Mathf.Max(0f, startDist - probeSpan * 0.5f));
                var pFull = route.SampleBranch(branch, Mathf.Max(0f, startDist - probeSpan));
                var minSep = float.PositiveInfinity;

                for (var s = 0; s < beastCharges.Count; s++)
                {
                    var sibling = beastCharges[s];
                    if (sibling == null || sibling == requester || !sibling.HasActiveBranch)
                    {
                        continue;
                    }

                    var sibBranch = sibling.ActiveBranchIndex;
                    var sibStart = route.EstimateBranchDistance(sibBranch, transform.position, out _);
                    var sHalf = route.SampleBranch(sibBranch, Mathf.Max(0f, sibStart - probeSpan * 0.5f));
                    var sFull = route.SampleBranch(sibBranch, Mathf.Max(0f, sibStart - probeSpan));
                    var sep = (Vector3.Distance(pHalf, sHalf) + Vector3.Distance(pFull, sFull)) * 0.5f;
                    if (sep < minSep)
                    {
                        minSep = sep;
                    }
                }

                if (bestSeparation < 0f || minSep > bestSeparation + 1f)
                {
                    bestSeparation = minSep;
                    bestBranch = branch;
                }
            }

            nextBeastBranchCursor = (nextBeastBranchCursor + 1) % count;
            return bestBranch;
        }

        public void NotifyBeastLaunched()
        {
            if (beastCharges.Count <= 1 || definition == null)
            {
                return;
            }

            var interval = Mathf.Max(0.5f, definition.fireInterval / Mathf.Max(0.05f, fireRateMultiplier));
            nextBeastReadyTime = Time.time + interval;
            PromoteStandbyBeast();
        }

        public void NotifyBeastReturned()
        {
            if (beastCharges.Count <= 1)
            {
                return;
            }

            PromoteStandbyBeast();
        }

        private void PromoteStandbyBeast()
        {
            for (var i = 0; i < beastCharges.Count; i++)
            {
                if (beastCharges[i] != null && beastCharges[i].IsResting)
                {
                    return;
                }
            }

            for (var i = 0; i < beastCharges.Count; i++)
            {
                if (beastCharges[i] != null && beastCharges[i].IsStandby)
                {
                    var wait = Mathf.Max(0.5f, nextBeastReadyTime - Time.time);
                    beastCharges[i].EnterPen(wait);
                    return;
                }
            }
        }

        public void RecordDamage(float damage)
        {
            DamageDealt += damage;
        }

        public void RecordDamageBreakdown(float hpDamage, float armorDamage, float fireDamage, float poisonDamage, EnemyDefinition enemy)
        {
            if (hpDamage > 0f) HealthDamageDealt += hpDamage;
            if (armorDamage > 0f) ArmorDamageDealt += armorDamage;
            if (fireDamage > 0f) FireDamageDealt += fireDamage;
            if (poisonDamage > 0f) PoisonDamageDealt += poisonDamage;

            var total = hpDamage + armorDamage + fireDamage + poisonDamage;
            if (total <= 0f || enemy == null)
            {
                return;
            }

            if (enemy.healsEnemies)
            {
                ShamanDamageDealt += total;
            }
            else if (enemy.role == EnemyRole.Heavy || enemy.cannotBePushed)
            {
                BruteDamageDealt += total;
            }
            else
            {
                RunnerDamageDealt += total;
            }
        }

        private void UpdateAuraVisual()
        {
            if (definition == null || definition.behavior != TowerBehavior.SlowAura)
            {
                if (auraDisc != null)
                {
                    auraDisc.SetActive(false);
                }
                return;
            }

            EnsureAuraVisual();
            auraDisc.SetActive(definition.slowPercent > 0f && definition.slowCapacity > 0f);
            auraDisc.transform.position = transform.position + Vector3.up * 0.22f;
            auraDisc.transform.localScale = new Vector3(definition.range * 2f, 0.025f, definition.range * 2f);
        }

        private void EnsureAuraVisual()
        {
            if (auraDisc != null)
            {
                return;
            }

            auraDisc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            auraDisc.name = "BellSlowAura";
            auraDisc.GetComponent<Renderer>().material = BootstrapMaterials.Get(PlaceholderPalette.Grey(.644f, 0.12f));
        }

        private void EnsureSelectionVisual()
        {
            if (selectionDisc != null)
            {
                return;
            }

            selectionDisc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            selectionDisc.name = "TowerSelectionRange";
            selectionDisc.GetComponent<Renderer>().material = BootstrapMaterials.Get(PlaceholderPalette.Grey(.856f, 0.16f));
            selectionDisc.SetActive(false);
        }

        private void EnsureRallyMarkerVisual()
        {
            if (rallyMarker != null)
            {
                return;
            }

            rallyMarker = new GameObject("CaveRallyMarker");

            var outer = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            outer.name = "OuterRing";
            outer.transform.SetParent(rallyMarker.transform, false);
            outer.transform.localScale = new Vector3(2.2f, 0.035f, 2.2f);
            outer.GetComponent<Renderer>().material = BootstrapMaterials.Get(new Color(1f, 0.78f, 0.2f, 0.45f));

            var center = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            center.name = "CenterDot";
            center.transform.SetParent(rallyMarker.transform, false);
            center.transform.localPosition = Vector3.up * 0.02f;
            center.transform.localScale = new Vector3(0.65f, 0.04f, 0.65f);
            center.GetComponent<Renderer>().material = BootstrapMaterials.Get(new Color(1f, 0.92f, 0.45f, 0.85f));

            rallyMarker.SetActive(false);
        }
    }
}
