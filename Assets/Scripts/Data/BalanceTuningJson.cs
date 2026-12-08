using System;
using UnityEngine;

namespace TowerDefense.Data
{
    [Serializable]
    public sealed class BalanceTuningData
    {
        public float stunImmunitySeconds = 2f;
        public LevelTwoTuningData level2 = new();
        public TowerTuningData towers = new();
    }

    [Serializable]
    public sealed class LevelTwoTuningData
    {
        public int runners = 450;
        public int brutes = 52;
        public float seconds = 31f;
        public float phase1BruteShare = 0.7f;
        public float phase1RunnerShare = 0.3f;
        public float bruteHpMin = 118f;
        public float bruteHpMax = 150f;
        public float bruteArmor = 4.5f;
        public float bruteSlowResistance = 0.75f;
        public float bruteRewardMass = 4f;
        public float bruteWallDamage = 5f;
    }

    [Serializable]
    public sealed class TowerTuningData
    {
        public int spearBasePierce = 1;
        public float spearBaseFireInterval = 1.38f;
        public float spearBaseHeavyMult = 1.6f;
        public float spearBigGameMult = 3.2f;
        public float cavemanBaseHp = 55f;
        public float cavemanBaseDamage = 8f;
        public float mammothBaseDamage = 3.15f;
        public float mammothBaseHealth = 50f;
        public float mammothBaseCooldown = 13.8f;
        public float ricochetBaseDamagePercent = 25f;
        public float ricochetStepDamagePercent = 5f;
    }

    /// <summary>
    /// Loads shared combat balance numbers from Resources/BalanceTuning.json so Unity and
    /// Tools/Balance read the same source of truth.
    /// </summary>
    public static class BalanceTuningJson
    {
        private const string ResourcePath = "BalanceTuning";

        public static BalanceTuningData Load()
        {
            var asset = Resources.Load<TextAsset>(ResourcePath);
            if (asset == null || string.IsNullOrWhiteSpace(asset.text))
            {
                return new BalanceTuningData();
            }

            try
            {
                var parsed = JsonUtility.FromJson<BalanceTuningData>(asset.text);
                if (parsed == null)
                {
                    return new BalanceTuningData();
                }

                parsed.level2 ??= new LevelTwoTuningData();
                parsed.towers ??= new TowerTuningData();
                return parsed;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"BalanceTuningJson: failed to parse {ResourcePath}.json ({ex.Message}); using defaults.");
                return new BalanceTuningData();
            }
        }
    }
}
