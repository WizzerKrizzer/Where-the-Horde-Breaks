using System;
using System.Collections.Generic;
using TowerDefense.Data;

namespace TowerDefense.Save
{
    [Serializable]
    public sealed class PlayerProfile
    {
        public List<CurrencyBalance> currencies = new();
        public List<string> unlockedLevelIds = new();
        public List<string> clearedLevelIds = new();
        public List<string> encounteredEnemyIds = new();
        public List<string> purchasedUpgradeIds = new();
        // Order and try number of each bought rank, e.g. "level_02 try 3: Quick Hands [rock_cooldown] 2/8".
        public List<string> purchaseLog = new();
        // Level challenges won, as "levelId/challengeId" (user, 2026-11-19); each pays once.
        public List<string> completedChallengeIds = new();
        public List<LevelTowerLayout> towerLayouts = new();
        public List<LevelProgressRecord> levelProgress = new();
        public string selectedLevelId = "level_01";
        // 1 once the old three-lane "level_02" became "test_lanes" (2026-11-22, level 2 is the stone
        // gorge now), so old saves do not count it as a cleared level 2 or put its towers there.
        // 2 once the Perfect Sigil (currency 2) is gone from the balances (2026-11-23).
        public int levelIdsVersion;

        public void MigrateLevelIds()
        {
            if (levelIdsVersion < 2)
            {
                currencies.RemoveAll(balance => (int)balance.currency == 2);
            }

            if (levelIdsVersion >= 1)
            {
                levelIdsVersion = 2;
                return;
            }

            levelIdsVersion = 2;
            Rename(unlockedLevelIds);
            Rename(clearedLevelIds);
            foreach (var layout in towerLayouts)
            {
                if (layout.levelId == "level_02")
                {
                    layout.levelId = "test_lanes";
                }
            }

            foreach (var record in levelProgress ?? new List<LevelProgressRecord>())
            {
                if (record.levelId == "level_02")
                {
                    record.levelId = "test_lanes";
                }
            }

            if (selectedLevelId == "level_02")
            {
                selectedLevelId = "test_lanes";
            }

            static void Rename(List<string> ids)
            {
                var index = ids.IndexOf("level_02");
                if (index >= 0)
                {
                    ids[index] = "test_lanes";
                }
            }
        }

        public int GetCurrency(CurrencyType currency)
        {
            return currencies.Find(entry => entry.currency == currency)?.amount ?? 0;
        }

        public void AddCurrency(CurrencyType currency, int amount)
        {
            var entry = currencies.Find(balance => balance.currency == currency);
            if (entry == null)
            {
                currencies.Add(new CurrencyBalance { currency = currency, amount = amount });
            }
            else
            {
                entry.amount += amount;
            }
        }

        public void ClearCurrencies()
        {
            currencies.Clear();
        }

        public void ClearLevelRewardProgress()
        {
            clearedLevelIds.Clear();
            completedChallengeIds?.Clear();
            if (levelProgress != null)
            {
                foreach (var record in levelProgress)
                {
                    record.firstClearClaimed = false;
                    record.bossClearClaimed = false;
                    record.challengeClaimed = false;
                    record.bestLivesRemaining = 0;
                }
            }
        }

        public void ResetBalanceTestProgress()
        {
            if (levelProgress == null)
            {
                return;
            }

            foreach (var record in levelProgress)
            {
                record.testSessionAttempts = 0;
                record.testSessionVictories = 0;
                record.testSessionFirstVictoryAttempt = 0;
                record.testSessionEquivalentAttempts = 0;
                record.testSessionFirstVictoryEquivalentAttempt = 0;
            }
        }

        public bool TrySpend(CurrencyAmount cost)
        {
            if (GetCurrency(cost.currency) < cost.amount)
            {
                return false;
            }

            AddCurrency(cost.currency, -cost.amount);
            return true;
        }

        public LevelTowerLayout GetOrCreateLayout(string levelId)
        {
            var layout = towerLayouts.Find(record => record.levelId == levelId);
            if (layout != null)
            {
                return layout;
            }

            layout = new LevelTowerLayout { levelId = levelId };
            towerLayouts.Add(layout);
            return layout;
        }

        public LevelProgressRecord GetOrCreateLevelProgress(string levelId)
        {
            if (levelProgress == null)
            {
                levelProgress = new List<LevelProgressRecord>();
            }

            var record = levelProgress.Find(entry => entry.levelId == levelId);
            if (record != null)
            {
                return record;
            }

            record = new LevelProgressRecord { levelId = levelId };
            levelProgress.Add(record);
            return record;
        }
    }

    [Serializable]
    public sealed class CurrencyBalance
    {
        public CurrencyType currency;
        public int amount;
    }

    [Serializable]
    public sealed class LevelTowerLayout
    {
        public string levelId;
        public List<TowerPlacementRecord> placements = new();
    }

    [Serializable]
    public sealed class LevelProgressRecord
    {
        public string levelId;
        public int attempts;
        public int victories;
        public int firstVictoryAttempt;
        public int bestLivesRemaining;
        public int testSessionAttempts;
        public int testSessionVictories;
        public int testSessionFirstVictoryAttempt;
        public int testSessionEquivalentAttempts;
        public int testSessionFirstVictoryEquivalentAttempt;
        public bool firstClearClaimed;
        public bool bossClearClaimed;
        public bool challengeClaimed;
    }

    [Serializable]
    public sealed class TowerPlacementRecord
    {
        public string towerId;
        public TowerTargetingMode targetingMode;
        public float x;
        public float y;
        public float z;
        public bool hasCustomRally;
        public float rallyX;
        public float rallyY;
        public float rallyZ;
    }
}
