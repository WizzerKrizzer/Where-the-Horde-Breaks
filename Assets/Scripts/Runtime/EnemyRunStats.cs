using System.Collections.Generic;
using TowerDefense.Data;
using UnityEngine;

namespace TowerDefense.Runtime
{
    public sealed class EnemyTypeRunStats
    {
        public EnemyDefinition Definition { get; }
        public int Spawned { get; internal set; }
        public int Killed { get; internal set; }
        public int Escaped { get; internal set; }
        public float BaseHealthSpawned { get; internal set; }
        public float HealingReceived { get; internal set; }
        public int TimesHealed { get; internal set; }
        public float DamageToWall { get; internal set; }
        public float DamageToAllies { get; internal set; }
        public int AlliesKilled { get; internal set; }
        public float HealingDone { get; internal set; }
        public int HealApplications { get; internal set; }

        private readonly Dictionary<EnemyDefinition, float> healingDoneByTarget = new();
        public IReadOnlyDictionary<EnemyDefinition, float> HealingDoneByTarget => healingDoneByTarget;

        public float EffectiveHealth => BaseHealthSpawned + HealingReceived;

        internal EnemyTypeRunStats(EnemyDefinition definition)
        {
            Definition = definition;
        }

        internal void AddHealingDoneTo(EnemyDefinition target, float amount)
        {
            HealingDone += amount;
            HealApplications++;
            if (target == null)
            {
                return;
            }

            healingDoneByTarget.TryGetValue(target, out var current);
            healingDoneByTarget[target] = current + amount;
        }
    }

    /// <summary>
    /// Per-run breakdown of how much pressure each enemy type created: HP pool absorbed,
    /// shaman healing (total and per target type), wall/defender damage, ally kills and leaks.
    /// Kept after a run ends until the next run starts so the player can inspect it.
    /// </summary>
    public sealed class EnemyRunStats
    {
        private readonly List<EnemyTypeRunStats> entries = new();
        private readonly Dictionary<EnemyDefinition, EnemyTypeRunStats> byDefinition = new();

        public IReadOnlyList<EnemyTypeRunStats> Entries => entries;
        public float TotalBaseHealth { get; private set; }
        public float TotalHealed { get; private set; }
        public float TotalEffectiveHealth => TotalBaseHealth + TotalHealed;
        public int TotalHealApplications { get; private set; }
        public float TotalWallDamage { get; private set; }
        public float TotalAllyDamage { get; private set; }
        public int TotalAlliesKilled { get; private set; }
        public int TotalEscaped { get; private set; }
        public int Version { get; private set; }
        public bool HasData => entries.Count > 0;

        public void Reset()
        {
            entries.Clear();
            byDefinition.Clear();
            TotalBaseHealth = 0f;
            TotalHealed = 0f;
            TotalHealApplications = 0;
            TotalWallDamage = 0f;
            TotalAllyDamage = 0f;
            TotalAlliesKilled = 0;
            TotalEscaped = 0;
            Version++;
        }

        public void RecordSpawn(EnemyDefinition definition, float spawnedHealth)
        {
            var entry = GetOrCreate(definition);
            if (entry == null)
            {
                return;
            }

            var hp = Mathf.Max(0f, spawnedHealth);
            entry.Spawned++;
            entry.BaseHealthSpawned += hp;
            TotalBaseHealth += hp;
            Version++;
        }

        public void RecordKilled(EnemyDefinition definition)
        {
            var entry = GetOrCreate(definition);
            if (entry == null)
            {
                return;
            }

            entry.Killed++;
            Version++;
        }

        public void RecordEscaped(EnemyDefinition definition)
        {
            var entry = GetOrCreate(definition);
            if (entry == null)
            {
                return;
            }

            entry.Escaped++;
            TotalEscaped++;
            Version++;
        }

        public void RecordHeal(EnemyDefinition healerDefinition, EnemyDefinition targetDefinition, float amount)
        {
            var healed = Mathf.Max(0f, amount);
            if (healed <= 0.0001f)
            {
                return;
            }

            var targetEntry = GetOrCreate(targetDefinition);
            if (targetEntry != null)
            {
                targetEntry.HealingReceived += healed;
                targetEntry.TimesHealed++;
            }

            var healerEntry = GetOrCreate(healerDefinition);
            if (healerEntry != null)
            {
                healerEntry.AddHealingDoneTo(targetDefinition, healed);
            }

            TotalHealed += healed;
            TotalHealApplications++;
            Version++;
        }

        public void RecordTargetHit(EnemyDefinition sourceDefinition, CombatTargetKind targetKind, float damageDealt, bool killedTarget)
        {
            var entry = GetOrCreate(sourceDefinition);
            if (entry == null)
            {
                return;
            }

            var dmg = Mathf.Max(0f, damageDealt);
            if (dmg <= 0.0001f && !killedTarget)
            {
                return;
            }

            if (targetKind == CombatTargetKind.Barrier)
            {
                entry.DamageToWall += dmg;
                TotalWallDamage += dmg;
            }
            else
            {
                entry.DamageToAllies += dmg;
                TotalAllyDamage += dmg;
                if (killedTarget)
                {
                    entry.AlliesKilled++;
                    TotalAlliesKilled++;
                }
            }

            Version++;
        }

        private EnemyTypeRunStats GetOrCreate(EnemyDefinition definition)
        {
            if (definition == null)
            {
                return null;
            }

            if (!byDefinition.TryGetValue(definition, out var entry))
            {
                entry = new EnemyTypeRunStats(definition);
                byDefinition[definition] = entry;
                entries.Add(entry);
            }

            return entry;
        }
    }
}
