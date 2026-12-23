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

    public sealed partial class GameSession : MonoBehaviour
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
        private const float DevAutoTestLoopDelay = 0.65f;
        private const float DevAutoPurchaseWindowSeconds = 3f;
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

        // The levels the menus show: the campaign levels (Level 1, Level 2, Level 3). The test
        // maps stay in the game for the tests, which select them by id, but are not listed.
        private static readonly string[] ListedLevelIds = { "level_01", "level_02", "level_03" };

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
            var available = new List<TowerDefinition>(towers.AvailableTowers ?? Array.Empty<TowerDefinition>());
            available.Sort((left, right) =>
            {
                var orderDiff = GetSmartBotTowerPlacementPriority(left).CompareTo(GetSmartBotTowerPlacementPriority(right));
                return orderDiff != 0 ? orderDiff : ScoreBestBotTowerDefinition(right).CompareTo(ScoreBestBotTowerDefinition(left));
            });
            foreach (var definition in available)
            {
                for (var count = towers.GetPerTypeLimit(definition); count > 0; count--)
                {
                    if (!TryPlaceSmartBotTower(definition))
                    {
                        break;
                    }
                }
            }

            ApplySmartBotTowerTargeting();
            SaveLayout();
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
            profile.purchaseLog?.Clear();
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
            progression.IsNodeAvailable = IsUpgradeNodeAvailable;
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

        public bool IsUpgradeNodeAvailable(SkillNodeDefinition node)
        {
            if (node == null)
            {
                return false;
            }

            if (node.minLevelIndex >= 2)
            {
                return (profile?.unlockedLevelIds != null && profile.unlockedLevelIds.Contains("level_02")) ||
                       (profile?.clearedLevelIds != null && profile.clearedLevelIds.Contains("level_01")) ||
                       (level != null && level.id != "level_01");
            }

            return true;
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
                RecordPurchaseLog(nodeId);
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

        public bool CanRefundUpgradeBranch(string nodeId)
        {
            return progression.CanRefundBranch(nodeId);
        }

        public bool TryRefundUpgrade(string nodeId) => TryRefundUpgrade(nodeId, false);

        public bool TryRefundUpgrade(string nodeId, bool deferReset)
        {
            var refundedIds = new List<string>();
            var refunded = progression.TryRefundLatestRank(nodeId, refundedIds);
            if (refunded)
            {
                FinishUpgradeRefund(refundedIds, deferReset);
            }

            return refunded;
        }

        public bool TryRefundUpgradeBranch(string nodeId, bool deferReset = false)
        {
            var refundedIds = new List<string>();
            var refunded = progression.TryRefundBranch(nodeId, refundedIds);
            if (refunded)
            {
                FinishUpgradeRefund(refundedIds, deferReset);
            }

            return refunded;
        }

        private void FinishUpgradeRefund(List<string> refundedIds, bool deferReset)
        {
            for (var i = 0; i < refundedIds.Count; i++)
            {
                RemoveLastPurchaseLog(refundedIds[i]);
            }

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

        private void RecordPurchaseLog(string nodeId)
        {
            if (profile == null || progression == null || string.IsNullOrEmpty(nodeId))
            {
                return;
            }

            var levelId = level != null && !string.IsNullOrEmpty(level.id) ? level.id : (profile.selectedLevelId ?? "level_01");
            var progress = profile.GetOrCreateLevelProgress(levelId);
            var tryNumber = progress.attempts + 1;
            SkillNodeDefinition node = null;
            if (skillTree?.nodes != null)
            {
                for (var i = 0; i < skillTree.nodes.Length; i++)
                {
                    if (skillTree.nodes[i] != null && skillTree.nodes[i].id == nodeId)
                    {
                        node = skillTree.nodes[i];
                        break;
                    }
                }
            }

            var rank = progression.GetPurchasedRank(nodeId);
            var maxRank = node != null ? Mathf.Max(1, node.maxRanks) : 1;
            var name = node != null ? node.displayName : nodeId;
            profile.purchaseLog ??= new List<string>();
            profile.purchaseLog.Add($"{levelId} try {tryNumber}: {name} [{nodeId}] {rank}/{maxRank}");
        }

        private void RemoveLastPurchaseLog(string nodeId)
        {
            if (profile?.purchaseLog == null || string.IsNullOrEmpty(nodeId))
            {
                return;
            }

            var marker = $"[{nodeId}]";
            for (var i = profile.purchaseLog.Count - 1; i >= 0; i--)
            {
                if (profile.purchaseLog[i] != null && profile.purchaseLog[i].Contains(marker))
                {
                    profile.purchaseLog.RemoveAt(i);
                    break;
                }
            }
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
            progression.IsNodeAvailable = IsUpgradeNodeAvailable;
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
                    if (lives <= 0 || ChallengeWallViolated)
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

                // A click on a built tower selects it, to change its targeting or rally point (user, 2026-11-18).
                if (state.PlaceTower && towers.GetTowerAt(state.PointerWorld) != null)
                {
                    towers.TrySelectNearest(state.PointerWorld);
                }
                else if (state.PlaceTower && towers.SelectedTower != null &&
                         towers.SelectedTower.CanSetRallyPoint &&
                         towers.SelectedTower.TrySetRallyPoint(state.PointerWorld))
                {
                    SaveLayout();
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
                if (towers.GetTowerAt(state.PointerWorld) != null)
                {
                    towers.TrySelectNearest(state.PointerWorld);
                }
                else if (towers.SelectedTower != null &&
                         towers.SelectedTower.CanSetRallyPoint &&
                         towers.SelectedTower.TrySetRallyPoint(state.PointerWorld))
                {
                    SaveLayout();
                }
                else
                {
                    towers.TrySelectNearest(state.PointerWorld);
                }

                return;
            }

            if (lives <= 0 || ChallengeWallViolated)
            {
                Finish(false);
            }
            else if (enemies.IsWaveComplete)
            {
                Finish(true);
            }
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
                   type == UpgradeEffectType.TowerArmorDamagePercent ||
                   type == UpgradeEffectType.TowerBeastArmorDamagePercent ||
                   type == UpgradeEffectType.TowerBeastMeleeDamagePercent ||
                   type == UpgradeEffectType.TowerBeastMaxActiveFlat ||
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
            LevelWall.BeginRunAll(enemies);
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

            var effectiveWon = ResolveChallengeRun(won);
            this.won = effectiveWon;
            var progress = profile.GetOrCreateLevelProgress(level.id);
            if (effectiveWon)
            {
                progress.bestLivesRemaining = Mathf.Max(progress.bestLivesRemaining, lives);
                progress.testSessionVictories++;
                if (progress.testSessionFirstVictoryAttempt <= 0)
                {
                    progress.testSessionFirstVictoryAttempt = progress.testSessionAttempts;
                    progress.testSessionFirstVictoryEquivalentAttempt = progress.testSessionEquivalentAttempts;
                }
            }

            var levelEndEssenceBonus = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.LevelEndKillEssenceFlat));
            if (levelEndEssenceBonus > 0 && !InChallenge)
            {
                profile.AddCurrency(CurrencyType.KillEssence, levelEndEssenceBonus * rewardTestMultiplier);
            }

            SaveLayout();
            CaptureLastRunCurrencyDeltas();
            killRewardSavePending = false;
            profileStore.Save(profile);
            RecordPlaytestFinish(effectiveWon);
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
            if (devBestBotRunning && enemy != null && (enemy.role == EnemyRole.Heavy || enemy.role == EnemyRole.Boss))
            {
                devBestBotAttemptHeavyKills++;
            }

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

            if (devBestBotRunning && enemy != null && (enemy.role == EnemyRole.Heavy || enemy.role == EnemyRole.Boss))
            {
                devBestBotAttemptHeavyEscaped++;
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
            if (LevelWall.ActiveAll.Count > 0 && progression != null)
            {
                // A challenge may take the wall away for its run (user, 2026-11-19).
                var challenge = SelectedChallenge;
                var wallOff = challenge >= 0 && Challenges[challenge].disableWall;
                LevelWall.ConfigureAll(!wallOff && progression.GetEffectTotal(UpgradeEffectType.UnlockWall) > 0f,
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
                    towerDefinition.beastBaseDamage = baseDamage;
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
                    towerDefinition.pierce += Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerPierceFlat, towerDefinition.id));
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
                    towerDefinition.heavyDamageMultiplier += progression.GetEffectTotal(UpgradeEffectType.TowerHeavyDamagePercent, towerDefinition.id) / 100f;
                    towerDefinition.armorDamageBonus = progression.GetEffectTotal(UpgradeEffectType.TowerArmorDamagePercent, towerDefinition.id) / 100f;
                    towerDefinition.poisonDamagePerSecond = progression.GetEffectTotal(UpgradeEffectType.TowerPoisonDamagePerSecondFlat, towerDefinition.id);
                    towerDefinition.poisonSeconds = progression.GetEffectTotal(UpgradeEffectType.TowerPoisonSecondsFlat, towerDefinition.id);
                    towerDefinition.poisonCloudTargets = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerPoisonCloudTargetsFlat, towerDefinition.id));
                    towerDefinition.poisonSlowFraction = Mathf.Clamp(progression.GetEffectTotal(UpgradeEffectType.TowerPoisonSlowPercent, towerDefinition.id), 0f, 80f) / 100f;
                    towerDefinition.poisonDamageReductionFraction = Mathf.Clamp(progression.GetEffectTotal(UpgradeEffectType.TowerPoisonDamageReductionPercent, towerDefinition.id), 0f, 80f) / 100f;
                    towerDefinition.beastArmor = progression.GetEffectTotal(UpgradeEffectType.TowerBeastArmorFlat, towerDefinition.id);
                    towerDefinition.beastArmorDamageBonus = progression.GetEffectTotal(UpgradeEffectType.TowerBeastArmorDamagePercent, towerDefinition.id) / 100f;
                    towerDefinition.beastMeleeDamageBonus = progression.GetEffectTotal(UpgradeEffectType.TowerBeastMeleeDamagePercent, towerDefinition.id) / 100f;
                    towerDefinition.beastMaxActive = 1 + Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerBeastMaxActiveFlat, towerDefinition.id));
                    towerDefinition.beastExtraHealth = towerDefinition.behavior == TowerBehavior.Charge
                        ? progression.GetEffectTotal(UpgradeEffectType.TowerHealthFlat, towerDefinition.id)
                        : 0f;
                    towerDefinition.beastCrowdResistance = Mathf.Clamp(progression.GetEffectTotal(UpgradeEffectType.TowerBeastCrowdPercent, towerDefinition.id), 0f, 90f) / 100f;
                    towerDefinition.riderCount = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerBeastRidersFlat, towerDefinition.id));
                    towerDefinition.slamTargets = Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.TowerBeastSlamTargetsFlat, towerDefinition.id));
                    towerDefinition.slamRadius = progression.GetEffectTotal(UpgradeEffectType.TowerBeastSlamRadiusFlat, towerDefinition.id);
                    towerDefinition.slamStunSeconds = progression.GetEffectTotal(UpgradeEffectType.TowerBeastSlamStunSecondsFlat, towerDefinition.id);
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
                if (IsTowerForbiddenByChallenge(tower.id))
                {
                    continue;
                }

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
            private readonly int pierce;
            private readonly float heavyDamageMultiplier;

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
                pierce = tower.pierce;
                heavyDamageMultiplier = tower.heavyDamageMultiplier;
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
                tower.pierce = pierce;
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
                tower.heavyDamageMultiplier = heavyDamageMultiplier;
                tower.armorDamageBonus = 0f;
                tower.poisonDamagePerSecond = 0f;
                tower.poisonSeconds = 0f;
                tower.poisonCloudTargets = 0;
                tower.poisonSlowFraction = 0f;
                tower.poisonDamageReductionFraction = 0f;
                tower.beastArmor = 0f;
                tower.beastArmorDamageBonus = 0f;
                tower.beastMeleeDamageBonus = 0f;
                tower.beastMaxActive = 1;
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

            var previousMap = ActiveMapLevel;
            var next = selectedChallenge == index ? -1 : index;
            SaveLayout();
            ExitChallengeSetup();
            selectedChallenge = next;
            if (next >= 0)
            {
                EnterChallengeSetup(Challenges[next]);
            }

            if (ActiveMapLevel != previousMap)
            {
                ReloadActiveMap();
            }

            ApplyChallengeLimits();
            ResetToPlanning();
        }

        private LevelDefinition ActiveMapLevel
        {
            get
            {
                var index = SelectedChallenge;
                return index >= 0 && Challenges[index].mapOverride != null ? Challenges[index].mapOverride : level;
            }
        }

        private void ReloadActiveMap()
        {
            var mapLevel = ActiveMapLevel;
            if (loadLevelMap == null || mapLevel == null)
            {
                return;
            }

            enemies?.StopWave();
            towers?.RemoveAll();
            path = loadLevelMap(mapLevel);
            enemies?.SetLevelRoute(path);
            towers.Initialize(enemies, path, GetUnlockedTowers());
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
            profileStore = new ProfileStore(devBestBotRunning ? $"best_bot_challenge_{level.id}_{rule.id}.json" : $"challenge_budget_{level.id}_{rule.id}.json");
            var setup = devBestBotRunning ? new PlayerProfile() : profileStore.LoadOrCreate();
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
            progression.IsNodeAvailable = IsUpgradeNodeAvailable;
            progression.IsNodeBlocked = node => ChallengeForbids(rule, node);
            progression.IsNodeRefundBlocked = node =>
                (rule.maxActiveWeaponTree && IsActiveWeaponNode(node)) ||
                (rule.maxWallTree && IsWallNode(node));
            if ((rule.maxActiveWeaponTree || rule.maxWallTree) && skillTree?.nodes != null)
            {
                foreach (var node in skillTree.nodes)
                {
                    var shouldMax = (rule.maxActiveWeaponTree && IsActiveWeaponNode(node)) ||
                                    (rule.maxWallTree && IsWallNode(node));
                    if (node == null || node.startsUnlocked || !shouldMax || ChallengeForbids(rule, node))
                    {
                        continue;
                    }

                    var ranks = Mathf.Max(1, node.maxRanks);
                    for (var i = 0; i < ranks; i++)
                    {
                        setup.purchasedUpgradeIds.Add(node.id);
                    }
                }
            }

            foreach (var id in plan)
            {
                progression.TryPurchase(id);
            }

            profileStore.Save(profile);
            towers.SetAvailableTowers(GetUnlockedTowers());
            ApplyProgressionStats();
        }

        private static bool IsActiveWeaponNode(SkillNodeDefinition node)
        {
            if (node?.effects == null)
            {
                return false;
            }

            foreach (var effect in node.effects)
            {
                if (effect.type.ToString().StartsWith("ActiveWeapon"))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsWallNode(SkillNodeDefinition node)
        {
            if (node?.effects == null)
            {
                return false;
            }

            foreach (var effect in node.effects)
            {
                if (effect.type == UpgradeEffectType.UnlockWall || effect.type == UpgradeEffectType.WallHealthFlat)
                {
                    return true;
                }
            }

            return false;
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

                if (rule.maxCaves > 0 && effect.type == UpgradeEffectType.PerTypeTowerLimitFlat && effect.targetId == "cave")
                {
                    var definition = GetTowerDefinition("cave");
                    var limit = (definition != null ? definition.perTypeLimit : 0) +
                                Mathf.RoundToInt(progression.GetEffectTotal(UpgradeEffectType.PerTypeTowerLimitFlat, "cave"));
                    if (limit >= rule.maxCaves)
                    {
                        return true;
                    }
                }

                if (rule.disallowActiveWeapon && IsActiveWeaponNode(node))
                {
                    return true;
                }

                if (rule.disallowAutoThrow && effect.type == UpgradeEffectType.ActiveWeaponAutoFireUnlock)
                {
                    return true;
                }

                if (rule.disableWall && IsWallNode(node))
                {
                    return true;
                }

                if (IsTowerForbiddenByRule(rule, effect.targetId))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsTowerForbiddenByChallenge(string towerId)
        {
            var index = SelectedChallenge;
            return InChallenge && index >= 0 && index < Challenges.Length &&
                   IsTowerForbiddenByRule(Challenges[index], towerId);
        }

        private static bool IsTowerForbiddenByRule(ChallengeRule rule, string towerId)
        {
            if (string.IsNullOrEmpty(towerId) || rule.forbiddenTowerIds == null || rule.forbiddenTowerIds.Length == 0)
            {
                return false;
            }

            for (var i = 0; i < rule.forbiddenTowerIds.Length; i++)
            {
                if (string.Equals(rule.forbiddenTowerIds[i], towerId, StringComparison.OrdinalIgnoreCase))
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
                if (rule.useDescriptionAsRuleLine && !string.IsNullOrEmpty(rule.description))
                {
                    return $"CHALLENGE {rule.displayName.ToUpperInvariant()}: {rule.description}";
                }

                var rules = new List<string>();
                if (rule.forbiddenTowerIds != null && rule.forbiddenTowerIds.Length > 0)
                {
                    for (var i = 0; i < rule.forbiddenTowerIds.Length; i++)
                    {
                        var forbiddenId = rule.forbiddenTowerIds[i];
                        var def = GetTowerDefinition(forbiddenId);
                        var name = def != null && !string.IsNullOrEmpty(def.displayName) ? def.displayName : forbiddenId;
                        rules.Add($"no {name}");
                    }
                }

                if (rule.maxTowers > 0)
                {
                    rules.Add($"at most {rule.maxTowers} towers");
                }

                if (rule.maxCaves > 0)
                {
                    rules.Add($"at most {rule.maxCaves} cave{(rule.maxCaves == 1 ? "" : "s")}");
                }

                if (rule.disallowActiveWeapon)
                {
                    rules.Add("no spear (its upgrades are locked)");
                }

                if (rule.disallowAutoThrow)
                {
                    rules.Add("no Auto Throw");
                }

                if (rule.minActiveDamageShare > 0f)
                {
                    rules.Add($"at least {rule.minActiveDamageShare * 100f:0}% spear damage");
                }

                if (rule.wave != null)
                {
                    rules.Add(FormatChallengeWaveSummary(rule.wave));
                }

                if (rule.requireWallUntouched)
                {
                    rules.Add("wall required, any hit loses");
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
                budget.Add(amount.currency switch
                {
                    CurrencyType.ChallengeToken => $"{amount.amount} Challenge Sigil{(amount.amount == 1 ? "" : "s")}",
                    CurrencyType.VictorySigil => $"{amount.amount} Victory Sigil{(amount.amount == 1 ? "" : "s")}",
                    _ => $"{amount.amount} Kill Essence"
                });
            }

            return $"{rule.difficulty?.ToUpperInvariant()}: {rule.displayName}\n{(InChallenge && SelectedChallenge == index ? ChallengeRuleLine : rule.description)}\n" +
                   $"Budget: {string.Join(", ", budget)}. Spend it in UPGRADES on a fresh tree; nothing is earned here.\n" +
                   (IsChallengeCompleted(index) ? $"Reward: {reward} (already won)" : $"Reward: {reward}");
        }

        public WaveDefinition ActiveWave => RunWave;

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

                if (rule.maxCaves > 0)
                {
                    var caveDef = GetTowerDefinition("cave");
                    var caveCount = caveDef != null ? towers.CountOf(caveDef) : 0;
                    if (caveCount > rule.maxCaves)
                    {
                        var extra = caveCount - rule.maxCaves;
                        return $"{rule.displayName}: remove {extra} cave{(extra == 1 ? "" : "s")} (at most {rule.maxCaves})";
                    }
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
                    if (rule.requireWallUntouched && WallWasHit())
                    {
                        return $"{rule.displayName}: failed, the wall was hit";
                    }

                    if (rule.minActiveDamageShare > 0f)
                    {
                        return $"{ChallengeRuleLine} | Spear: {ActiveWeaponDamageShare * 100f:0}% / {rule.minActiveDamageShare * 100f:0}%";
                    }

                    return ChallengeRuleLine;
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

        private bool ChallengeWallViolated =>
            challengeRunIndex >= 0 && challengeRunIndex < Challenges.Length &&
            Challenges[challengeRunIndex].requireWallUntouched && WallWasHit();

        private float ActiveWeaponDamageShare
        {
            get
            {
                var active = activeWeapon != null ? activeWeapon.TotalDamageDealt : 0f;
                var towerTotal = towers != null ? towers.TotalDamageDealt : 0f;
                var total = active + towerTotal;
                return total <= 0f ? 0f : active / total;
            }
        }

        private static string FormatChallengeWaveSummary(WaveDefinition wave)
        {
            var goblins = 0;
            var brutes = 0;
            var shamans = 0;
            if (wave.entries != null)
            {
                foreach (var entry in wave.entries)
                {
                    if (entry.enemy != null && entry.enemy.healsEnemies)
                    {
                        shamans += entry.count;
                    }
                    else if (entry.enemy != null && entry.enemy.role == EnemyRole.Heavy)
                    {
                        brutes += entry.count;
                    }
                    else
                    {
                        goblins += entry.count;
                    }
                }
            }

            var parts = new List<string>();
            if (goblins > 0 || (brutes == 0 && shamans == 0))
            {
                parts.Add($"{(goblins > 0 ? goblins : wave.totalEnemyCount)} goblins");
            }
            if (brutes > 0)
            {
                parts.Add($"{brutes} brutes");
            }
            if (shamans > 0)
            {
                parts.Add($"{shamans} shamans");
            }

            var counts = string.Join(" + ", parts);
            return wave.continuousSpawnRate > 0f
                ? $"{counts}, {wave.continuousSpawnRate:0.#} a second"
                : counts;
        }

        private static bool WallWasHit()
        {
            return LevelWall.AnyWallHit();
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
            progression.IsNodeAvailable = IsUpgradeNodeAvailable;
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

        private bool ResolveChallengeRun(bool won)
        {
            if (challengeRunIndex < 0 || challengeRunIndex >= Challenges.Length)
            {
                LastChallengeResult = string.Empty;
                return won;
            }

            var rule = Challenges[challengeRunIndex];
            if (!won)
            {
                LastChallengeResult = rule.requireWallUntouched && WallWasHit()
                    ? $"{rule.displayName}: failed, the wall was hit"
                    : $"{rule.displayName}: lost";
                return false;
            }

            if (rule.requireWallUntouched && WallWasHit())
            {
                LastChallengeResult = $"{rule.displayName}: failed, the wall was hit";
                return false;
            }

            if (rule.minActiveDamageShare > 0f && ActiveWeaponDamageShare < rule.minActiveDamageShare - 0.0001f)
            {
                LastChallengeResult = $"{rule.displayName}: failed, spear dealt {ActiveWeaponDamageShare * 100f:0}% (need {rule.minActiveDamageShare * 100f:0}%+)";
                return false;
            }

            if (IsChallengeCompleted(challengeRunIndex))
            {
                LastChallengeResult = $"{rule.displayName}: won again (already paid)";
                return true;
            }

            var home = HomeProfile;
            home.completedChallengeIds ??= new List<string>();
            home.completedChallengeIds.Add(ChallengeKey(rule));
            home.AddCurrency(rule.reward.currency, rule.reward.amount);
            (challengeHomeStore ?? profileStore).Save(home);
            LastChallengeResult = $"{rule.displayName}: COMPLETE, +{rule.reward.amount} Challenge Sigil{(rule.reward.amount == 1 ? "" : "s")}";
            return true;
        }

        // ---- The Smart bot (user, 2026-11-18) ----

        private void GetSmartLevelEnemyProfile(out float minHealth, out float maxHealth, out float heavyShare)
        {
            minHealth = 8f;
            maxHealth = 14f;
            heavyShare = 0f;
            var wave = level != null ? level.wave : null;
            if (wave == null)
            {
                return;
            }

            if (wave.runnerHealthMin > 0f && wave.runnerHealthMax >= wave.runnerHealthMin)
            {
                minHealth = wave.runnerHealthMin;
                maxHealth = wave.runnerHealthMax;
            }

            if (wave.entries == null || wave.entries.Length == 0)
            {
                return;
            }

            var totalCount = 0;
            var heavyCount = 0;
            var regularMin = float.MaxValue;
            var regularMax = 0f;
            for (var i = 0; i < wave.entries.Length; i++)
            {
                var entry = wave.entries[i];
                if (entry.enemy == null || entry.count <= 0)
                {
                    continue;
                }

                totalCount += entry.count;
                if (entry.enemy.role == EnemyRole.Heavy || entry.enemy.role == EnemyRole.Boss)
                {
                    heavyCount += entry.count;
                }
                else if (entry.enemy.maxHealth > 0f)
                {
                    regularMin = Mathf.Min(regularMin, entry.enemy.maxHealth);
                    regularMax = Mathf.Max(regularMax, entry.enemy.maxHealth);
                }
            }

            if (wave.runnerHealthMin <= 0f && regularMax > 0f)
            {
                minHealth = regularMin;
                maxHealth = regularMax;
            }

            if (totalCount > 0)
            {
                heavyShare = heavyCount / (float)totalCount;
            }
        }

        // The share of a regular enemy one hit of `damage` is worth, averaged over the level's
        // runner health range (a goblin that takes 2 hits is worth half a kill a hit).
        private static float SmartKillsPerHit(float damage, float minHealth = 8f, float maxHealth = 14f)
        {
            var clampedMin = Mathf.Max(1f, minHealth);
            var clampedMax = Mathf.Max(clampedMin, maxHealth);
            var span = clampedMax - clampedMin;
            var step = span <= 0.01f ? 1f : Mathf.Max(0.5f, span / 12f);
            var kills = 0f;
            var count = 0;
            for (var health = clampedMin; health <= clampedMax + 0.001f; health += step)
            {
                kills += 1f / Mathf.Max(1f, Mathf.Ceil(health / Mathf.Max(0.1f, damage)));
                count++;
            }

            return kills / Mathf.Max(1, count);
        }

        // Kills a second of the towers and of the spear, as the bot rates them.
        private static float SmartTowerKillRate(int towerCount, float damage, float interval, float minHealth = 8f, float maxHealth = 14f)
        {
            return towerCount / Mathf.Max(0.05f, interval) * SmartKillsPerHit(damage, minHealth, maxHealth);
        }

        private static float SmartSpearKillRate(float damage, float cooldown, float minHealth = 8f, float maxHealth = 14f)
        {
            return 1f / Mathf.Max(0.05f, cooldown) * SmartKillsPerHit(damage, minHealth, maxHealth);
        }

        private void GetSmartWaveTotals(out int totalEnemies, out int totalHeavies)
        {
            totalEnemies = 0;
            totalHeavies = 0;
            var wave = level != null ? level.wave : null;
            if (wave == null)
            {
                return;
            }

            if (wave.entries != null && wave.entries.Length > 0)
            {
                for (var i = 0; i < wave.entries.Length; i++)
                {
                    var entry = wave.entries[i];
                    if (entry.enemy == null || entry.count <= 0)
                    {
                        continue;
                    }

                    totalEnemies += entry.count;
                    if (entry.enemy.role == EnemyRole.Heavy || entry.enemy.role == EnemyRole.Boss)
                    {
                        totalHeavies += entry.count;
                    }
                }
            }

            if (totalEnemies <= 0)
            {
                totalEnemies = Mathf.Max(0, wave.totalEnemyCount);
            }
        }

        private BestBotAttemptRecord GetLastSmartAttemptForCurrentLevel()
        {
            if (level == null || devBestBotAttempts == null || devBestBotAttempts.Count == 0)
            {
                return null;
            }

            for (var i = devBestBotAttempts.Count - 1; i >= 0; i--)
            {
                var attempt = devBestBotAttempts[i];
                if (attempt != null && attempt.LevelId == level.id)
                {
                    return attempt;
                }
            }

            return null;
        }

        private float GetSmartRunSeconds(BestBotAttemptRecord lastAttempt)
        {
            if (lastAttempt != null && lastAttempt.GameSeconds > 15f)
            {
                return Mathf.Clamp(lastAttempt.GameSeconds, 30f, 110f);
            }

            var wave = level != null ? level.wave : null;
            if (wave != null)
            {
                GetSmartWaveTotals(out var totalEnemies, out _);
                if (wave.continuousSpawnRate > 0.01f && totalEnemies > 0)
                {
                    return Mathf.Clamp(totalEnemies / wave.continuousSpawnRate + 15f, 30f, 110f);
                }
            }

            return 35f;
        }

        private bool IsSmartNearWin(BestBotAttemptRecord lastAttempt)
        {
            if (lastAttempt == null || lastAttempt.Won || lastAttempt.TotalWaveEnemies <= 0)
            {
                return false;
            }

            var killRatio = lastAttempt.Kills / (float)lastAttempt.TotalWaveEnemies;
            return killRatio >= 0.88f;
        }

        private void GetSmartLossAdaptation(
            BestBotAttemptRecord lastAttempt,
            out float heavyBoost,
            out float swarmBoost,
            out float holdBoost)
        {
            heavyBoost = 1f;
            swarmBoost = 1f;
            holdBoost = 1f;
            if (lastAttempt == null || lastAttempt.Won || lastAttempt.TotalWaveEnemies <= 0)
            {
                return;
            }

            var overallKillRatio = lastAttempt.Kills / (float)lastAttempt.TotalWaveEnemies;
            if (lastAttempt.TotalWaveHeavies > 0)
            {
                var heavyKillRatio = lastAttempt.HeavyKills / (float)lastAttempt.TotalWaveHeavies;
                if (lastAttempt.HeavyEscaped > 0 || heavyKillRatio + 0.15f < overallKillRatio)
                {
                    heavyBoost = 1.35f;
                }
                else if (overallKillRatio < 0.85f)
                {
                    swarmBoost = 1.25f;
                }
            }
            else if (overallKillRatio < 0.90f)
            {
                swarmBoost = 1.20f;
            }

            if (lastAttempt.WallBroken && lastAttempt.GameSeconds > 10f && lastAttempt.WallBreakSeconds < lastAttempt.GameSeconds * 0.72f)
            {
                holdBoost = 1.40f;
            }
        }

        private string GetSmartFocusArchetype()
        {
            if (!string.IsNullOrEmpty(devBestBotBuildOverride) && devBestBotBuildOverride != "auto")
            {
                devBestBotSmartFocusArchetype = devBestBotBuildOverride;
                return devBestBotSmartFocusArchetype;
            }

            // Existing unlocked Level 2+ tower always defines the focused build.
            if (progression.GetEffectTotal(UpgradeEffectType.UnlockTower, "spear_thrower") > 0f)
            {
                devBestBotSmartFocusArchetype = "spear_thrower";
                return devBestBotSmartFocusArchetype;
            }

            if (progression.GetEffectTotal(UpgradeEffectType.UnlockTower, "cave") > 0f)
            {
                devBestBotSmartFocusArchetype = "cave";
                return devBestBotSmartFocusArchetype;
            }

            if (progression.GetEffectTotal(UpgradeEffectType.UnlockTower, "mammoth") > 0f)
            {
                devBestBotSmartFocusArchetype = "mammoth";
                return devBestBotSmartFocusArchetype;
            }

            if (!string.IsNullOrEmpty(devBestBotSmartFocusArchetype))
            {
                return devBestBotSmartFocusArchetype;
            }

            if (level != null && level.id == "level_01")
            {
                return "slingers";
            }

            if (DevBestBotOnlyTowers != null)
            {
                foreach (var allowed in DevBestBotOnlyTowers)
                {
                    if (allowed == "spear_thrower" || allowed == "cave" || allowed == "mammoth")
                    {
                        devBestBotSmartFocusArchetype = allowed;
                        return devBestBotSmartFocusArchetype;
                    }
                }

                return "slingers";
            }

            if (profile.GetCurrency(CurrencyType.VictorySigil) > 0)
            {
                GetSmartLevelEnemyProfile(out _, out _, out var heavyShare);
                devBestBotSmartFocusArchetype = heavyShare > 0.05f ? "spear_thrower" : "mammoth";
                return devBestBotSmartFocusArchetype;
            }

            return "slingers";
        }

        private float GetSmartArchetypeMultiplier(SkillNodeDefinition node, string focus)
        {
            if (node == null || string.IsNullOrEmpty(focus))
            {
                return 1f;
            }

            var hasExplicitOverride = !string.IsNullOrEmpty(devBestBotBuildOverride) && devBestBotBuildOverride != "auto";
            if (!hasExplicitOverride && level != null && level.id == "level_01")
            {
                return 1f;
            }

            var id = node.id ?? string.Empty;
            var isFocused = false;
            var isOffFocus = false;

            if (focus == "active")
            {
                isFocused = id.StartsWith("rock_") || id.StartsWith("spear_heavy") || id.StartsWith("spear_volley") || id.StartsWith("spear_precise") || id == "spear_auto";
                isOffFocus = id.StartsWith("cave_") || id.StartsWith("mammoth_") || (id.StartsWith("spear_") && !isFocused);
            }
            else if (focus == "spear_thrower")
            {
                isFocused = id.StartsWith("spear_") && !id.StartsWith("spear_auto") && !id.StartsWith("spear_heavy") && !id.StartsWith("spear_volley") && !id.StartsWith("spear_precise");
                isOffFocus = id.StartsWith("cave_") || id.StartsWith("mammoth_");
            }
            else if (focus == "cave")
            {
                isFocused = id.StartsWith("cave_");
                isOffFocus = id.StartsWith("mammoth_") || (id.StartsWith("spear_") && !id.StartsWith("spear_heavy") && !id.StartsWith("spear_volley") && !id.StartsWith("spear_precise") && !id.StartsWith("spear_auto"));
            }
            else if (focus == "mammoth")
            {
                isFocused = id.StartsWith("mammoth_");
                isOffFocus = id.StartsWith("cave_") || (id.StartsWith("spear_") && !id.StartsWith("spear_heavy") && !id.StartsWith("spear_volley") && !id.StartsWith("spear_precise") && !id.StartsWith("spear_auto"));
            }
            else
            {
                isFocused = id.StartsWith("slingers_") || id.StartsWith("spear_heavy") || id.StartsWith("spear_volley") || id.StartsWith("spear_precise") || id.StartsWith("rock_");
            }

            // Synergistic Challenge Sigil pairs per archetype get an extra pull so the bot does not scatter sigils.
            var isSigilSynergy = focus switch
            {
                "active" => id == "spear_heavy" || id == "spear_volley" || id == "spear_precise" || id == "spear_auto",
                "spear_thrower" => id == "spear_big_game" || id == "spear_pierce" || id == "spear_poison" || id == "spear_crew",
                "cave" => id == "cave_shields" || id == "cave_torches" || id == "cave_chief",
                "mammoth" => id == "mammoth_slam" || id == "mammoth_riders" || id == "mammoth_armor",
                _ => id == "slingers_stun" || id == "spear_heavy" || id == "slingers_shrapnel" || id == "slingers_ricochet"
            };

            if (isSigilSynergy)
            {
                return hasExplicitOverride ? 2.10f : 1.55f;
            }

            if (isFocused)
            {
                return hasExplicitOverride ? 1.75f : 1.32f;
            }

            if (isOffFocus)
            {
                return hasExplicitOverride ? 0.45f : 0.72f;
            }

            return 1f;
        }

        // About how many more kills a run one more rank of this node brings.
        private float SmartNodeValue(SkillNodeDefinition node)
        {
            var lastAttempt = GetLastSmartAttemptForCurrentLevel();
            var runSeconds = GetSmartRunSeconds(lastAttempt);
            GetSmartLossAdaptation(lastAttempt, out var heavyBoost, out var swarmBoost, out var holdBoost);
            GetSmartLevelEnemyProfile(out var minEnemyHealth, out var maxEnemyHealth, out var heavyShare);
            var avgEnemyHealth = Mathf.Max(1f, (minEnemyHealth + maxEnemyHealth) * 0.5f);
            var hasHeavies = heavyShare > 0f || (level != null && level.id != "level_01");
            var slingers = GetTowerDefinition("slingers");
            var unlocked = progression.GetEffectTotal(UpgradeEffectType.UnlockTower, "slingers") > 0f;
            var towerCount = slingers != null && unlocked ? towers.GetPerTypeLimit(slingers) : 0;
            var damage = slingers != null ? slingers.damage : 0f;
            var interval = slingers != null ? slingers.fireInterval : 1f;
            var baseDamage = GetTowerBaseDamage("slingers");
            var baseRate = GetTowerBaseFireRate("slingers");
            var towerRate = SmartTowerKillRate(towerCount, damage, interval, minEnemyHealth, maxEnemyHealth);
            var spearThrower = GetTowerDefinition("spear_thrower");
            var throwerUnlocked = progression.GetEffectTotal(UpgradeEffectType.UnlockTower, "spear_thrower") > 0f;
            var throwerCount = spearThrower != null && throwerUnlocked ? towers.GetPerTypeLimit(spearThrower) : 0;
            var throwerDamage = spearThrower != null ? spearThrower.damage : 0f;
            var throwerInterval = spearThrower != null ? spearThrower.fireInterval : 1f;
            var throwerBaseDamage = GetTowerBaseDamage("spear_thrower");
            var throwerBaseRate = GetTowerBaseFireRate("spear_thrower");
            var throwerThrowsPerSec = throwerCount > 0 ? throwerCount / Mathf.Max(0.05f, throwerInterval) : 0f;
            var throwerRate = throwerThrowsPerSec * (throwerDamage / avgEnemyHealth) * (1f + (spearThrower?.pierce ?? 0) * (spearThrower?.pierceDamageKeep ?? 0f));
            var cave = GetTowerDefinition("cave");
            var caveUnlocked = progression.GetEffectTotal(UpgradeEffectType.UnlockTower, "cave") > 0f;
            var caveCount = cave != null && caveUnlocked ? towers.GetPerTypeLimit(cave) : 0;
            var cavemen = cave != null ? cave.barracksCapacity : 0;
            var mammoth = GetTowerDefinition("mammoth");
            var mammothUnlocked = progression.GetEffectTotal(UpgradeEffectType.UnlockTower, "mammoth") > 0f;
            var mammothCount = mammoth != null && mammothUnlocked ? towers.GetPerTypeLimit(mammoth) : 0;
            var spearRate = SmartSpearKillRate(activeWeapon.Damage, activeWeapon.CooldownSeconds, minEnemyHealth, maxEnemyHealth);
            var value = 0f;
            // A challenge's rules make some upgrades worth nothing (2026-11-19).
            var rule = InChallenge && SelectedChallenge >= 0 ? Challenges[SelectedChallenge] : default;
            foreach (var effect in node.effects ?? Array.Empty<UpgradeEffect>())
            {
                if (InChallenge &&
                    (effect.type == UpgradeEffectType.LevelEndKillEssenceFlat ||
                     (rule.maxTowers > 0 && effect.type == UpgradeEffectType.PerTypeTowerLimitFlat && towerCount >= rule.maxTowers) ||
                     (rule.disallowActiveWeapon && effect.type.ToString().StartsWith("ActiveWeapon")) ||
                     (rule.disallowAutoThrow && effect.type == UpgradeEffectType.ActiveWeaponAutoFireUnlock) ||
                     IsTowerForbiddenByRule(rule, effect.targetId) ||
                     (rule.disableWall && (effect.type == UpgradeEffectType.WallHealthFlat || effect.type == UpgradeEffectType.UnlockWall))))
                {
                    continue;
                }

                switch (effect.type)
                {
                    case UpgradeEffectType.UnlockTower:
                    {
                        var targetTower = GetTowerDefinition(effect.targetId);
                        if (targetTower == null)
                        {
                            break;
                        }

                        var baseLimit = Mathf.Max(1, towers.GetPerTypeLimit(targetTower));
                        if (effect.targetId == "spear_thrower")
                        {
                            var perSec = baseLimit / Mathf.Max(0.05f, targetTower.fireInterval);
                            var heavyMultiplier = hasHeavies ? 1.45f : 1f;
                            value += Mathf.Max(180f, perSec * (targetTower.damage / avgEnemyHealth) * runSeconds * 3.5f * heavyMultiplier);
                        }
                        else if (effect.targetId == "cave")
                        {
                            value += Mathf.Max(175f, baseLimit * (targetTower.barracksCapacity * 28f + 45f));
                        }
                        else if (effect.targetId == "mammoth")
                        {
                            value += Mathf.Max(185f, baseLimit * (targetTower.damage / Mathf.Max(0.05f, targetTower.fireInterval) * 18f));
                        }
                        else
                        {
                            value += 160f;
                        }

                        break;
                    }
                    case UpgradeEffectType.PerTypeTowerLimitFlat when effect.targetId == "slingers" && unlocked:
                        // An extra tower also multiplies future damage/speed/special upgrades and adds road coverage.
                        value += SmartTowerKillRate(1, damage, interval, minEnemyHealth, maxEnemyHealth) * runSeconds * 1.65f * swarmBoost;
                        break;
                    case UpgradeEffectType.PerTypeTowerLimitFlat when effect.targetId == "spear_thrower" && throwerUnlocked && spearThrower != null:
                        value += (1f / Mathf.Max(0.05f, throwerInterval)) * (throwerDamage / avgEnemyHealth) * (1f + spearThrower.pierce * spearThrower.pierceDamageKeep) * runSeconds * 1.35f * heavyBoost;
                        break;
                    case UpgradeEffectType.PerTypeTowerLimitFlat when effect.targetId == "mammoth" && mammothUnlocked && mammoth != null:
                        value += mammoth.damage / Mathf.Max(0.05f, mammoth.fireInterval) * 14f * effect.value * swarmBoost;
                        break;
                    case UpgradeEffectType.TowerDamagePercent when effect.targetId == "slingers":
                        value += (SmartTowerKillRate(towerCount, damage + baseDamage * effect.value / 100f, interval, minEnemyHealth, maxEnemyHealth) - towerRate) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerFireRatePercent when effect.targetId == "slingers":
                    {
                        var rate = 1f / Mathf.Max(0.05f, interval) + baseRate * effect.value / 100f;
                        // Faster throws waste less overkill and trigger specials more reliably.
                        value += (SmartTowerKillRate(towerCount, damage, 1f / rate, minEnemyHealth, maxEnemyHealth) - towerRate) * runSeconds * 1.35f * swarmBoost;
                        break;
                    }
                    case UpgradeEffectType.TowerRangeFlat when effect.targetId == "slingers":
                        // Modest coverage gain once towers already sit on turns and by the wall.
                        value += towerRate * 0.06f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponDamagePercent:
                        var bruteBonus = hasHeavies ? (0.25f + heavyShare) * (effect.value / 100f) * spearRate * runSeconds : 0f;
                        value += ((SmartSpearKillRate(activeWeapon.Damage + SpearDamage * effect.value / 100f, activeWeapon.CooldownSeconds, minEnemyHealth, maxEnemyHealth) - spearRate) * runSeconds + bruteBonus) * heavyBoost;
                        break;
                    case UpgradeEffectType.ActiveWeaponCooldownPercent:
                        // Quick Hands scales every active spear throw (and its focus-fire/specials) throughout the run.
                        value += (SmartSpearKillRate(activeWeapon.Damage, Mathf.Max(0.1f, activeWeapon.CooldownSeconds - SpearCooldown * effect.value / 100f), minEnemyHealth, maxEnemyHealth) - spearRate) * runSeconds * 2.8f;
                        break;
                    case UpgradeEffectType.WallHealthFlat when progression.GetEffectTotal(UpgradeEffectType.UnlockWall) > 0f:
                        // The horde piles up fast at the wall; DPS outvalues extra wall ranks unless the wall broke early.
                        value += (towerRate + throwerRate + spearRate) * effect.value / 12f * holdBoost;
                        break;
                    case UpgradeEffectType.LevelEndKillEssenceFlat:
                        // Skip extra economy ranks when already on the doorstep of winning the target level.
                        if (IsSmartNearWin(lastAttempt) && devBestBotCurrentLevelIndex >= devBestBotTargetLevelIndex)
                        {
                            break;
                        }

                        // Kill Essence later on: 10 kills each, worth half of that now.
                        value += effect.value * 5f;
                        break;
                    case UpgradeEffectType.TowerCrewFlat when effect.targetId == "slingers" && slingers != null:
                        value += towerRate * (effect.value / Mathf.Max(1f, slingers.crewSize)) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerCrewFlat when effect.targetId == "spear_thrower" && throwerUnlocked && spearThrower != null:
                        value += throwerRate * (effect.value / Mathf.Max(1f, spearThrower.crewSize)) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerStunChancePercent when effect.targetId == "slingers" && slingers != null:
                        value += towerRate * (0.25f + Mathf.Max(0, slingers.stunTargets - 1) * 0.04f) * (effect.value / 100f) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerStunSecondsFlat when effect.targetId == "slingers" && slingers != null:
                        value += towerRate * 0.12f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.TowerStunTargetsFlat when effect.targetId == "slingers" && slingers != null:
                        value += towerRate * Mathf.Max(0.12f, slingers.stunChance) * 0.12f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.TowerStunShockPercent when effect.targetId == "slingers" && slingers != null:
                        value += towerRate * Mathf.Max(0.12f, slingers.stunChance) * Mathf.Max(1, slingers.stunTargets) * (effect.value / 100f) * runSeconds;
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
                    case UpgradeEffectType.TowerShrapnelDamagePercent when effect.targetId == "slingers" && slingers != null:
                        value += towerRate * Mathf.Max(0.15f, slingers.shrapnelChance) * Mathf.Max(1, slingers.shrapnelTargets) * 0.55f * (effect.value / 100f) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerDamagePercent when effect.targetId == "spear_thrower" && throwerUnlocked:
                        value += throwerThrowsPerSec * (throwerBaseDamage * effect.value / 100f / avgEnemyHealth) * (1f + spearThrower.pierce * spearThrower.pierceDamageKeep) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerFireRatePercent when effect.targetId == "spear_thrower" && throwerUnlocked:
                    {
                        var oldRate = 1f / Mathf.Max(0.05f, throwerInterval);
                        var newRate = oldRate + throwerBaseRate * effect.value / 100f;
                        value += throwerRate * (newRate / oldRate - 1f) * runSeconds;
                        break;
                    }
                    case UpgradeEffectType.TowerRangeFlat when effect.targetId == "spear_thrower" && throwerUnlocked:
                        value += throwerRate * 0.06f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.TowerPierceFlat when effect.targetId == "spear_thrower" && throwerUnlocked:
                        value += throwerThrowsPerSec * (throwerDamage / avgEnemyHealth) * spearThrower.pierceDamageKeep * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.TowerPierceFalloffPercent when effect.targetId == "spear_thrower" && throwerUnlocked && effect.value < 0f:
                        value += throwerThrowsPerSec * (throwerDamage / avgEnemyHealth) * Mathf.Max(1, spearThrower.pierce) * (-effect.value / 100f) * runSeconds;
                        break;
                    case UpgradeEffectType.TowerHeavyDamagePercent when effect.targetId == "spear_thrower" && throwerUnlocked:
                        value += throwerRate * (hasHeavies ? 0.35f + heavyShare : 0.15f) * (effect.value / 100f) * runSeconds * heavyBoost;
                        break;
                    case UpgradeEffectType.TowerArmorDamagePercent when effect.targetId == "spear_thrower" && throwerUnlocked:
                        value += throwerRate * (hasHeavies ? 0.45f : 0.05f) * (effect.value / 100f) * runSeconds * heavyBoost;
                        break;
                    case UpgradeEffectType.TowerPoisonDamagePerSecondFlat when effect.targetId == "spear_thrower" && throwerUnlocked:
                    case UpgradeEffectType.TowerPoisonSecondsFlat when effect.targetId == "spear_thrower" && throwerUnlocked:
                        value += throwerRate * 0.35f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.TowerPoisonCloudTargetsFlat when effect.targetId == "spear_thrower" && throwerUnlocked:
                        value += throwerRate * 0.25f * effect.value * runSeconds;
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
                    case UpgradeEffectType.TowerTorchTargetsFlat when effect.targetId == "cave" && caveUnlocked:
                        value += caveCount * cavemen * 1.6f * effect.value;
                        break;
                    case UpgradeEffectType.TowerDamagePercent when effect.targetId == "mammoth" && mammothUnlocked:
                    case UpgradeEffectType.TowerBeastArmorDamagePercent when effect.targetId == "mammoth" && mammothUnlocked:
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
                    case UpgradeEffectType.TowerBeastRidersFlat when effect.targetId == "mammoth" && mammothUnlocked:
                        value += mammothCount * 18f * effect.value;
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
                    case UpgradeEffectType.TowerBeastSlamStunSecondsFlat when effect.targetId == "mammoth" && mammothUnlocked:
                        value += mammothCount * 15f * effect.value;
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
                    case UpgradeEffectType.ActiveWeaponCritPierceFlat:
                        value += spearRate * Mathf.Max(0.06f, activeWeapon.SpearCritChance) * 0.7f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponAutoFireUnlock:
                        value += 2f;
                        break;
                    case UpgradeEffectType.ActiveWeaponRollDistanceFlat:
                        value += spearRate * 0.08f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponFireTrailUnlock:
                        value += spearRate * 0.45f * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponFireDamagePercent:
                        value += spearRate * 0.015f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponFireTicksPerSecondFlat:
                        value += spearRate * 0.18f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponQuakeRadiusFlat:
                        value += spearRate * 0.14f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponQuakeSecondsFlat:
                        value += spearRate * 0.2f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponShatterShardsFlat:
                        value += spearRate * 0.12f * effect.value * runSeconds;
                        break;
                    case UpgradeEffectType.ActiveWeaponShatterDamagePercent:
                        value += spearRate * 0.012f * effect.value * runSeconds;
                        break;
                }
            }

            if (value > 0f)
            {
                value *= GetSmartArchetypeMultiplier(node, GetSmartFocusArchetype());

                // Look 1 step ahead: small bonus if buying this rank unlocks a major follow-up node.
                if (skillTree?.nodes != null && progression.GetPurchasedRank(node.id) == 0)
                {
                    for (var i = 0; i < skillTree.nodes.Length; i++)
                    {
                        var child = skillTree.nodes[i];
                        if (child?.prerequisiteNodeIds == null)
                        {
                            continue;
                        }

                        for (var j = 0; j < child.prerequisiteNodeIds.Length; j++)
                        {
                            if (child.prerequisiteNodeIds[j] == node.id)
                            {
                                value *= child.isMajorUnlock ? 1.12f : 1.04f;
                                break;
                            }
                        }
                    }
                }
            }

            return value;
        }

        /// <summary>
        /// For tests (2026-11-23: 5 Spear Throwers, 3 caves, 3 mammoths): more of a tower than the
        /// tree allows, by its id, or null.
        /// </summary>
        public static Dictionary<string, int> DevExtraTowerLimits { get; set; }

        private bool SmartCanEverBuy(SkillNodeDefinition node)
        {
            if (node == null || !IsUpgradeNodeAvailable(node) || !AreUpgradePrerequisitesMet(node) ||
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

            // User-selected Spend All override or automatic All-in when near a win.
            var lastAttempt = GetLastSmartAttemptForCurrentLevel();
            if (devBestBotSpendOverride == 2 || (devBestBotSpendOverride == 0 && IsSmartNearWin(lastAttempt)))
            {
                return bestAffordable;
            }

            var currentKe = profile.GetCurrency(CurrencyType.KillEssence);
            var maxSaveKe = GetSmartMaxUpgradeKeCost(nodes);

            // User-selected Save override waits strictly for the single highest-value upgrade,
            // never saving more than the most expensive upgrade currently in the game.
            if (devBestBotSpendOverride == 1)
            {
                if (best != null && progression.CanPurchase(best.id))
                {
                    return best;
                }

                return maxSaveKe > 0 && currentKe >= maxSaveKe ? bestAffordable : null;
            }

            // Far from winning: save up for the strongest value-per-cost spike unless an affordable
            // upgrade is nearly as good (at least 78% as efficient), we have already saved up to the
            // most expensive upgrade in the game, or the target is too far away (> ~1.5 runs).
            if (best != null && progression.CanPurchase(best.id))
            {
                return best;
            }

            if (bestAffordable != null)
            {
                if (bestAffordableRatio >= bestRatio * 0.78f || (maxSaveKe > 0 && currentKe >= maxSaveKe))
                {
                    return bestAffordable;
                }

                var bestKeCost = 0;
                if (best != null)
                {
                    foreach (var cost in progression.GetCurrentCosts(best.id))
                    {
                        if (cost.currency == CurrencyType.KillEssence)
                        {
                            bestKeCost = cost.amount;
                            break;
                        }
                    }
                }

                var expectedRunKe = lastAttempt != null
                    ? Mathf.Max(40f, (lastAttempt.Kills - lastAttempt.HeavyKills) * 0.1f + lastAttempt.HeavyKills * 0.3f + progression.GetEffectTotal(UpgradeEffectType.LevelEndKillEssenceFlat) + 15f)
                    : 60f;
                var tooFarToSave = bestKeCost > currentKe + expectedRunKe * 1.5f;
                if (tooFarToSave && bestAffordableRatio >= bestRatio * 0.35f)
                {
                    return bestAffordable;
                }
            }

            return null;
        }

        private int GetSmartMaxUpgradeKeCost(SkillNodeDefinition[] nodes)
        {
            var maxKeCost = 0;
            if (nodes == null)
            {
                return 0;
            }

            for (var i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i];
                if (node == null ||
                    !IsUpgradeNodeAvailable(node) ||
                    progression.GetPurchasedRank(node.id) >= progression.GetMaxRank(node.id))
                {
                    continue;
                }

                foreach (var cost in progression.GetCurrentCosts(node.id))
                {
                    if (cost.currency == CurrencyType.KillEssence && cost.amount > maxKeCost)
                    {
                        maxKeCost = cost.amount;
                    }
                }
            }

            return maxKeCost;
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
                var rank = progression.GetPurchasedRank(node.id);
                var maxRank = progression.GetMaxRank(node.id);
                var effectSummary = FormatBestBotUpgradeEffects(node);
                devBestBotLastPurchases.Add($"{node.displayName} ({rank}/{maxRank}) — {effectSummary}");
                if (!InChallenge) devBestBotPurchases.Add(new BestBotPurchaseRecord
                {
                    LevelId = level.id,
                    LevelName = level.displayName,
                    Attempt = devBestBotAttemptCount + 1,
                    DisplayName = node.displayName,
                    Rank = rank,
                    MaxRank = maxRank,
                    EffectSummary = effectSummary
                });
            }

            var lastAttempt = GetLastSmartAttemptForCurrentLevel();
            GetSmartLossAdaptation(lastAttempt, out var heavyBoost, out var swarmBoost, out var holdBoost);
            var adaptNote = heavyBoost > 1.05f ? "Heavy pressure"
                : holdBoost > 1.05f ? "Wall fell early"
                : swarmBoost > 1.05f ? "Swarm pressure"
                : "Balanced";
            var modeNote = devBestBotSpendOverride == 2 ? "Spend All"
                : devBestBotSpendOverride == 1 ? "Strict Save"
                : IsSmartNearWin(lastAttempt) ? "ALL-IN (near win)"
                : "Smart Save";
            devBestBotLastDecisionNote = $"{modeNote} | Focus: {GetSmartFocusArchetype()} | {adaptNote}";

            if (bought > 0)
            {
                profileStore.Save(profile);
            }

            return bought;
        }

        private static int GetSmartBotTowerPlacementPriority(TowerDefinition definition)
        {
            if (definition == null)
            {
                return 99;
            }

            if (definition.behavior == TowerBehavior.Barrier || definition.behavior == TowerBehavior.Barracks)
            {
                return 0;
            }

            if (definition.behavior == TowerBehavior.Charge || definition.id == "spear_thrower")
            {
                return 1;
            }

            return 2;
        }

        private void ApplySmartBotTowerTargeting()
        {
            if (towers?.Towers == null)
            {
                return;
            }

            GetSmartLevelEnemyProfile(out _, out _, out var heavyShare);
            var hasHeavies = heavyShare > 0f || (level != null && level.id != "level_01");
            var spearAntiHeavy = hasHeavies ||
                                 progression.GetEffectTotal(UpgradeEffectType.TowerHeavyDamagePercent, "spear_thrower") > 0f ||
                                 progression.GetEffectTotal(UpgradeEffectType.TowerArmorDamagePercent, "spear_thrower") > 0f;

            for (var i = 0; i < towers.Towers.Count; i++)
            {
                var tower = towers.Towers[i];
                if (tower?.Definition == null || !tower.CanChangeTargeting)
                {
                    continue;
                }

                if (tower.Definition.id == "spear_thrower" && spearAntiHeavy)
                {
                    tower.SetTargetingMode(TowerTargetingMode.Heaviest);
                }
                else if (tower.Definition.id == "slingers")
                {
                    tower.SetTargetingMode(TowerTargetingMode.First);
                }
            }
        }

        // Where a tower covers the most road that counts: where the road turns (the horde piles up
        // there) and the stretch before the wall (it waits there). Towers may stand close together.
        private bool TryPlaceSmartBotTower(TowerDefinition definition)
        {
            if (definition == null || path == null || path.TotalLength <= 0f)
            {
                return false;
            }

            const float step = 0.5f;
            var samples = Mathf.CeilToInt(path.TotalLength / step);
            var roadPoints = new Vector3[samples + 1];
            var roadTangents = new Vector3[samples + 1];
            var roadWeights = new float[samples + 1];
            var wallDistance = LevelWall.Active != null && LevelWall.Active.IsBuilt
                ? path.TotalLength - level.wallDistanceFromEnd
                : path.TotalLength;
            var isBarracks = definition.behavior == TowerBehavior.Barracks;
            var isCharge = definition.behavior == TowerBehavior.Charge;
            var isPiercing = definition.behavior == TowerBehavior.Projectile && (definition.pierce > 0 || definition.id == "spear_thrower");
            var wallZone = isBarracks ? 10f : 6.5f;
            for (var i = 0; i <= samples; i++)
            {
                var distance = Mathf.Min(path.TotalLength, i * step);
                roadPoints[i] = path.Sample(distance);
                roadTangents[i] = GetPathTangent(distance);
                var turnStrength = GetPathTurnStrength(distance / path.TotalLength);
                var weight = isCharge
                    ? 1f + 0.8f * turnStrength + (distance <= wallDistance && distance > wallDistance - 12f ? 0.6f * (1f - turnStrength) : 0f)
                    : 1f + 2f * turnStrength;
                if (distance <= wallDistance && distance > wallDistance - wallZone)
                {
                    weight += isBarracks ? 3.2f : 2.2f;
                }

                // Ranged towers love shooting where caves already stall the horde.
                if (definition.behavior == TowerBehavior.Projectile && towers.Towers != null)
                {
                    for (var t = 0; t < towers.Towers.Count; t++)
                    {
                        var placed = towers.Towers[t];
                        if (placed?.Definition != null &&
                            placed.Definition.behavior == TowerBehavior.Barracks &&
                            (placed.transform.position - roadPoints[i]).sqrMagnitude <= 30.25f)
                        {
                            weight += 2.2f;
                            break;
                        }
                    }
                }

                // Past the wall the goblins are already through.
                roadWeights[i] = distance > wallDistance + 0.5f ? 0f : weight;
            }

            var min = level.cameraMinBounds;
            var max = level.cameraMaxBounds;
            var range = isBarracks
                ? Mathf.Max(definition.alliedUnitAggroRange, definition.range)
                : isCharge
                    ? Mathf.Max(6f, definition.range)
                    : Mathf.Max(1f, definition.range);
            var rangeSq = range * range;
            var bestScore = float.MinValue;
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
                        var delta = roadPoints[i] - center;
                        if (delta.sqrMagnitude <= rangeSq)
                        {
                            var sampleScore = roadWeights[i];
                            // Piercing towers shoot down the length of the road so one spear skewers a whole line.
                            if (isPiercing && delta.sqrMagnitude > 0.25f)
                            {
                                var alignment = Mathf.Abs(Vector3.Dot(delta.normalized, roadTangents[i]));
                                sampleScore *= 1f + 0.85f * alignment * alignment;
                            }

                            score += sampleScore;
                        }
                    }

                    // Spread caves and mammoths slightly so they hold staggered choke points.
                    if ((isBarracks || isCharge) && towers.Towers != null)
                    {
                        var desiredSpacing = isBarracks ? 7.5f : 6f;
                        for (var t = 0; t < towers.Towers.Count; t++)
                        {
                            var placed = towers.Towers[t];
                            if (placed?.Definition != null && placed.Definition.id == definition.id)
                            {
                                var dist = Vector3.Distance(placed.transform.position, candidate);
                                score -= Mathf.Max(0f, desiredSpacing - dist) * 2.8f;
                            }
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

            return found && bestScore > 0f && towers.TryPlace(definition, bestPosition);
        }

    }
}
