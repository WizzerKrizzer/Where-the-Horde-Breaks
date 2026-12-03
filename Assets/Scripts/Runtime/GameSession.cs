using System;
using System.Collections.Generic;
using System.Text;
using TowerDefense.Data;
using TowerDefense.Input;
using TowerDefense.Progression;
using TowerDefense.Rewards;
using TowerDefense.Save;
using TowerDefense.Simulation;
using UnityEngine;

namespace TowerDefense.Runtime
{
    public enum DevBestBotRunMode
    {
        Campaign,
        Snapshot
    }

    public sealed class GameSession : MonoBehaviour
    {
        private readonly RewardService rewards = new();
        private ProfileStore profileStore;
        private PlayerProfile profile;
        private IReadOnlyList<LevelDefinition> allLevels;
        private LevelDefinition level;
        private SkillTreeDefinition skillTree;
        private ProgressionService progression;
        private EnemyManager enemies;
        private TowerManager towers;
        private ActiveWeaponController activeWeapon;
        private WorldPopupManager popups;
        private PlayerInputRouter input;
        private PathRoute path;
        private Func<LevelDefinition, PathRoute> loadLevelMap;
        private IReadOnlyList<TowerDefinition> allTowerDefinitions;
        private readonly Dictionary<string, TowerBaseStats> baseTowerStats = new();
        private readonly Dictionary<CurrencyType, int> runStartCurrencies = new();
        private readonly Dictionary<CurrencyType, int> lastRunCurrencyDeltas = new();
        private int lives;
        private int maxLivesForRun;
        private int enemiesKilled;
        private float killRewardMassProgress;
        private bool killRewardSavePending;
        private float baseActiveWeaponDamage;
        private float baseActiveWeaponCooldown;
        private float baseActiveWeaponRadius;
        private int baseActiveWeaponMaxTargets;
        private int rewardTestMultiplier = 1;
        private bool running;
        private bool finished;
        private bool won;
        private bool devAutoTestLoopEnabled;
        private bool devAutoTestLoopWaitingToStart;
        private float devAutoTestLoopTimer;
        private string devLastAutoPurchase = "None";
        private string devLastAutoPurchaseDetails = "None";
        private bool devBestBotRunning;
        private bool devBestBotWaitingToStart;
        private float devBestBotStartTimer;
        private float devBestBotGameSeconds;
        private float devBestBotRealSeconds;
        private float devBestBotLevelGameSeconds;
        private float devBestBotLevelRealSeconds;
        private float devBestBotCurrentAttemptSeconds;
        private int devBestBotAttemptCount;
        private int devBestBotCurrentSeed;
        private int devBestBotLastBaseDamage;
        private string devBestBotStatus = "Ready";
        private string devBestBotReport = string.Empty;
        private string devBestBotPurchaseHistory = string.Empty;
        private float devBestBotTowerUpgradeSpend;
        private float devBestBotActiveUpgradeSpend;
        private float devBestBotOtherUpgradeSpend;
        private int devBestBotSelectedProfileIndex;
        private int devBestBotRunningProfileIndex;
        private float devBestBotSelectedTimeScale = 30f;
        private bool devBestBotRunAll;
        private bool devBestBotPendingNextProfile;
        private float devBestBotNextProfileTimer;
        private DevBestBotRunMode devBestBotRunMode = DevBestBotRunMode.Campaign;
        private LevelDefinition devBestBotTargetLevel;
        private int devBestBotTargetLevelIndex;
        private int devBestBotCurrentLevelIndex;
        private readonly List<BestBotComparisonRecord> devBestBotComparisons = new();
        private readonly List<BestBotPurchaseRecord> devBestBotPurchases = new();
        private readonly List<BestBotAttemptRecord> devBestBotAttempts = new();
        private readonly List<BestBotLevelRecord> devBestBotLevels = new();
        private ProfileStore devBestBotOriginalProfileStore;
        private PlayerProfile devBestBotOriginalProfile;
        private LevelDefinition devBestBotOriginalLevel;
        private UnityEngine.Random.State devBestBotOriginalRandomState;
        private float devBestBotOriginalTimeScale = 1f;
        private bool devBestBotOriginalAutoActive;
        private float devBestBotOriginalAutoEfficiency = 1f;
        private int devBestBotOriginalRewardMultiplier = 1;
        private const float DevAutoTestLoopDelay = 0.65f;
        private const float DevAutoPurchaseWindowSeconds = 3f;
        private const float DevBestBotPlanningDelay = 0.2f;
        private const int DevBestBotSeedBase = 73001;
        private static readonly BestBotSkillProfile[] DevBestBotSkillProfiles =
        {
            new("Best", 0.60f, 0.00f, 1.00f, 1.00f, 1.00f, 2, false, true),
            new("Skilled", 0.58f, 0.03f, 0.98f, 0.96f, 0.96f, 2, true, false),
            new("Average", 0.56f, 0.07f, 0.94f, 0.88f, 0.90f, 1, true, false),
            new("Casual", 0.53f, 0.12f, 0.85f, 0.76f, 0.80f, 1, true, false),
            new("Novice", 0.51f, 0.15f, 0.65f, 0.72f, 0.76f, 1, true, false),
            // The smart player (user, 2026-11-18): the first tower and the wall first, then three
            // Gatherers, then whatever adds the most kills for its price; towers where the road
            // turns and before the wall. The "Best" profile above is kept as it was.
            new("Smart", 0.60f, 0.00f, 1.00f, 1.00f, 1.00f, 0, false, true, true)
        };
        private static readonly DevAutoUpgradeGoal[] DevAutoUpgradePriority =
        {
            new("steady_tithe_01", 3),
            new("archer_unlock", 1),
            new("archer_limit_01", 4),
            new("volley_damage_01", 4),
            new("volley_pierce_01", 3),
            new("archer_damage_01", 6),
            new("archer_speed_01", 5),
            new("archer_double_01", 5),
            new("archer_flat_damage_01", 3),
            new("archer_flat_speed_01", 3),
            new("projectile_aim_assist_01", 3),
            new("volley_cooldown_01", 4),
            new("volley_radius_01", 3),
            new("archer_projectile_speed_01", 5),
            new("archer_range_01", 5),
            new("archer_damage_01", 10),
            new("archer_speed_01", 8),
            new("archer_flat_damage_01", 10),
            new("archer_flat_speed_01", 8),
            new("projectile_aim_assist_01", 5),
            new("volley_damage_01", 10),
            new("volley_pierce_01", 6),
            new("volley_cooldown_01", 8),
            new("volley_radius_01", 5),
            new("base_health_01", 8)
        };

        public PlayerProfile Profile => profile;
        public LevelDefinition Level => level;
        public IReadOnlyList<LevelDefinition> AllLevels => allLevels ?? Array.Empty<LevelDefinition>();

        // The levels the menus show (user, 2026-11-22): only the real level 1 and level 2. The test
        // maps stay in the game for the tests, which select them by id, but are not listed.
        private static readonly string[] ListedLevelIds = { "level_01", "level_02" };

        public IReadOnlyList<LevelDefinition> ListedLevels
        {
            get
            {
                var listed = new List<LevelDefinition>();
                foreach (var candidate in AllLevels)
                {
                    if (candidate != null && Array.IndexOf(ListedLevelIds, candidate.id) >= 0)
                    {
                        listed.Add(candidate);
                    }
                }

                return listed;
            }
        }
        public int Lives => lives;
        public int EnemiesKilled => enemiesKilled;
        public bool IsPlanning => !running && !finished;
        public bool IsRunning => running;
        public bool Finished => finished;
        public bool Won => finished && won;
        public IReadOnlyDictionary<CurrencyType, int> LastRunCurrencyDeltas => lastRunCurrencyDeltas;
        public IReadOnlyList<SkillNodeDefinition> UpgradeNodes => progression.GetNodes();
        public IReadOnlyList<TowerDefinition> AllTowerDefinitions => allTowerDefinitions;
        public IReadOnlyList<TowerDefinition> UnlockedTowerDefinitions => towers?.AvailableTowers ?? System.Array.Empty<TowerDefinition>();
        public float PathLength => path?.TotalLength ?? 0f;
        // The thrown spear's own numbers, before upgrades (user, 2026-11-18: 12 damage, every 0.7 s).
        // The tree's tooltips read them here, so they show what the spear really does.
        public const float SpearDamage = 12f;
        public const float SpearCooldown = 0.7f;
        public float BaseActiveWeaponDamage => activeWeapon != null && activeWeapon.Spear ? SpearDamage : baseActiveWeaponDamage;
        public float BaseActiveWeaponCooldown => activeWeapon != null && activeWeapon.Spear ? SpearCooldown : baseActiveWeaponCooldown;
        public float BaseActiveWeaponRadius => baseActiveWeaponRadius;
        public int BaseActiveWeaponMaxTargets => baseActiveWeaponMaxTargets;
        public int RewardTestMultiplier => rewardTestMultiplier;
        public bool RewardTestingEnabled => rewardTestMultiplier > 1;
        public bool DevAutoActiveEnabled => activeWeapon != null && activeWeapon.DevAutoActiveEnabled;
        public bool DevAutoTestLoopEnabled => devAutoTestLoopEnabled;
        public bool DevAutoPurchaseWindowVisible => devAutoTestLoopEnabled && devAutoTestLoopWaitingToStart;
        public string DevLastAutoPurchase => devLastAutoPurchase;
        public string DevLastAutoPurchaseDetails => devLastAutoPurchaseDetails;
        public bool DevBestBotRunning => devBestBotRunning || devBestBotPendingNextProfile;
        public bool DevBestBotWaitingToStart => devBestBotRunning && devBestBotWaitingToStart;
        public int DevBestBotAttemptCount => devBestBotAttemptCount;
        public string DevBestBotStatus => devBestBotStatus;
        public bool DevBestBotReportAvailable => !string.IsNullOrEmpty(devBestBotReport);
        public string DevBestBotReport => devBestBotReport;
        public string DevBestBotPurchaseHistory => devBestBotPurchaseHistory;
        public string DevBestBotSelectedProfileName => DevBestBotSkillProfiles[devBestBotSelectedProfileIndex].Name;
        public float DevBestBotSelectedTimeScale => devBestBotSelectedTimeScale;
        public bool DevBestBotRunAll => devBestBotRunAll;
        public string DevBestBotRunModeName => devBestBotRunMode == DevBestBotRunMode.Campaign ? "Campaign" : "Snapshot";
        public string DevBestBotTargetLevelName => DevBestBotRunning && devBestBotTargetLevel != null ? devBestBotTargetLevel.displayName : level?.displayName ?? "Unknown";

        public IReadOnlyList<EnemyDefinition> GetDebugSpawnableEnemies()
        {
            var result = new List<EnemyDefinition>();
            var entries = level?.wave?.entries;
            if (entries == null)
            {
                return result;
            }

            foreach (var entry in entries)
            {
                if (entry.enemy != null && !result.Contains(entry.enemy))
                {
                    result.Add(entry.enemy);
                }
            }

            return result;
        }

        public void SpawnDebugEnemy(EnemyDefinition enemyDefinition)
        {
            enemies?.SpawnDebug(enemyDefinition, path);
        }

        public bool HasEncounteredEnemy(EnemyDefinition enemyDefinition)
        {
            EnsureEncounteredEnemyList();
            return enemyDefinition != null && profile.encounteredEnemyIds.Contains(enemyDefinition.id);
        }

        public LevelProgressRecord GetLevelProgress(string levelId = null)
        {
            return profile.GetOrCreateLevelProgress(string.IsNullOrEmpty(levelId) ? level.id : levelId);
        }

        public bool IsLevelUnlocked(LevelDefinition definition)
        {
            if (definition == null)
            {
                return false;
            }

            if (definition.id == "level_01")
            {
                return true;
            }

            if (profile.unlockedLevelIds.Contains(definition.id) || profile.clearedLevelIds.Contains(definition.id))
            {
                return true;
            }

            // Level 2 is the stone gorge (2026-11-22); the old three-lane level 2 is a test map now.
            if (definition.id == "level_02" || definition.id == "test_lanes")
            {
                return profile.clearedLevelIds.Contains("level_01");
            }

            if (definition.id == "level_02_1")
            {
                return profile.clearedLevelIds.Contains("test_lanes");
            }

            if (definition.id == "level_03")
            {
                return profile.clearedLevelIds.Contains("level_02");
            }

            if (definition.id == "level_04")
            {
                return profile.clearedLevelIds.Contains("level_03");
            }

            if (definition.id == "level_05")
            {
                return profile.clearedLevelIds.Contains("level_04");
            }

            if (definition.id == "level_06")
            {
                return profile.clearedLevelIds.Contains("level_05");
            }

            return definition.id == "level_07" && profile.clearedLevelIds.Contains("level_06");
        }

        public bool SelectLevel(string levelId)
        {
            if (running || string.IsNullOrEmpty(levelId) || allLevels == null)
            {
                return false;
            }

            var nextLevel = FindLevel(levelId);
            if (nextLevel == null || nextLevel == level)
            {
                return false;
            }

            SaveLayout();
            enemies?.StopWave();
            towers?.RemoveAll();
            level = nextLevel;
            ClearChallengeSelection();
            profile.selectedLevelId = level.id;
            path = loadLevelMap != null ? loadLevelMap(level) : path;
            enemies?.SetLevelRoute(path);
            towers.Initialize(enemies, this.path, GetUnlockedTowers());
            ApplyProgressionStats();
            enemiesKilled = 0;
            killRewardMassProgress = 0f;
            CaptureRunStartCurrencies();
            lastRunCurrencyDeltas.Clear();
            running = false;
            finished = false;
            won = false;
            activeWeapon.CanFire = false;
            lives = maxLivesForRun;
            towers.LoadLayout(profile.GetOrCreateLayout(level.id).placements);
            profileStore.Save(profile);
            enemies?.PrepareWave(level.wave, path, level.useDataHordePrototype);
            return true;
        }

        public void AddCurrency(CurrencyType currency, int amount)
        {
            // A negative amount takes away, but never below zero.
            amount = Mathf.Max(amount, -profile.GetCurrency(currency));
            profile.AddCurrency(currency, amount);
            profileStore.Save(profile);
        }

        public void ClearCurrencies()
        {
            profile.ClearCurrencies();
            profileStore.Save(profile);
        }

        public void ToggleRewardTesting()
        {
            rewardTestMultiplier = rewardTestMultiplier switch
            {
                1 => 2,
                2 => 3,
                3 => 5,
                5 => 10,
                _ => 1
            };
        }

        public void ToggleDevAutoActive()
        {
            if (activeWeapon != null)
            {
                activeWeapon.DevAutoActiveEnabled = !activeWeapon.DevAutoActiveEnabled;
            }
        }

        public void ToggleDevAutoTestLoop()
        {
            devAutoTestLoopEnabled = !devAutoTestLoopEnabled;
            devAutoTestLoopWaitingToStart = false;
            devAutoTestLoopTimer = devAutoTestLoopEnabled ? 0f : DevAutoTestLoopDelay;
            if (devAutoTestLoopEnabled && activeWeapon != null)
            {
                activeWeapon.DevAutoActiveEnabled = true;
            }
        }

        // For the challenge tests (2026-11-19): spends a challenge's budget as the Smart bot would.
        public int DevSpendBudgetSmartly()
        {
            if (!IsPlanning || !InChallenge)
            {
                return 0;
            }

            var bought = 0;
            // A sigil plan (2026-11-24): the slingers first, then these specials, then the rest.
            if (DevChallengeSigilPlan != null && DevChallengeSigilPlan.Length > 0)
            {
                foreach (var id in System.Linq.Enumerable.Concat(new[] { "slingers_unlock" }, DevChallengeSigilPlan))
                {
                    if (progression.TryPurchase(id))
                    {
                        bought++;
                    }
                    else
                    {
                        Debug.LogWarning($"BOT challenge plan could not buy {id}.");
                    }
                }

                towers.SetAvailableTowers(GetUnlockedTowers());
                ApplyProgressionStats();
            }

            for (var guard = 0; guard < 300; guard++)
            {
                var node = PickSmartBotNode();
                if (node == null || !progression.TryPurchase(node.id))
                {
                    break;
                }

                bought++;
                towers.SetAvailableTowers(GetUnlockedTowers());
                ApplyProgressionStats();
            }

            profileStore.Save(profile);
            ResetToPlanning();
            return bought;
        }

        /// <summary>
        /// For the challenge tests (user, 2026-11-24: a new try changes tactics a little): the
        /// specials to buy first with a challenge's sigils, or null to let the Smart bot choose.
        /// </summary>
        public static string[] DevChallengeSigilPlan { get; set; }

        /// <summary>
        /// For the challenge tests: 0 plays the Smart bot as it is; above 0 each upgrade's worth and
        /// each tower spot's score is scaled by up to that much either way, fixed by the seed.
        /// </summary>
        public static float DevSmartJitter { get; set; }
        public static int DevSmartJitterSeed { get; set; }

        private static float SmartJitter(string key, int salt)
        {
            if (DevSmartJitter <= 0f)
            {
                return 1f;
            }

            unchecked
            {
                var hash = (uint)(DevSmartJitterSeed * 73856093) ^ (uint)(salt * 19349663);
                foreach (var c in key ?? string.Empty)
                {
                    hash = hash * 16777619u ^ c;
                }

                hash ^= hash >> 15;
                hash *= 2246822519u;
                hash ^= hash >> 13;
                return 1f + DevSmartJitter * ((hash & 0xFFFF) / 32767.5f - 1f);
            }
        }

        public string DevPurchasedSummary()
        {
            var counts = new SortedDictionary<string, int>();
            foreach (var id in profile.purchasedUpgradeIds)
            {
                counts.TryGetValue(id, out var count);
                counts[id] = count + 1;
            }

            var parts = new List<string>();
            foreach (var entry in counts)
            {
                parts.Add($"{entry.Key} {entry.Value}");
            }

            return string.Join(", ", parts) + $" | left: {profile.GetCurrency(CurrencyType.KillEssence)} KE, {profile.GetCurrency(CurrencyType.ChallengeToken)} Sigils";
        }

        // For the challenge tests (2026-11-19): builds every tower allowed where the Smart bot would.
        public void DevPlaceSmartTowers()
        {
            if (!IsPlanning)
            {
                return;
            }

            towers.RemoveAll();
            foreach (var definition in towers.AvailableTowers ?? Array.Empty<TowerDefinition>())
            {
                for (var count = towers.GetPerTypeLimit(definition); count > 0; count--)
                {
                    if (!TryPlaceSmartBotTower(definition))
                    {
                        break;
                    }
                }
            }

            SaveLayout();
        }

        public void ToggleDevBestBot()
        {
            if (devBestBotRunning)
            {
                StopDevBestBot();
                return;
            }

            StartDevBestBot();
        }

        public void SelectPreviousDevBestBotProfile()
        {
            if (!devBestBotRunning && !devBestBotPendingNextProfile)
            {
                devBestBotSelectedProfileIndex = (devBestBotSelectedProfileIndex + DevBestBotSkillProfiles.Length - 1) % DevBestBotSkillProfiles.Length;
            }
        }

        public void SelectNextDevBestBotProfile()
        {
            if (!devBestBotRunning && !devBestBotPendingNextProfile)
            {
                devBestBotSelectedProfileIndex = (devBestBotSelectedProfileIndex + 1) % DevBestBotSkillProfiles.Length;
            }
        }

        public void SetDevBestBotTimeScale(float speed)
        {
            if (!devBestBotRunning && !devBestBotPendingNextProfile)
            {
                devBestBotSelectedTimeScale = Mathf.Clamp(speed, 20f, 50f);
            }
        }

        public void ToggleDevBestBotRunMode()
        {
            if (!devBestBotRunning && !devBestBotPendingNextProfile)
            {
                devBestBotRunMode = devBestBotRunMode == DevBestBotRunMode.Campaign
                    ? DevBestBotRunMode.Snapshot
                    : DevBestBotRunMode.Campaign;
            }
        }

        public void StopDevBestBot()
        {
            if (devBestBotPendingNextProfile)
            {
                devBestBotPendingNextProfile = false;
                devBestBotRunAll = false;
                devBestBotReport = BuildDevBestBotComparisonReport();
                devBestBotPurchaseHistory = BuildDevBestBotComparisonPurchaseHistory();
                devBestBotStatus = "Run All stopped between profiles";
                return;
            }

            if (!devBestBotRunning)
            {
                return;
            }

            devBestBotReport = BuildDevBestBotReport(false, "Stopped manually");
            devBestBotRunAll = false;
            devBestBotPendingNextProfile = false;
            RestoreProfileAfterDevBestBot();
        }

        public void StartAllDevBestBots()
        {
            if (devBestBotRunning || devBestBotPendingNextProfile)
            {
                return;
            }

            devBestBotRunAll = true;
            devBestBotComparisons.Clear();
            devBestBotSelectedProfileIndex = 0;
            StartDevBestBot();
        }

        public void DismissDevBestBotReport()
        {
            devBestBotReport = string.Empty;
            devBestBotPurchaseHistory = string.Empty;
        }

        public void ClearLevelRewardProgress()
        {
            profile.ClearLevelRewardProgress();
            profile.ResetBalanceTestProgress();
            profileStore.Save(profile);
        }

        public void RefundAndResetUpgrades()
        {
            progression.RefundAndResetPurchasedUpgrades();
            profile.ResetBalanceTestProgress();
            profileStore.Save(profile);
            ResetToPlanning();
        }

        public void ResetBalanceTestProgress()
        {
            profile.ResetBalanceTestProgress();
            profileStore.Save(profile);
        }

        public void SaveDevSnapshot(int slot)
        {
            SaveLayout();
            profileStore.SaveDevSnapshot(profile, slot);
        }

        public bool HasDevSnapshot(int slot)
        {
            return profileStore.HasDevSnapshot(slot);
        }

        public bool TryLoadDevSnapshot(int slot)
        {
            if (!profileStore.TryLoadDevSnapshot(slot, out var loadedProfile))
            {
                return false;
            }

            profile = loadedProfile;
            progression = new ProgressionService(skillTree, profile);
            var savedLevel = FindLevel(profile.selectedLevelId);
            if (savedLevel != null && savedLevel != level)
            {
                level = savedLevel;
                path = loadLevelMap != null ? loadLevelMap(level) : path;
                enemies?.SetLevelRoute(path);
                towers.Initialize(enemies, path, GetUnlockedTowers());
            }

            profileStore.Save(profile);
            ResetToPlanning();
            return true;
        }

        public void SetSelectedTowerTargeting(TowerTargetingMode mode)
        {
            if (towers?.SelectedTower == null || !towers.SelectedTower.CanChangeTargeting)
            {
                return;
            }

            towers.SelectedTower.SetTargetingMode(mode);
            SaveLayout();
        }

        public bool IsUpgradePurchased(string nodeId)
        {
            return progression.IsPurchased(nodeId);
        }

        public bool UpgradePrerequisitesMet(SkillNodeDefinition node)
        {
            return progression.PrerequisitesMet(node);
        }

        public int GetUpgradeRank(string nodeId)
        {
            return progression.GetPurchasedRank(nodeId);
        }

        public int GetUpgradeMaxRank(string nodeId)
        {
            return progression.GetMaxRank(nodeId);
        }

        public float GetUpgradeEffectTotal(UpgradeEffectType type, string targetId = null)
        {
            return progression.GetEffectTotal(type, targetId);
        }

        public TowerDefinition GetTowerDefinition(string towerId)
        {
            if (allTowerDefinitions == null || string.IsNullOrEmpty(towerId))
            {
                return null;
            }

            for (var i = 0; i < allTowerDefinitions.Count; i++)
            {
                if (allTowerDefinitions[i] != null && allTowerDefinitions[i].id == towerId)
                {
                    return allTowerDefinitions[i];
                }
            }

            return null;
        }

        public float GetTowerBaseDamage(string towerId)
        {
            if (!string.IsNullOrEmpty(towerId) && baseTowerStats.TryGetValue(towerId, out var stats))
            {
                return stats.Damage;
            }

            return GetTowerDefinition(towerId)?.damage ?? 0f;
        }

        public float GetTowerBaseFireRate(string towerId)
        {
            if (!string.IsNullOrEmpty(towerId) && baseTowerStats.TryGetValue(towerId, out var stats))
            {
                return stats.FireRate;
            }

            var tower = GetTowerDefinition(towerId);
            return tower == null ? 0f : 1f / Mathf.Max(0.01f, tower.fireInterval);
        }

        public float GetTowerBaseProjectileSpeed(string towerId)
        {
            if (!string.IsNullOrEmpty(towerId) && baseTowerStats.TryGetValue(towerId, out var stats))
            {
                return stats.ProjectileSpeed;
            }

            return GetTowerDefinition(towerId)?.projectileSpeed ?? 0f;
        }

        public CurrencyAmount[] GetUpgradeNextCosts(string nodeId)
        {
            return progression.GetCurrentCosts(nodeId);
        }

        public bool CanPurchaseUpgrade(string nodeId)
        {
            return progression.CanPurchase(nodeId);
        }

        public bool TryPurchaseUpgrade(string nodeId) => TryPurchaseUpgrade(nodeId, false);

        /// <summary>
        /// Buys the next rank. With deferReset (the upgrade tree, user 2026-11-27: a click took about
        /// half a second) only the numbers change now; the save and the rebuilt towers and wave wait
        /// for ApplyPendingUpgradeChanges, when the tree closes or the level starts.
        /// </summary>
        public bool TryPurchaseUpgrade(string nodeId, bool deferReset)
        {
            var purchased = progression.TryPurchase(nodeId);
            if (purchased)
            {
                ApplyProgressionStats();
                if (deferReset)
                {
                    upgradeResetPending = true;
                }
                else
                {
                    profileStore.Save(profile);
                    ResetToPlanning();
                }
            }

            return purchased;
        }

        private bool upgradeResetPending;

        /// <summary>Saves and rebuilds the level once after upgrades bought or refunded with deferReset.</summary>
        public void ApplyPendingUpgradeChanges()
        {
            if (!upgradeResetPending)
            {
                return;
            }

            upgradeResetPending = false;
            profileStore.Save(profile);
            ResetToPlanning();
        }

        public bool CanRefundUpgrade(string nodeId)
        {
            return progression.CanRefundLatestRank(nodeId);
        }

        public bool TryRefundUpgrade(string nodeId) => TryRefundUpgrade(nodeId, false);

        public bool TryRefundUpgrade(string nodeId, bool deferReset)
        {
            var refunded = progression.TryRefundLatestRank(nodeId);
            if (refunded)
            {
                ApplyProgressionStats();
                profile.ResetBalanceTestProgress();
                if (deferReset)
                {
                    upgradeResetPending = true;
                }
                else
                {
                    profileStore.Save(profile);
                    ResetToPlanning();
                }
            }

            return refunded;
        }

        public void Initialize(
            IReadOnlyList<LevelDefinition> levelDefinitions,
            LevelDefinition levelDefinition,
            SkillTreeDefinition skillTree,
            PathRoute path,
            Func<LevelDefinition, PathRoute> levelMapLoader,
            IReadOnlyList<TowerDefinition> availableTowers,
            EnemyManager enemyManager,
            TowerManager towerManager,
            ActiveWeaponController activeWeaponController,
            WorldPopupManager popupManager,
            PlayerInputRouter inputRouter)
        {
            allLevels = levelDefinitions;
            this.skillTree = skillTree;
            profileStore = new ProfileStore();
            profile = profileStore.LoadOrCreate();
            loadLevelMap = levelMapLoader;
            level = FindLevel(profile.selectedLevelId) ?? levelDefinition;
            if (level != null)
            {
                profile.selectedLevelId = level.id;
            }

            progression = new ProgressionService(skillTree, profile);
            enemies = enemyManager;
            towers = towerManager;
            activeWeapon = activeWeaponController;
            popups = popupManager;
            input = inputRouter;
            this.path = level != levelDefinition && loadLevelMap != null ? loadLevelMap(level) : path;
            enemies?.SetLevelRoute(this.path);
            allTowerDefinitions = availableTowers;
            CaptureBaseTowerStats();
            baseActiveWeaponDamage = activeWeapon.Damage;
            baseActiveWeaponCooldown = activeWeapon.CooldownSeconds;
            baseActiveWeaponRadius = activeWeapon.Radius;
            baseActiveWeaponMaxTargets = activeWeapon.MaxTargets;

            enemiesKilled = 0;
            killRewardMassProgress = 0f;
            CaptureRunStartCurrencies();
            lastRunCurrencyDeltas.Clear();
            running = false;
            finished = false;
            won = false;
            activeWeapon.CanFire = false;

            enemies.EnemyKilled += OnEnemyKilled;
            enemies.EnemyEscaped += OnEnemyEscaped;
            enemies.EnemySpawned += OnEnemySpawned;
            towers.Initialize(enemies, this.path, GetUnlockedTowers());
            ApplyProgressionStats();
            lives = maxLivesForRun;
            towers.LoadLayout(profile.GetOrCreateLayout(level.id).placements);
            enemies?.PrepareWave(level.wave, this.path, level.useDataHordePrototype);
        }

        private LevelDefinition FindLevel(string levelId)
        {
            if (allLevels == null)
            {
                return null;
            }

            for (var i = 0; i < allLevels.Count; i++)
            {
                if (allLevels[i] != null && allLevels[i].id == levelId)
                {
                    return allLevels[i];
                }
            }

            return null;
        }

        private int FindLevelIndex(string levelId)
        {
            if (string.IsNullOrEmpty(levelId) || allLevels == null)
            {
                return -1;
            }

            for (var i = 0; i < allLevels.Count; i++)
            {
                if (allLevels[i] != null && allLevels[i].id == levelId)
                {
                    return i;
                }
            }

            return -1;
        }

        private void Update()
        {
            FlushPendingKillRewardSave();

            if (input == null)
            {
                return;
            }

            if (devBestBotPendingNextProfile)
            {
                devBestBotNextProfileTimer -= Time.unscaledDeltaTime;
                if (devBestBotNextProfileTimer <= 0f)
                {
                    devBestBotPendingNextProfile = false;
                    StartDevBestBot();
                }

                return;
            }

            if (devBestBotRunning)
            {
                UpdateDevBestBot();
                if (devBestBotRunning && running)
                {
                    if (lives <= 0)
                    {
                        Finish(false);
                    }
                    else if (enemies.IsWaveComplete)
                    {
                        Finish(true);
                    }
                }

                return;
            }

            UpdateDevAutoTestLoop();

            var state = input.Current;
            if (state.RestartLevel)
            {
                ResetToPlanning();
                return;
            }

            if (finished)
            {
                return;
            }

            if (IsPlanning)
            {
                if (state.StartLevel)
                {
                    StartLevel();
                    return;
                }

                // A click on a built tower selects it, to change its targeting (user, 2026-11-18).
                if (state.PlaceTower && towers.GetTowerAt(state.PointerWorld) != null)
                {
                    towers.TrySelectNearest(state.PointerWorld);
                }
                else if (state.PlaceTower && towers.SelectedTower != null)
                {
                    // A click away from the towers lets go of the selected one, and builds nothing.
                    towers.ClearSelection();
                }
                else if (state.PlaceTower && towers.GetPlaceableTower(state.SelectedTowerIndex) != null)
                {
                    var selectedTower = towers.GetPlaceableTower(state.SelectedTowerIndex);
                    var spot = towers.SpotForPointer(selectedTower, state.PointerWorld);
                    var blockReason = towers.GetPlacementBlockReason(selectedTower, spot);
                    if (string.IsNullOrEmpty(blockReason) && towers.TryPlace(selectedTower, spot))
                    {
                        SaveLayout();
                    }
                    else
                    {
                        popups?.Show(blockReason, state.PointerWorld);
                    }
                }

                if (state.RemoveTower && towers.RemoveNearest(state.PointerWorld))
                {
                    SaveLayout();
                }

                if (state.RemoveAllTowers)
                {
                    towers.RemoveAll();
                    SaveLayout();
                }

                return;
            }

            if (state.PlaceTower)
            {
                towers.TrySelectNearest(state.PointerWorld);
                return;
            }

            if (lives <= 0)
            {
                Finish(false);
            }
            else if (enemies.IsWaveComplete)
            {
                Finish(true);
            }
        }

        private void StartDevBestBot()
        {
            var levelOne = FindLevel("level_01");
            var requestedTarget = level ?? levelOne;
            var requestedTargetIndex = FindLevelIndex(requestedTarget?.id);
            if (levelOne == null || requestedTarget == null || requestedTargetIndex < 0 || profileStore == null || enemies == null || towers == null || activeWeapon == null)
            {
                devBestBotStatus = "Cannot start: selected level is unavailable";
                return;
            }

            PlayerProfile snapshotProfile = null;
            if (devBestBotRunMode == DevBestBotRunMode.Snapshot && requestedTargetIndex > 0)
            {
                var previousLevel = allLevels[requestedTargetIndex - 1];
                if (!profileStore.TryLoadBalanceBotSnapshot(DevBestBotSkillProfiles[devBestBotSelectedProfileIndex].Name, previousLevel.id, out snapshotProfile))
                {
                    devBestBotStatus = $"Missing {DevBestBotSkillProfiles[devBestBotSelectedProfileIndex].Name} snapshot after {previousLevel.displayName}. Run Campaign first.";
                    if (devBestBotComparisons.Count > 0)
                    {
                        devBestBotReport = BuildDevBestBotComparisonReport();
                        devBestBotPurchaseHistory = BuildDevBestBotComparisonPurchaseHistory();
                    }
                    devBestBotRunAll = false;
                    devBestBotPendingNextProfile = false;
                    return;
                }
            }

            // The bot plays with the player's own profile, never a challenge's.
            ClearChallengeSelection();
            SaveLayout();
            enemies.StopWave();
            towers.RemoveAll();
            if (!devBestBotRunAll)
            {
                devBestBotComparisons.Clear();
            }

            devBestBotOriginalProfileStore = profileStore;
            devBestBotOriginalProfile = profile;
            devBestBotOriginalLevel = level;
            devBestBotOriginalRandomState = UnityEngine.Random.state;
            devBestBotOriginalTimeScale = Mathf.Approximately(Time.timeScale, 0f) ? 1f : Time.timeScale;
            devBestBotOriginalAutoActive = activeWeapon.DevAutoActiveEnabled;
            devBestBotOriginalAutoEfficiency = activeWeapon.DevAutoEfficiency;
            devBestBotOriginalRewardMultiplier = rewardTestMultiplier;
            devBestBotRunningProfileIndex = devBestBotSelectedProfileIndex;
            devBestBotTargetLevel = requestedTarget;
            devBestBotTargetLevelIndex = requestedTargetIndex;
            devBestBotCurrentLevelIndex = devBestBotRunMode == DevBestBotRunMode.Campaign ? 0 : requestedTargetIndex;

            profileStore = new ProfileStore("best_bot_test_profile.json");
            profile = snapshotProfile ?? new PlayerProfile();
            var startingLevel = allLevels[devBestBotCurrentLevelIndex];
            profile.selectedLevelId = startingLevel.id;
            if (!profile.unlockedLevelIds.Contains(startingLevel.id))
            {
                profile.unlockedLevelIds.Add(startingLevel.id);
            }
            progression = new ProgressionService(skillTree, profile);
            if (snapshotProfile != null)
            {
                ApplyDevBestBotSigilPlan();
            }

            level = startingLevel;
            path = loadLevelMap != null ? loadLevelMap(level) : path;
            enemies.SetLevelRoute(path);
            towers.Initialize(enemies, path, GetUnlockedTowers());
            ApplyProgressionStats();
            lives = maxLivesForRun;
            enemiesKilled = 0;
            killRewardMassProgress = 0f;
            running = false;
            finished = false;
            won = false;
            activeWeapon.CanFire = false;
            activeWeapon.DevAutoActiveEnabled = true;
            activeWeapon.DevAutoEfficiency = RunningDevBestBotProfile.ActiveWeaponEfficiency;
            rewardTestMultiplier = 1;
            devAutoTestLoopEnabled = false;
            lastRunCurrencyDeltas.Clear();
            profileStore.Save(profile);

            devBestBotAttemptCount = 0;
            devBestBotGameSeconds = 0f;
            devBestBotRealSeconds = 0f;
            devBestBotLevelGameSeconds = 0f;
            devBestBotLevelRealSeconds = 0f;
            devBestBotCurrentAttemptSeconds = 0f;
            devBestBotCurrentSeed = 0;
            devBestBotLastBaseDamage = 0;
            devBestBotPurchases.Clear();
            devBestBotAttempts.Clear();
            devBestBotLevels.Clear();
            devBestBotTowerUpgradeSpend = 0f;
            devBestBotActiveUpgradeSpend = 0f;
            devBestBotOtherUpgradeSpend = 0f;
            devBestBotReport = string.Empty;
            devBestBotPurchaseHistory = string.Empty;
            devBestBotRunning = true;
            devBestBotWaitingToStart = true;
            devBestBotStartTimer = DevBestBotPlanningDelay;
            if (snapshotProfile != null)
            {
                TryBuyBestBotUpgrades();
                RebuildBestBotTowerLayout();
            }
            devBestBotStatus = devBestBotRunMode == DevBestBotRunMode.Campaign
                ? $"Preparing {RunningDevBestBotProfile.Name} campaign to {devBestBotTargetLevel.displayName}"
                : $"Preparing {RunningDevBestBotProfile.Name} snapshot on {devBestBotTargetLevel.displayName}";
            Time.timeScale = devBestBotSelectedTimeScale;
        }

        private void UpdateDevBestBot()
        {
            devBestBotRealSeconds += Time.unscaledDeltaTime;
            devBestBotLevelRealSeconds += Time.unscaledDeltaTime;
            if (running)
            {
                devBestBotGameSeconds += Time.deltaTime;
                devBestBotLevelGameSeconds += Time.deltaTime;
                devBestBotCurrentAttemptSeconds += Time.deltaTime;
                devBestBotStatus = $"{level.displayName} | attempt {devBestBotAttemptCount} | {FormatBotDuration(devBestBotCurrentAttemptSeconds)} | seed {devBestBotCurrentSeed}";
                return;
            }

            if (finished)
            {
                CaptureDevBestBotAttempt();
                if (won)
                {
                    CompleteDevBestBotVictory();
                    return;
                }

                ResetToPlanning();
                var purchaseCount = TryBuyBestBotUpgrades();
                RebuildBestBotTowerLayout();
                devBestBotWaitingToStart = true;
                devBestBotStartTimer = DevBestBotPlanningDelay;
                devBestBotStatus = purchaseCount > 0
                    ? $"Planning attempt {devBestBotAttemptCount + 1} | bought {purchaseCount} rank(s)"
                    : $"Planning attempt {devBestBotAttemptCount + 1} | no affordable upgrades";
                return;
            }

            if (!IsPlanning)
            {
                return;
            }

            if (!devBestBotWaitingToStart)
            {
                devBestBotWaitingToStart = true;
                devBestBotStartTimer = DevBestBotPlanningDelay;
            }

            devBestBotStartTimer -= Time.unscaledDeltaTime;
            if (devBestBotStartTimer > 0f)
            {
                return;
            }

            devBestBotWaitingToStart = false;
            devBestBotAttemptCount++;
            devBestBotCurrentAttemptSeconds = 0f;
            devBestBotCurrentSeed = DevBestBotSeedBase + DevBestBotSeedOffset * 1000003 + devBestBotCurrentLevelIndex * 104729 + devBestBotAttemptCount * 7919;
            UnityEngine.Random.InitState(devBestBotCurrentSeed);
            StartLevel();
        }

        private void CompleteDevBestBotVictory()
        {
            ApplyDevBestBotClearEntitlements();
            CaptureDevBestBotLevelRecord();
            profileStore.SaveBalanceBotSnapshot(profile, RunningDevBestBotProfile.Name, level.id);
            profileStore.Save(profile);

            if (devBestBotRunMode == DevBestBotRunMode.Campaign && devBestBotCurrentLevelIndex < devBestBotTargetLevelIndex)
            {
                AdvanceDevBestBotCampaignLevel();
                return;
            }

            if (!devBestBotRunAll)
            {
                devBestBotReport = BuildDevBestBotReport(true, $"{devBestBotTargetLevel.displayName} cleared");
                RestoreProfileAfterDevBestBot();
                return;
            }

            devBestBotComparisons.Add(CreateDevBestBotComparisonRecord());
            var nextProfileIndex = devBestBotRunningProfileIndex + 1;
            RestoreProfileAfterDevBestBot();
            if (nextProfileIndex < DevBestBotSkillProfiles.Length)
            {
                devBestBotSelectedProfileIndex = nextProfileIndex;
                devBestBotReport = string.Empty;
                devBestBotPurchaseHistory = string.Empty;
                devBestBotPendingNextProfile = true;
                devBestBotNextProfileTimer = 0.35f;
                devBestBotStatus = $"Next: {DevBestBotSkillProfiles[nextProfileIndex].Name}";
                return;
            }

            devBestBotRunAll = false;
            devBestBotReport = BuildDevBestBotComparisonReport();
            devBestBotPurchaseHistory = BuildDevBestBotComparisonPurchaseHistory();
            devBestBotStatus = "All five bot profiles finished";
        }

        private void ApplyDevBestBotClearEntitlements()
        {
            var progress = profile.GetOrCreateLevelProgress(level.id);
            var receivesChallenge = RunningDevBestBotProfile.ReceivesChallengeReward;
            // A level with challenges of its own pays them only when they are won.
            if (receivesChallenge && !progress.challengeClaimed && Challenges.Length == 0)
            {
                progress.challengeClaimed = true;
                profile.AddCurrency(level.challengeReward.currency, level.challengeReward.amount);
            }
        }

        private void CaptureDevBestBotLevelRecord()
        {
            var towerDamage = 0f;
            var activeDamage = 0f;
            var kills = 0;
            for (var i = 0; i < devBestBotAttempts.Count; i++)
            {
                towerDamage += devBestBotAttempts[i].TowerDamage;
                activeDamage += devBestBotAttempts[i].ActiveWeaponDamage;
                kills += devBestBotAttempts[i].Kills;
            }

            var finalAttempt = devBestBotAttempts.Count > 0 ? devBestBotAttempts[devBestBotAttempts.Count - 1] : null;
            devBestBotLevels.Add(new BestBotLevelRecord
            {
                LevelId = level.id,
                LevelName = level.displayName,
                Attempts = devBestBotAttemptCount,
                GameSeconds = devBestBotLevelGameSeconds,
                RealSeconds = devBestBotLevelRealSeconds,
                WinningRunSeconds = finalAttempt?.GameSeconds ?? 0f,
                LivesRemaining = finalAttempt?.LivesRemaining ?? lives,
                Kills = kills,
                TowerDamage = towerDamage,
                ActiveDamage = activeDamage,
                Currencies = FormatBestBotCurrencies()
            });
        }

        /// <summary>
        /// For tests (user, 2026-11-24): the Challenge Sigils a player would bring from level 1's
        /// challenges, and the specials they go on, in order (node ids, repeats allowed), or null.
        /// Given and bought once, when the bot moves past level 1 or starts from the snapshot after it; sigils left over are
        /// taken back, so the bot spends none on its own.
        /// </summary>
        public static int DevBestBotSigils { get; set; }
        public static string[] DevBestBotSigilPlan { get; set; }
        public static int DevBestBotSeedOffset { get; set; }

        private void ApplyDevBestBotSigilPlan()
        {
            if (DevBestBotSigils <= 0 || allLevels[devBestBotCurrentLevelIndex - 1].id != "level_01")
            {
                return;
            }

            profile.AddCurrency(CurrencyType.ChallengeToken, DevBestBotSigils);
            foreach (var nodeId in DevBestBotSigilPlan ?? System.Array.Empty<string>())
            {
                if (!progression.TryPurchase(nodeId))
                {
                    Debug.LogWarning($"BOT sigil plan: {nodeId} could not be bought.");
                }
            }

            Debug.Log($"BOT sigil plan bought: {string.Join(", ", DevBestBotSigilPlan ?? System.Array.Empty<string>())}; {profile.GetCurrency(CurrencyType.ChallengeToken)} sigils taken back.");
            profile.AddCurrency(CurrencyType.ChallengeToken, -profile.GetCurrency(CurrencyType.ChallengeToken));
        }

        private void AdvanceDevBestBotCampaignLevel()
        {
            devBestBotCurrentLevelIndex++;
            var nextLevel = allLevels[devBestBotCurrentLevelIndex];
            towers.RemoveAll();
            level = nextLevel;
            profile.selectedLevelId = nextLevel.id;
            if (!profile.unlockedLevelIds.Contains(nextLevel.id))
            {
                profile.unlockedLevelIds.Add(nextLevel.id);
            }

            progression = new ProgressionService(skillTree, profile);
            ApplyDevBestBotSigilPlan();
            path = loadLevelMap != null ? loadLevelMap(level) : path;
            enemies.SetLevelRoute(path);
            towers.Initialize(enemies, path, GetUnlockedTowers());
            ApplyProgressionStats();
            lives = maxLivesForRun;
            enemiesKilled = 0;
            killRewardMassProgress = 0f;
            running = false;
            finished = false;
            won = false;
            activeWeapon.CanFire = false;
            lastRunCurrencyDeltas.Clear();

            devBestBotAttemptCount = 0;
            devBestBotLevelGameSeconds = 0f;
            devBestBotLevelRealSeconds = 0f;
            devBestBotCurrentAttemptSeconds = 0f;
            devBestBotCurrentSeed = 0;
            devBestBotLastBaseDamage = 0;
            devBestBotAttempts.Clear();
            var purchases = TryBuyBestBotUpgrades();
            RebuildBestBotTowerLayout();
            devBestBotWaitingToStart = true;
            devBestBotStartTimer = DevBestBotPlanningDelay;
            devBestBotStatus = $"Advanced to {nextLevel.displayName} | bought {purchases} rank(s)";
            profileStore.Save(profile);
        }

        private BestBotComparisonRecord CreateDevBestBotComparisonRecord()
        {
            var attempts = 0;
            var towerDamage = 0f;
            var activeDamage = 0f;
            for (var i = 0; i < devBestBotLevels.Count; i++)
            {
                attempts += devBestBotLevels[i].Attempts;
                towerDamage += devBestBotLevels[i].TowerDamage;
                activeDamage += devBestBotLevels[i].ActiveDamage;
            }

            var finalLevel = devBestBotLevels.Count > 0 ? devBestBotLevels[devBestBotLevels.Count - 1] : null;
            return new BestBotComparisonRecord
            {
                Name = RunningDevBestBotProfile.Name,
                Attempts = attempts,
                GameSeconds = devBestBotGameSeconds,
                RealSeconds = devBestBotRealSeconds,
                WinningRunSeconds = finalLevel?.WinningRunSeconds ?? 0f,
                LivesRemaining = finalLevel?.LivesRemaining ?? 0,
                TowerDamage = towerDamage,
                ActiveDamage = activeDamage,
                PurchaseHistory = BuildDevBestBotPurchaseHistory(),
                LevelSummary = BuildDevBestBotLevelSummary()
            };
        }

        private string BuildDevBestBotComparisonReport()
        {
            var text = new StringBuilder();
            text.AppendLine($"ALL 5 BOTS — {devBestBotRunMode.ToString().ToUpperInvariant()} TO {devBestBotTargetLevel?.displayName?.ToUpperInvariant()}");
            text.AppendLine($"Speed: {devBestBotSelectedTimeScale:0}x   Deterministic seeds per level");
            text.AppendLine("Profile      Runs   Game    Real    Win     HP    Tower dmg   Active dmg");
            for (var i = 0; i < devBestBotComparisons.Count; i++)
            {
                var result = devBestBotComparisons[i];
                text.AppendLine($"{result.Name,-10} {result.Attempts,4}   {FormatBotDuration(result.GameSeconds),5}   {FormatBotDuration(result.RealSeconds),5}   {FormatBotDuration(result.WinningRunSeconds),5}   {result.LivesRemaining,3}   {result.TowerDamage,9:0}   {result.ActiveDamage,10:0}");
            }

            text.AppendLine();
            text.AppendLine("PER-LEVEL RESULTS");
            for (var i = 0; i < devBestBotComparisons.Count; i++)
            {
                text.AppendLine();
                text.AppendLine(devBestBotComparisons[i].Name.ToUpperInvariant());
                text.AppendLine(devBestBotComparisons[i].LevelSummary);
            }

            return text.ToString().TrimEnd();
        }

        private string BuildDevBestBotComparisonPurchaseHistory()
        {
            var text = new StringBuilder();
            for (var i = 0; i < devBestBotComparisons.Count; i++)
            {
                if (i > 0)
                {
                    text.AppendLine();
                    text.AppendLine("────────────────────────");
                    text.AppendLine();
                }

                text.AppendLine($"{devBestBotComparisons[i].Name.ToUpperInvariant()} BOT");
                text.AppendLine(devBestBotComparisons[i].PurchaseHistory);
            }

            return text.ToString().TrimEnd();
        }

        private string BuildDevBestBotLevelSummary()
        {
            if (devBestBotLevels.Count == 0)
            {
                return "No completed levels";
            }

            var text = new StringBuilder();
            text.AppendLine("Level             Runs   Game    Real    Win     HP    Tower dmg   Active dmg   Final currencies");
            for (var i = 0; i < devBestBotLevels.Count; i++)
            {
                var result = devBestBotLevels[i];
                text.AppendLine($"{result.LevelName,-17} {result.Attempts,4}   {FormatBotDuration(result.GameSeconds),5}   {FormatBotDuration(result.RealSeconds),5}   {FormatBotDuration(result.WinningRunSeconds),5}   {result.LivesRemaining,3}   {result.TowerDamage,9:0}   {result.ActiveDamage,10:0}   {result.Currencies}");
            }

            return text.ToString().TrimEnd();
        }

        private void UpdateDevAutoTestLoop()
        {
            if (!devAutoTestLoopEnabled)
            {
                return;
            }

            if (devAutoTestLoopWaitingToStart)
            {
                devAutoTestLoopTimer -= Time.unscaledDeltaTime;
                if (devAutoTestLoopTimer > 0f)
                {
                    return;
                }

                devAutoTestLoopWaitingToStart = false;
                StartLevel();
                return;
            }

            if (finished)
            {
                if (won)
                {
                    devAutoTestLoopEnabled = false;
                    return;
                }

                devAutoTestLoopTimer -= Time.unscaledDeltaTime;
                if (devAutoTestLoopTimer > 0f)
                {
                    return;
                }

                ResetToPlanning();
                var boughtUpgrades = TryBuyDevAutoUpgrades();
                TryDevAutoPlaceTowers();
                if (boughtUpgrades)
                {
                    devAutoTestLoopWaitingToStart = true;
                    devAutoTestLoopTimer = DevAutoPurchaseWindowSeconds;
                }
                else
                {
                    StartLevel();
                    devAutoTestLoopTimer = DevAutoTestLoopDelay;
                }
                return;
            }

            if (IsPlanning)
            {
                var boughtUpgrades = TryBuyDevAutoUpgrades();
                TryDevAutoPlaceTowers();
                if (!boughtUpgrades)
                {
                    StartLevel();
                }
                else
                {
                    devAutoTestLoopWaitingToStart = true;
                    devAutoTestLoopTimer = DevAutoPurchaseWindowSeconds;
                }
            }
        }

        private bool TryBuyDevAutoUpgrades()
        {
            var purchases = new List<string>();
            var guard = 0;
            while (guard++ < 80)
            {
                var boughtThisPass = false;
                for (var i = 0; i < DevAutoUpgradePriority.Length; i++)
                {
                    var goal = DevAutoUpgradePriority[i];
                    if (progression.GetPurchasedRank(goal.NodeId) >= goal.TargetRank || !progression.CanPurchase(goal.NodeId))
                    {
                        continue;
                    }

                    if (!progression.TryPurchase(goal.NodeId))
                    {
                        continue;
                    }

                    ApplyProgressionStats();
                    purchases.Add(FormatAutoUpgradePurchase(goal.NodeId));
                    boughtThisPass = true;
                    break;
                }

                if (!boughtThisPass)
                {
                    break;
                }
            }

            if (purchases.Count == 0)
            {
                devLastAutoPurchase = "None affordable";
                devLastAutoPurchaseDetails = "None affordable";
                return false;
            }

            profileStore.Save(profile);
            devLastAutoPurchaseDetails = purchases.Count <= 8
                ? string.Join("\n", purchases)
                : $"{string.Join("\n", purchases.GetRange(0, 8))}\n+{purchases.Count - 8} more";
            devLastAutoPurchase = purchases.Count <= 3
                ? string.Join(", ", purchases)
                : $"{string.Join(", ", purchases.GetRange(0, 3))} +{purchases.Count - 3} more";
            return true;
        }

        private string FormatAutoUpgradePurchase(string nodeId)
        {
            if (skillTree?.nodes == null)
            {
                return nodeId;
            }

            for (var i = 0; i < skillTree.nodes.Length; i++)
            {
                var node = skillTree.nodes[i];
                if (node != null && node.id == nodeId)
                {
                    return $"{node.displayName} {progression.GetPurchasedRank(nodeId)}/{progression.GetMaxRank(nodeId)}";
                }
            }

            return nodeId;
        }

        private void TryDevAutoPlaceTowers()
        {
            TryDevAutoPlaceTowerType("archer");
            SaveLayout();
        }

        private void TryDevAutoPlaceTowerType(string towerId)
        {
            var definition = GetTowerDefinition(towerId);
            if (definition == null || !IsTowerAvailable(definition))
            {
                return;
            }

            var limit = towers.GetPerTypeLimit(definition);
            var guard = 0;
            while (towers.CountOf(definition) < limit && guard++ < 24)
            {
                if (!TryPlaceDevTowerAtBestCandidate(definition))
                {
                    return;
                }
            }
        }

        private bool IsTowerAvailable(TowerDefinition definition)
        {
            if (definition == null || towers.AvailableTowers == null)
            {
                return false;
            }

            for (var i = 0; i < towers.AvailableTowers.Count; i++)
            {
                if (towers.AvailableTowers[i] == definition)
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryPlaceDevTowerAtBestCandidate(TowerDefinition definition)
        {
            if (path == null || path.TotalLength <= 0f)
            {
                return false;
            }

            var fractions = new[] { 0.14f, 0.26f, 0.38f, 0.5f, 0.62f, 0.74f, 0.86f, 0.2f, 0.44f, 0.68f, 0.92f };
            var sideDistances = new[] { 4.05f, -4.05f, 5.2f, -5.2f, 6.25f, -6.25f };
            var startIndex = Mathf.Max(0, towers.CountOf(definition)) % fractions.Length;
            for (var i = 0; i < fractions.Length; i++)
            {
                var fraction = fractions[(startIndex + i) % fractions.Length];
                var distance = path.TotalLength * fraction;
                var center = path.Sample(distance);
                var tangent = GetPathTangent(distance);
                var side = new Vector3(-tangent.z, 0f, tangent.x).normalized;
                if (side.sqrMagnitude < 0.01f)
                {
                    side = Vector3.right;
                }

                for (var j = 0; j < sideDistances.Length; j++)
                {
                    var candidate = center + side * sideDistances[j];
                    candidate.y = 0f;
                    if (IsTooCloseToSameDevTower(definition, candidate))
                    {
                        continue;
                    }

                    if (towers.TryPlace(definition, candidate))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private bool IsTooCloseToSameDevTower(TowerDefinition definition, Vector3 candidate)
        {
            const float minimumSpacing = 7.25f;
            var minimumSpacingSq = minimumSpacing * minimumSpacing;
            foreach (var tower in towers.Towers)
            {
                if (tower == null || tower.Definition != definition)
                {
                    continue;
                }

                var delta = tower.transform.position - candidate;
                delta.y = 0f;
                if (delta.sqrMagnitude < minimumSpacingSq)
                {
                    return true;
                }
            }

            return false;
        }

        private Vector3 GetPathTangent(float distance)
        {
            var before = path.Sample(Mathf.Max(0f, distance - 0.5f));
            var after = path.Sample(Mathf.Min(path.TotalLength, distance + 0.5f));
            var tangent = after - before;
            tangent.y = 0f;
            return tangent.sqrMagnitude > 0.001f ? tangent.normalized : Vector3.forward;
        }

        private int TryBuyBestBotUpgrades()
        {
            if (RunningDevBestBotProfile.Smart)
            {
                return TryBuySmartBotUpgrades();
            }

            var bought = 0;
            var guard = 0;
            while (guard++ < 200)
            {
                SkillNodeDefinition bestNode = null;
                SkillNodeDefinition bestTowerNode = null;
                SkillNodeDefinition bestActiveNode = null;
                SkillNodeDefinition bestOtherNode = null;
                var bestTowerScore = float.MinValue;
                var bestActiveScore = float.MinValue;
                var bestOtherScore = float.MinValue;
                var nodes = progression.GetNodes();
                var incomeNode = RunningDevBestBotProfile.IncomePolicy > 0 ? FindBestBotIncomeNode(nodes) : null;
                if (incomeNode != null && progression.CanPurchase(incomeNode.id))
                {
                    bestNode = incomeNode;
                }

                for (var i = 0; i < nodes.Length; i++)
                {
                    var node = nodes[i];
                    if (bestNode != null || node == null || !progression.CanPurchase(node.id))
                    {
                        continue;
                    }

                    if (!RunningDevBestBotProfile.AllowBaseLives && HasUpgradeEffect(node, UpgradeEffectType.BaseLivesFlat))
                    {
                        continue;
                    }

                    if (incomeNode != null && RunningDevBestBotProfile.IncomePolicy >= 2 && !CanBuyWithoutSpendingReservedIncomeCurrency(node, incomeNode))
                    {
                        continue;
                    }

                    var score = ScoreBestBotUpgrade(node);
                    switch (GetBestBotUpgradeCategory(node))
                    {
                        case BestBotUpgradeCategory.Tower when score > bestTowerScore:
                            bestTowerScore = score;
                            bestTowerNode = node;
                            break;
                        case BestBotUpgradeCategory.ActiveWeapon when score > bestActiveScore:
                            bestActiveScore = score;
                            bestActiveNode = node;
                            break;
                        case BestBotUpgradeCategory.Other when score > bestOtherScore:
                            bestOtherScore = score;
                            bestOtherNode = node;
                            break;
                    }
                }

                bestNode ??= SelectBalancedBestBotCombatUpgrade(bestTowerNode, bestActiveNode, bestOtherNode);

                if (bestNode == null)
                {
                    break;
                }

                var category = GetBestBotUpgradeCategory(bestNode);
                var purchaseSpend = GetBestBotWeightedUpgradeCost(bestNode);
                if (!progression.TryPurchase(bestNode.id))
                {
                    break;
                }

                if (category == BestBotUpgradeCategory.Tower)
                {
                    devBestBotTowerUpgradeSpend += purchaseSpend;
                }
                else if (category == BestBotUpgradeCategory.ActiveWeapon)
                {
                    devBestBotActiveUpgradeSpend += purchaseSpend;
                }
                else
                {
                    devBestBotOtherUpgradeSpend += purchaseSpend;
                }

                bought++;
                devBestBotPurchases.Add(new BestBotPurchaseRecord
                {
                    LevelId = level.id,
                    LevelName = level.displayName,
                    Attempt = devBestBotAttemptCount + 1,
                    DisplayName = bestNode.displayName,
                    Rank = progression.GetPurchasedRank(bestNode.id),
                    MaxRank = progression.GetMaxRank(bestNode.id),
                    EffectSummary = FormatBestBotUpgradeEffects(bestNode)
                });
            }

            if (bought > 0)
            {
                // A tower bought now (the Slingers for 1 Kill Essence) can be built this planning.
                towers.SetAvailableTowers(GetUnlockedTowers());
                ApplyProgressionStats();
                profileStore.Save(profile);
            }

            return bought;
        }

        private SkillNodeDefinition SelectBalancedBestBotCombatUpgrade(
            SkillNodeDefinition towerNode,
            SkillNodeDefinition activeNode,
            SkillNodeDefinition otherNode)
        {
            var totalSpend = devBestBotTowerUpgradeSpend + devBestBotActiveUpgradeSpend + devBestBotOtherUpgradeSpend;
            var profile = RunningDevBestBotProfile;
            var activeTarget = Mathf.Max(0f, 1f - profile.TowerSpendTarget - profile.OtherSpendTarget);
            var towerDeficit = towerNode == null ? float.MinValue : profile.TowerSpendTarget * (totalSpend + 1f) - devBestBotTowerUpgradeSpend;
            var activeDeficit = activeNode == null ? float.MinValue : activeTarget * (totalSpend + 1f) - devBestBotActiveUpgradeSpend;
            var otherDeficit = otherNode == null ? float.MinValue : profile.OtherSpendTarget * (totalSpend + 1f) - devBestBotOtherUpgradeSpend;

            if (towerDeficit >= activeDeficit && towerDeficit >= otherDeficit)
            {
                return towerNode;
            }

            return activeDeficit >= otherDeficit ? activeNode : otherNode;
        }

        private BestBotSkillProfile RunningDevBestBotProfile => DevBestBotSkillProfiles[Mathf.Clamp(devBestBotRunningProfileIndex, 0, DevBestBotSkillProfiles.Length - 1)];

        private float DeterministicBestBotNoise(string key, int salt)
        {
            unchecked
            {
                uint hash = 2166136261;
                if (!string.IsNullOrEmpty(key))
                {
                    for (var i = 0; i < key.Length; i++)
                    {
                        hash = (hash ^ key[i]) * 16777619;
                    }
                }

                hash = (hash ^ (uint)(salt * 397 + devBestBotAttemptCount * 7919 + devBestBotRunningProfileIndex * 104729)) * 16777619;
                return (hash & 0x00ffffff) / 16777215f;
            }
        }

        private float GetBestBotWeightedUpgradeCost(SkillNodeDefinition node)
        {
            var weightedCost = 0f;
            var costs = progression.GetCurrentCosts(node.id);
            for (var i = 0; i < costs.Length; i++)
            {
                weightedCost += costs[i].amount * GetBestBotCurrencyWeight(costs[i].currency);
            }

            return Mathf.Max(1f, weightedCost);
        }

        private static BestBotUpgradeCategory GetBestBotUpgradeCategory(SkillNodeDefinition node)
        {
            if (node?.effects == null)
            {
                return BestBotUpgradeCategory.Other;
            }

            for (var i = 0; i < node.effects.Length; i++)
            {
                if (IsTowerUpgradeEffect(node.effects[i].type))
                {
                    return BestBotUpgradeCategory.Tower;
                }

                if (IsActiveWeaponUpgradeEffect(node.effects[i].type))
                {
                    return BestBotUpgradeCategory.ActiveWeapon;
                }
            }

            return BestBotUpgradeCategory.Other;
        }

        private static bool IsTowerUpgradeEffect(UpgradeEffectType type)
        {
            // The wall counts with the towers: the bot spends on it from the same share.
            return type == UpgradeEffectType.UnlockTower ||
                   type == UpgradeEffectType.UnlockWall ||
                   type == UpgradeEffectType.WallHealthFlat ||
                   type == UpgradeEffectType.TowerCrewFlat ||
                   type == UpgradeEffectType.PerTypeTowerLimitFlat ||
                   type == UpgradeEffectType.TowerDamageFlat ||
                   type == UpgradeEffectType.TowerDamagePercent ||
                   type == UpgradeEffectType.TowerFireRateFlat ||
                   type == UpgradeEffectType.TowerFireRatePercent ||
                   type == UpgradeEffectType.TowerProjectileSpeedPercent ||
                   type == UpgradeEffectType.TowerAimAssistPercent ||
                   type == UpgradeEffectType.TowerPierceFlat ||
                   type == UpgradeEffectType.TowerDoubleShotChancePercent ||
                   type == UpgradeEffectType.TowerSlowPercentFlat ||
                   type == UpgradeEffectType.TowerSlowCapacityFlat ||
                   type == UpgradeEffectType.TowerRangeFlat ||
                   type == UpgradeEffectType.TowerHealthFlat ||
                   type == UpgradeEffectType.TowerThornsDamageFlat ||
                   type == UpgradeEffectType.BarracksUnitCapacityFlat ||
                   type == UpgradeEffectType.BarracksUnitDamagePercent ||
                   type == UpgradeEffectType.BarracksUnitHealthPercent ||
                   type == UpgradeEffectType.BarracksRespawnCooldownPercent ||
                   type == UpgradeEffectType.EnableTowerFire ||
                   type == UpgradeEffectType.TowerFireDamagePerTickFlat ||
                   type == UpgradeEffectType.TowerFireTicksPerSecondFlat ||
                   type == UpgradeEffectType.TowerFireMaxStacksFlat ||
                   type == UpgradeEffectType.TowerFireDurationFlat ||
                   type == UpgradeEffectType.TowerStunChancePercent ||
                   type == UpgradeEffectType.TowerStunSecondsFlat ||
                   type == UpgradeEffectType.TowerRicochetBouncesFlat ||
                   type == UpgradeEffectType.TowerRicochetDamagePercent ||
                   type == UpgradeEffectType.TowerShrapnelTargetsFlat ||
                   type == UpgradeEffectType.TowerShrapnelDamagePercent ||
                   type == UpgradeEffectType.TowerRicochetChancePercent ||
                   type == UpgradeEffectType.TowerShrapnelChancePercent ||
                   type == UpgradeEffectType.TowerStunTargetsFlat ||
                   type == UpgradeEffectType.TowerStunShockPercent ||
                   type == UpgradeEffectType.TowerPoisonCloudTargetsFlat ||
                   type == UpgradeEffectType.TowerTorchTargetsFlat ||
                   (type >= UpgradeEffectType.TowerPierceFalloffPercent && type <= UpgradeEffectType.TowerTorchBurnSecondsFlat);
        }

        private static bool IsActiveWeaponUpgradeEffect(UpgradeEffectType type)
        {
            return type == UpgradeEffectType.ActiveWeaponDamagePercent ||
                   type == UpgradeEffectType.ActiveWeaponCooldownPercent ||
                   type == UpgradeEffectType.ActiveWeaponRadiusFlat ||
                   type == UpgradeEffectType.ActiveWeaponPierceFlat ||
                   type == UpgradeEffectType.ActiveWeaponAutoFireUnlock ||
                   type == UpgradeEffectType.ActiveWeaponRollDistanceFlat ||
                   type == UpgradeEffectType.ActiveWeaponFireTrailUnlock ||
                   type == UpgradeEffectType.ActiveWeaponFireDamagePercent ||
                   type == UpgradeEffectType.ActiveWeaponFireTicksPerSecondFlat ||
                   type == UpgradeEffectType.ActiveWeaponShatterShardsFlat ||
                   type == UpgradeEffectType.ActiveWeaponShatterDamagePercent ||
                   type == UpgradeEffectType.ActiveWeaponQuakeRadiusFlat ||
                   type == UpgradeEffectType.ActiveWeaponQuakeSecondsFlat ||
                   type == UpgradeEffectType.ActiveWeaponSplashRadiusFlat ||
                   type == UpgradeEffectType.ActiveWeaponSplashDamagePercent ||
                   type == UpgradeEffectType.ActiveWeaponSplashTargetsFlat ||
                   type == UpgradeEffectType.ActiveWeaponExtraSpearsFlat ||
                   type == UpgradeEffectType.ActiveWeaponExtraSpearsChancePercent ||
                   type == UpgradeEffectType.ActiveWeaponCritChancePercent ||
                   type == UpgradeEffectType.ActiveWeaponCritMultiplierFlat ||
                   type == UpgradeEffectType.ActiveWeaponCritPierceFlat;
        }

        private string FormatBestBotUpgradeEffects(SkillNodeDefinition node)
        {
            if (node?.effects == null || node.effects.Length == 0)
            {
                return string.IsNullOrWhiteSpace(node?.description) ? "Milestone unlock" : node.description;
            }

            var parts = new List<string>();
            for (var i = 0; i < node.effects.Length; i++)
            {
                parts.Add(FormatBestBotUpgradeEffect(node.effects[i]));
            }

            return string.Join("; ", parts);
        }

        private string FormatBestBotUpgradeEffect(UpgradeEffect effect)
        {
            var target = FormatBestBotTarget(effect.targetId);
            switch (effect.type)
            {
                case UpgradeEffectType.UnlockTower:
                    return $"Unlocks the {target}";
                case UpgradeEffectType.PerTypeTowerLimitFlat:
                    return $"+{effect.value:0} {target} placement limit";
                case UpgradeEffectType.TowerDamageFlat:
                    return $"+{effect.value:0.#} {target} damage per hit";
                case UpgradeEffectType.TowerDamagePercent:
                    return string.IsNullOrEmpty(effect.targetId) ? $"+{effect.value:0.#}% tower damage" : $"+{effect.value:0.#}% {target} damage";
                case UpgradeEffectType.TowerFireRateFlat:
                    return $"+{effect.value:0.#} {target} shots per second";
                case UpgradeEffectType.TowerFireRatePercent:
                    return string.IsNullOrEmpty(effect.targetId) ? $"+{effect.value:0.#}% tower fire rate" : $"+{effect.value:0.#}% {target} fire rate";
                case UpgradeEffectType.TowerProjectileSpeedPercent:
                    return $"+{effect.value:0.#}% {target} projectile speed";
                case UpgradeEffectType.TowerAimAssistPercent:
                    return $"+{effect.value:0.#}% {target} aim assist";
                case UpgradeEffectType.TowerPierceFlat:
                    return $"+{effect.value:0} {target} pierce";
                case UpgradeEffectType.TowerDoubleShotChancePercent:
                    return $"+{effect.value:0.#}% {target} double-shot chance";
                case UpgradeEffectType.TowerSlowPercentFlat:
                    return $"+{effect.value:0.#}% {target} slow";
                case UpgradeEffectType.TowerSlowCapacityFlat:
                    return $"+{effect.value:0.#} {target} slow capacity";
                case UpgradeEffectType.TowerRangeFlat:
                    return $"+{effect.value:0.#} {target} range";
                case UpgradeEffectType.TowerHealthFlat:
                    return $"+{effect.value:0.#} {target} health";
                case UpgradeEffectType.TowerThornsDamageFlat:
                    return $"+{effect.value:0.#} {target} thorns damage";
                case UpgradeEffectType.BarracksUnitCapacityFlat:
                    return $"+{effect.value:0} {target} troop slot";
                case UpgradeEffectType.BarracksUnitDamagePercent:
                    return $"+{effect.value:0.#}% {target} troop damage";
                case UpgradeEffectType.BarracksUnitHealthPercent:
                    return $"+{effect.value:0.#}% {target} troop health";
                case UpgradeEffectType.BarracksRespawnCooldownPercent:
                    return $"-{effect.value:0.#}% {target} respawn time";
                case UpgradeEffectType.EnableTowerFire:
                    return $"Enables {target} fire damage";
                case UpgradeEffectType.TowerBeastSlamTargetsFlat:
                    return $"+{effect.value:0} {target} slam goblins";
                case UpgradeEffectType.TowerBeastSlamRadiusFlat:
                    return $"+{effect.value:0.#} m {target} slam reach";
                case UpgradeEffectType.TowerPushesHeavy:
                    return $"{target} also throws heavy enemies";
                case UpgradeEffectType.ActiveWeaponRollDistanceFlat:
                    return $"+{effect.value:0.#} m rock roll";
                case UpgradeEffectType.ActiveWeaponFireTrailUnlock:
                    return "The rock leaves a burning trail";
                case UpgradeEffectType.TowerFireDamagePerTickFlat:
                    return $"+{effect.value:0.#} {target} fire damage per tick";
                case UpgradeEffectType.TowerFireTicksPerSecondFlat:
                    return $"+{effect.value:0.#} {target} fire ticks per second";
                case UpgradeEffectType.TowerFireMaxStacksFlat:
                    return $"+{effect.value:0} {target} fire stacks";
                case UpgradeEffectType.TowerFireDurationFlat:
                    return $"+{effect.value:0.#}s {target} fire duration";
                case UpgradeEffectType.ActiveWeaponDamagePercent:
                    return $"+{effect.value:0.#}% active weapon damage";
                case UpgradeEffectType.ActiveWeaponCooldownPercent:
                    return $"-{effect.value:0.#}% active weapon cooldown";
                case UpgradeEffectType.ActiveWeaponRadiusFlat:
                    return $"+{effect.value:0.#} active weapon radius";
                case UpgradeEffectType.ActiveWeaponPierceFlat:
                    return $"+{effect.value:0} active weapon targets";
                case UpgradeEffectType.ActiveWeaponAutoFireUnlock:
                    return "Unlocks active weapon auto-fire";
                case UpgradeEffectType.BaseLivesFlat:
                    return $"+{effect.value:0} base lives";
                case UpgradeEffectType.LevelEndKillEssenceFlat:
                    return $"+{effect.value:0} Kill Essence after each run";
                case UpgradeEffectType.UnlockWall:
                    return "Builds the wall";
                case UpgradeEffectType.WallHealthFlat:
                    return $"+{effect.value:0} wall health";
                case UpgradeEffectType.TowerCrewFlat:
                    return $"+{effect.value:0} thrower on each {target} tower";
                case UpgradeEffectType.UnlockEra:
                    return $"Unlocks the {target} era";
                default:
                    return $"{effect.type} +{effect.value:0.#}";
            }
        }

        private string FormatBestBotTarget(string targetId)
        {
            if (string.IsNullOrWhiteSpace(targetId))
            {
                return "all towers";
            }

            var tower = GetTowerDefinition(targetId);
            return tower != null ? tower.displayName : targetId.Replace('_', ' ');
        }

        private SkillNodeDefinition FindBestBotIncomeNode(SkillNodeDefinition[] nodes)
        {
            for (var i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i];
                if (node == null || !HasUpgradeEffect(node, UpgradeEffectType.LevelEndKillEssenceFlat))
                {
                    continue;
                }

                if (progression.GetPurchasedRank(node.id) < progression.GetMaxRank(node.id) && AreUpgradePrerequisitesMet(node))
                {
                    return node;
                }
            }

            return null;
        }

        private bool CanBuyWithoutSpendingReservedIncomeCurrency(SkillNodeDefinition candidate, SkillNodeDefinition incomeNode)
        {
            var candidateCosts = progression.GetCurrentCosts(candidate.id);
            var reservedCosts = progression.GetCurrentCosts(incomeNode.id);
            for (var i = 0; i < reservedCosts.Length; i++)
            {
                var candidateAmount = 0;
                for (var j = 0; j < candidateCosts.Length; j++)
                {
                    if (candidateCosts[j].currency == reservedCosts[i].currency)
                    {
                        candidateAmount += candidateCosts[j].amount;
                    }
                }

                if (profile.GetCurrency(reservedCosts[i].currency) - candidateAmount < reservedCosts[i].amount)
                {
                    return false;
                }
            }

            return true;
        }

        private bool AreUpgradePrerequisitesMet(SkillNodeDefinition node)
        {
            return progression.PrerequisitesMet(node);
        }

        private static bool HasUpgradeEffect(SkillNodeDefinition node, UpgradeEffectType effectType)
        {
            if (node?.effects == null)
            {
                return false;
            }

            for (var i = 0; i < node.effects.Length; i++)
            {
                if (node.effects[i].type == effectType)
                {
                    return true;
                }
            }

            return false;
        }

        private float ScoreBestBotUpgrade(SkillNodeDefinition node)
        {
            var score = 0f;
            if (node.effects != null)
            {
                for (var i = 0; i < node.effects.Length; i++)
                {
                    score += ScoreBestBotEffect(node.effects[i]);
                }
            }

            if (skillTree?.nodes != null)
            {
                for (var i = 0; i < skillTree.nodes.Length; i++)
                {
                    var candidate = skillTree.nodes[i];
                    if (candidate?.prerequisiteNodeIds == null)
                    {
                        continue;
                    }

                    for (var j = 0; j < candidate.prerequisiteNodeIds.Length; j++)
                    {
                        if (candidate.prerequisiteNodeIds[j] == node.id)
                        {
                            score += candidate.isMajorUnlock ? 18f : 4f;
                        }
                    }
                }
            }

            var weightedCost = 0f;
            var costs = progression.GetCurrentCosts(node.id);
            for (var i = 0; i < costs.Length; i++)
            {
                weightedCost += costs[i].amount * GetBestBotCurrencyWeight(costs[i].currency);
            }

            var valuePerCost = score / Mathf.Max(1f, weightedCost);
            var decisionQuality = RunningDevBestBotProfile.DecisionQuality;
            var noise = 0.15f + DeterministicBestBotNoise(node.id, progression.GetPurchasedRank(node.id)) * 1.7f;
            return valuePerCost * Mathf.Lerp(noise, 1f, decisionQuality);
        }

        private float ScoreBestBotEffect(UpgradeEffect effect)
        {
            var towerUnlocked = string.IsNullOrEmpty(effect.targetId) || progression.GetEffectTotal(UpgradeEffectType.UnlockTower, effect.targetId) > 0f;
            var towerFactor = towerUnlocked ? 1f : 0.3f;
            switch (effect.type)
            {
                case UpgradeEffectType.UnlockTower:
                    return effect.targetId == "archer" ? 180f : 120f;
                case UpgradeEffectType.PerTypeTowerLimitFlat:
                    return 55f * effect.value * towerFactor;
                // The wall holds the horde where the towers can hit it (2026-11-18).
                case UpgradeEffectType.UnlockWall:
                    return 150f;
                case UpgradeEffectType.WallHealthFlat:
                    return 6f * effect.value;
                case UpgradeEffectType.TowerCrewFlat:
                    return 40f * effect.value * towerFactor;
                case UpgradeEffectType.TowerDamageFlat:
                    return 18f * effect.value * towerFactor;
                case UpgradeEffectType.TowerDamagePercent:
                case UpgradeEffectType.TowerFireRatePercent:
                    return 2.4f * effect.value * towerFactor;
                case UpgradeEffectType.TowerFireRateFlat:
                    return 24f * effect.value * towerFactor;
                case UpgradeEffectType.TowerPierceFlat:
                    return 28f * effect.value * towerFactor;
                case UpgradeEffectType.TowerDoubleShotChancePercent:
                    return 2.2f * effect.value * towerFactor;
                case UpgradeEffectType.TowerRangeFlat:
                    return 16f * effect.value * towerFactor;
                case UpgradeEffectType.TowerProjectileSpeedPercent:
                case UpgradeEffectType.TowerAimAssistPercent:
                    return 0.7f * effect.value * towerFactor;
                case UpgradeEffectType.TowerSlowPercentFlat:
                    return 1.8f * effect.value * towerFactor;
                case UpgradeEffectType.TowerSlowCapacityFlat:
                    return 2.5f * effect.value * towerFactor;
                case UpgradeEffectType.TowerHealthFlat:
                    return 0.45f * effect.value * towerFactor;
                case UpgradeEffectType.TowerThornsDamageFlat:
                    return 8f * effect.value * towerFactor;
                case UpgradeEffectType.BarracksUnitCapacityFlat:
                    return 38f * effect.value * towerFactor;
                case UpgradeEffectType.BarracksUnitDamagePercent:
                case UpgradeEffectType.BarracksUnitHealthPercent:
                case UpgradeEffectType.BarracksRespawnCooldownPercent:
                    return 1.5f * effect.value * towerFactor;
                case UpgradeEffectType.EnableTowerFire:
                    return 70f * towerFactor;
                case UpgradeEffectType.TowerFireDamagePerTickFlat:
                    return 16f * effect.value * towerFactor;
                case UpgradeEffectType.TowerFireTicksPerSecondFlat:
                    return 20f * effect.value * towerFactor;
                case UpgradeEffectType.TowerFireMaxStacksFlat:
                    return 15f * effect.value * towerFactor;
                case UpgradeEffectType.TowerFireDurationFlat:
                    return 7f * effect.value * towerFactor;
                case UpgradeEffectType.ActiveWeaponDamagePercent:
                    return 3.2f * effect.value;
                case UpgradeEffectType.ActiveWeaponCooldownPercent:
                    return 4f * effect.value;
                case UpgradeEffectType.ActiveWeaponRadiusFlat:
                    return 42f * effect.value;
                case UpgradeEffectType.ActiveWeaponPierceFlat:
                    return 20f * effect.value;
                case UpgradeEffectType.ActiveWeaponAutoFireUnlock:
                    return 8f;
                case UpgradeEffectType.BaseLivesFlat:
                    return RunningDevBestBotProfile.AllowBaseLives ? Mathf.Max(0.25f, effect.value * 0.25f) : float.MinValue;
                case UpgradeEffectType.LevelEndKillEssenceFlat:
                    return 12f * effect.value;
                case UpgradeEffectType.UnlockEra:
                    return 35f;
                default:
                    return Mathf.Max(1f, effect.value);
            }
        }

        private static float GetBestBotCurrencyWeight(CurrencyType currency)
        {
            return currency switch
            {
                CurrencyType.KillEssence => 1f,
                CurrencyType.VictorySigil => 20f,
                CurrencyType.ChallengeToken => 24f,
                CurrencyType.BossCore => 40f,
                _ => 1f
            };
        }

        private void RebuildBestBotTowerLayout()
        {
            towers.RemoveAll();
            var available = new List<TowerDefinition>(towers.AvailableTowers ?? Array.Empty<TowerDefinition>());
            available.Sort((left, right) => ScoreBestBotTowerDefinition(right).CompareTo(ScoreBestBotTowerDefinition(left)));
            for (var i = 0; i < available.Count; i++)
            {
                var definition = available[i];
                var limit = towers.GetPerTypeLimit(definition);
                for (var count = 0; count < limit; count++)
                {
                    if (!TryPlaceBestBotTower(definition))
                    {
                        break;
                    }
                }
            }

            SaveLayout();
        }

        private static float ScoreBestBotTowerDefinition(TowerDefinition definition)
        {
            if (definition == null)
            {
                return 0f;
            }

            return definition.behavior switch
            {
                TowerBehavior.Projectile => definition.damage / Mathf.Max(0.05f, definition.fireInterval) * (1f + definition.pierce * 0.6f) + definition.splashRadius * 6f,
                TowerBehavior.SlowAura => definition.slowPercent * definition.slowCapacity * 10f,
                TowerBehavior.Barracks => definition.barracksCapacity * definition.alliedUnitDamage / Mathf.Max(0.05f, definition.alliedUnitAttackInterval),
                TowerBehavior.Barrier => definition.health * 0.05f + definition.thornsDamage,
                // A charge hits every enemy it runs over, roughly a dozen in a dense wave.
                TowerBehavior.Charge => definition.damage / Mathf.Max(0.05f, definition.fireInterval) * 12f,
                _ => 1f
            };
        }

        private bool TryPlaceBestBotTower(TowerDefinition definition)
        {
            if (RunningDevBestBotProfile.Smart && definition != null && definition.behavior == TowerBehavior.Projectile)
            {
                return TryPlaceSmartBotTower(definition);
            }

            if (definition == null || path == null || path.TotalLength <= 0f)
            {
                return false;
            }

            var isBarrier = definition.behavior == TowerBehavior.Barrier;
            var sideDistances = isBarrier
                ? new[] { 0f, 0.65f, -0.65f }
                : new[] { 3.35f, -3.35f, 4.15f, -4.15f, 5.1f, -5.1f, 6.1f, -6.1f };
            var bestScore = float.MinValue;
            var bestPosition = Vector3.zero;
            var found = false;
            for (var step = 2; step <= 31; step++)
            {
                var fraction = step / 33f;
                var distance = path.TotalLength * fraction;
                var center = path.Sample(distance);
                var tangent = GetPathTangent(distance);
                var side = new Vector3(-tangent.z, 0f, tangent.x).normalized;
                for (var sideIndex = 0; sideIndex < sideDistances.Length; sideIndex++)
                {
                    var candidate = center + side * sideDistances[sideIndex];
                    candidate.y = 0f;
                    if (!towers.CanPlace(definition, candidate))
                    {
                        continue;
                    }

                    var score = ScoreBestBotTowerPosition(definition, candidate, fraction);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPosition = candidate;
                        found = true;
                    }
                }
            }

            return found && towers.TryPlace(definition, bestPosition);
        }

        private float ScoreBestBotTowerPosition(TowerDefinition definition, Vector3 candidate, float pathFraction)
        {
            if (definition.behavior == TowerBehavior.Barrier)
            {
                var barrierScore = 80f + pathFraction * 20f + GetPathTurnStrength(pathFraction) * 14f;
                for (var i = 0; i < towers.Towers.Count; i++)
                {
                    var distance = Vector3.Distance(towers.Towers[i].transform.position, candidate);
                    barrierScore -= Mathf.Max(0f, 9f - distance) * 9f;
                }

                return ApplyDevBestBotPlacementQuality(definition, candidate, barrierScore);
            }

            var effectiveRange = definition.behavior == TowerBehavior.Barracks
                ? Mathf.Max(definition.alliedUnitAggroRange, definition.range)
                : Mathf.Max(1f, definition.range);
            var coverageScore = 0f;
            const int samples = 72;
            for (var i = 0; i <= samples; i++)
            {
                var sampleFraction = i / (float)samples;
                var sample = path.Sample(path.TotalLength * sampleFraction);
                var distance = Vector3.Distance(candidate, sample);
                if (distance <= effectiveRange)
                {
                    coverageScore += 1f + sampleFraction * 0.18f;
                }
            }

            for (var i = 0; i < towers.Towers.Count; i++)
            {
                var distance = Vector3.Distance(towers.Towers[i].transform.position, candidate);
                coverageScore -= Mathf.Max(0f, 5.5f - distance) * 3.5f;
            }

            var turnStrength = GetPathTurnStrength(pathFraction);
            var cornerAndChokeControl = turnStrength * (12f + Mathf.Max(0f, definition.splashRadius) * 5f);
            return ApplyDevBestBotPlacementQuality(definition, candidate, coverageScore + cornerAndChokeControl + pathFraction * 2f);
        }

        private float GetPathTurnStrength(float pathFraction)
        {
            if (path == null || path.TotalLength <= 0.01f)
            {
                return 0f;
            }

            var centerDistance = Mathf.Clamp01(pathFraction) * path.TotalLength;
            var sampleOffset = Mathf.Clamp(path.TotalLength * 0.035f, 1.5f, 4f);
            var before = GetPathTangent(Mathf.Max(0f, centerDistance - sampleOffset));
            var after = GetPathTangent(Mathf.Min(path.TotalLength, centerDistance + sampleOffset));
            return Mathf.Clamp01((1f - Vector3.Dot(before, after)) * 0.5f);
        }

        private float ApplyDevBestBotPlacementQuality(TowerDefinition definition, Vector3 candidate, float idealScore)
        {
            var quality = RunningDevBestBotProfile.PlacementQuality;
            var positionSalt = Mathf.RoundToInt(candidate.x * 17f + candidate.z * 31f);
            var randomScore = DeterministicBestBotNoise(definition?.id, positionSalt) * 100f;
            return idealScore * quality + randomScore * (1f - quality);
        }

        public void StartLevel()
        {
            if (!IsPlanning || !string.IsNullOrEmpty(ChallengeStartBlockReason))
            {
                return;
            }

            ApplyPendingUpgradeChanges();
            FlushPendingKillRewardSave();
            SaveLayout();
            RecordPlaytestStart();
            var progress = profile.GetOrCreateLevelProgress(level.id);
            progress.attempts++;
            progress.testSessionAttempts++;
            progress.testSessionEquivalentAttempts += rewardTestMultiplier;
            profileStore.Save(profile);
            enemiesKilled = 0;
            killRewardMassProgress = 0f;
            CaptureRunStartCurrencies();
            lastRunCurrencyDeltas.Clear();
            activeWeapon.ResetRunStats();
            running = true;
            activeWeapon.CanFire = true;
            challengeRunIndex = SelectedChallenge;
            LastChallengeResult = string.Empty;
            if (challengeRunIndex >= 0 && Challenges[challengeRunIndex].disallowActiveWeapon)
            {
                activeWeapon.CanFire = false;
            }

            enemies.BeginWave(RunWave, path, level.useDataHordePrototype);
            // The map's wall (if any, and bought) stands whole again and the horde can hit it.
            ConfigureLevelWall();
            LevelWall.Active?.BeginRun(enemies);
        }

        public void ResetToPlanning()
        {
            FlushPendingKillRewardSave();
            enemies.EnemyKilled -= OnEnemyKilled;
            enemies.EnemyEscaped -= OnEnemyEscaped;
            enemies.StopWave();
            // A tower bought in the upgrades can be built at once.
            towers.SetAvailableTowers(GetUnlockedTowers());
            ApplyProgressionStats();
            towers.LoadLayout(profile.GetOrCreateLayout(level.id).placements);
            lives = maxLivesForRun;
            enemiesKilled = 0;
            killRewardMassProgress = 0f;
            running = false;
            finished = false;
            won = false;
            activeWeapon.CanFire = false;
            lastRunCurrencyDeltas.Clear();
            enemies?.PrepareWave(RunWave, path, level.useDataHordePrototype);
            enemies.EnemyKilled += OnEnemyKilled;
            enemies.EnemyEscaped += OnEnemyEscaped;
        }

        // CONTINUE after a win (user, 2026-11-24): a won challenge goes back to the level without
        // one, a won level goes on to the next unlocked listed level, else back to planning.
        public void ContinueAfterWin()
        {
            if (!Won)
            {
                return;
            }

            if (SelectedChallenge >= 0)
            {
                var challenge = SelectedChallenge;
                ResetToPlanning();
                SelectChallenge(challenge);
                return;
            }

            var levels = ListedLevels;
            var at = -1;
            for (var i = 0; i < levels.Count; i++)
            {
                if (levels[i] == level)
                {
                    at = i;
                }
            }

            for (var i = at + 1; at >= 0 && i < levels.Count; i++)
            {
                if (IsLevelUnlocked(levels[i]) && SelectLevel(levels[i].id))
                {
                    return;
                }
            }

            ResetToPlanning();
        }

        public void SurrenderRun()
        {
            if (!running || finished)
            {
                return;
            }

            lives = 0;
            Finish(false);
        }

        public void AutoResolveRun()
        {
            if (finished)
            {
                return;
            }

            if (IsPlanning)
            {
                StartLevel();
            }

            if (!running)
            {
                return;
            }

            var remainingEnemies = BuildRemainingEnemySequence();
            if (remainingEnemies.Count == 0)
            {
                Finish(lives > 0);
                return;
            }

            var damageBudget = EstimateAutoResolveDamageBudget(remainingEnemies.Count);
            var simulatedKills = 0;
            var simulatedKillMass = 0f;
            for (var i = 0; i < remainingEnemies.Count; i++)
            {
                var enemy = remainingEnemies[i];
                var health = Mathf.Max(1f, enemy.maxHealth);
                if (damageBudget < health)
                {
                    break;
                }

                damageBudget -= health;
                simulatedKills++;
                simulatedKillMass += Mathf.Max(0f, enemy.mass);
            }

            enemiesKilled += simulatedKills;
            AwardKillEssenceForMass(simulatedKillMass);

            var remainingLives = lives;
            for (var i = simulatedKills; i < remainingEnemies.Count && remainingLives > 0; i++)
            {
                remainingLives -= Mathf.Max(1, remainingEnemies[i].lifeDamage);
            }

            lives = Mathf.Max(0, remainingLives);
            Finish(simulatedKills >= remainingEnemies.Count && lives > 0);
        }

        private void Finish(bool won)
        {
            finished = true;
            running = false;
            this.won = won;
            activeWeapon.CanFire = false;
            enemies.StopWave();
            if (!InChallenge)
            {
                rewards.ApplyLevelRewards(profile, level, won, rewardTestMultiplier);
            }

            var progress = profile.GetOrCreateLevelProgress(level.id);
            if (won)
            {
                progress.bestLivesRemaining = Mathf.Max(progress.bestLivesRemaining, lives);
                progress.testSessionVictories++;
                if (progress.testSessionFirstVictoryAttempt <= 0)
                {
                    progress.testSessionFirstVictoryAttempt = progress.testSessionAttempts;
                    progress.testSessionFirstVictoryEquivalentAttempt = progress.testSessionEquivalentAttempts;
                }
            }

            ResolveChallengeRun(won);
            var levelEndEssenceBonus = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.LevelEndKillEssenceFlat));
            if (levelEndEssenceBonus > 0 && !InChallenge)
            {
                profile.AddCurrency(CurrencyType.KillEssence, levelEndEssenceBonus * rewardTestMultiplier);
            }

            SaveLayout();
            CaptureLastRunCurrencyDeltas();
            killRewardSavePending = false;
            profileStore.Save(profile);
            RecordPlaytestFinish(won);
        }

        private void CaptureDevBestBotAttempt()
        {
            var towerDamage = new Dictionary<string, float>();
            var totalTowerDamage = 0f;
            for (var i = 0; i < towers.Towers.Count; i++)
            {
                var tower = towers.Towers[i];
                if (tower?.Definition == null)
                {
                    continue;
                }

                var id = tower.Definition.id;
                towerDamage.TryGetValue(id, out var accumulated);
                towerDamage[id] = accumulated + tower.DamageDealt;
                totalTowerDamage += tower.DamageDealt;
            }

            devBestBotLastBaseDamage = Mathf.Max(0, maxLivesForRun - lives);
            devBestBotAttempts.Add(new BestBotAttemptRecord
            {
                Attempt = devBestBotAttemptCount,
                Seed = devBestBotCurrentSeed,
                Won = won,
                GameSeconds = devBestBotCurrentAttemptSeconds,
                Kills = enemiesKilled,
                LivesRemaining = lives,
                BaseDamage = devBestBotLastBaseDamage,
                TowerCount = towers.TowerCount,
                TowerDamage = totalTowerDamage,
                ActiveWeaponDamage = activeWeapon.TotalDamageDealt,
                TowerDamageById = towerDamage
            });
        }

        private string BuildDevBestBotReport(bool victory, string reason)
        {
            devBestBotPurchaseHistory = BuildDevBestBotPurchaseHistory();
            var text = new StringBuilder();
            text.AppendLine(victory ? $"{RunningDevBestBotProfile.Name.ToUpperInvariant()} BOT — {devBestBotTargetLevel?.displayName?.ToUpperInvariant()} CLEARED" : $"{RunningDevBestBotProfile.Name.ToUpperInvariant()} BOT — TEST STOPPED");
            text.AppendLine(reason);
            text.AppendLine($"Mode: {devBestBotRunMode}   Skill: {RunningDevBestBotProfile.Name}   Speed: {devBestBotSelectedTimeScale:0}x");
            text.AppendLine($"Clear rewards: {FormatDevBestBotRewardAccess()}");
            var totalAttempts = 0;
            for (var i = 0; i < devBestBotLevels.Count; i++)
            {
                totalAttempts += devBestBotLevels[i].Attempts;
            }
            if (!victory)
            {
                totalAttempts += devBestBotAttemptCount;
            }
            text.AppendLine($"Attempts: {totalAttempts}   Game time: {FormatBotDuration(devBestBotGameSeconds)}   Real time: {FormatBotDuration(devBestBotRealSeconds)}");
            if (devBestBotLevels.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("PER-LEVEL RESULTS");
                text.AppendLine(BuildDevBestBotLevelSummary());
                text.AppendLine();
            }

            BestBotAttemptRecord finalAttempt = null;
            if (devBestBotAttempts.Count > 0)
            {
                finalAttempt = devBestBotAttempts[devBestBotAttempts.Count - 1];
                text.AppendLine($"Final run: {FormatBotDuration(finalAttempt.GameSeconds)}   Seed: {finalAttempt.Seed}   Lives: {finalAttempt.LivesRemaining}");
                text.AppendLine($"Final damage: towers {finalAttempt.TowerDamage:0}   active {finalAttempt.ActiveWeaponDamage:0}   kills {finalAttempt.Kills}");
            }

            var totalTowerDamage = 0f;
            var totalActiveDamage = 0f;
            var totalKills = 0;
            var damageByTower = new Dictionary<string, float>();
            for (var i = 0; i < devBestBotAttempts.Count; i++)
            {
                var attempt = devBestBotAttempts[i];
                totalTowerDamage += attempt.TowerDamage;
                totalActiveDamage += attempt.ActiveWeaponDamage;
                totalKills += attempt.Kills;
                foreach (var entry in attempt.TowerDamageById)
                {
                    damageByTower.TryGetValue(entry.Key, out var accumulated);
                    damageByTower[entry.Key] = accumulated + entry.Value;
                }
            }

            text.AppendLine($"All attempts: {totalKills} kills   tower damage {totalTowerDamage:0}   active damage {totalActiveDamage:0}");
            if (damageByTower.Count > 0)
            {
                var towerParts = new List<string>();
                foreach (var entry in damageByTower)
                {
                    var definition = GetTowerDefinition(entry.Key);
                    towerParts.Add($"{(definition != null ? definition.displayName : entry.Key)} {entry.Value:0}");
                }

                text.AppendLine($"Tower split: {string.Join(" | ", towerParts)}");
            }

            text.AppendLine($"Purchased ranks: {devBestBotPurchases.Count}   Final currencies: {FormatBestBotCurrencies()}");
            var upgradeSpend = devBestBotTowerUpgradeSpend + devBestBotActiveUpgradeSpend + devBestBotOtherUpgradeSpend;
            var towerSpendPercent = upgradeSpend <= 0f ? 0f : devBestBotTowerUpgradeSpend / upgradeSpend * 100f;
            var activeSpendPercent = upgradeSpend <= 0f ? 0f : devBestBotActiveUpgradeSpend / upgradeSpend * 100f;
            var otherSpendPercent = upgradeSpend <= 0f ? 0f : devBestBotOtherUpgradeSpend / upgradeSpend * 100f;
            text.AppendLine($"Upgrade spend: towers {devBestBotTowerUpgradeSpend:0} ({towerSpendPercent:0}%)   active {devBestBotActiveUpgradeSpend:0} ({activeSpendPercent:0}%)   utility {devBestBotOtherUpgradeSpend:0} ({otherSpendPercent:0}%)");
            var recentStart = Mathf.Max(0, devBestBotAttempts.Count - 6);
            if (devBestBotAttempts.Count > 0)
            {
                text.AppendLine("Recent attempts:");
                for (var i = recentStart; i < devBestBotAttempts.Count; i++)
                {
                    var attempt = devBestBotAttempts[i];
                    text.AppendLine($"#{attempt.Attempt} {(attempt.Won ? "WIN" : "loss")}  {FormatBotDuration(attempt.GameSeconds)}  kills {attempt.Kills}  base damage {attempt.BaseDamage}  towers {attempt.TowerCount}");
                }
            }

            return text.ToString().TrimEnd();
        }

        private string BuildDevBestBotPurchaseHistory()
        {
            var text = new StringBuilder();
            for (var levelIndex = 0; levelIndex < devBestBotLevels.Count; levelIndex++)
            {
                var levelResult = devBestBotLevels[levelIndex];
                AppendDevBestBotLevelPurchaseHistory(text, levelResult.LevelId, levelResult.LevelName, levelResult.Attempts);
            }

            var currentAlreadyCompleted = devBestBotLevels.Count > 0 && devBestBotLevels[devBestBotLevels.Count - 1].LevelId == level.id;
            if (!currentAlreadyCompleted)
            {
                AppendDevBestBotLevelPurchaseHistory(text, level.id, level.displayName, Mathf.Max(1, devBestBotAttemptCount));
            }

            return text.ToString().TrimEnd();
        }

        private void AppendDevBestBotLevelPurchaseHistory(StringBuilder text, string levelId, string levelName, int attempts)
        {
            if (text.Length > 0)
            {
                text.AppendLine("────────────────────────");
            }
            text.AppendLine(levelName.ToUpperInvariant());
            for (var attempt = 1; attempt <= Mathf.Max(1, attempts); attempt++)
            {
                text.AppendLine($"BEFORE ATTEMPT #{attempt}");
                var purchaseCount = 0;
                for (var i = 0; i < devBestBotPurchases.Count; i++)
                {
                    var purchase = devBestBotPurchases[i];
                    if (purchase.LevelId != levelId || purchase.Attempt != attempt)
                    {
                        continue;
                    }

                    text.AppendLine($"  • {purchase.DisplayName}  {purchase.Rank}/{purchase.MaxRank}");
                    text.AppendLine($"    {purchase.EffectSummary}");
                    purchaseCount++;
                }

                if (purchaseCount == 0)
                {
                    text.AppendLine(attempt == 1 && levelId == "level_01" ? "  Fresh profile — no purchases" : "  No affordable purchases");
                }
                text.AppendLine();
            }
        }

        private string FormatBestBotCurrencies()
        {
            var parts = new List<string>();
            foreach (CurrencyType currency in Enum.GetValues(typeof(CurrencyType)))
            {
                var amount = profile.GetCurrency(currency);
                if (amount > 0)
                {
                    parts.Add($"{currency} {amount}");
                }
            }

            return parts.Count == 0 ? "none" : string.Join(", ", parts);
        }

        private string FormatDevBestBotRewardAccess()
        {
            var rewardsText = "normal";
            if (RunningDevBestBotProfile.ReceivesChallengeReward)
            {
                rewardsText += " + challenge";
            }
            return rewardsText;
        }

        private void RestoreProfileAfterDevBestBot()
        {
            ClearChallengeSelection();
            enemies.StopWave();
            towers.RemoveAll();
            profileStore = devBestBotOriginalProfileStore;
            profile = devBestBotOriginalProfile;
            level = devBestBotOriginalLevel;
            progression = new ProgressionService(skillTree, profile);
            path = loadLevelMap != null ? loadLevelMap(level) : path;
            enemies.SetLevelRoute(path);
            towers.Initialize(enemies, path, GetUnlockedTowers());
            rewardTestMultiplier = devBestBotOriginalRewardMultiplier;
            ApplyProgressionStats();
            towers.LoadLayout(profile.GetOrCreateLayout(level.id).placements);
            lives = maxLivesForRun;
            enemiesKilled = 0;
            killRewardMassProgress = 0f;
            running = false;
            finished = false;
            won = false;
            activeWeapon.CanFire = false;
            activeWeapon.DevAutoActiveEnabled = devBestBotOriginalAutoActive;
            activeWeapon.DevAutoEfficiency = devBestBotOriginalAutoEfficiency;
            lastRunCurrencyDeltas.Clear();
            CaptureRunStartCurrencies();
            UnityEngine.Random.state = devBestBotOriginalRandomState;
            Time.timeScale = devBestBotOriginalTimeScale;
            devBestBotRunning = false;
            devBestBotWaitingToStart = false;
            devBestBotStatus = "Finished — report ready";
            devBestBotOriginalProfileStore = null;
            devBestBotOriginalProfile = null;
            devBestBotOriginalLevel = null;
        }

        private static string FormatBotDuration(float seconds)
        {
            var totalSeconds = Mathf.Max(0, Mathf.RoundToInt(seconds));
            return $"{totalSeconds / 60:00}:{totalSeconds % 60:00}";
        }

        private void OnEnemyKilled(EnemyDefinition enemy)
        {
            // SPAWN before the battle (user, 2026-11-26): a free try of the towers.
            if (!running)
            {
                return;
            }

            enemiesKilled++;
            AwardKillEssenceForMass(Mathf.Max(0f, enemy == null ? 1f : enemy.rewardMass > 0f ? enemy.rewardMass : enemy.mass));
        }

        private void AwardKillEssenceForMass(float mass)
        {
            // A challenge is played on its budget only (user, 2026-11-19).
            if (InChallenge)
            {
                return;
            }

            killRewardMassProgress += mass;
            var essenceReward = 0;
            // 1 Kill Essence for every 10 goblins killed (user, 2026-11-18; it was 2).
            while (killRewardMassProgress >= 10f)
            {
                essenceReward += 1;
                killRewardMassProgress -= 10f;
            }

            if (essenceReward > 0)
            {
                profile.AddCurrency(CurrencyType.KillEssence, essenceReward * rewardTestMultiplier);
                // A GPU area kill can resolve thousands of agents in one frame.
                // Persist the combined reward once instead of serializing the
                // whole profile separately for every small essence increment.
                killRewardSavePending = true;
            }
        }

        private void FlushPendingKillRewardSave()
        {
            if (!killRewardSavePending || profileStore == null || profile == null)
            {
                return;
            }

            killRewardSavePending = false;
            profileStore.Save(profile);
        }

        private void OnDisable()
        {
            FlushPendingKillRewardSave();
        }

        private List<EnemyDefinition> BuildRemainingEnemySequence()
        {
            var sequence = new List<EnemyDefinition>();
            var wave = level != null ? RunWave : null;
            if (wave?.entries == null)
            {
                return sequence;
            }

            for (var i = 0; i < wave.entries.Length && sequence.Count < wave.totalEnemyCount; i++)
            {
                var entry = wave.entries[i];
                if (entry.enemy == null || entry.count <= 0)
                {
                    continue;
                }

                var count = Mathf.Min(entry.count, wave.totalEnemyCount - sequence.Count);
                for (var j = 0; j < count; j++)
                {
                    sequence.Add(entry.enemy);
                }
            }

            var resolved = Mathf.Clamp(enemies != null ? enemies.TotalResolved : 0, 0, sequence.Count);
            if (resolved > 0)
            {
                sequence.RemoveRange(0, resolved);
            }

            return sequence;
        }

        private float EstimateAutoResolveDamageBudget(int remainingEnemyCount)
        {
            var wave = level != null ? RunWave : null;
            var averageBurst = 1f;
            if (wave != null)
            {
                if (wave.randomSpawnBurstMax >= wave.randomSpawnBurstMin && wave.randomSpawnBurstMin > 0)
                {
                    averageBurst = (wave.randomSpawnBurstMin + wave.randomSpawnBurstMax) * 0.5f;
                }
                else if (wave.spawnBurstPattern != null && wave.spawnBurstPattern.Length > 0)
                {
                    var sum = 0f;
                    for (var i = 0; i < wave.spawnBurstPattern.Length; i++)
                    {
                        sum += Mathf.Max(1, wave.spawnBurstPattern[i]);
                    }

                    averageBurst = sum / wave.spawnBurstPattern.Length;
                }
            }

            var spawnDuration = wave == null ? remainingEnemyCount * 0.5f : remainingEnemyCount / Mathf.Max(1f, averageBurst) * Mathf.Max(0.05f, wave.spawnInterval);
            var pathTravelDuration = path != null ? path.TotalLength / 4.2f : 18f;
            var combatDuration = Mathf.Max(5f, spawnDuration * 0.35f + pathTravelDuration * 0.25f);
            return EstimateTowerDps() * combatDuration + EstimateActiveWeaponDps() * combatDuration;
        }

        private float EstimateTowerDps()
        {
            if (towers?.Towers == null)
            {
                return 0f;
            }

            var dps = 0f;
            foreach (var tower in towers.Towers)
            {
                var definition = tower != null ? tower.Definition : null;
                if (definition == null)
                {
                    continue;
                }

                switch (definition.behavior)
                {
                    case TowerBehavior.Projectile:
                    {
                        var shotsPerSecond = 1f / Mathf.Max(0.05f, definition.fireInterval);
                        var doubleShotMultiplier = 1f + Mathf.Clamp01(definition.doubleShotChance);
                        var pierceMultiplier = 1f + Mathf.Min(2f, Mathf.Max(0, definition.pierce) * 0.32f);
                        var splashMultiplier = definition.projectilePattern == ProjectilePattern.ArcSplash ? 1.65f : 1f;
                        var reliability = definition.canHitFlying ? 0.24f : 0.22f;
                        reliability += definition.aimAssistStrength * 0.12f;
                        reliability += Mathf.Clamp((definition.projectileSpeed - 12f) / 55f, 0f, 0.08f);
                        dps += definition.damage * shotsPerSecond * doubleShotMultiplier * pierceMultiplier * splashMultiplier * reliability;
                        break;
                    }
                    case TowerBehavior.Barracks:
                    {
                        var troops = Mathf.Max(1, definition.barracksCapacity);
                        var attackRate = 1f / Mathf.Max(0.15f, definition.alliedUnitAttackInterval);
                        dps += troops * definition.alliedUnitDamage * attackRate * 0.3f;
                        break;
                    }
                    case TowerBehavior.Barrier:
                        dps += Mathf.Max(0f, definition.thornsDamage) * 0.18f;
                        break;
                    case TowerBehavior.SlowAura:
                        dps += Mathf.Max(0f, definition.slowPercent) * 0.025f;
                        break;
                    case TowerBehavior.Charge:
                        dps += definition.damage / Mathf.Max(0.05f, definition.fireInterval) * 12f * 0.22f;
                        break;
                }
            }

            return dps;
        }

        private float EstimateActiveWeaponDps()
        {
            if (activeWeapon == null || !activeWeapon.AutoFireUnlocked)
            {
                return 0f;
            }

            var hitsPerShot = Mathf.Max(1, activeWeapon.MaxTargets) * Mathf.Clamp01(activeWeapon.Radius / 4.5f);
            return activeWeapon.Damage * hitsPerShot / Mathf.Max(0.1f, activeWeapon.CooldownSeconds) * 0.12f;
        }

        private void CaptureRunStartCurrencies()
        {
            runStartCurrencies.Clear();
            foreach (CurrencyType currency in System.Enum.GetValues(typeof(CurrencyType)))
            {
                runStartCurrencies[currency] = profile.GetCurrency(currency);
            }
        }

        private void CaptureLastRunCurrencyDeltas()
        {
            lastRunCurrencyDeltas.Clear();
            foreach (CurrencyType currency in System.Enum.GetValues(typeof(CurrencyType)))
            {
                runStartCurrencies.TryGetValue(currency, out var startAmount);
                var delta = profile.GetCurrency(currency) - startAmount;
                if (delta > 0)
                {
                    lastRunCurrencyDeltas[currency] = delta;
                }
            }
        }

        private void OnEnemyEscaped(EnemyDefinition enemy)
        {
            if (!running || (level != null && level.preventLifeLoss))
            {
                return;
            }

            lives -= enemy != null ? enemy.lifeDamage : 1;
        }

        private void OnEnemySpawned(EnemyDefinition enemy)
        {
            EnsureEncounteredEnemyList();
            if (enemy == null || profile.encounteredEnemyIds.Contains(enemy.id))
            {
                return;
            }

            profile.encounteredEnemyIds.Add(enemy.id);
            profileStore.Save(profile);
        }

        private void EnsureEncounteredEnemyList()
        {
            if (profile.encounteredEnemyIds == null)
            {
                profile.encounteredEnemyIds = new List<string>();
            }
        }

        private void SaveLayout()
        {
            var layout = profile.GetOrCreateLayout(level.id);
            layout.placements = towers.CaptureLayout();
            profileStore.Save(profile);
        }

        // The wall is bought (1 Kill Essence) and its health upgraded (user, 2026-11-18).
        private void ConfigureLevelWall()
        {
            if (LevelWall.Active != null && progression != null)
            {
                // A challenge may take the wall away for its run (user, 2026-11-19).
                var challenge = SelectedChallenge;
                var wallOff = challenge >= 0 && Challenges[challenge].disableWall;
                LevelWall.Active.Configure(!wallOff && progression.GetEffectTotal(UpgradeEffectType.UnlockWall) > 0f,
                    progression.GetEffectTotal(UpgradeEffectType.WallHealthFlat));
            }
        }

        private void ApplyProgressionStats()
        {
            ConfigureLevelWall();
            var bonusLives = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.BaseLivesFlat));
            var towerDamageMultiplier = 1f + progression.GetEffectTotal(UpgradeEffectType.TowerDamagePercent) / 100f;
            var towerFireRateMultiplier = 1f + progression.GetEffectTotal(UpgradeEffectType.TowerFireRatePercent) / 100f;
            var activeDamageMultiplier = 1f + progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponDamagePercent) / 100f;
            var activeCooldownMultiplier = Mathf.Max(0.1f, 1f - progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponCooldownPercent) / 100f);
            var activeRadiusBonus = progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponRadiusFlat);
            var activePierceBonus = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponPierceFlat));
            var activeAutoFireUnlocked = progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponAutoFireUnlock) > 0f;

            maxLivesForRun = level.startingLives + bonusLives;
            towers.SetAvailableTowers(GetUnlockedTowers());
            towers.ClearPerTypeLimitBonuses();
            towers.ClearPerTypeDamageMultipliers();
            towers.ClearPerTypeFireRateMultipliers();
            if (allTowerDefinitions != null)
            {
                foreach (var towerDefinition in allTowerDefinitions)
                {
                    RestoreBaseTowerStats(towerDefinition);
                    var perTypeBonus = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.PerTypeTowerLimitFlat, towerDefinition.id));
                    if (DevExtraTowerLimits != null && DevExtraTowerLimits.TryGetValue(towerDefinition.id, out var extraTowers))
                    {
                        perTypeBonus += extraTowers;
                    }
                    var perTypeDamageFlat = progression.GetEffectTotal(UpgradeEffectType.TowerDamageFlat, towerDefinition.id);
                    var perTypeDamagePercent = progression.GetEffectTotal(UpgradeEffectType.TowerDamagePercent, towerDefinition.id);
                    var perTypeFireRateFlat = progression.GetEffectTotal(UpgradeEffectType.TowerFireRateFlat, towerDefinition.id);
                    var perTypeFireRatePercent = progression.GetEffectTotal(UpgradeEffectType.TowerFireRatePercent, towerDefinition.id);
                    var perTypeProjectileSpeedPercent = progression.GetEffectTotal(UpgradeEffectType.TowerProjectileSpeedPercent, towerDefinition.id);
                    var baseDamage = towerDefinition.damage;
                    var baseFireRate = 1f / Mathf.Max(0.01f, towerDefinition.fireInterval);
                    towerDefinition.damage = baseDamage * (1f + perTypeDamagePercent / 100f) + perTypeDamageFlat;
                    towerDefinition.fireInterval = 1f / Mathf.Max(0.01f, baseFireRate * (1f + perTypeFireRatePercent / 100f) + perTypeFireRateFlat);
                    // More throwers (user, 2026-11-18): each throws as often as before, so the tower
                    // throws that much more often.
                    var extraCrew = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerCrewFlat, towerDefinition.id));
                    if (towerDefinition.crewSize > 0 && extraCrew > 0)
                    {
                        var crew = Mathf.Min(8, towerDefinition.crewSize + extraCrew);
                        towerDefinition.fireInterval *= towerDefinition.crewSize / (float)crew;
                        towerDefinition.crewSize = crew;
                    }
                    towerDefinition.projectileSpeed *= 1f + perTypeProjectileSpeedPercent / 100f;
                    var perTypeAimAssist = Mathf.Clamp01(progression.GetEffectTotal(UpgradeEffectType.TowerAimAssistPercent, towerDefinition.id) / 100f);
                    towerDefinition.aimAssistStrength = towerDefinition.behavior == TowerBehavior.Projectile ? perTypeAimAssist : 0f;

                    towers.SetPerTypeLimitBonus(towerDefinition.id, perTypeBonus);
                    towers.SetPerTypeDamageMultiplier(towerDefinition.id, 1f);
                    towers.SetPerTypeFireRateMultiplier(towerDefinition.id, 1f);
                    towerDefinition.pierce = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerPierceFlat, towerDefinition.id));
                    towerDefinition.doubleShotChance = progression.GetEffectTotal(UpgradeEffectType.TowerDoubleShotChancePercent, towerDefinition.id) / 100f;
                    towerDefinition.stunChance = Mathf.Clamp01(progression.GetEffectTotal(UpgradeEffectType.TowerStunChancePercent, towerDefinition.id) / 100f);
                    towerDefinition.stunSeconds = progression.GetEffectTotal(UpgradeEffectType.TowerStunSecondsFlat, towerDefinition.id);
                    towerDefinition.stunTargets = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerStunTargetsFlat, towerDefinition.id));
                    towerDefinition.stunShockFraction = progression.GetEffectTotal(UpgradeEffectType.TowerStunShockPercent, towerDefinition.id) / 100f;
                    towerDefinition.ricochetBounces = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerRicochetBouncesFlat, towerDefinition.id));
                    towerDefinition.ricochetDamageFraction = progression.GetEffectTotal(UpgradeEffectType.TowerRicochetDamagePercent, towerDefinition.id) / 100f;
                    towerDefinition.shrapnelTargets = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerShrapnelTargetsFlat, towerDefinition.id));
                    towerDefinition.shrapnelDamageFraction = progression.GetEffectTotal(UpgradeEffectType.TowerShrapnelDamagePercent, towerDefinition.id) / 100f;
                    towerDefinition.ricochetChance = Mathf.Clamp01(progression.GetEffectTotal(UpgradeEffectType.TowerRicochetChancePercent, towerDefinition.id) / 100f);
                    towerDefinition.shrapnelChance = Mathf.Clamp01(progression.GetEffectTotal(UpgradeEffectType.TowerShrapnelChancePercent, towerDefinition.id) / 100f);
                    towerDefinition.pierceDamageKeep = 1f - Mathf.Clamp(progression.GetEffectTotal(UpgradeEffectType.TowerPierceFalloffPercent, towerDefinition.id), 0f, 90f) / 100f;
                    towerDefinition.heavyDamageMultiplier = 1f + progression.GetEffectTotal(UpgradeEffectType.TowerHeavyDamagePercent, towerDefinition.id) / 100f;
                    towerDefinition.poisonDamagePerSecond = progression.GetEffectTotal(UpgradeEffectType.TowerPoisonDamagePerSecondFlat, towerDefinition.id);
                    towerDefinition.poisonSeconds = progression.GetEffectTotal(UpgradeEffectType.TowerPoisonSecondsFlat, towerDefinition.id);
                    towerDefinition.poisonCloudTargets = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerPoisonCloudTargetsFlat, towerDefinition.id));
                    towerDefinition.beastArmor = progression.GetEffectTotal(UpgradeEffectType.TowerBeastArmorFlat, towerDefinition.id);
                    towerDefinition.beastExtraHealth = towerDefinition.behavior == TowerBehavior.Charge
                        ? progression.GetEffectTotal(UpgradeEffectType.TowerHealthFlat, towerDefinition.id)
                        : 0f;
                    towerDefinition.beastCrowdResistance = Mathf.Clamp(progression.GetEffectTotal(UpgradeEffectType.TowerBeastCrowdPercent, towerDefinition.id), 0f, 90f) / 100f;
                    towerDefinition.riderCount = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerBeastRidersFlat, towerDefinition.id));
                    towerDefinition.slamTargets = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerBeastSlamTargetsFlat, towerDefinition.id));
                    towerDefinition.slamRadius = progression.GetEffectTotal(UpgradeEffectType.TowerBeastSlamRadiusFlat, towerDefinition.id);
                    towerDefinition.riderDamage = progression.GetEffectTotal(UpgradeEffectType.TowerBeastRiderDamageFlat, towerDefinition.id);
                    towerDefinition.rageBonus = progression.GetEffectTotal(UpgradeEffectType.TowerBeastRagePercent, towerDefinition.id) / 100f;
                    towerDefinition.rageThreshold = Mathf.Clamp01(progression.GetEffectTotal(UpgradeEffectType.TowerBeastRageThresholdPercent, towerDefinition.id) / 100f);
                    towerDefinition.alliedUnitDamageReduction = Mathf.Clamp(progression.GetEffectTotal(UpgradeEffectType.TowerUnitDamageReductionPercent, towerDefinition.id), 0f, 90f) / 100f;
                    towerDefinition.alliedUnitBonusArmor = progression.GetEffectTotal(UpgradeEffectType.TowerUnitArmorFlat, towerDefinition.id);
                    towerDefinition.alliedUnitThornsFraction = Mathf.Clamp(progression.GetEffectTotal(UpgradeEffectType.TowerUnitThornsPercent, towerDefinition.id), 0f, 100f) / 100f;
                    towerDefinition.alliedUnitBlockCapacity += progression.GetEffectTotal(UpgradeEffectType.BarracksUnitBlockFlat, towerDefinition.id);
                    towerDefinition.chiefAuraBonus = progression.GetEffectTotal(UpgradeEffectType.TowerChiefAuraPercent, towerDefinition.id) / 100f;
                    towerDefinition.chiefHealthBonus = progression.GetEffectTotal(UpgradeEffectType.TowerChiefHealthPercent, towerDefinition.id) / 100f;
                    towerDefinition.torchBurnDamagePerSecond = progression.GetEffectTotal(UpgradeEffectType.TowerTorchBurnDamagePerSecondFlat, towerDefinition.id);
                    towerDefinition.torchBurnSeconds = progression.GetEffectTotal(UpgradeEffectType.TowerTorchBurnSecondsFlat, towerDefinition.id);
                    towerDefinition.torchTargets = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerTorchTargetsFlat, towerDefinition.id));
                    towerDefinition.slowPercent = progression.GetEffectTotal(UpgradeEffectType.TowerSlowPercentFlat, towerDefinition.id) / 100f;
                    towerDefinition.slowCapacity = progression.GetEffectTotal(UpgradeEffectType.TowerSlowCapacityFlat, towerDefinition.id);
                    towerDefinition.range += progression.GetEffectTotal(UpgradeEffectType.TowerRangeFlat, towerDefinition.id);
                    towerDefinition.health += progression.GetEffectTotal(UpgradeEffectType.TowerHealthFlat, towerDefinition.id);
                    towerDefinition.thornsDamage = progression.GetEffectTotal(UpgradeEffectType.TowerThornsDamageFlat, towerDefinition.id);
                    towerDefinition.barracksCapacity += Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.BarracksUnitCapacityFlat, towerDefinition.id));
                    towerDefinition.alliedUnitDamage *= 1f + progression.GetEffectTotal(UpgradeEffectType.BarracksUnitDamagePercent, towerDefinition.id) / 100f;
                    towerDefinition.alliedUnitHealth *= 1f + progression.GetEffectTotal(UpgradeEffectType.BarracksUnitHealthPercent, towerDefinition.id) / 100f;
                    towerDefinition.barracksRespawnSeconds *= Mathf.Max(0.1f, 1f - progression.GetEffectTotal(UpgradeEffectType.BarracksRespawnCooldownPercent, towerDefinition.id) / 100f);
                    towerDefinition.appliesFire = progression.GetEffectTotal(UpgradeEffectType.EnableTowerFire, towerDefinition.id) > 0f;
                    // Every mammoth throws Orc Brutes now (user, 2026-12-02: Brute Tosser became the base).
                    towerDefinition.pushesHeavy = towerDefinition.behavior == TowerBehavior.Charge ||
                                                  progression.GetEffectTotal(UpgradeEffectType.TowerPushesHeavy, towerDefinition.id) > 0f;
                    towerDefinition.fireDamagePerTick = progression.GetEffectTotal(UpgradeEffectType.TowerFireDamagePerTickFlat, towerDefinition.id);
                    towerDefinition.fireTicksPerSecond = progression.GetEffectTotal(UpgradeEffectType.TowerFireTicksPerSecondFlat, towerDefinition.id);
                    towerDefinition.fireMaxStacks = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerFireMaxStacksFlat, towerDefinition.id));
                    towerDefinition.fireDuration = progression.GetEffectTotal(UpgradeEffectType.TowerFireDurationFlat, towerDefinition.id);
                }
            }
            towers.SetTowerDamageMultiplier(towerDamageMultiplier);
            towers.SetTowerFireRateMultiplier(towerFireRateMultiplier);
            activeWeapon.Damage = baseActiveWeaponDamage * activeDamageMultiplier;
            activeWeapon.CooldownSeconds = baseActiveWeaponCooldown * activeCooldownMultiplier;
            activeWeapon.Radius = baseActiveWeaponRadius + activeRadiusBonus;
            activeWeapon.MaxTargets = baseActiveWeaponMaxTargets + activePierceBonus;
            activeWeapon.KnockbackDistance = 0f;
            activeWeapon.KnockbackPropagationRadius = 0f;
            activeWeapon.ShockwaveArenaCenter = Vector3.zero;
            activeWeapon.ShockwaveArenaRadius = 0f;
            // The rock replaces the Volley of Arrows (user, 2026-11-08). TEMPORARY numbers until
            // balancing; the upgrades scale them like they scaled the volley.
            activeWeapon.Rock = true;
            activeWeapon.DisplayName = "Rolling Rock";
            activeWeapon.Damage = 30f * activeDamageMultiplier;
            activeWeapon.CooldownSeconds = 6f * activeCooldownMultiplier;
            activeWeapon.Radius = 2.5f + activeRadiusBonus;
            activeWeapon.MaxTargets = 40 + activePierceBonus;
            activeWeapon.KnockbackDistance = 2f;
            activeWeapon.RockRollDistance = 8f + progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponRollDistanceFlat);
            activeWeapon.RockFireTrail = progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponFireTrailUnlock) > 0f;
            activeWeapon.RockFireDamageMultiplier = 1f + progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponFireDamagePercent) / 100f;
            activeWeapon.RockFireTicksPerSecond = 2f + progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponFireTicksPerSecondFlat);
            activeWeapon.RockShatterShards = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponShatterShardsFlat));
            activeWeapon.RockShatterDamageFraction = progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponShatterDamagePercent) / 100f;
            activeWeapon.RockQuakeRadius = progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponQuakeRadiusFlat);
            activeWeapon.RockQuakeSeconds = progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponQuakeSecondsFlat);
            // The thrown spear replaces the rock as the first active weapon (user, 2026-11-12: the rock
            // is slow, fiddly and made for big crowds the first levels do not have). The rock's code
            // and settings stay for later. TEMPORARY numbers: a runner dies to one spear, one a second;
            // the rock's damage and cooldown upgrades scale it.
            activeWeapon.Rock = false;
            activeWeapon.Spear = true;
            activeWeapon.DisplayName = "Thrown Spear";
            activeWeapon.Damage = SpearDamage * activeDamageMultiplier;
            // Every 0.7 s, not 1 s (user, 2026-11-18, balancing level 1).
            activeWeapon.CooldownSeconds = SpearCooldown * activeCooldownMultiplier;
            activeWeapon.Radius = ThrownSpear.PickRadius;
            activeWeapon.MaxTargets = 1;
            activeWeapon.KnockbackDistance = 0f;
            activeWeapon.SpearStuckSeconds = 3f;
            // Spear upgrades (user, 2026-11-12), TEMPORARY numbers: the heavy spear's blow hurts the
            // goblins around its target for 40% of its damage; the volley throws more spears; a
            // precise strike deals 3 times the damage, more with upgrades.
            activeWeapon.SpearSplashRadius = progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponSplashRadiusFlat);
            // Its share and how many it reaches come from the tree (user, 2026-11-27: 30% and 6 at
            // first, up to 40% and 18; it was 40% for up to 24).
            activeWeapon.SpearSplashFraction = progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponSplashDamagePercent) / 100f;
            activeWeapon.SpearSplashTargets = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponSplashTargetsFlat));
            activeWeapon.SpearExtraSpears = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponExtraSpearsFlat));
            activeWeapon.SpearExtraSpearsChance = Mathf.Clamp01(progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponExtraSpearsChancePercent) / 100f);
            activeWeapon.SpearCritChance = Mathf.Clamp01(progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponCritChancePercent) / 100f);
            activeWeapon.SpearCritMultiplier = 3f + progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponCritMultiplierFlat);
            activeWeapon.SpearCritPierce = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponCritPierceFlat));
            // The rock is the weapon on every level (user, 2026-11-08): the crowd-lab weapons of
            // Levels 2, 2.1 (Physics Charge) and 7 (Shockwave Bomb) no longer replace it.
            activeWeapon.AutoFireUnlocked = activeAutoFireUnlocked;
        }

        private IReadOnlyList<TowerDefinition> GetUnlockedTowers()
        {
            var unlocked = new List<TowerDefinition>();
            if (allTowerDefinitions == null)
            {
                return unlocked;
            }

            foreach (var tower in allTowerDefinitions)
            {
                if (progression.GetEffectTotal(UpgradeEffectType.UnlockTower, tower.id) > 0f)
                {
                    unlocked.Add(tower);
                }
            }

            return unlocked;
        }

        private void CaptureBaseTowerStats()
        {
            baseTowerStats.Clear();
            if (allTowerDefinitions == null)
            {
                return;
            }

            foreach (var tower in allTowerDefinitions)
            {
                baseTowerStats[tower.id] = new TowerBaseStats(tower);
            }
        }

        private void RestoreBaseTowerStats(TowerDefinition tower)
        {
            if (tower == null || !baseTowerStats.TryGetValue(tower.id, out var stats))
            {
                return;
            }

            stats.Apply(tower);
        }

        private readonly struct TowerBaseStats
        {
            private readonly float range;
            private readonly float damage;
            private readonly float fireInterval;
            private readonly float projectileSpeed;
            private readonly float health;
            private readonly float alliedUnitHealth;
            private readonly float alliedUnitDamage;
            private readonly float barracksRespawnSeconds;
            private readonly int barracksCapacity;
            private readonly float alliedUnitBlockCapacity;
            private readonly int crewSize;

            public TowerBaseStats(TowerDefinition tower)
            {
                range = tower.range;
                damage = tower.damage;
                fireInterval = tower.fireInterval;
                projectileSpeed = tower.projectileSpeed;
                health = tower.health;
                alliedUnitHealth = tower.alliedUnitHealth;
                alliedUnitDamage = tower.alliedUnitDamage;
                barracksRespawnSeconds = tower.barracksRespawnSeconds;
                barracksCapacity = tower.barracksCapacity;
                alliedUnitBlockCapacity = tower.alliedUnitBlockCapacity;
                crewSize = tower.crewSize;
            }

            public void Apply(TowerDefinition tower)
            {
                tower.crewSize = crewSize;
                tower.range = range;
                tower.damage = damage;
                tower.fireInterval = fireInterval;
                tower.projectileSpeed = projectileSpeed;
                tower.aimAssistStrength = 0f;
                tower.health = health;
                tower.alliedUnitHealth = alliedUnitHealth;
                tower.alliedUnitDamage = alliedUnitDamage;
                tower.barracksRespawnSeconds = barracksRespawnSeconds;
                tower.barracksCapacity = barracksCapacity;
                tower.alliedUnitBlockCapacity = alliedUnitBlockCapacity;
                tower.pierce = 0;
                tower.doubleShotChance = 0f;
                tower.stunChance = 0f;
                tower.stunSeconds = 0f;
                tower.stunTargets = 0;
                tower.stunShockFraction = 0f;
                tower.ricochetBounces = 0;
                tower.ricochetDamageFraction = 0f;
                tower.shrapnelTargets = 0;
                tower.shrapnelDamageFraction = 0f;
                tower.ricochetChance = 0f;
                tower.shrapnelChance = 0f;
                tower.pierceDamageKeep = 1f;
                tower.heavyDamageMultiplier = 1f;
                tower.poisonDamagePerSecond = 0f;
                tower.poisonSeconds = 0f;
                tower.poisonCloudTargets = 0;
                tower.beastArmor = 0f;
                tower.beastExtraHealth = 0f;
                tower.beastCrowdResistance = 0f;
                tower.riderCount = 0;
                tower.slamTargets = 0;
                tower.slamRadius = 0f;
                tower.riderDamage = 0f;
                tower.rageBonus = 0f;
                tower.rageThreshold = 0f;
                tower.alliedUnitDamageReduction = 0f;
                tower.alliedUnitBonusArmor = 0f;
                tower.chiefAuraBonus = 0f;
                tower.chiefHealthBonus = 0f;
                tower.torchBurnDamagePerSecond = 0f;
                tower.torchBurnSeconds = 0f;
                tower.torchTargets = 0;
                tower.slowPercent = 0f;
                tower.slowCapacity = 0f;
                tower.thornsDamage = 0f;
                tower.appliesFire = false;
                tower.fireDamagePerTick = 0f;
                tower.fireTicksPerSecond = 0f;
                tower.fireMaxStacks = 0;
                tower.fireDuration = 0f;
            }

            public float Damage => damage;
            public float FireRate => 1f / Mathf.Max(0.01f, fireInterval);
            public float ProjectileSpeed => projectileSpeed;
        }

        private readonly struct DevAutoUpgradeGoal
        {
            public readonly string NodeId;
            public readonly int TargetRank;

            public DevAutoUpgradeGoal(string nodeId, int targetRank)
            {
                NodeId = nodeId;
                TargetRank = Mathf.Max(1, targetRank);
            }
        }

        private sealed class BestBotAttemptRecord
        {
            public int Attempt;
            public int Seed;
            public bool Won;
            public float GameSeconds;
            public int Kills;
            public int LivesRemaining;
            public int BaseDamage;
            public int TowerCount;
            public float TowerDamage;
            public float ActiveWeaponDamage;
            public Dictionary<string, float> TowerDamageById;
        }

        private sealed class BestBotPurchaseRecord
        {
            public string LevelId;
            public string LevelName;
            public int Attempt;
            public string DisplayName;
            public int Rank;
            public int MaxRank;
            public string EffectSummary;
        }

        private sealed class BestBotComparisonRecord
        {
            public string Name;
            public int Attempts;
            public float GameSeconds;
            public float RealSeconds;
            public float WinningRunSeconds;
            public int LivesRemaining;
            public float TowerDamage;
            public float ActiveDamage;
            public string PurchaseHistory;
            public string LevelSummary;
        }

        private sealed class BestBotLevelRecord
        {
            public string LevelId;
            public string LevelName;
            public int Attempts;
            public float GameSeconds;
            public float RealSeconds;
            public float WinningRunSeconds;
            public int LivesRemaining;
            public int Kills;
            public float TowerDamage;
            public float ActiveDamage;
            public string Currencies;
        }

        private enum BestBotUpgradeCategory
        {
            Tower,
            ActiveWeapon,
            Other
        }

        // ---- Level challenges (user, 2026-11-19) ----
        // After a level's first win its challenges open. The player picks one before a run; the rule
        // holds for that run only and the upgrades stay. A won run that kept the rule pays its
        // Challenge Sigils, once.

        private int selectedChallenge = -1;
        private int challengeRunIndex = -1;
        // While a challenge is picked the session plays on its setup's own profile; these are the
        // player's, put back when it is unpicked.
        private PlayerProfile challengeHomeProfile;
        private ProfileStore challengeHomeStore;
        private ProgressionService challengeHomeProgression;

        public bool InChallenge => challengeHomeProfile != null;
        private PlayerProfile HomeProfile => challengeHomeProfile ?? profile;

        public ChallengeRule[] Challenges => level?.challenges ?? Array.Empty<ChallengeRule>();
        public bool ChallengesUnlocked => level != null && Challenges.Length > 0 && HomeProfile.clearedLevelIds.Contains(level.id);
        public int SelectedChallenge => ChallengesUnlocked && selectedChallenge < Challenges.Length ? selectedChallenge : -1;
        public string LastChallengeResult { get; private set; } = string.Empty;

        public bool IsChallengeCompleted(int index)
        {
            return index >= 0 && index < Challenges.Length && HomeProfile.completedChallengeIds != null &&
                   HomeProfile.completedChallengeIds.Contains(ChallengeKey(Challenges[index]));
        }

        public string DescribeChallenge(int index)
        {
            if (index < 0 || index >= Challenges.Length)
            {
                return string.Empty;
            }

            var rule = Challenges[index];
            var reward = $"+{rule.reward.amount} Sigil{(rule.reward.amount == 1 ? "" : "s")}";
            return $"{rule.difficulty?.ToUpperInvariant()}  {rule.displayName}: {rule.description}  " +
                   (IsChallengeCompleted(index) ? "(done)" : $"({reward})");
        }

        // Clicking the picked challenge again plays the level without one.
        public void SelectChallenge(int index)
        {
            if (!IsPlanning || !ChallengesUnlocked || index < 0 || index >= Challenges.Length)
            {
                return;
            }

            var next = selectedChallenge == index ? -1 : index;
            SaveLayout();
            ExitChallengeSetup();
            selectedChallenge = next;
            if (next >= 0)
            {
                EnterChallengeSetup(Challenges[next]);
            }

            ApplyChallengeLimits();
            ResetToPlanning();
        }

        // The challenge's own profile: a fresh tree, its budget to spend on it, its own tower layout,
        // all kept between visits in its own file. Its purchases are bought again from the budget
        // each visit, so the budget never grows; nothing in it reaches the player's own profile.
        private void EnterChallengeSetup(ChallengeRule rule)
        {
            challengeHomeProfile = profile;
            challengeHomeStore = profileStore;
            challengeHomeProgression = progression;
            // "budget_": files from the fixed-setup version (2026-11-19) held that setup as a plan and
            // would spend the whole budget on it.
            profileStore = new ProfileStore($"challenge_budget_{level.id}_{rule.id}.json");
            var setup = profileStore.LoadOrCreate();
            var plan = new List<string>(setup.purchasedUpgradeIds ?? new List<string>());
            setup.ClearCurrencies();
            foreach (var amount in rule.budget ?? Array.Empty<CurrencyAmount>())
            {
                setup.AddCurrency(amount.currency, amount.amount);
            }

            setup.selectedLevelId = level.id;
            setup.unlockedLevelIds = new List<string> { level.id };
            setup.clearedLevelIds = new List<string> { level.id };
            setup.purchasedUpgradeIds = new List<string>();
            profile = setup;
            progression = new ProgressionService(skillTree, profile);
            progression.IsNodeBlocked = node => ChallengeForbids(rule, node);
            foreach (var id in plan)
            {
                progression.TryPurchase(id);
            }

            profileStore.Save(profile);
            towers.SetAvailableTowers(GetUnlockedTowers());
            ApplyProgressionStats();
        }

        // The upgrades a challenge's rule makes useless cannot be bought in it: more towers than it
        // allows, the spear when it is not thrown, the wall when there is none (user, 2026-11-19).
        private bool ChallengeForbids(ChallengeRule rule, SkillNodeDefinition node)
        {
            foreach (var effect in node.effects ?? Array.Empty<UpgradeEffect>())
            {
                if (rule.maxTowers > 0 && effect.type == UpgradeEffectType.PerTypeTowerLimitFlat)
                {
                    var definition = GetTowerDefinition(effect.targetId);
                    var limit = (definition != null ? definition.perTypeLimit : 0) +
                                Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.PerTypeTowerLimitFlat, effect.targetId));
                    if (limit >= rule.maxTowers)
                    {
                        return true;
                    }
                }

                if (rule.disallowActiveWeapon && effect.type.ToString().StartsWith("ActiveWeapon"))
                {
                    return true;
                }

                if (rule.disableWall && (effect.type == UpgradeEffectType.UnlockWall || effect.type == UpgradeEffectType.WallHealthFlat))
                {
                    return true;
                }
            }

            return false;
        }

        // One line with the picked challenge's rule, for the tree and the run (user, 2026-11-19: the
        // rules must be written out where they apply).
        public string ChallengeRuleLine
        {
            get
            {
                var index = SelectedChallenge;
                if (!InChallenge || index < 0)
                {
                    return string.Empty;
                }

                var rule = Challenges[index];
                var rules = new List<string>();
                if (rule.maxTowers > 0)
                {
                    rules.Add($"at most {rule.maxTowers} towers");
                }

                if (rule.disallowActiveWeapon)
                {
                    rules.Add("no spear (its upgrades are locked)");
                }

                if (rule.wave != null)
                {
                    rules.Add($"{rule.wave.totalEnemyCount} goblins, {rule.wave.continuousSpawnRate:0} a second");
                }

                if (rule.disableWall)
                {
                    rules.Add("no wall: one goblin through loses");
                }

                return $"CHALLENGE {rule.displayName.ToUpperInvariant()}: {string.Join(", ", rules)}";
            }
        }

        private void ExitChallengeSetup()
        {
            if (!InChallenge)
            {
                return;
            }

            profile = challengeHomeProfile;
            profileStore = challengeHomeStore;
            progression = challengeHomeProgression;
            challengeHomeProfile = null;
            challengeHomeStore = null;
            challengeHomeProgression = null;
            towers.SetAvailableTowers(GetUnlockedTowers());
            ApplyProgressionStats();
        }

        // What the challenge's info panel says: the rule, its setup (open the tree to see it) and reward.
        public string DescribeChallengeDetails(int index)
        {
            if (index < 0 || index >= Challenges.Length)
            {
                return string.Empty;
            }

            var rule = Challenges[index];
            var reward = $"{rule.reward.amount} Challenge Sigil{(rule.reward.amount == 1 ? "" : "s")}";
            var budget = new List<string>();
            foreach (var amount in rule.budget ?? Array.Empty<CurrencyAmount>())
            {
                budget.Add(amount.currency == CurrencyType.ChallengeToken
                    ? $"{amount.amount} Challenge Sigil{(amount.amount == 1 ? "" : "s")}"
                    : $"{amount.amount} Kill Essence");
            }

            return $"{rule.difficulty?.ToUpperInvariant()}: {rule.displayName}\n{(InChallenge && SelectedChallenge == index ? ChallengeRuleLine : rule.description)}\n" +
                   $"Budget: {string.Join(", ", budget)}. Spend it in UPGRADES on a fresh tree; nothing is earned here.\n" +
                   (IsChallengeCompleted(index) ? $"Reward: {reward} (already won)" : $"Reward: {reward}");
        }

        // The wave this run plays: the picked challenge's own, or the level's.
        private WaveDefinition RunWave
        {
            get
            {
                var index = SelectedChallenge;
                return index >= 0 && Challenges[index].wave != null ? Challenges[index].wave : level.wave;
            }
        }

        // Why the picked challenge's run cannot start yet, or empty.
        public string ChallengeStartBlockReason
        {
            get
            {
                var index = SelectedChallenge;
                if (index < 0)
                {
                    return string.Empty;
                }

                var rule = Challenges[index];
                if (rule.maxTowers > 0 && towers.TowerCount > rule.maxTowers)
                {
                    var extra = towers.TowerCount - rule.maxTowers;
                    return $"{rule.displayName}: remove {extra} tower{(extra == 1 ? "" : "s")} (at most {rule.maxTowers})";
                }

                if (rule.requireWallUntouched && progression.GetEffectTotal(UpgradeEffectType.UnlockWall) <= 0f)
                {
                    return $"{rule.displayName}: build the Palisade first";
                }

                return string.Empty;
            }
        }

        // The line over the challenge buttons: what is picked, or how the run's challenge goes.
        public string ChallengeStatus
        {
            get
            {
                if (finished)
                {
                    return LastChallengeResult;
                }

                if (running)
                {
                    if (challengeRunIndex < 0)
                    {
                        return string.Empty;
                    }

                    var rule = Challenges[challengeRunIndex];
                    return rule.requireWallUntouched && WallWasHit() ? $"{rule.displayName}: failed, the wall was hit" : ChallengeRuleLine;
                }

                var block = ChallengeStartBlockReason;
                if (!string.IsNullOrEmpty(block))
                {
                    return block;
                }

                return SelectedChallenge >= 0 ? $"Challenge: {Challenges[SelectedChallenge].displayName}" : string.Empty;
            }
        }

        private string ChallengeKey(ChallengeRule rule) => level.id + "/" + rule.id;

        private static bool WallWasHit()
        {
            var wall = LevelWall.Active;
            return wall == null || !wall.IsBuilt || wall.CurrentHealth < wall.MaximumHealth - 0.01f;
        }

        private void ApplyChallengeLimits()
        {
            var index = SelectedChallenge;
            towers.MaxTotalTowers = index >= 0 ? Mathf.Max(0, Challenges[index].maxTowers) : 0;
        }

        private void ClearChallengeSelection()
        {
            ExitChallengeSetup();
            selectedChallenge = -1;
            challengeRunIndex = -1;
            LastChallengeResult = string.Empty;
            if (towers != null)
            {
                towers.MaxTotalTowers = 0;
            }

            ConfigureLevelWall();
        }

        // ---- Playtest log (user, 2026-11-26) ----
        // The player's own playthrough: tries per level and per challenge, and the state before the
        // first try of each, to go back to with everything bought before it kept. Bot runs and test
        // runs are not counted.

        private PlaytestLogStore playtestStore;
        private PlaytestLog playtestLog;
        private string playtestRunKey;
        private float playtestRunStartTime;

        // Goes up on every change, so the panel knows to redraw.
        public int PlaytestVersion { get; private set; }

        public PlaytestLog Playtest
        {
            get
            {
                if (playtestLog == null)
                {
                    playtestStore ??= new PlaytestLogStore();
                    playtestLog = playtestStore.Load();
                }

                return playtestLog;
            }
        }

        public string PlaytestCurrentStageKey => PlaytestListed ? PlaytestStageKey : string.Empty;

        private bool PlaytestRecording => !PlaytestLogStore.DisabledForTests && !DevBestBotRunning && !devAutoTestLoopEnabled && PlaytestListed;

        private bool PlaytestListed
        {
            get
            {
                foreach (var listed in ListedLevels)
                {
                    if (listed == level)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        private string PlaytestStageKey => SelectedChallenge >= 0 ? $"{level.id}/{Challenges[SelectedChallenge].id}" : level.id;

        private string PlaytestStageLabel
        {
            get
            {
                var number = 0;
                var listed = ListedLevels;
                for (var i = 0; i < listed.Count; i++)
                {
                    if (listed[i] == level)
                    {
                        number = i + 1;
                    }
                }

                return SelectedChallenge >= 0
                    ? $"Level {number} challenge: {Challenges[SelectedChallenge].displayName}"
                    : $"Level {number}: {level.displayName}";
            }
        }

        private void RecordPlaytestStart()
        {
            playtestRunKey = null;
            if (!PlaytestRecording)
            {
                return;
            }

            playtestRunKey = PlaytestStageKey;
            playtestRunStartTime = Time.time;
            Playtest.RecordStart(playtestRunKey, PlaytestStageLabel, SelectedChallenge >= 0, CapturePlaytestState);
            SavePlaytest();
        }

        private void RecordPlaytestFinish(bool won)
        {
            if (string.IsNullOrEmpty(playtestRunKey))
            {
                return;
            }

            Playtest.RecordFinish(playtestRunKey, won, enemiesKilled, RunWave != null ? RunWave.totalEnemyCount : 0, Time.time - playtestRunStartTime);
            playtestRunKey = null;
            SavePlaytest();
        }

        private void SavePlaytest()
        {
            playtestStore ??= new PlaytestLogStore();
            if (!PlaytestLogStore.DisabledForTests)
            {
                playtestStore.Save(Playtest);
            }

            PlaytestVersion++;
        }

        private PlaytestCheckpoint CapturePlaytestState()
        {
            playtestStore ??= new PlaytestLogStore();
            SaveLayout();
            var home = HomeProfile;
            var sigils = home.GetCurrency(CurrencyType.ChallengeToken);
            return new PlaytestCheckpoint
            {
                profileJson = JsonUtility.ToJson(home),
                challengeFiles = playtestStore.ReadChallengeFiles(),
                summary = $"{home.GetCurrency(CurrencyType.KillEssence)} KE  ·  {sigils} sigil{(sigils == 1 ? "" : "s")}  ·  " +
                          $"{home.purchasedUpgradeIds?.Count ?? 0} ranks bought"
            };
        }

        public bool CanChangePlaytest => !running && !DevBestBotRunning;

        public bool RestorePlaytestCheckpoint(string key)
        {
            var checkpoint = Playtest.FindCheckpoint(key);
            if (!CanChangePlaytest || checkpoint == null)
            {
                return false;
            }

            var current = CapturePlaytestState();
            Playtest.RewindTo(checkpoint, current, $"went back to: {checkpoint.label}");
            ApplyPlaytestState(checkpoint);
            SavePlaytest();
            return true;
        }

        // A new playthrough from nothing: a fresh profile and no challenge setups.
        public bool StartNewPlaythrough()
        {
            if (!CanChangePlaytest)
            {
                return false;
            }

            var current = CapturePlaytestState();
            Playtest.StartFresh(current);
            ApplyPlaytestState(new PlaytestCheckpoint
            {
                profileJson = JsonUtility.ToJson(ProfileStore.CreateDefaultProfile()),
                challengeFiles = new List<PlaytestFile>()
            });
            SavePlaytest();
            return true;
        }

        public bool UndoPlaytestReset()
        {
            if (!CanChangePlaytest || !Playtest.hasUndo)
            {
                return false;
            }

            var state = Playtest.TakeUndo();
            if (state == null)
            {
                return false;
            }

            ApplyPlaytestState(state);
            SavePlaytest();
            return true;
        }

        // Puts a saved state in place: the profile, the challenge setups and the level it was on.
        // The towers on the map now are not saved into it (SelectLevel would do that).
        private void ApplyPlaytestState(PlaytestCheckpoint state)
        {
            FlushPendingKillRewardSave();
            ClearChallengeSelection();
            playtestStore.WriteChallengeFiles(state.challengeFiles);
            var loaded = string.IsNullOrEmpty(state.profileJson) ? null : JsonUtility.FromJson<PlayerProfile>(state.profileJson);
            loaded ??= ProfileStore.CreateDefaultProfile();
            loaded.MigrateLevelIds();
            profile = loaded;
            progression = new ProgressionService(skillTree, profile);
            var target = FindLevel(profile.selectedLevelId) ?? FindLevel("level_01") ?? level;
            if (target != level)
            {
                enemies?.StopWave();
                towers?.RemoveAll();
                level = target;
                path = loadLevelMap != null ? loadLevelMap(level) : path;
                enemies?.SetLevelRoute(path);
                towers.Initialize(enemies, path, GetUnlockedTowers());
            }

            profile.selectedLevelId = level.id;
            profileStore.Save(profile);
            ResetToPlanning();

            // Back before a challenge: that challenge is picked again.
            var slash = state.isChallenge && state.key != null ? state.key.IndexOf('/') : -1;
            if (slash >= 0)
            {
                var challengeId = state.key.Substring(slash + 1);
                for (var i = 0; i < Challenges.Length; i++)
                {
                    if (Challenges[i].id == challengeId)
                    {
                        SelectChallenge(i);
                    }
                }
            }
        }

        private void ResolveChallengeRun(bool won)
        {
            if (challengeRunIndex < 0 || challengeRunIndex >= Challenges.Length)
            {
                LastChallengeResult = string.Empty;
                return;
            }

            var rule = Challenges[challengeRunIndex];
            if (!won)
            {
                LastChallengeResult = $"{rule.displayName}: lost";
                return;
            }

            if (rule.requireWallUntouched && WallWasHit())
            {
                LastChallengeResult = $"{rule.displayName}: failed, the wall was hit";
                return;
            }

            if (IsChallengeCompleted(challengeRunIndex))
            {
                LastChallengeResult = $"{rule.displayName}: won again (already paid)";
                return;
            }

            var home = HomeProfile;
            home.completedChallengeIds ??= new List<string>();
            home.completedChallengeIds.Add(ChallengeKey(rule));
            home.AddCurrency(rule.reward.currency, rule.reward.amount);
            (challengeHomeStore ?? profileStore).Save(home);
            LastChallengeResult = $"{rule.displayName}: COMPLETE, +{rule.reward.amount} Challenge Sigil{(rule.reward.amount == 1 ? "" : "s")}";
        }

        // ---- The Smart bot (user, 2026-11-18) ----

        // Goblin health on level 1 runs from 8 to 14: the share of a goblin one hit of `damage` is
        // worth, averaged over that range (a goblin that takes 2 hits is worth half a kill a hit).
        private static float SmartKillsPerHit(float damage)
        {
            var kills = 0f;
            var count = 0;
            for (var health = 8f; health <= 14.001f; health += 0.5f)
            {
                kills += 1f / Mathf.Max(1f, Mathf.Ceil(health / Mathf.Max(0.1f, damage)));
                count++;
            }

            return kills / Mathf.Max(1, count);
        }

        // Kills a second of the towers and of the spear, as the bot rates them.
        private static float SmartTowerKillRate(int towerCount, float damage, float interval)
        {
            return towerCount / Mathf.Max(0.05f, interval) * SmartKillsPerHit(damage);
        }

        private static float SmartSpearKillRate(float damage, float cooldown)
        {
            return 1f / Mathf.Max(0.05f, cooldown) * SmartKillsPerHit(damage);
        }

        // About how many more kills a run one more rank of this node brings.
        private float SmartNodeValue(SkillNodeDefinition node)
        {
            const float runSeconds = 30f;
            var slingers = GetTowerDefinition("slingers");
            var unlocked = progression.GetEffectTotal(UpgradeEffectType.UnlockTower, "slingers") > 0f;
            var towerCount = slingers != null && unlocked ? towers.GetPerTypeLimit(slingers) : 0;
            var damage = slingers != null ? slingers.damage : 0f;
            var interval = slingers != null ? slingers.fireInterval : 1f;
            var baseDamage = GetTowerBaseDamage("slingers");
            var baseRate = GetTowerBaseFireRate("slingers");
            var towerRate = SmartTowerKillRate(towerCount, damage, interval);
            var spearThrower = GetTowerDefinition("spear_thrower");
            var throwerUnlocked = progression.GetEffectTotal(UpgradeEffectType.UnlockTower, "spear_thrower") > 0f;
            var throwerCount = spearThrower != null && throwerUnlocked ? towers.GetPerTypeLimit(spearThrower) : 0;
            var throwerDamage = spearThrower != null ? spearThrower.damage : 0f;
            var throwerInterval = spearThrower != null ? spearThrower.fireInterval : 1f;
            var throwerBaseDamage = GetTowerBaseDamage("spear_thrower");
            var throwerBaseRate = GetTowerBaseFireRate("spear_thrower");
            var throwerThrowsPerSec = throwerCount > 0 ? throwerCount / Mathf.Max(0.05f, throwerInterval) : 0f;
            var throwerRate = throwerThrowsPerSec * (throwerDamage / 11f) * (1f + (spearThrower?.pierce ?? 0) * (spearThrower?.pierceDamageKeep ?? 0f));
            var cave = GetTowerDefinition("cave");
            var caveUnlocked = progression.GetEffectTotal(UpgradeEffectType.UnlockTower, "cave") > 0f;
            var caveCount = cave != null && caveUnlocked ? towers.GetPerTypeLimit(cave) : 0;
            var cavemen = cave != null ? cave.barracksCapacity : 0;
            var mammoth = GetTowerDefinition("mammoth");
            var mammothUnlocked = progression.GetEffectTotal(UpgradeEffectType.UnlockTower, "mammoth") > 0f;
            var mammothCount = mammoth != null && mammothUnlocked ? towers.GetPerTypeLimit(mammoth) : 0;
            var spearRate = SmartSpearKillRate(activeWeapon.Damage, activeWeapon.CooldownSeconds);
            var value = 0f;
            // A challenge's rules make some upgrades worth nothing (2026-11-19).
            var rule = InChallenge && SelectedChallenge >= 0 ? Challenges[SelectedChallenge] : default;
            foreach (var effect in node.effects ?? Array.Empty<UpgradeEffect>())
            {
                if (InChallenge &&
                    (effect.type == UpgradeEffectType.LevelEndKillEssenceFlat ||
                     (rule.maxTowers > 0 && effect.type == UpgradeEffectType.PerTypeTowerLimitFlat && towerCount >= rule.maxTowers) ||
                     (rule.disallowActiveWeapon && effect.type.ToString().StartsWith("ActiveWeapon")) ||
                     (rule.disableWall && (effect.type == UpgradeEffectType.WallHealthFlat || effect.type == UpgradeEffectType.UnlockWall))))
                {
                    continue;
                }

                switch (effect.type)
                {
                    case UpgradeEffectType.PerTypeTowerLimitFlat when effect.targetId == "slingers" && unlocked:
                        value += SmartTowerKillRate(1, damage, interval) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerDamagePercent when effect.targetId == "slingers":
                        value += (SmartTowerKillRate(towerCount, damage + baseDamage * effect.value / 100f, interval) - towerRate) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerFireRatePercent when effect.targetId == "slingers":
                    {
                        var rate = 1f / Mathf.Max(0.05f, interval) + baseRate * effect.value / 100f;
                        value += (SmartTowerKillRate(towerCount, damage, 1f / rate) - towerRate) * runSeconds;
                        break;
                    }
                    case UpgradeEffectType.TowerRangeFlat when effect.targetId == "slingers":
                        // A little more road in reach: about 6% more throws for 0.4 m.
                        value += towerRate * 0.15f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponDamagePercent:
                        var bruteBonus = level != null && level.id != "level_01" ? 0.25f * (effect.value / 100f) * spearRate * runSeconds : 0f;
                        value += (SmartSpearKillRate(activeWeapon.Damage + SpearDamage * effect.value / 100f, activeWeapon.CooldownSeconds) - spearRate) * runSeconds + bruteBonus;
                        break;
                    case UpgradeEffectType.ActiveWeaponCooldownPercent:
                        value += (SmartSpearKillRate(activeWeapon.Damage, Mathf.Max(0.1f, activeWeapon.CooldownSeconds - SpearCooldown * effect.value / 100f)) - spearRate) * runSeconds;
                        break;
                    case UpgradeEffectType.WallHealthFlat when progression.GetEffectTotal(UpgradeEffectType.UnlockWall) > 0f:
                        // About four goblins hit it at once: 5 health holds them about 1.25 s longer.
                        value += (towerRate + spearRate) * effect.value / 4f;
                        break;
                    case UpgradeEffectType.LevelEndKillEssenceFlat:
                        // Kill Essence later on: 10 kills each, worth half of that now.
                        value += effect.value * 5f;
                        break;
                    case UpgradeEffectType.TowerCrewFlat when effect.targetId == "slingers":
                        value += towerRate * runSeconds;
                        break;
                    case UpgradeEffectType.TowerStunChancePercent when effect.targetId == "slingers" && slingers != null:
                        value += towerRate * 0.25f * (effect.value / 100f) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerStunSecondsFlat when effect.targetId == "slingers" && slingers != null:
                        value += towerRate * 0.12f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.TowerRicochetBouncesFlat when effect.targetId == "slingers" && slingers != null:
                        value += towerRate * slingers.ricochetChance * slingers.ricochetDamageFraction * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.TowerRicochetChancePercent when effect.targetId == "slingers" && slingers != null:
                        value += towerRate * slingers.ricochetBounces * slingers.ricochetDamageFraction * (effect.value / 100f) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerShrapnelTargetsFlat when effect.targetId == "slingers" && slingers != null:
                        value += towerRate * slingers.shrapnelChance * slingers.shrapnelDamageFraction * 0.5f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.TowerShrapnelChancePercent when effect.targetId == "slingers" && slingers != null:
                        value += towerRate * slingers.shrapnelTargets * slingers.shrapnelDamageFraction * 0.6f * (effect.value / 100f) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerDamagePercent when effect.targetId == "spear_thrower" && throwerUnlocked:
                        value += throwerThrowsPerSec * (throwerBaseDamage * effect.value / 100f / 11f) * (1f + spearThrower.pierce * spearThrower.pierceDamageKeep) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerFireRatePercent when effect.targetId == "spear_thrower" && throwerUnlocked:
                    {
                        var oldRate = 1f / Mathf.Max(0.05f, throwerInterval);
                        var newRate = oldRate + throwerBaseRate * effect.value / 100f;
                        value += throwerRate * (newRate / oldRate - 1f) * runSeconds;
                        break;
                    }
                    case UpgradeEffectType.TowerRangeFlat when effect.targetId == "spear_thrower" && throwerUnlocked:
                        value += throwerRate * 0.12f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.TowerPierceFlat when effect.targetId == "spear_thrower" && throwerUnlocked:
                        value += throwerThrowsPerSec * (throwerDamage / 11f) * spearThrower.pierceDamageKeep * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.TowerPierceFalloffPercent when effect.targetId == "spear_thrower" && throwerUnlocked && effect.value < 0f:
                        value += throwerThrowsPerSec * (throwerDamage / 11f) * Mathf.Max(1, spearThrower.pierce) * (-effect.value / 100f) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerHeavyDamagePercent when effect.targetId == "spear_thrower" && throwerUnlocked:
                        value += throwerRate * 0.25f * (effect.value / 100f) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerPoisonDamagePerSecondFlat when effect.targetId == "spear_thrower" && throwerUnlocked:
                    case UpgradeEffectType.TowerPoisonSecondsFlat when effect.targetId == "spear_thrower" && throwerUnlocked:
                        value += throwerRate * 0.35f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.PerTypeTowerLimitFlat when effect.targetId == "cave" && caveUnlocked:
                        value += cavemen * 18f + 12f;
                        break;
                    case UpgradeEffectType.BarracksUnitCapacityFlat when effect.targetId == "cave" && caveUnlocked:
                        value += caveCount * 16f * effect.value;
                        break;
                    case UpgradeEffectType.BarracksUnitDamagePercent when effect.targetId == "cave" && caveUnlocked:
                        value += caveCount * cavemen * 0.18f * effect.value;
                        break;
                    case UpgradeEffectType.BarracksUnitHealthPercent when effect.targetId == "cave" && caveUnlocked:
                        value += caveCount * cavemen * 0.22f * effect.value;
                        break;
                    case UpgradeEffectType.BarracksUnitBlockFlat when effect.targetId == "cave" && caveUnlocked:
                        value += caveCount * cavemen * 3.5f * effect.value;
                        break;
                    case UpgradeEffectType.BarracksRespawnCooldownPercent when effect.targetId == "cave" && caveUnlocked:
                        value += caveCount * cavemen * 0.25f * effect.value;
                        break;
                    case UpgradeEffectType.TowerUnitDamageReductionPercent when effect.targetId == "cave" && caveUnlocked:
                        value += caveCount * cavemen * 0.3f * effect.value;
                        break;
                    case UpgradeEffectType.TowerUnitThornsPercent when effect.targetId == "cave" && caveUnlocked:
                        value += caveCount * cavemen * 0.15f * effect.value;
                        break;
                    case UpgradeEffectType.TowerChiefAuraPercent when effect.targetId == "cave" && caveUnlocked:
                        value += caveCount * cavemen * 0.15f * effect.value;
                        break;
                    case UpgradeEffectType.TowerChiefHealthPercent when effect.targetId == "cave" && caveUnlocked:
                        value += caveCount * 0.12f * effect.value;
                        break;
                    case UpgradeEffectType.TowerTorchBurnDamagePerSecondFlat when effect.targetId == "cave" && caveUnlocked:
                    case UpgradeEffectType.TowerTorchBurnSecondsFlat when effect.targetId == "cave" && caveUnlocked:
                        value += caveCount * cavemen * 2.5f * effect.value;
                        break;
                    case UpgradeEffectType.TowerDamagePercent when effect.targetId == "mammoth" && mammothUnlocked:
                        value += mammothCount * 1.4f * effect.value;
                        break;
                    case UpgradeEffectType.TowerHealthFlat when effect.targetId == "mammoth" && mammothUnlocked:
                    case UpgradeEffectType.TowerBeastArmorFlat when effect.targetId == "mammoth" && mammothUnlocked:
                        value += mammothCount * 1.6f * effect.value;
                        break;
                    case UpgradeEffectType.TowerFireRatePercent when effect.targetId == "mammoth" && mammothUnlocked:
                        value += mammothCount * 1.5f * effect.value;
                        break;
                    case UpgradeEffectType.TowerBeastCrowdPercent when effect.targetId == "mammoth" && mammothUnlocked:
                        value += mammothCount * 0.9f * effect.value;
                        break;
                    case UpgradeEffectType.TowerBeastRiderDamageFlat when effect.targetId == "mammoth" && mammothUnlocked:
                        value += mammothCount * 14f * effect.value;
                        break;
                    case UpgradeEffectType.TowerBeastRagePercent when effect.targetId == "mammoth" && mammothUnlocked:
                        value += mammothCount * 0.8f * effect.value;
                        break;
                    case UpgradeEffectType.TowerBeastRageThresholdPercent when effect.targetId == "mammoth" && mammothUnlocked:
                        value += mammothCount * 0.5f * effect.value;
                        break;
                    case UpgradeEffectType.TowerBeastSlamTargetsFlat when effect.targetId == "mammoth" && mammothUnlocked:
                        value += mammothCount * 2.5f * effect.value;
                        break;
                    case UpgradeEffectType.TowerBeastSlamRadiusFlat when effect.targetId == "mammoth" && mammothUnlocked:
                        value += mammothCount * 12f * effect.value;
                        break;
                    case UpgradeEffectType.ActiveWeaponSplashRadiusFlat:
                        value += spearRate * 0.25f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponSplashDamagePercent:
                        value += spearRate * 0.08f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponSplashTargetsFlat:
                        value += spearRate * 0.05f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponExtraSpearsFlat:
                        value += spearRate * Mathf.Max(0.07f, activeWeapon.SpearExtraSpearsChance) * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponExtraSpearsChancePercent:
                        value += spearRate * Mathf.Max(1, activeWeapon.SpearExtraSpears) * (effect.value / 100f) * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponCritChancePercent:
                        value += spearRate * (activeWeapon.SpearCritMultiplier - 1f + activeWeapon.SpearCritPierce) * (effect.value / 100f) * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponCritMultiplierFlat:
                        value += spearRate * activeWeapon.SpearCritChance * effect.value * runSeconds;
                        break;
                }
            }

            return value;
        }

        /// <summary>
        /// For tests (2026-11-23: level 2 with the Slingers alone): the only towers the bot may
        /// unlock, or null for any.
        /// </summary>
        public static string[] DevBestBotOnlyTowers { get; set; }

        /// <summary>
        /// For tests (2026-11-23: 5 Spear Throwers, 3 caves, 3 mammoths): more of a tower than the
        /// tree allows, by its id, or null.
        /// </summary>
        public static Dictionary<string, int> DevExtraTowerLimits { get; set; }

        private bool SmartCanEverBuy(SkillNodeDefinition node)
        {
            if (node == null || !AreUpgradePrerequisitesMet(node) ||
                progression.GetPurchasedRank(node.id) >= progression.GetMaxRank(node.id))
            {
                return false;
            }

            if (DevBestBotOnlyTowers != null && node.effects != null)
            {
                foreach (var effect in node.effects)
                {
                    if (effect.type == UpgradeEffectType.UnlockTower && System.Array.IndexOf(DevBestBotOnlyTowers, effect.targetId) < 0)
                    {
                        return false;
                    }
                }
            }

            // Saving up only makes sense in Kill Essence; sigils come from elsewhere, so a sigil
            // node counts only once there are enough of them.
            foreach (var cost in progression.GetCurrentCosts(node.id))
            {
                if (cost.currency != CurrencyType.KillEssence && profile.GetCurrency(cost.currency) < cost.amount)
                {
                    return false;
                }
            }

            return true;
        }

        // The next node to buy now, or null to save up for it.
        private SkillNodeDefinition PickSmartBotNode()
        {
            var nodes = progression.GetNodes();
            // The first tower, the wall, and then three Gatherers come first, saved up for. In a
            // challenge there is nothing to save up for and no income: no Gatherers.
            var challengeRule = InChallenge && SelectedChallenge >= 0 ? Challenges[SelectedChallenge] : default;
            foreach (var id in new[] { "slingers_unlock", "wall_unlock" })
            {
                if (id == "wall_unlock" && challengeRule.disableWall)
                {
                    continue;
                }

                var first = FindSmartNode(nodes, id);
                if (SmartCanEverBuy(first))
                {
                    return progression.CanPurchase(id) ? first : null;
                }
            }

            var gatherers = FindSmartNode(nodes, "essence_gatherers");
            if (!InChallenge && SmartCanEverBuy(gatherers) && progression.GetPurchasedRank(gatherers.id) < 3)
            {
                return progression.CanPurchase(gatherers.id) ? gatherers : null;
            }

            SkillNodeDefinition best = null;
            SkillNodeDefinition bestAffordable = null;
            var bestRatio = 0f;
            var bestAffordableRatio = 0f;
            foreach (var node in nodes)
            {
                if (!SmartCanEverBuy(node))
                {
                    continue;
                }

                var value = SmartNodeValue(node) * SmartJitter(node.id, progression.GetPurchasedRank(node.id));
                if (value <= 0f)
                {
                    continue;
                }

                var ratio = value / Mathf.Max(1f, GetBestBotWeightedUpgradeCost(node));
                if (ratio > bestRatio)
                {
                    bestRatio = ratio;
                    best = node;
                }

                if (progression.CanPurchase(node.id) && ratio > bestAffordableRatio)
                {
                    bestAffordableRatio = ratio;
                    bestAffordable = node;
                }
            }

            if (InChallenge)
            {
                return bestAffordable;
            }

            // Saves up for the best one, unless something affordable now is nearly as good.
            if (best != null && progression.CanPurchase(best.id))
            {
                return best;
            }

            return bestAffordable != null && bestAffordableRatio >= bestRatio * 0.7f ? bestAffordable : null;
        }

        private static SkillNodeDefinition FindSmartNode(SkillNodeDefinition[] nodes, string id)
        {
            foreach (var node in nodes)
            {
                if (node != null && node.id == id)
                {
                    return node;
                }
            }

            return null;
        }

        private int TryBuySmartBotUpgrades()
        {
            var bought = 0;
            for (var guard = 0; guard < 200; guard++)
            {
                var node = PickSmartBotNode();
                if (node == null || !progression.TryPurchase(node.id))
                {
                    break;
                }

                bought++;
                // Each purchase changes the numbers the next choice is rated on.
                towers.SetAvailableTowers(GetUnlockedTowers());
                ApplyProgressionStats();
                devBestBotPurchases.Add(new BestBotPurchaseRecord
                {
                    LevelId = level.id,
                    LevelName = level.displayName,
                    Attempt = devBestBotAttemptCount + 1,
                    DisplayName = node.displayName,
                    Rank = progression.GetPurchasedRank(node.id),
                    MaxRank = progression.GetMaxRank(node.id),
                    EffectSummary = FormatBestBotUpgradeEffects(node)
                });
            }

            if (bought > 0)
            {
                profileStore.Save(profile);
            }

            return bought;
        }

        // Where a tower covers the most road that counts: where the road turns (the horde piles up
        // there) and the stretch before the wall (it waits there). Towers may stand close together.
        private bool TryPlaceSmartBotTower(TowerDefinition definition)
        {
            if (path == null || path.TotalLength <= 0f)
            {
                return false;
            }

            const float step = 0.5f;
            var samples = Mathf.CeilToInt(path.TotalLength / step);
            var roadPoints = new Vector3[samples + 1];
            var roadWeights = new float[samples + 1];
            var wallDistance = LevelWall.Active != null && LevelWall.Active.IsBuilt
                ? path.TotalLength - level.wallDistanceFromEnd
                : path.TotalLength;
            for (var i = 0; i <= samples; i++)
            {
                var distance = Mathf.Min(path.TotalLength, i * step);
                roadPoints[i] = path.Sample(distance);
                var weight = 1f + 2f * GetPathTurnStrength(distance / path.TotalLength);
                if (distance <= wallDistance && distance > wallDistance - 6f)
                {
                    weight += 2f;
                }

                // Past the wall the goblins are already through.
                roadWeights[i] = distance > wallDistance + 0.5f ? 0f : weight;
            }

            var min = level.cameraMinBounds;
            var max = level.cameraMaxBounds;
            var range = Mathf.Max(1f, definition.range);
            var bestScore = 0f;
            var bestPosition = Vector3.zero;
            var found = false;
            for (var x = min.x; x <= max.x; x += 1f)
            {
                for (var z = min.y; z <= max.y; z += 1f)
                {
                    var candidate = new Vector3(x, 0f, z);
                    if (!towers.CanPlace(definition, candidate))
                    {
                        continue;
                    }

                    // The range is measured from the building, set back about 1.3 m from the road.
                    var center = candidate - towers.FacingRoad(candidate) * 1.3f;
                    var score = 0f;
                    for (var i = 0; i <= samples; i++)
                    {
                        if ((roadPoints[i] - center).sqrMagnitude <= range * range)
                        {
                            score += roadWeights[i];
                        }
                    }

                    score *= SmartJitter("spot", Mathf.RoundToInt(x) * 1000 + Mathf.RoundToInt(z));

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPosition = candidate;
                        found = true;
                    }
                }
            }

            return found && towers.TryPlace(definition, bestPosition);
        }

        private readonly struct BestBotSkillProfile
        {
            public readonly string Name;
            public readonly float TowerSpendTarget;
            public readonly float OtherSpendTarget;
            public readonly float ActiveWeaponEfficiency;
            public readonly float DecisionQuality;
            public readonly float PlacementQuality;
            public readonly int IncomePolicy;
            public readonly bool AllowBaseLives;
            public readonly bool ReceivesChallengeReward;
            public readonly bool Smart;

            public BestBotSkillProfile(
                string name,
                float towerSpendTarget,
                float otherSpendTarget,
                float activeWeaponEfficiency,
                float decisionQuality,
                float placementQuality,
                int incomePolicy,
                bool allowBaseLives,
                bool receivesChallengeReward,
                bool smart = false)
            {
                Smart = smart;
                Name = name;
                TowerSpendTarget = Mathf.Clamp01(towerSpendTarget);
                OtherSpendTarget = Mathf.Clamp(otherSpendTarget, 0f, 1f - TowerSpendTarget);
                ActiveWeaponEfficiency = Mathf.Clamp(activeWeaponEfficiency, 0.1f, 1f);
                DecisionQuality = Mathf.Clamp01(decisionQuality);
                PlacementQuality = Mathf.Clamp01(placementQuality);
                IncomePolicy = Mathf.Clamp(incomePolicy, 0, 2);
                AllowBaseLives = allowBaseLives;
                ReceivesChallengeReward = receivesChallengeReward;
            }
        }
    }
}
