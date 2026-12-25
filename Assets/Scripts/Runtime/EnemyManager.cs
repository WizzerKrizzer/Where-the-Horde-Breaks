using System;
using System.Collections.Generic;
using TowerDefense.Data;
using TowerDefense.Simulation;
using UnityEngine;

namespace TowerDefense.Runtime
{
    public sealed class EnemyManager : MonoBehaviour
    {
        private readonly List<EnemyActor> activeEnemies = new();
        private readonly List<ICombatTarget> combatTargets = new();
        private readonly Queue<EnemyActor> pool = new();
        private readonly List<EnemyDefinition> spawnSequence = new();
        private readonly Dictionary<Vector2Int, List<EnemyActor>> spatialBuckets = new();
        private readonly List<EnemyActor> targetCandidates = new();
        private static Mesh sharedDetailedEnemyMesh;
        private static Mesh sharedLowEnemyMesh;
        private WaveDefinition wave;
        private PathRoute path;
        private EnemyCorpseManager corpseManager;
        private HordeEnemyManager hordePrototype;
        private readonly List<EnemyDistance> damageCandidates = new();
        private const float SpatialCellSize = 3.2f;
        private const int MaxNearbyEnemyResults = 42;
        private int spatialBucketsFrame = -1;
        private float elapsed;
        private float spawnWindowStartTime;
        private float nextSpawnTime;
        private int burstPatternIndex;
        private int currentWindowSpawnCount;
        private int currentWindowSpawned;
        private int actorSpawnSequenceIndex;
        private int totalSpawned;
        private int totalResolved;
        private readonly EnemyRunStats fallbackRunStats = new();

        public IReadOnlyList<EnemyActor> ActiveEnemies => activeEnemies;
        public EnemyRunStats RunStats => hordePrototype != null && (hordePrototype.IsRunning || hordePrototype.RunStats.HasData)
            ? hordePrototype.RunStats
            : fallbackRunStats;
        public int ActiveEnemyCount => hordePrototype != null && hordePrototype.IsRunning ? hordePrototype.ActiveCount : activeEnemies.Count;
        public int TotalSpawned => hordePrototype != null && hordePrototype.IsRunning ? hordePrototype.TotalSpawned : totalSpawned;
        public int TotalResolved => hordePrototype != null && hordePrototype.IsRunning ? hordePrototype.TotalResolved : totalResolved;
        public HordeEnemyManager.HordePerformanceSnapshot HordePerformance => hordePrototype != null
            ? hordePrototype.Performance
            : default;
        public bool HasWave => wave != null || (hordePrototype != null && hordePrototype.IsRunning);
        public bool IsWaveComplete => hordePrototype != null && hordePrototype.IsRunning
            ? hordePrototype.IsComplete
            : wave != null && totalSpawned >= spawnSequence.Count && activeEnemies.Count == 0;
        public event Action<EnemyDefinition> EnemySpawned;
        public event Action<EnemyDefinition> EnemyKilled;
        public event Action<EnemyDefinition> EnemyEscaped;

        public void SetCorpseManager(EnemyCorpseManager manager)
        {
            corpseManager = manager;
        }

        public void SetHordePrototype(HordeEnemyManager manager)
        {
            if (hordePrototype != null)
            {
                hordePrototype.EnemySpawned -= ForwardHordeEnemySpawned;
                hordePrototype.EnemyKilled -= ForwardHordeEnemyKilled;
                hordePrototype.EnemyEscaped -= ForwardHordeEnemyEscaped;
            }

            hordePrototype = manager;
            if (hordePrototype != null)
            {
                hordePrototype.EnemySpawned += ForwardHordeEnemySpawned;
                hordePrototype.EnemyKilled += ForwardHordeEnemyKilled;
                hordePrototype.EnemyEscaped += ForwardHordeEnemyEscaped;
                hordePrototype.SetCombatTargets(combatTargets);
            }
        }

        private void OnDestroy()
        {
            SetHordePrototype(null);
        }

        private void ForwardHordeEnemySpawned(EnemyDefinition definition) => EnemySpawned?.Invoke(definition);
        private void ForwardHordeEnemyKilled(EnemyDefinition definition) => EnemyKilled?.Invoke(definition);
        private void ForwardHordeEnemyEscaped(EnemyDefinition definition) => EnemyEscaped?.Invoke(definition);

        public void SetLevelRoute(PathRoute route)
        {
            path = route;
        }

        public void BeginWave(WaveDefinition waveDefinition, PathRoute route, bool useDataHordePrototype = false)
        {
            ClearAll(clearCombatTargets: false);
            corpseManager?.ClearAllVisuals();
            if (useDataHordePrototype)
            {
                wave = null;
                path = route;
                totalSpawned = 0;
                totalResolved = 0;
                hordePrototype?.BeginWave(waveDefinition, route);
                return;
            }

            hordePrototype?.StopWave();

            wave = waveDefinition;
            path = route;
            elapsed = 0f;
            spawnWindowStartTime = 0f;
            nextSpawnTime = 0f;
            burstPatternIndex = 0;
            currentWindowSpawnCount = GetNextWindowSpawnCount();
            currentWindowSpawned = 0;
            actorSpawnSequenceIndex = 0;
            totalSpawned = 0;
            totalResolved = 0;
            BuildSpawnSequence();
            // A wave without enemies (Level 1 for now) stays set, so it is complete at once.
            if (path == null || !path.HasUsableRoute)
            {
                wave = null;
            }
        }

        public void PrepareWave(WaveDefinition waveDefinition, PathRoute route, bool useDataHordePrototype)
        {
            if (useDataHordePrototype)
            {
                hordePrototype?.PrepareWave(waveDefinition, route);
            }
        }

        public void StopWave()
        {
            wave = null;
            hordePrototype?.StopWave();
            ClearAll(clearCombatTargets: true);
            corpseManager?.ClearAllVisuals();
        }

        public void SpawnDebug(EnemyDefinition enemyDefinition, PathRoute route)
        {
            if (enemyDefinition == null || route == null || !route.HasUsableRoute)
            {
                return;
            }

            // A level whose wave is a horde sends real horde goblins before the battle.
            if (hordePrototype != null && hordePrototype.TrySpawnSandbox(enemyDefinition))
            {
                return;
            }

            path = route;
            Spawn(enemyDefinition, 0f, countTowardWaveTotal: false);
        }

        public void SpawnConvertedEnemy(EnemyDefinition enemyDefinition, Vector3 position)
        {
            if (enemyDefinition == null || path == null || !path.HasUsableRoute)
            {
                return;
            }

            Spawn(enemyDefinition, EstimatePathDistance(position), countTowardWaveTotal: false);
        }

        private void Update()
        {
            if (wave == null || spawnSequence.Count == 0)
            {
                return;
            }

            elapsed += Time.deltaTime;
            while (elapsed >= nextSpawnTime && totalSpawned < spawnSequence.Count)
            {
                Spawn(spawnSequence[totalSpawned]);
                AdvanceSpawnSchedule();
            }
        }

        public void CollectNearbyEnemies(Vector3 position, float radius, List<EnemyActor> results, int maxResults = MaxNearbyEnemyResults)
        {
            results.Clear();
            if (activeEnemies.Count == 0 || radius <= 0f)
            {
                return;
            }

            RebuildSpatialBucketsIfNeeded();
            var center = GetSpatialCell(position);
            var cellRadius = Mathf.CeilToInt(radius / SpatialCellSize);
            var radiusSq = radius * radius;
            for (var x = center.x - cellRadius; x <= center.x + cellRadius; x++)
            {
                for (var y = center.y - cellRadius; y <= center.y + cellRadius; y++)
                {
                    if (!spatialBuckets.TryGetValue(new Vector2Int(x, y), out var bucket))
                    {
                        continue;
                    }

                    for (var i = 0; i < bucket.Count; i++)
                    {
                        var enemy = bucket[i];
                        if (enemy == null || !enemy.IsAlive)
                        {
                            continue;
                        }

                        var offset = enemy.transform.position - position;
                        if (offset.x * offset.x + offset.z * offset.z <= radiusSq)
                        {
                            results.Add(enemy);
                            if (maxResults > 0 && results.Count >= maxResults)
                            {
                                return;
                            }
                        }
                    }
                }
            }
        }

        private void RebuildSpatialBucketsIfNeeded()
        {
            var rebuildInterval = activeEnemies.Count >= 5000 ? 4 : activeEnemies.Count >= 2500 ? 3 : activeEnemies.Count >= 900 ? 2 : 1;
            if (spatialBucketsFrame >= 0 && Time.frameCount - spatialBucketsFrame < rebuildInterval)
            {
                return;
            }

            spatialBucketsFrame = Time.frameCount;
            foreach (var bucket in spatialBuckets.Values)
            {
                bucket.Clear();
            }

            for (var i = 0; i < activeEnemies.Count; i++)
            {
                var enemy = activeEnemies[i];
                if (enemy == null || !enemy.IsAlive)
                {
                    continue;
                }

                var cell = GetSpatialCell(enemy.transform.position);
                if (!spatialBuckets.TryGetValue(cell, out var bucket))
                {
                    bucket = new List<EnemyActor>(16);
                    spatialBuckets.Add(cell, bucket);
                }

                bucket.Add(enemy);
            }
        }

        private static Vector2Int GetSpatialCell(Vector3 position)
        {
            return new Vector2Int(
                Mathf.FloorToInt(position.x / SpatialCellSize),
                Mathf.FloorToInt(position.z / SpatialCellSize));
        }

        private void BuildSpawnSequence()
        {
            spawnSequence.Clear();
            if (wave?.entries == null)
            {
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
                }
            }
        }

        private int GetNextWindowSpawnCount()
        {
            if (wave.randomSpawnBurstMax >= wave.randomSpawnBurstMin && wave.randomSpawnBurstMin > 0)
            {
                return UnityEngine.Random.Range(wave.randomSpawnBurstMin, wave.randomSpawnBurstMax + 1);
            }

            var pattern = wave.spawnBurstPattern;
            if (pattern != null && pattern.Length > 0)
            {
                var count = Mathf.Max(1, pattern[burstPatternIndex % pattern.Length]);
                burstPatternIndex++;
                return count;
            }

            return 1;
        }

        private void AdvanceSpawnSchedule()
        {
            currentWindowSpawned++;
            var windowDuration = Mathf.Max(0.01f, wave.spawnInterval);
            if (currentWindowSpawned < currentWindowSpawnCount)
            {
                nextSpawnTime = spawnWindowStartTime + windowDuration * currentWindowSpawned / currentWindowSpawnCount;
                return;
            }

            spawnWindowStartTime += windowDuration;
            currentWindowSpawnCount = GetNextWindowSpawnCount();
            currentWindowSpawned = 0;
            nextSpawnTime = spawnWindowStartTime;
        }

        public void NotifyEnemyKilled(EnemyActor enemy)
        {
            if (activeEnemies.Remove(enemy))
            {
                corpseManager?.SpawnCorpse(enemy);
                totalResolved++;
                EnemyKilled?.Invoke(enemy.Definition);
            }
        }

        public void NotifyEnemyEscaped(EnemyActor enemy)
        {
            if (activeEnemies.Remove(enemy))
            {
                totalResolved++;
                EnemyEscaped?.Invoke(enemy.Definition);
            }
        }

        public EnemyActor GetNearestEnemy(Vector3 position, float range)
        {
            return GetNearestEnemy(position, range, canHitFlying: true);
        }

        public EnemyActor GetNearestEnemy(Vector3 position, float range, bool canHitFlying)
        {
            return GetEnemyByTargetingMode(position, range, canHitFlying, TowerTargetingMode.Closest);
        }

        public bool TryGetLeadEnemyAimPoint(float radius, out Vector3 aimPoint)
        {
            aimPoint = Vector3.zero;
            if (hordePrototype != null && hordePrototype.IsRunning)
            {
                return hordePrototype.TryGetLeadAimPoint(radius, out aimPoint);
            }

            if (path == null || activeEnemies.Count == 0)
            {
                return false;
            }

            EnemyActor lead = null;
            var bestPathDistance = float.MinValue;
            foreach (var enemy in activeEnemies)
            {
                if (enemy == null || !enemy.IsAlive)
                {
                    continue;
                }

                if (enemy.PathDistance > bestPathDistance)
                {
                    lead = enemy;
                    bestPathDistance = enemy.PathDistance;
                }
            }

            if (lead == null)
            {
                return false;
            }

            var lookBack = Mathf.Max(0.2f, radius * 0.55f);
            var speedLead = Mathf.Clamp(lead.Definition != null ? lead.Definition.speed * 0.22f : 0f, 0f, radius * 0.28f);
            aimPoint = path.Sample(Mathf.Max(0f, lead.PathDistance + speedLead - lookBack));
            return true;
        }

        public bool TryGetSmartEnemyAimPoint(
            float radius,
            bool preferHeavy,
            bool preferCluster,
            float minRemainingHealth,
            out Vector3 aimPoint,
            out Vector3 rollDirection)
        {
            aimPoint = Vector3.zero;
            rollDirection = Vector3.zero;
            if (hordePrototype != null && hordePrototype.IsRunning)
            {
                return hordePrototype.TryGetSmartAimPoint(
                    radius,
                    preferHeavy,
                    preferCluster,
                    minRemainingHealth,
                    out aimPoint,
                    out rollDirection);
            }

            if (path == null || activeEnemies.Count == 0)
            {
                return false;
            }

            EnemyActor chosen = null;
            var bestScore = float.MinValue;
            foreach (var enemy in activeEnemies)
            {
                if (enemy == null || !enemy.IsAlive)
                {
                    continue;
                }

                var isHeavy = enemy.Definition != null &&
                              (enemy.Definition.role == EnemyRole.Heavy || enemy.Definition.role == EnemyRole.Boss);
                var score = enemy.PathDistance;
                if (preferHeavy && isHeavy)
                {
                    score += 1000f;
                }
                else if (minRemainingHealth > 0f && enemy.Health <= minRemainingHealth)
                {
                    score -= 100f;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    chosen = enemy;
                }
            }

            if (chosen == null)
            {
                return false;
            }

            var targetDistance = preferCluster
                ? Mathf.Max(0f, chosen.PathDistance - Mathf.Max(0.45f, radius * 0.65f))
                : chosen.PathDistance;
            aimPoint = path.Sample(targetDistance);
            var ahead = path.Sample(Mathf.Min(path.TotalLength, targetDistance + 0.5f));
            var tangent = ahead - aimPoint;
            tangent.y = 0f;
            rollDirection = tangent.sqrMagnitude > 0.0001f ? -tangent.normalized : Vector3.zero;
            return true;
        }

        public EnemyActor GetEnemyByTargetingMode(Vector3 position, float range, bool canHitFlying, TowerTargetingMode targetingMode)
        {
            if (hordePrototype != null && hordePrototype.IsRunning)
            {
                return null;
            }

            EnemyActor best = null;
            var bestDistance = range * range;
            var bestScore = float.MinValue;
            CollectNearbyEnemies(position, range, targetCandidates);
            foreach (var enemy in targetCandidates)
            {
                if (!IsValidTowerTarget(enemy, canHitFlying))
                {
                    continue;
                }

                var distance = (enemy.transform.position - position).sqrMagnitude;
                if (distance > range * range)
                {
                    continue;
                }

                var score = -distance;
                switch (targetingMode)
                {
                    case TowerTargetingMode.First:
                        score = enemy.PathDistance;
                        break;
                    case TowerTargetingMode.Last:
                        score = -enemy.PathDistance;
                        break;
                    case TowerTargetingMode.HighestHealth:
                        score = enemy.Health;
                        break;
                    case TowerTargetingMode.Heaviest:
                        score = (enemy.Definition != null ? enemy.Definition.mass : 1f) * 100000f + enemy.PathDistance;
                        break;
                }

                if (best == null || score > bestScore || (Mathf.Approximately(score, bestScore) && distance < bestDistance))
                {
                    best = enemy;
                    bestScore = score;
                    bestDistance = distance;
                }
            }

            return best;
        }

        public EnemyActor GetNearestEnemyExcept(Vector3 position, float range, bool canHitFlying, EnemyActor excludedEnemy)
        {
            EnemyActor best = null;
            var bestDistance = range * range;
            CollectNearbyEnemies(position, range, targetCandidates);
            foreach (var enemy in targetCandidates)
            {
                if (!enemy.IsAlive || enemy == excludedEnemy || (enemy.Definition.isFlying && !canHitFlying))
                {
                    continue;
                }

                var distance = (enemy.transform.position - position).sqrMagnitude;
                if (distance <= bestDistance)
                {
                    best = enemy;
                    bestDistance = distance;
                }
            }

            return best;
        }

        private static bool IsValidTowerTarget(EnemyActor enemy, bool canHitFlying)
        {
            return enemy != null && enemy.IsAlive && (!enemy.Definition.isFlying || canHitFlying);
        }

        public ICombatTarget GetNearestCombatTarget(Vector3 position, float range, float enemyMass)
        {
            ICombatTarget best = null;
            var bestDistance = float.PositiveInfinity;
            for (var i = combatTargets.Count - 1; i >= 0; i--)
            {
                var target = combatTargets[i];
                if (target == null || !target.IsAlive)
                {
                    combatTargets.RemoveAt(i);
                    continue;
                }

                if (target.CurrentBlockedMass + enemyMass > target.BlockCapacity)
                {
                    continue;
                }

                var allowedRange = range + Mathf.Max(0f, target.CombatRadius);
                var distance = XzDistanceSq(target.Position, position);
                if (distance <= allowedRange * allowedRange && distance <= bestDistance)
                {
                    best = target;
                    bestDistance = distance;
                }
            }

            return best;
        }

        public void RegisterCombatTarget(ICombatTarget target)
        {
            if (target != null && !combatTargets.Contains(target))
            {
                combatTargets.Add(target);
                hordePrototype?.SetCombatTargets(combatTargets);
            }
        }

        public void UnregisterCombatTarget(ICombatTarget target)
        {
            combatTargets.Remove(target);
            hordePrototype?.SetCombatTargets(combatTargets);
        }

        public PathRoute Route => path;

        public Vector3 GetNearestPathPosition(Vector3 position)
        {
            if (path == null || path.TotalLength <= 0f)
            {
                return position;
            }

            return path.Sample(EstimatePathDistance(position));
        }

        public Vector3 GetPathSidePosition(Vector3 position, float sideDistance)
        {
            if (path == null || path.TotalLength <= 0f)
            {
                return position;
            }

            var distance = EstimatePathDistance(position);
            var center = path.Sample(distance);
            var before = path.Sample(Mathf.Max(0f, distance - 0.5f));
            var after = path.Sample(Mathf.Min(path.TotalLength, distance + 0.5f));
            var tangent = after - before;
            tangent.y = 0f;
            if (tangent.sqrMagnitude < 0.001f)
            {
                tangent = Vector3.forward;
            }

            var side = Vector3.Cross(Vector3.up, tangent.normalized);
            var desiredSide = Vector3.Dot(position - center, side) >= 0f ? side : -side;
            return center + desiredSide * Mathf.Max(0f, sideDistance);
        }

        private static float XzDistanceSq(Vector3 a, Vector3 b)
        {
            var x = a.x - b.x;
            var z = a.z - b.z;
            return x * x + z * z;
        }

        public void HealEnemiesInRadius(Vector3 center, float radius, float amount, EnemyActor excludedEnemy)
        {
            if (amount <= 0f)
            {
                return;
            }

            var radiusSq = radius * radius;
            CollectNearbyEnemies(center, radius, targetCandidates, maxResults: 96);
            foreach (var enemy in targetCandidates)
            {
                if (!enemy.IsAlive || enemy == excludedEnemy || (enemy.transform.position - center).sqrMagnitude > radiusSq)
                {
                    continue;
                }

                var beforeHeal = enemy.Health;
                enemy.Heal(amount);
                var actualHealed = Mathf.Max(0f, enemy.Health - beforeHeal);
                if (actualHealed > 0.0001f)
                {
                    fallbackRunStats.RecordHeal(excludedEnemy != null ? excludedEnemy.Definition : null, enemy.Definition, actualHealed);
                }
            }
        }

        public void ApplySlowAura(Vector3 center, float radius, float slowPercent, float capacity)
        {
            if (hordePrototype != null && hordePrototype.IsRunning)
            {
                hordePrototype.ApplySlowAura(center, radius, slowPercent, capacity);
                return;
            }

            if (slowPercent <= 0f || capacity <= 0f)
            {
                return;
            }

            var radiusSq = radius * radius;
            var usedCapacity = 0f;
            CollectNearbyEnemies(center, radius, targetCandidates, maxResults: 96);
            foreach (var enemy in targetCandidates)
            {
                if (!enemy.IsAlive || (enemy.transform.position - center).sqrMagnitude > radiusSq)
                {
                    continue;
                }

                var cost = Mathf.Max(0.1f, enemy.Definition.mass);
                if (usedCapacity + cost > capacity)
                {
                    continue;
                }

                enemy.ApplySlow(slowPercent, 0.15f);
                usedCapacity += cost;
            }
        }

        /// <summary>Stuns every enemy within radius of center for seconds (the rock's quake, mammoth slam).</summary>
        public void StunInRadius(Vector3 center, float radius, float seconds, bool heavySlowInsteadOfStun = false)
        {
            if (hordePrototype != null && hordePrototype.IsRunning)
            {
                hordePrototype.StunInRadius(center, radius, seconds, heavySlowInsteadOfStun);
                return;
            }

            if (radius <= 0f || seconds <= 0f)
            {
                return;
            }

            var radiusSq = radius * radius;
            CollectNearbyEnemies(center, radius, targetCandidates, maxResults: 128);
            foreach (var enemy in targetCandidates)
            {
                if (enemy.IsAlive && (enemy.transform.position - center).sqrMagnitude <= radiusSq)
                {
                    if (heavySlowInsteadOfStun && enemy.Definition != null && enemy.Definition.mass >= 2.5f)
                    {
                        enemy.ApplySlow(0.60f, seconds * 1.5f);
                    }
                    else
                    {
                        enemy.ApplySlow(0.95f, seconds);
                    }
                }
            }
        }

        /// <summary>Stuns up to maxTargets horde goblins around center (Stunning Stones, 2026-11-28).</summary>
        public void StunAround(Vector3 center, float radius, float seconds, int maxTargets)
        {
            if (hordePrototype != null && hordePrototype.IsRunning)
            {
                hordePrototype.StunAround(center, radius, seconds, maxTargets);
            }
        }

        /// <summary>Sets up to maxTargets horde goblins around center burning, or poisoned (2026-11-28).</summary>
        public void BurnAround(Vector3 center, float radius, float damagePerSecond, float seconds, int maxTargets, int maxStacks, bool poison, Action<float> onBurnDamage = null, float poisonSlowFraction = 0f, float poisonDamageReductionFraction = 0f)
        {
            if (hordePrototype != null && hordePrototype.IsRunning)
            {
                hordePrototype.BurnAround(center, radius, damagePerSecond, seconds, maxTargets, maxStacks, poison, onBurnDamage, poisonSlowFraction, poisonDamageReductionFraction);
            }
        }

        /// <summary>Stuns one horde goblin for seconds (the slingers' stunning stone).</summary>
        public void StunHordeTarget(int targetIndex, float seconds)
        {
            if (hordePrototype != null && hordePrototype.IsRunning)
            {
                hordePrototype.StunTarget(targetIndex, seconds);
            }
        }

        /// <summary>
        /// Damage to the enemies in the circle. With <paramref name="onDealt"/> the damage really
        /// done is reported through it (for the GPU horde a few frames later) and only that should
        /// be counted; the return value is then 0 for the horde.
        /// </summary>
        public float DamageInRadius(Vector3 center, float radius, float damage, int maxTargets, out int hitCount, int skipHordeIndex = -1, System.Action<float> onDealt = null, bool ignoreArmor = false)
        {
            if (hordePrototype != null && hordePrototype.IsRunning)
            {
                return hordePrototype.DamageInRadius(center, radius, damage, maxTargets, out hitCount, skipHordeIndex, onDealt, ignoreArmor);
            }

            var radiusSq = radius * radius;
            hitCount = 0;
            var appliedDamage = 0f;
            damageCandidates.Clear();
            CollectNearbyEnemies(center, radius, targetCandidates, maxResults: 128);
            for (var i = targetCandidates.Count - 1; i >= 0; i--)
            {
                var enemy = targetCandidates[i];
                if (!enemy.IsAlive)
                {
                    continue;
                }

                var distanceSq = (enemy.transform.position - center).sqrMagnitude;
                if (distanceSq <= radiusSq)
                {
                    damageCandidates.Add(new EnemyDistance(enemy, distanceSq));
                }
            }

            damageCandidates.Sort((a, b) => a.distanceSq.CompareTo(b.distanceSq));
            var targetCount = Mathf.Min(Mathf.Max(0, maxTargets), damageCandidates.Count);
            for (var i = 0; i < targetCount; i++)
            {
                appliedDamage += damageCandidates[i].enemy.ApplyDamage(damage);
                hitCount++;
            }

            if (appliedDamage > 0f)
            {
                onDealt?.Invoke(appliedDamage);
            }

            return appliedDamage;
        }

        public float DamageAndKnockbackInRadius(
            Vector3 center,
            float radius,
            float damage,
            float knockbackDistance,
            out int hitCount,
            TowerActor burnSource = null,
            float burnDamagePerTick = 0f,
            float burnTicksPerSecond = 0f,
            float burnDuration = 0f,
            int maxBurnStacks = 0,
            float launch = 0f,
            Vector3? pushAxis = null,
            float pushForward = 1f,
            bool canHitFlying = true,
            Action<float> onDealt = null)
        {
            return DamageAndKnockbackInRadiusInternal(
                center,
                radius,
                damage,
                knockbackDistance,
                160,
                out hitCount,
                burnSource,
                burnDamagePerTick,
                burnTicksPerSecond,
                burnDuration,
                maxBurnStacks,
                0f,
                launch,
                0,
                0f,
                false,
                pushAxis,
                pushForward,
                canHitFlying,
                onDealt);
        }

        public float DamageAndKnockbackInRadius(
            Vector3 center,
            float radius,
            float damage,
            float knockbackDistance,
            int maxTargets,
            out int hitCount,
            float knockbackPropagationRadius = 0f,
            float launch = 0f,
            int reportId = 0,
            float maxPushMass = 0f,
            bool ignoreArmor = false,
            Vector3? pushAxis = null,
            float pushForward = 1f,
            bool canHitFlying = true,
            Action<float> onDealt = null)
        {
            return DamageAndKnockbackInRadiusInternal(
                center,
                radius,
                damage,
                knockbackDistance,
                maxTargets,
                out hitCount,
                null,
                0f,
                0f,
                0f,
                0,
                knockbackPropagationRadius,
                launch,
                reportId,
                maxPushMass,
                ignoreArmor,
                pushAxis,
                pushForward,
                canHitFlying,
                onDealt);
        }

        // Nothing pushes an enemy that cannot be pushed (the boss); maxPushMass > 0 also spares the
        // heavier ones (the mammoth does not push Orc Brutes until upgraded).
        internal static bool CanBePushed(EnemyDefinition definition, float maxPushMass)
        {
            return definition == null ||
                   (!definition.cannotBePushed && (maxPushMass <= 0f || definition.mass <= maxPushMass));
        }

        private int lastAreaReportId;
        private readonly Dictionary<int, float> cpuAreaReports = new();
        private readonly Dictionary<int, float> cpuBlockedReports = new();
        private float cpuBlockedMass;

        /// <summary>
        /// The mass of the enemies that effects with this report id hit but could not push (see
        /// CanBePushed), returned and cleared.
        /// </summary>
        public float TakeBlockedReport(int reportId)
        {
            var mass = 0f;
            if (cpuBlockedReports.TryGetValue(reportId, out var cpuMass))
            {
                mass += cpuMass;
                cpuBlockedReports.Remove(reportId);
            }

            if (hordePrototype != null)
            {
                mass += hordePrototype.TakeBlockedReport(reportId);
            }

            return mass;
        }

        /// <summary>
        /// A new id for DamageAndKnockbackInRadius's reportId: the mass of enemies on the ground that
        /// those effects hit adds up under it, and TakeAreaReport returns and clears it. The GPU
        /// horde reports a few frames late.
        /// </summary>
        public int CreateAreaReport() => ++lastAreaReportId;

        public float TakeAreaReport(int reportId)
        {
            var mass = 0f;
            if (cpuAreaReports.TryGetValue(reportId, out var cpuMass))
            {
                mass += cpuMass;
                cpuAreaReports.Remove(reportId);
            }

            if (hordePrototype != null)
            {
                mass += hordePrototype.TakeAreaReport(reportId);
            }

            return mass;
        }

        /// <summary>
        /// Throws every enemy within radius off the line through center along axis: mostly sideways,
        /// a little forward (the rolling rock). Without the GPU horde it pushes straight out instead.
        /// </summary>
        /// <summary>
        /// Throws the goblins within radius off the axis: sideways and along it, none back. forward
        /// scales the share along it (1: mostly sideways, the rock; 3: mostly ahead, the mammoth's
        /// scoop). Bodies heavier than maxPushMass stay put (0: no limit).
        /// </summary>
        public void ThrowOffLine(Vector3 center, float radius, float knockback, float launch, Vector3 axis,
            float forward = 1f, float maxPushMass = 0f)
        {
            if (hordePrototype != null && hordePrototype.IsRunning &&
                hordePrototype.ThrowOffLine(center, radius, knockback, launch, axis, forward, maxPushMass))
            {
                return;
            }

            DamageAndKnockbackInRadius(center, radius, 0f, knockback, 0, out _, launch: launch, maxPushMass: maxPushMass);
        }

        /// <summary>
        /// A bomb (user, 2026-11-14; only the test bomb for now): everything within coreRadius takes
        /// coreDamage and is thrown; a wave then spreads to reach, hurting (edgeDamage at the core's
        /// edge down to nothing at reach) and pushing out, hardest near the core. The GPU horde only.
        /// </summary>
        public bool Bomb(Vector3 center, float coreRadius, float reach, float coreDamage, float edgeDamage,
            float coreKnockback, float waveKnockback, float coreLaunch = 1.6f, float waveLaunch = 0.2f)
        {
            return hordePrototype != null && hordePrototype.IsRunning &&
                   hordePrototype.Bomb(center, coreRadius, reach, coreDamage, edgeDamage, coreKnockback,
                       waveKnockback, coreLaunch, waveLaunch);
        }

        private float DamageAndKnockbackInRadiusInternal(
            Vector3 center,
            float radius,
            float damage,
            float knockbackDistance,
            int maxTargets,
            out int hitCount,
            TowerActor burnSource,
            float burnDamagePerTick,
            float burnTicksPerSecond,
            float burnDuration,
            int maxBurnStacks,
            float knockbackPropagationRadius,
            float launch = 0f,
            int reportId = 0,
            float maxPushMass = 0f,
            bool ignoreArmor = false,
            Vector3? pushAxis = null,
            float pushForward = 1f,
            bool canHitFlying = true,
            Action<float> onDealt = null)
        {
            if (hordePrototype != null && hordePrototype.IsRunning)
            {
                return hordePrototype.DamageAndKnockbackInRadius(
                    center,
                    radius,
                    damage,
                    knockbackDistance,
                    maxTargets,
                    out hitCount,
                    burnDamagePerTick,
                    burnTicksPerSecond,
                    burnDuration,
                    maxBurnStacks,
                    knockbackPropagationRadius,
                    launch,
                    reportId,
                    maxPushMass,
                    ignoreArmor,
                    burnSource != null ? burnSource.RecordDamage : null,
                    pushAxis,
                    pushForward,
                    canHitFlying,
                    onDealt);
            }

            if (reportId != 0)
            {
                cpuBlockedMass = 0f;
                var applied = DamageAndKnockbackInRadiusInternal(center, radius, damage, knockbackDistance, maxTargets, out hitCount,
                    burnSource, burnDamagePerTick, burnTicksPerSecond, burnDuration, maxBurnStacks, knockbackPropagationRadius, launch,
                    0, maxPushMass);
                cpuAreaReports.TryGetValue(reportId, out var reported);
                cpuAreaReports[reportId] = reported + hitCount;
                if (cpuBlockedMass > 0f)
                {
                    cpuBlockedReports.TryGetValue(reportId, out var blocked);
                    cpuBlockedReports[reportId] = blocked + cpuBlockedMass;
                }

                return applied;
            }

            var radiusSq = radius * radius;
            hitCount = 0;
            var appliedDamage = 0f;
            CollectNearbyEnemies(center, radius, targetCandidates, maxTargets > 0 ? maxTargets : 0);
            for (var i = targetCandidates.Count - 1; i >= 0; i--)
            {
                if (maxTargets > 0 && hitCount >= maxTargets)
                {
                    break;
                }

                var enemy = targetCandidates[i];
                if (!enemy.IsAlive)
                {
                    continue;
                }

                if ((enemy.transform.position - center).sqrMagnitude > radiusSq)
                {
                    continue;
                }

                if (CanBePushed(enemy.Definition, maxPushMass))
                {
                    enemy.ApplyKnockback(center, knockbackDistance);
                }
                else if (knockbackDistance > 0f)
                {
                    cpuBlockedMass += Mathf.Max(0.1f, enemy.Definition.mass);
                }

                appliedDamage += enemy.ApplyDamage(damage);
                enemy.ApplyBurn(burnSource, burnDamagePerTick, burnTicksPerSecond, burnDuration, maxBurnStacks);
                hitCount++;
            }

            return appliedDamage;
        }

        public bool TryGetHordeTargetPosition(Vector3 position, float range, bool canHitFlying, TowerTargetingMode targetingMode, out Vector3 targetPosition)
        {
            targetPosition = Vector3.zero;
            return hordePrototype != null
                && hordePrototype.IsRunning
                && hordePrototype.TryGetTargetPosition(position, range, canHitFlying, targetingMode, out targetPosition);
        }

        public bool TryGetHordeTargetSnapshot(Vector3 position, float range, bool canHitFlying, TowerTargetingMode targetingMode, out int targetIndex, out Vector3 targetPosition, out Vector3 targetVelocity)
        {
            targetIndex = -1;
            targetPosition = Vector3.zero;
            targetVelocity = Vector3.zero;
            return hordePrototype != null
                && hordePrototype.IsRunning
                && hordePrototype.TryGetTargetSnapshot(position, range, canHitFlying, targetingMode, out targetIndex, out targetPosition, out targetVelocity);
        }

        public bool TryGetNearestHordeTargetExcept(Vector3 position, float range, bool canHitFlying, int excludedIndex, out int targetIndex, out Vector3 targetPosition, out Vector3 targetVelocity)
        {
            targetIndex = -1;
            targetPosition = Vector3.zero;
            targetVelocity = Vector3.zero;
            return hordePrototype != null
                && hordePrototype.IsRunning
                && hordePrototype.TryGetNearestTargetExcept(position, range, canHitFlying, excludedIndex, out targetIndex, out targetPosition, out targetVelocity);
        }

        public bool TryGetSecondaryHordeTargetSnapshot(Vector3 position, float range, bool canHitFlying, TowerTargetingMode targetingMode, out int targetIndex, out Vector3 targetPosition, out Vector3 targetVelocity)
        {
            targetIndex = -1;
            targetPosition = Vector3.zero;
            targetVelocity = Vector3.zero;
            return hordePrototype != null
                && hordePrototype.IsRunning
                && hordePrototype.TryGetSecondaryTargetSnapshot(position, range, canHitFlying, targetingMode, out targetIndex, out targetPosition, out targetVelocity);
        }

        public float DamageHordeTarget(Vector3 position, float range, bool canHitFlying, TowerTargetingMode targetingMode, float damage, out Vector3 targetPosition)
        {
            targetPosition = Vector3.zero;
            return hordePrototype != null && hordePrototype.IsRunning
                ? hordePrototype.DamageTarget(position, range, canHitFlying, targetingMode, damage, out targetPosition)
                : 0f;
        }

        // Where a horde goblin was last seen, while it can still be hit.
        public bool TryGetHordeAgentPosition(int targetIndex, out Vector3 position)
        {
            position = Vector3.zero;
            return hordePrototype != null && hordePrototype.IsRunning && hordePrototype.TryGetAgentPosition(targetIndex, out position);
        }

        // `from`: where the blow came from, so a kill falls away from it.
        public float DamageHordeTarget(int targetIndex, float damage, Vector3? from = null, bool ignoreArmor = false, float knockback = 0f, float lift = 0f)
        {
            return hordePrototype != null && hordePrototype.IsRunning
                ? hordePrototype.DamageTarget(targetIndex, damage, from, ignoreArmor, knockback, lift)
                : 0f;
        }

        public bool TryReserveHordeDamage(int targetIndex, float damage)
        {
            return hordePrototype != null && hordePrototype.IsRunning && hordePrototype.TryReserveDamage(targetIndex, damage);
        }

        public float ResolveReservedHordeDamage(int targetIndex, float damage, Vector3? from = null, float knockback = 0f, float lift = 0f)
        {
            return hordePrototype != null && hordePrototype.IsRunning
                ? hordePrototype.ResolveReservedDamage(targetIndex, damage, from, knockback, lift)
                : 0f;
        }

        public void ReleaseReservedHordeDamage(int targetIndex, float damage)
        {
            if (hordePrototype != null && hordePrototype.IsRunning)
            {
                hordePrototype.ReleaseReservedDamage(targetIndex, damage);
            }
        }

        public bool QueueHordeProjectile(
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
            System.Action<float> onDealt = null,
            float poisonSlowFraction = 0f,
            float poisonDamageReductionFraction = 0f)
        {
            return hordePrototype != null && hordePrototype.IsRunning && hordePrototype.QueueProjectile(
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
                onDealt,
                poisonSlowFraction,
                poisonDamageReductionFraction);
        }

        public uint CreateHordeProjectileId()
        {
            return hordePrototype != null && hordePrototype.IsRunning
                ? hordePrototype.CreateProjectileId()
                : 0u;
        }

        public void ClearAll(bool clearCombatTargets = true)
        {
            foreach (var enemy in activeEnemies)
            {
                if (enemy != null)
                {
                    enemy.gameObject.SetActive(false);
                    pool.Enqueue(enemy);
                }
            }

            activeEnemies.Clear();
            spatialBucketsFrame = -1;
            actorSpawnSequenceIndex = 0;
            if (clearCombatTargets)
            {
                combatTargets.Clear();
            }
        }

        private void Spawn(EnemyDefinition enemyDefinition)
        {
            Spawn(enemyDefinition, 0f, countTowardWaveTotal: true);
        }

        private void Spawn(EnemyDefinition enemyDefinition, float initialOffset, bool countTowardWaveTotal)
        {
            if (path == null || !path.HasUsableRoute)
            {
                return;
            }

            var actor = pool.Count > 0 ? pool.Dequeue() : CreateEnemyActor(enemyDefinition);
            var individualSpeed = ResolveActorSpeed(enemyDefinition, actorSpawnSequenceIndex++);
            actor.Initialize(
                enemyDefinition,
                path,
                this,
                Mathf.Clamp(initialOffset, 0f, path.TotalLength),
                wave != null && wave.useEndpointSeeking,
                individualSpeed);
            activeEnemies.Add(actor);
            if (countTowardWaveTotal)
            {
                totalSpawned++;
            }
            EnemySpawned?.Invoke(enemyDefinition);
        }

        private float ResolveActorSpeed(EnemyDefinition enemyDefinition, int spawnIndex)
        {
            var speed = Mathf.Max(0.1f, enemyDefinition != null ? enemyDefinition.speed : 3f);
            if (wave != null)
            {
                speed *= Mathf.Max(0.1f, wave.enemySpeedMultiplier);
                if (wave.randomEnemySpeedMin > 0f && wave.randomEnemySpeedMax >= wave.randomEnemySpeedMin)
                {
                    return UnityEngine.Random.Range(wave.randomEnemySpeedMin, wave.randomEnemySpeedMax);
                }
            }

            return speed * EnemyActor.GetPersonalSpeedFactor(spawnIndex);
        }

        public float EstimatePathDistance(Vector3 position)
        {
            if (path == null || path.TotalLength <= 0f)
            {
                return 0f;
            }

            var bestDistance = 0f;
            var bestDistanceSq = float.PositiveInfinity;
            var step = Mathf.Max(0.5f, path.TotalLength / 90f);
            for (var distance = 0f; distance <= path.TotalLength; distance += step)
            {
                var distanceSq = (path.Sample(distance) - position).sqrMagnitude;
                if (distanceSq < bestDistanceSq)
                {
                    bestDistanceSq = distanceSq;
                    bestDistance = distance;
                }
            }

            return bestDistance;
        }

        private EnemyActor CreateEnemyActor(EnemyDefinition enemyDefinition)
        {
            var go = new GameObject($"Enemy_{enemyDefinition.id}");
            go.name = $"Enemy_{enemyDefinition.id}";
            go.transform.SetParent(transform);
            var meshFilter = go.AddComponent<MeshFilter>();
            meshFilter.sharedMesh = GetDetailedEnemyMesh();
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = BootstrapMaterials.Get(enemyDefinition.color);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go.AddComponent<EnemyActor>();
        }

        public static Mesh GetLowEnemyMesh()
        {
            if (sharedLowEnemyMesh != null)
            {
                return sharedLowEnemyMesh;
            }

            const int segments = 12;
            const int rings = 6;
            var vertices = new Vector3[2 + segments * (rings - 1)];
            var triangles = new int[segments * 6 * (rings - 1)];
            vertices[0] = new Vector3(0f, 2f, 0f);
            for (var ring = 1; ring < rings; ring++)
            {
                var latitude = Mathf.PI * ring / rings;
                var radius = Mathf.Sin(latitude);
                var y = 1f + Mathf.Cos(latitude);
                for (var segment = 0; segment < segments; segment++)
                {
                    var longitude = Mathf.PI * 2f * segment / segments;
                    vertices[1 + (ring - 1) * segments + segment] = new Vector3(
                        Mathf.Cos(longitude) * radius,
                        y,
                        Mathf.Sin(longitude) * radius);
                }
            }

            var bottomIndex = vertices.Length - 1;
            vertices[bottomIndex] = Vector3.zero;
            var triangle = 0;
            for (var segment = 0; segment < segments; segment++)
            {
                var next = (segment + 1) % segments;
                triangles[triangle++] = 0;
                triangles[triangle++] = 1 + segment;
                triangles[triangle++] = 1 + next;
            }

            for (var ring = 0; ring < rings - 2; ring++)
            {
                var currentRing = 1 + ring * segments;
                var nextRing = currentRing + segments;
                for (var segment = 0; segment < segments; segment++)
                {
                    var next = (segment + 1) % segments;
                    triangles[triangle++] = currentRing + segment;
                    triangles[triangle++] = nextRing + segment;
                    triangles[triangle++] = nextRing + next;
                    triangles[triangle++] = currentRing + segment;
                    triangles[triangle++] = nextRing + next;
                    triangles[triangle++] = currentRing + next;
                }
            }

            var lastRing = 1 + (rings - 2) * segments;
            for (var segment = 0; segment < segments; segment++)
            {
                var next = (segment + 1) % segments;
                triangles[triangle++] = lastRing + segment;
                triangles[triangle++] = bottomIndex;
                triangles[triangle++] = lastRing + next;
            }

            // The procedural latitude/longitude order above is counter-clockwise in
            // Unity's mesh convention. Reverse every face so back-face culling keeps
            // the outside surface rather than making the far LOD look hollow.
            for (var index = 0; index < triangles.Length; index += 3)
            {
                (triangles[index + 1], triangles[index + 2]) =
                    (triangles[index + 2], triangles[index + 1]);
            }

            sharedLowEnemyMesh = new Mesh
            {
                name = "LowEnemyRounded",
                vertices = vertices,
                triangles = triangles
            };
            sharedLowEnemyMesh.RecalculateNormals();
            sharedLowEnemyMesh.RecalculateBounds();
            return sharedLowEnemyMesh;
        }

        public static Mesh GetDetailedEnemyMesh()
        {
            if (sharedDetailedEnemyMesh != null)
            {
                return sharedDetailedEnemyMesh;
            }

            var template = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var templateMesh = template.GetComponent<MeshFilter>().sharedMesh;
            var vertices = templateMesh.vertices;
            for (var i = 0; i < vertices.Length; i++)
            {
                vertices[i] = new Vector3(vertices[i].x * 2f, vertices[i].y * 1.9f + 1f, vertices[i].z * 2f);
            }

            sharedDetailedEnemyMesh = new Mesh
            {
                name = "DetailedEnemy",
                vertices = vertices,
                triangles = templateMesh.triangles
            };
            UnityEngine.Object.Destroy(template);
            sharedDetailedEnemyMesh.RecalculateNormals();
            sharedDetailedEnemyMesh.RecalculateBounds();
            return sharedDetailedEnemyMesh;
        }

        private static void RemovePrimitiveColliders(GameObject gameObject)
        {
            var components = gameObject.GetComponents<Component>();
            for (var i = components.Length - 1; i >= 0; i--)
            {
                var component = components[i];
                if (component != null && component.GetType().Name.Contains("Collider"))
                {
                    Destroy(component);
                }
            }
        }

        private readonly struct EnemyDistance
        {
            public readonly EnemyActor enemy;
            public readonly float distanceSq;

            public EnemyDistance(EnemyActor enemy, float distanceSq)
            {
                this.enemy = enemy;
                this.distanceSq = distanceSq;
            }
        }
    }
}
