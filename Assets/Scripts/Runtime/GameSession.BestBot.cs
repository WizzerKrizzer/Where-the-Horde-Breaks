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
    public sealed partial class GameSession : MonoBehaviour
    {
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

        private int devBestBotAttemptHeavyKills;

        private int devBestBotAttemptHeavyEscaped;

        private bool devBestBotAttemptWallBroken;

        private float devBestBotAttemptWallBreakSeconds;

        private string devBestBotSmartFocusArchetype = string.Empty;

        private bool devBestBotOriginalAutoSmartAim;

        private string devBestBotBuildOverride = "auto";

        private int devBestBotSpendOverride; // 0 = Auto, 1 = Save, 2 = Spend All

        private bool devBestBotPauseAfterBuy;

        private bool devBestBotWaitingForContinue;

        private string devBestBotLiveFeed = string.Empty;

        private string devBestBotLastDecisionNote = string.Empty;

        private readonly List<string> devBestBotLastPurchases = new();

        private static readonly string[] DevBestBotBuildOptions =
        {
            "auto",
            "slingers",
            "spear_thrower",
            "cave",
            "mammoth",
            "active"
        };

        // Maps 5 user-facing intelligence levels (1..5) onto the 5 human-like bot profiles.
        private static readonly int[] DevBestBotIntelligenceProfileIndices = { 4, 3, 2, 1, 5 };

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

        private int devBestBotChallengeIndex = -1;

        private int devBestBotChallengeAttemptCount;

        private const int DevBestBotMaxChallengeAttempts = 12;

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

        public bool DevBestBotPauseAfterBuy => devBestBotPauseAfterBuy;

        public bool DevBestBotWaitingForContinue => devBestBotRunning && devBestBotWaitingForContinue;

        public string DevBestBotLiveFeed => devBestBotLiveFeed;

        public string DevBestBotBuildFocusLabel => devBestBotBuildOverride switch
        {
            "slingers" => "SLINGERS",
            "spear_thrower" => "SPEAR THROWER",
            "cave" => "CAVE",
            "mammoth" => "MAMMOTH",
            "active" => "ACTIVE WEAPON",
            _ => "AUTO"
        };

        public string DevBestBotSpendModeLabel => devBestBotSpendOverride switch
        {
            1 => "SAVE",
            2 => "SPEND ALL",
            _ => "AUTO"
        };

        public int DevBestBotIntelligenceLevel
        {
            get
            {
                for (var i = 0; i < DevBestBotIntelligenceProfileIndices.Length; i++)
                {
                    if (DevBestBotIntelligenceProfileIndices[i] == devBestBotSelectedProfileIndex)
                    {
                        return i + 1;
                    }
                }

                return 5;
            }
        }

        public string DevBestBotIntelligenceLabel => DevBestBotIntelligenceLevel switch
        {
            1 => "1 - NOVICE",
            2 => "2 - CASUAL",
            3 => "3 - AVERAGE",
            4 => "4 - SKILLED",
            _ => "5 - SMART"
        };

        public void SetDevBestBotIntelligenceLevel(int level1To5)
        {
            if (devBestBotRunning || devBestBotPendingNextProfile)
            {
                return;
            }

            var clamped = Mathf.Clamp(level1To5, 1, DevBestBotIntelligenceProfileIndices.Length);
            devBestBotSelectedProfileIndex = DevBestBotIntelligenceProfileIndices[clamped - 1];
        }

        public void CycleDevBestBotBuildFocus()
        {
            var current = Array.IndexOf(DevBestBotBuildOptions, devBestBotBuildOverride);
            devBestBotBuildOverride = DevBestBotBuildOptions[(current + 1) % DevBestBotBuildOptions.Length];
            devBestBotSmartFocusArchetype = string.Empty;
            if (devBestBotRunning)
            {
                RefreshDevBestBotLiveFeed();
            }
        }

        public void CycleDevBestBotSpendMode()
        {
            devBestBotSpendOverride = (devBestBotSpendOverride + 1) % 3;
            if (devBestBotRunning)
            {
                RefreshDevBestBotLiveFeed();
            }
        }

        public void ToggleDevBestBotPauseAfterBuy()
        {
            devBestBotPauseAfterBuy = !devBestBotPauseAfterBuy;
            if (!devBestBotPauseAfterBuy && devBestBotWaitingForContinue)
            {
                ContinueDevBestBot();
            }
        }

        public void ContinueDevBestBot()
        {
            if (!devBestBotRunning || !devBestBotWaitingForContinue)
            {
                return;
            }

            devBestBotWaitingForContinue = false;
            devBestBotStartTimer = 0.05f;
            Time.timeScale = devBestBotSelectedTimeScale;
            RefreshDevBestBotLiveFeed();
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
            devBestBotSelectedTimeScale = Mathf.Clamp(speed, 1f, 50f);
            if (devBestBotRunning && !devBestBotWaitingForContinue)
            {
                Time.timeScale = devBestBotSelectedTimeScale;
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
            if (devBestBotRunMode == DevBestBotRunMode.Snapshot)
            {
                if (requestedTargetIndex > 0)
                {
                    var previousLevel = allLevels[requestedTargetIndex - 1];
                    if (!profileStore.TryLoadBalanceBotSnapshot(DevBestBotSkillProfiles[devBestBotSelectedProfileIndex].Name, previousLevel.id, out snapshotProfile))
                    {
                        if (devBestBotRunAll)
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

                        // Clone the player's current profile so they can test any bot on this level right away.
                        snapshotProfile = profile != null
                            ? JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(profile))
                            : new PlayerProfile();
                    }
                }
                else
                {
                    snapshotProfile = profile != null
                        ? JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(profile))
                        : new PlayerProfile();
                }
            }

            // The bot plays with the player's own profile, never a challenge's.
            ClearChallengeSelection();
            DevSmartJitter = 0f;
            DevSmartJitterSeed = 0;
            devBestBotChallengeIndex = -1;
            devBestBotChallengeAttemptCount = 0;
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
            devBestBotOriginalAutoSmartAim = activeWeapon.DevAutoSmartAim;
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
            activeWeapon.DevAutoSmartAim = RunningDevBestBotProfile.Smart;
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
            devBestBotAttemptHeavyKills = 0;
            devBestBotAttemptHeavyEscaped = 0;
            devBestBotAttemptWallBroken = false;
            devBestBotAttemptWallBreakSeconds = 0f;
            devBestBotSmartFocusArchetype = string.Empty;
            devBestBotChallengeIndex = -1;
            devBestBotChallengeAttemptCount = 0;
            DevSmartJitter = 0f;
            DevSmartJitterSeed = 0;
            devBestBotPurchases.Clear();
            devBestBotAttempts.Clear();
            devBestBotLevels.Clear();
            devBestBotTowerUpgradeSpend = 0f;
            devBestBotActiveUpgradeSpend = 0f;
            devBestBotOtherUpgradeSpend = 0f;
            devBestBotReport = string.Empty;
            devBestBotPurchaseHistory = string.Empty;
            devBestBotWaitingForContinue = false;
            devBestBotLastDecisionNote = "Starting bot run";
            devBestBotLastPurchases.Clear();
            devBestBotRunning = true;
            devBestBotWaitingToStart = true;
            devBestBotStartTimer = DevBestBotPlanningDelay;
            if (snapshotProfile != null)
            {
                var initialBought = TryBuyBestBotUpgrades();
                RebuildBestBotTowerLayout();
                if (devBestBotPauseAfterBuy && initialBought > 0)
                {
                    devBestBotWaitingForContinue = true;
                }
            }

            RefreshDevBestBotLiveFeed();
            devBestBotStatus = devBestBotRunMode == DevBestBotRunMode.Campaign
                ? $"Preparing {RunningDevBestBotProfile.Name} campaign to {devBestBotTargetLevel.displayName}"
                : $"Preparing {RunningDevBestBotProfile.Name} snapshot on {devBestBotTargetLevel.displayName}";
            Time.timeScale = devBestBotWaitingForContinue ? 1f : devBestBotSelectedTimeScale;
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
                if (!devBestBotAttemptWallBroken && LevelWall.Active != null && LevelWall.Active.IsBuilt && !LevelWall.Active.IsAlive)
                {
                    devBestBotAttemptWallBroken = true;
                    devBestBotAttemptWallBreakSeconds = devBestBotCurrentAttemptSeconds;
                }

                devBestBotStatus = $"{level.displayName} | attempt {devBestBotAttemptCount} | {FormatBotDuration(devBestBotCurrentAttemptSeconds)} | seed {devBestBotCurrentSeed}";
                return;
            }

            if (finished)
            {
                if (InChallenge)
                {
                    HandleDevBestBotChallengeFinish();
                    return;
                }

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
                if (devBestBotPauseAfterBuy)
                {
                    devBestBotWaitingForContinue = true;
                    Time.timeScale = 1f;
                }

                RefreshDevBestBotLiveFeed();
                devBestBotStatus = purchaseCount > 0
                    ? $"Planning attempt {devBestBotAttemptCount + 1} | bought {purchaseCount} rank(s)"
                    : $"Planning attempt {devBestBotAttemptCount + 1} | no affordable upgrades";
                return;
            }

            if (!IsPlanning)
            {
                return;
            }

            if (devBestBotWaitingForContinue)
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
            devBestBotAttemptHeavyKills = 0;
            devBestBotAttemptHeavyEscaped = 0;
            devBestBotAttemptWallBroken = false;
            devBestBotAttemptWallBreakSeconds = 0f;
            devBestBotCurrentSeed = DevBestBotSeedBase + DevBestBotSeedOffset * 1000003 + devBestBotCurrentLevelIndex * 104729 + devBestBotAttemptCount * 7919;
            UnityEngine.Random.InitState(devBestBotCurrentSeed);
            StartLevel();
        }

        private void CompleteDevBestBotVictory()
        {
            ApplyDevBestBotClearEntitlements();
            CaptureDevBestBotLevelRecord();
            if (ShouldPlayDevBestBotChallenges())
            {
                var firstChallenge = FindNextDevBestBotChallengeIndex(-1);
                if (firstChallenge >= 0)
                {
                    StartDevBestBotChallenge(firstChallenge);
                    return;
                }
            }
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

        private bool ShouldPlayDevBestBotChallenges()
        {
            return devBestBotRunMode == DevBestBotRunMode.Campaign &&
                   devBestBotCurrentLevelIndex < devBestBotTargetLevelIndex &&
                   RunningDevBestBotProfile.ReceivesChallengeReward &&
                   Challenges.Length > 0;
        }

        private int FindNextDevBestBotChallengeIndex(int afterIndex)
        {
            for (var i = Mathf.Max(0, afterIndex + 1); i < Challenges.Length; i++)
            {
                if (!IsChallengeCompleted(i))
                {
                    return i;
                }
            }

            return -1;
        }

        private void StartDevBestBotChallenge(int challengeIndex)
        {
            ResetToPlanning();
            SelectChallenge(challengeIndex);
            devBestBotChallengeIndex = challengeIndex;
            devBestBotChallengeAttemptCount = 0;
            DevSmartJitter = 0f;
            DevSmartJitterSeed = 0;
            var purchaseCount = TryBuyBestBotUpgrades();
            RebuildBestBotTowerLayout();
            devBestBotWaitingToStart = true;
            devBestBotStartTimer = DevBestBotPlanningDelay;
            devBestBotStatus = $"Challenge {Challenges[challengeIndex].displayName} | bought {purchaseCount} rank(s)";
        }

        private void HandleDevBestBotChallengeFinish()
        {
            if (won && SelectedChallenge >= 0 && IsChallengeCompleted(SelectedChallenge))
            {
                AdvanceAfterDevBestBotChallenge();
                return;
            }

            devBestBotChallengeAttemptCount++;
            if (devBestBotChallengeAttemptCount >= DevBestBotMaxChallengeAttempts)
            {
                AdvanceAfterDevBestBotChallenge();
                return;
            }

            DevSmartJitter = 0.3f;
            DevSmartJitterSeed = 101 + devBestBotChallengeAttemptCount;
            RefundAndResetUpgrades();
            var purchaseCount = TryBuyBestBotUpgrades();
            RebuildBestBotTowerLayout();
            devBestBotWaitingToStart = true;
            devBestBotStartTimer = DevBestBotPlanningDelay;
            devBestBotStatus = $"{Challenges[devBestBotChallengeIndex].displayName} retry {devBestBotChallengeAttemptCount + 1} | bought {purchaseCount} rank(s)";
        }

        private void AdvanceAfterDevBestBotChallenge()
        {
            ClearChallengeSelection();
            DevSmartJitter = 0f;
            DevSmartJitterSeed = 0;
            var nextChallenge = FindNextDevBestBotChallengeIndex(devBestBotChallengeIndex);
            devBestBotChallengeIndex = -1;
            devBestBotChallengeAttemptCount = 0;
            if (nextChallenge >= 0)
            {
                StartDevBestBotChallenge(nextChallenge);
                return;
            }

            FinishDevBestBotChallengesAndAdvance();
        }

        private void FinishDevBestBotChallengesAndAdvance()
        {
            devBestBotChallengeIndex = -1;
            devBestBotChallengeAttemptCount = 0;
            if (devBestBotLevels.Count > 0)
            {
                devBestBotLevels[devBestBotLevels.Count - 1].Currencies = FormatBestBotCurrencies();
            }

            profileStore.SaveBalanceBotSnapshot(profile, RunningDevBestBotProfile.Name, level.id);
            profileStore.Save(profile);
            AdvanceDevBestBotCampaignLevel();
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
            devBestBotAttemptHeavyKills = 0;
            devBestBotAttemptHeavyEscaped = 0;
            devBestBotAttemptWallBroken = false;
            devBestBotAttemptWallBreakSeconds = 0f;
            devBestBotSmartFocusArchetype = string.Empty;
            devBestBotChallengeIndex = -1;
            devBestBotChallengeAttemptCount = 0;
            DevSmartJitter = 0f;
            DevSmartJitterSeed = 0;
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

        private int TryBuyBestBotUpgrades()
        {
            devBestBotLastPurchases.Clear();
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
                var purchasedRank = progression.GetPurchasedRank(bestNode.id);
                var purchasedMaxRank = progression.GetMaxRank(bestNode.id);
                var effectSummary = FormatBestBotUpgradeEffects(bestNode);
                devBestBotLastPurchases.Add($"{bestNode.displayName} ({purchasedRank}/{purchasedMaxRank}) — {effectSummary}");
                if (!InChallenge) devBestBotPurchases.Add(new BestBotPurchaseRecord
                {
                    LevelId = level.id,
                    LevelName = level.displayName,
                    Attempt = devBestBotAttemptCount + 1,
                    DisplayName = bestNode.displayName,
                    Rank = purchasedRank,
                    MaxRank = purchasedMaxRank,
                    EffectSummary = effectSummary
                });
            }

            if (bought > 0)
            {
                // A tower bought now (the Slingers for 1 Kill Essence) can be built this planning.
                towers.SetAvailableTowers(GetUnlockedTowers());
                ApplyProgressionStats();
                profileStore.Save(profile);
                devBestBotLastDecisionNote = $"Bought {bought} upgrade(s)";
            }
            else
            {
                devBestBotLastDecisionNote = "Saving / no affordable upgrades";
            }

            return bought;
        }

        private void RefreshDevBestBotLiveFeed()
        {
            var sb = new StringBuilder();
            var profileName = RunningDevBestBotProfile.Name;
            var levelName = level != null ? level.displayName : "Unknown";
            sb.AppendLine($"{profileName.ToUpperInvariant()} BOT  |  {levelName}  |  Attempt #{devBestBotAttemptCount + (running ? 0 : 1)}  |  {devBestBotSelectedTimeScale:0.#}x");
            sb.AppendLine($"Build: {DevBestBotBuildFocusLabel}   Spend: {DevBestBotSpendModeLabel}   KE: {profile.GetCurrency(CurrencyType.KillEssence)}");

            var lastAttempt = GetLastSmartAttemptForCurrentLevel();
            if (lastAttempt != null)
            {
                var pct = lastAttempt.TotalWaveEnemies > 0
                    ? Mathf.RoundToInt(100f * lastAttempt.Kills / lastAttempt.TotalWaveEnemies)
                    : 0;
                sb.AppendLine($"Last run: {lastAttempt.Kills}/{lastAttempt.TotalWaveEnemies} kills ({pct}%) in {lastAttempt.GameSeconds:0.0}s");
            }

            if (!string.IsNullOrEmpty(devBestBotLastDecisionNote))
            {
                sb.AppendLine($"Decision: {devBestBotLastDecisionNote}");
            }

            if (devBestBotLastPurchases.Count > 0)
            {
                sb.AppendLine("Bought:");
                var limit = Mathf.Min(devBestBotLastPurchases.Count, 6);
                for (var i = 0; i < limit; i++)
                {
                    sb.AppendLine($"  + {devBestBotLastPurchases[i]}");
                }

                if (devBestBotLastPurchases.Count > limit)
                {
                    sb.AppendLine($"  ... +{devBestBotLastPurchases.Count - limit} more");
                }
            }
            else
            {
                sb.AppendLine("Bought: (none — saving currency)");
            }

            if (towers?.Towers != null && towers.Towers.Count > 0)
            {
                var counts = new Dictionary<string, int>();
                var modes = new Dictionary<string, TowerTargetingMode>();
                for (var i = 0; i < towers.Towers.Count; i++)
                {
                    var t = towers.Towers[i];
                    if (t?.Definition == null)
                    {
                        continue;
                    }

                    var name = t.Definition.displayName;
                    counts.TryGetValue(name, out var c);
                    counts[name] = c + 1;
                    if (t.CanChangeTargeting && !modes.ContainsKey(name))
                    {
                        modes[name] = t.TargetingMode;
                    }
                }

                var parts = new List<string>();
                foreach (var kv in counts)
                {
                    parts.Add(modes.TryGetValue(kv.Key, out var mode) ? $"{kv.Value}x {kv.Key} [{mode}]" : $"{kv.Value}x {kv.Key}");
                }

                sb.Append("Towers: ").Append(string.Join(", ", parts));
            }

            devBestBotLiveFeed = sb.ToString();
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
                case UpgradeEffectType.TowerBeastSlamStunSecondsFlat:
                    return $"+{effect.value:0.##} s {target} slam stun";
                case UpgradeEffectType.TowerArmorDamagePercent:
                    return $"+{effect.value:0.#}% {target} armoured damage";
                case UpgradeEffectType.TowerBeastArmorDamagePercent:
                    return $"+{effect.value:0.#}% {target} armoured damage";
                case UpgradeEffectType.TowerBeastMeleeDamagePercent:
                    return $"+{effect.value:0.#}% {target} melee damage";
                case UpgradeEffectType.TowerBeastMaxActiveFlat:
                    return $"+{effect.value:0} active {target} per pen";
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
            if (!string.IsNullOrEmpty(devBestBotBuildOverride) && devBestBotBuildOverride != "auto")
            {
                valuePerCost *= GetSmartArchetypeMultiplier(node, devBestBotBuildOverride);
            }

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
            if (RunningDevBestBotProfile.Smart)
            {
                // Place stalling/frontline towers first so ranged towers can stack around their kill zones.
                available.Sort((left, right) =>
                {
                    var orderDiff = GetSmartBotTowerPlacementPriority(left).CompareTo(GetSmartBotTowerPlacementPriority(right));
                    return orderDiff != 0 ? orderDiff : ScoreBestBotTowerDefinition(right).CompareTo(ScoreBestBotTowerDefinition(left));
                });
            }
            else
            {
                available.Sort((left, right) => ScoreBestBotTowerDefinition(right).CompareTo(ScoreBestBotTowerDefinition(left)));
            }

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

            if (RunningDevBestBotProfile.Smart)
            {
                ApplySmartBotTowerTargeting();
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
            if (RunningDevBestBotProfile.Smart && definition != null && definition.behavior != TowerBehavior.Barrier)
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

        private float ApplyDevBestBotPlacementQuality(TowerDefinition definition, Vector3 candidate, float idealScore)
        {
            var quality = RunningDevBestBotProfile.PlacementQuality;
            var positionSalt = Mathf.RoundToInt(candidate.x * 17f + candidate.z * 31f);
            var randomScore = DeterministicBestBotNoise(definition?.id, positionSalt) * 100f;
            return idealScore * quality + randomScore * (1f - quality);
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

            GetSmartWaveTotals(out var totalWaveEnemies, out var totalWaveHeavies);
            devBestBotLastBaseDamage = Mathf.Max(0, maxLivesForRun - lives);
            devBestBotAttempts.Add(new BestBotAttemptRecord
            {
                LevelId = level != null ? level.id : string.Empty,
                Attempt = devBestBotAttemptCount,
                Seed = devBestBotCurrentSeed,
                Won = won,
                GameSeconds = devBestBotCurrentAttemptSeconds,
                Kills = enemiesKilled,
                TotalWaveEnemies = totalWaveEnemies,
                TotalWaveHeavies = totalWaveHeavies,
                HeavyKills = devBestBotAttemptHeavyKills,
                HeavyEscaped = devBestBotAttemptHeavyEscaped,
                WallBroken = devBestBotAttemptWallBroken,
                WallBreakSeconds = devBestBotAttemptWallBreakSeconds,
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
            DevSmartJitter = 0f;
            DevSmartJitterSeed = 0;
            devBestBotChallengeIndex = -1;
            devBestBotChallengeAttemptCount = 0;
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
            activeWeapon.DevAutoSmartAim = devBestBotOriginalAutoSmartAim;
            lastRunCurrencyDeltas.Clear();
            CaptureRunStartCurrencies();
            UnityEngine.Random.state = devBestBotOriginalRandomState;
            Time.timeScale = devBestBotOriginalTimeScale;
            devBestBotRunning = false;
            devBestBotWaitingToStart = false;
            devBestBotWaitingForContinue = false;
            devBestBotLiveFeed = string.Empty;
            devBestBotStatus = "Finished — report ready";
            devBestBotOriginalProfileStore = null;
            devBestBotOriginalProfile = null;
            devBestBotOriginalLevel = null;
        }

        private sealed class BestBotAttemptRecord
        {
            public string LevelId;
            public int Attempt;
            public int Seed;
            public bool Won;
            public float GameSeconds;
            public int Kills;
            public int TotalWaveEnemies;
            public int TotalWaveHeavies;
            public int HeavyKills;
            public int HeavyEscaped;
            public bool WallBroken;
            public float WallBreakSeconds;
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

        private bool PlaytestRecording => !PlaytestLogStore.DisabledForTests && !DevBestBotRunning && !devAutoTestLoopEnabled && PlaytestListed;

        public bool CanChangePlaytest => !running && !DevBestBotRunning;

        /// <summary>
        /// For tests (2026-11-23: level 2 with the Slingers alone): the only towers the bot may
        /// unlock, or null for any.
        /// </summary>
        public static string[] DevBestBotOnlyTowers { get; set; }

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
