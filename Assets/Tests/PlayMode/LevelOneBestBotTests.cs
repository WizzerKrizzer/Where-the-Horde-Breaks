using System.Collections;
using System.Reflection;
using System.IO;
using System.Text;
using NUnit.Framework;
using TowerDefense.Data;
using TowerDefense.Input;
using TowerDefense.Runtime;
using TowerDefense.Save;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TowerDefense.Tests
{
    /// <summary>
    /// Level 1's theoretical shortest time (user, 2026-11-18): the "Best" bot plays it from an empty
    /// profile. It throws the spear whenever it is ready, buys the upgrades it rates best after
    /// every run and builds its towers, until it wins or gives up after MaxAttempts runs. It plays
    /// on a fixed clock as fast as the machine allows (Time.captureFramerate), so the times are
    /// game seconds. Every run is logged as a BOT line; the bot's own report goes to
    /// Logs/Reports/LevelOneBot/report.txt. The bot keeps its own profile and puts the player's back.
    /// CAPTURE_RUN=n records every run from the n-th until one is won, at 30 frames a game second, from
    /// the level's own view, to Logs/Captures/LevelOneBotWin (only the won run is kept).
    /// </summary>
    public sealed class LevelOneBestBotTests
    {
        private const string Output = "Logs/Reports/LevelOneBot";
        private const int MaxAttempts = 60;
        private const int FramesPerGameSecond = 20;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureFramerate = 0;
            GameSession.DevBestBotOnlyTowers = null;
            GameSession.DevExtraTowerLimits = null;
            GameSession.DevBestBotSigils = 0;
            GameSession.DevBestBotSigilPlan = null;
            GameSession.DevBestBotSeedOffset = 0;
            GameSession.DevSmartJitter = 0f;
            GameSession.DevSmartJitterSeed = 0;
            Time.timeScale = 1f;
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
        }

        [UnityTest, Timeout(3600000), Explicit("Plays the whole of level 1 with the bot; takes minutes.")]
        public IEnumerator BestBot_BeatsLevelOne() => Play("level_01", Output);

        // Level 2 (2026-11-23): the bot's campaign, level 1 first and then the Stone Gorge with what
        // it bought there. Its report goes to Logs/Reports/LevelTwoBot/report.txt.
        [UnityTest, Timeout(7200000), Explicit("Plays levels 1 and 2 with the bot; takes many minutes.")]
        public IEnumerator BestBot_BeatsLevelTwo() => Play("level_02", "Logs/Reports/LevelTwoBot");

        // Fair 1-to-1 check: Smart bot on level 2 starting with the exact 46-rank player build
        // (0 KE, 0 sigils, no pre-placed level 2 towers) to isolate placement and spear aiming.
        [UnityTest, Timeout(3600000), Explicit("Runs Smart bot on level 2 from the exact 46-rank player start.")]
        public IEnumerator SmartBot_LevelTwo_FromUserStart()
        {
            var snapshotPath = Path.Combine(Application.persistentDataPath, "balance_bot_smart_level_01.json");
            var hadSnapshot = File.Exists(snapshotPath);
            var previousSnapshot = hadSnapshot ? File.ReadAllText(snapshotPath) : null;
            try
            {
                var profile = new PlayerProfile { levelIdsVersion = 2, selectedLevelId = "level_02" };
                profile.unlockedLevelIds.Add("level_01");
                profile.unlockedLevelIds.Add("level_02");
                profile.clearedLevelIds.Add("level_01");
                profile.completedChallengeIds.Add("level_01/small_outpost");
                profile.completedChallengeIds.Add("level_01/no_spear");
                profile.completedChallengeIds.Add("level_01/double_horde");
                var ranks = new (string id, int count)[]
                {
                    ("slingers_unlock", 1), ("essence_gatherers", 4), ("wall_unlock", 1),
                    ("slingers_towers", 5), ("slingers_damage", 8), ("rock_damage", 2),
                    ("rock_cooldown", 8), ("slingers_speed", 8), ("wall_health", 2),
                    ("slingers_range", 3), ("mammoth_unlock", 1), ("mammoth_slam", 1),
                    ("mammoth_riders", 1), ("slingers_shrapnel", 1),
                };
                foreach (var (id, count) in ranks)
                {
                    for (var i = 0; i < count; i++)
                    {
                        profile.purchasedUpgradeIds.Add(id);
                    }
                }

                new ProfileStore().SaveBalanceBotSnapshot(profile, "Smart", "level_01");
                yield return Play("level_02", "Logs/Reports/LevelTwoUserStartBot", forcedProfile: "Smart", forceSnapshot: true);
            }
            finally
            {
                if (hadSnapshot)
                {
                    File.WriteAllText(snapshotPath, previousSnapshot);
                }
                else if (File.Exists(snapshotPath))
                {
                    File.Delete(snapshotPath);
                }
            }
        }

        private static void PrepareMaxedSnapshot(GameSession session, string levelId, string mix)
        {
            // "slingers": the Slingers alone, with SIGIL_PLAN's Challenge Sigil specials (user,
            // 2026-11-23: 9 sigils, 2 + 3 + 4 from level 1's challenges), e.g.
            // "slingers_stun,slingers_ricochet,slingers_crew*4".
            var tower = mix switch { "spear" => "spear_thrower", "cave" => "cave", "mammoth" => "mammoth", "slingers" => "slingers", _ => null };
            var unlock = mix switch { "spear" => "spear_unlock", "cave" => "cave_unlock", "mammoth" => "mammoth_unlock", _ => null };
            Assert.That(tower, Is.Not.Null, $"MAXED_MIX={mix}: spear, cave, mammoth or slingers.");
            GameSession.DevBestBotOnlyTowers = new[] { "slingers", tower };
            if (unlock != null)
            {
                GameSession.DevExtraTowerLimits = new System.Collections.Generic.Dictionary<string, int> { [tower] = mix == "spear" ? 4 : 2 };
            }

            var tree = (SkillTreeDefinition)typeof(GameSession).GetField("skillTree", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(session);
            var profile = new PlayerProfile { levelIdsVersion = 2, selectedLevelId = levelId };
            var levels = System.Linq.Enumerable.ToArray((System.Collections.Generic.IReadOnlyList<LevelDefinition>)typeof(GameSession)
                .GetField("allLevels", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(session));
            var index = System.Array.FindIndex(levels, level => level.id == levelId);
            Assert.That(index, Is.GreaterThan(0), $"{levelId} has no level before it.");
            for (var i = 0; i <= index; i++)
            {
                profile.unlockedLevelIds.Add(levels[i].id);
                if (i < index)
                {
                    profile.clearedLevelIds.Add(levels[i].id);
                }
            }

            var progression = new TowerDefense.Progression.ProgressionService(tree, profile);
            profile.AddCurrency(CurrencyType.KillEssence, 10000000);
            profile.AddCurrency(CurrencyType.VictorySigil, 1);
            if (unlock != null)
            {
                profile.AddCurrency(CurrencyType.ChallengeToken, 3);
                Assert.That(progression.TryPurchase(unlock), Is.True, $"{unlock} could not be bought.");
                profile.AddCurrency(CurrencyType.ChallengeToken, -profile.GetCurrency(CurrencyType.ChallengeToken));
            }
            else
            {
                // The Slingers first, then the sigils' plan on them.
                Assert.That(progression.TryPurchase("slingers_unlock"), Is.True);
                profile.AddCurrency(CurrencyType.ChallengeToken, 9);
                foreach (var step in (System.Environment.GetEnvironmentVariable("SIGIL_PLAN") ?? string.Empty).Split(','))
                {
                    if (string.IsNullOrWhiteSpace(step))
                    {
                        continue;
                    }

                    var parts = step.Split('*');
                    var ranks = parts.Length > 1 ? int.Parse(parts[1]) : 1;
                    for (var rank = 0; rank < ranks; rank++)
                    {
                        Assert.That(progression.TryPurchase(parts[0].Trim()), Is.True, $"{parts[0]} rank {rank + 1} could not be bought with the sigils left.");
                    }
                }

                Debug.Log($"BOT sigils left after the plan: {profile.GetCurrency(CurrencyType.ChallengeToken)}");
            }
            for (var bought = true; bought;)
            {
                bought = false;
                foreach (var node in tree.nodes)
                {
                    if (node == null || node.costs == null || System.Array.Exists(node.costs, cost => cost.currency != CurrencyType.KillEssence))
                    {
                        continue;
                    }

                    if (node.effects != null && System.Array.Exists(node.effects, effect =>
                            effect.type == UpgradeEffectType.UnlockTower && effect.targetId != "slingers" && effect.targetId != tower))
                    {
                        continue;
                    }

                    while (progression.TryPurchase(node.id))
                    {
                        bought = true;
                    }
                }
            }

            profile.AddCurrency(CurrencyType.KillEssence, -profile.GetCurrency(CurrencyType.KillEssence));
            Debug.Log($"BOT maxed {mix}: {profile.purchasedUpgradeIds.Count} ranks: {string.Join(", ", System.Linq.Enumerable.Distinct(profile.purchasedUpgradeIds))}");
            new ProfileStore().SaveBalanceBotSnapshot(profile, session.DevBestBotSelectedProfileName, levels[index - 1].id);
            if (session.DevBestBotRunModeName != "Snapshot")
            {
                session.ToggleDevBestBotRunMode();
            }
        }

        private static IEnumerator Play(string levelId, string output, string forcedProfile = null, bool forceSnapshot = false)
        {
            PrehistoricTowerTests.RequireComputeShaders();
            // BOT_ONLY_TOWERS=slingers (comma-separated ids): the bot unlocks no other tower
            // (2026-11-23: it had bought the Spear Throwers with its Victory Sigil).
            var onlyTowers = System.Environment.GetEnvironmentVariable("BOT_ONLY_TOWERS");
            GameSession.DevBestBotOnlyTowers = string.IsNullOrEmpty(onlyTowers) ? null : onlyTowers.Split(',');
            Debug.Log($"BOT only towers: {onlyTowers ?? "(any)"}");
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            yield return null;
            var session = Object.FindFirstObjectByType<GameSession>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            var towers = Object.FindFirstObjectByType<TowerManager>();
            var horde = Object.FindFirstObjectByType<HordeEnemyManager>();
            Assert.That(session != null && router != null && towers != null && horde != null, Is.True, "The Main scene is missing a part.");
            session.SelectLevel(levelId);
            Assert.That(session.Level != null && session.Level.id == levelId, Is.True, $"{levelId} could not be selected.");
            yield return null;
            router.enabled = false;
            typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, default(GameInputState));

            // BOT_PROFILE picks the bot (Best by default; Smart plays as a sensible player would).
            var profileName = forcedProfile ?? System.Environment.GetEnvironmentVariable("BOT_PROFILE");
            for (var guard = 0; !string.IsNullOrEmpty(profileName) && session.DevBestBotSelectedProfileName != profileName && guard < 10; guard++)
            {
                session.SelectNextDevBestBotProfile();
            }

            Debug.Log($"BOT profile {session.DevBestBotSelectedProfileName}");
            // MAXED_MIX=spear|cave|mammoth (user, 2026-11-23): one try at the level with every Kill
            // Essence upgrade of the Slingers, the wall, the active weapon and that tower bought to
            // the top (no Challenge Sigil specials), and up to 5 Spear Throwers, 3 caves or 3
            // mammoths. The bot starts from this as its snapshot after the level before.
            var mix = System.Environment.GetEnvironmentVariable("MAXED_MIX");
            if (!string.IsNullOrEmpty(mix))
            {
                PrepareMaxedSnapshot(session, levelId, mix);
            }

            // CAMPAIGN_SIGIL_PLAN (user, 2026-11-24): the campaign bot buys as it goes, and on
            // reaching level 2 gets level 1's 9 Challenge Sigils (2 + 3 + 4) spent on these
            // specials, e.g. "slingers_stun,slingers_ricochet". An empty value spends none.
            var campaignPlan = System.Environment.GetEnvironmentVariable("CAMPAIGN_SIGIL_PLAN");
            GameSession.DevBestBotSigils = campaignPlan != null ? (int.TryParse(System.Environment.GetEnvironmentVariable("CAMPAIGN_SIGILS"), out var parsedSigils) ? parsedSigils : 6) : 0;
            GameSession.DevBestBotSigilPlan = string.IsNullOrEmpty(campaignPlan) ? null : campaignPlan.Split(',');
            GameSession.DevBestBotSeedOffset = int.TryParse(System.Environment.GetEnvironmentVariable("BOT_SEED"), out var parsedSeed) ? parsedSeed : 0;
            // FROM_SNAPSHOT=1 (user, 2026-11-24): skip the levels before, starting from the bot's own
            // saved profile after the level before (left by an earlier campaign run).
            if ((forceSnapshot || System.Environment.GetEnvironmentVariable("FROM_SNAPSHOT") == "1") && session.DevBestBotRunModeName != "Snapshot")
            {
                session.ToggleDevBestBotRunMode();
            }

            session.ToggleDevBestBot();
            Assert.That(session.DevBestBotRunning, Is.True, session.DevBestBotStatus);
            Time.timeScale = 1f;
            Time.captureFramerate = FramesPerGameSecond;

            // Recording the winning run (user, 2026-11-18).
            var captureRun = int.TryParse(System.Environment.GetEnvironmentVariable("CAPTURE_RUN"), out var parsedRun) ? parsedRun : 0;
            // CAPTURE_ALL=1 keeps every run from CAPTURE_RUN on, each in its own run_NN folder, and
            // CAPTURE_EVERY=n writes every n-th frame only (user, 2026-11-18: all 15 runs, sped up).
            var captureAll = System.Environment.GetEnvironmentVariable("CAPTURE_ALL") == "1";
            var captureEvery = int.TryParse(System.Environment.GetEnvironmentVariable("CAPTURE_EVERY"), out var parsedEvery) ? Mathf.Max(1, parsedEvery) : 1;
            // CAPTURE_ONE=1 records only run CAPTURE_RUN of the tested level, won or lost, and stops
            // there (2026-11-23: the bot's best run on level 2). Frames go to Logs/Captures/<level>BotRun.
            var captureOne = System.Environment.GetEnvironmentVariable("CAPTURE_ONE") == "1";
            var captureOutput = captureOne ? $"Logs/Captures/{levelId}BotRun" : "Logs/Captures/LevelOneBotWin";
            var stopAfterCapture = false;
            var targetAttempts = int.TryParse(System.Environment.GetEnvironmentVariable("TARGET_ATTEMPTS"), out var parsedTarget) ? parsedTarget : 0;
            var runFolder = captureOutput;
            var captureTick = 0;
            if (captureAll && Directory.Exists(captureOutput))
            {
                Directory.Delete(captureOutput, true);
            }
            Camera captureCamera = null;
            RenderTexture captureTarget = null;
            Texture2D captureTexture = null;
            if (captureRun > 0)
            {
                var main = Camera.main;
                captureCamera = new GameObject("Bot Win Camera").AddComponent<Camera>();
                captureCamera.CopyFrom(main);
                captureCamera.enabled = false;
                captureTarget = new RenderTexture(StyleLowPolyTests.Width, StyleLowPolyTests.Height, 24) { antiAliasing = 4 };
                captureTexture = new Texture2D(StyleLowPolyTests.Width, StyleLowPolyTests.Height, TextureFormat.RGB24, false);
                captureCamera.targetTexture = captureTarget;
            }

            var recording = false;
            var recordedWin = false;
            var captureFrame = 0;
            var log = new StringBuilder();
            var realStart = Time.realtimeSinceStartup;
            var gameSeconds = 0f;
            var wasRunning = false;
            var runStart = 0f;
            var lastAttempt = 0;
            while (session.DevBestBotRunning && session.DevBestBotAttemptCount <= MaxAttempts)
            {
                if (recording && captureTick++ % captureEvery == 0)
                {
                    CavemenLevelTwoCaptureTests.DrawHorde(horde);
                    yield return StyleLowPolyTests.Capture(captureCamera, captureTarget, captureTexture, $"{runFolder}/frame_{captureFrame++:D4}.png");
                }
                else
                {
                    yield return null;
                }

                gameSeconds += Time.deltaTime;
                var runningNow = session.IsRunning;
                if (runningNow && !wasRunning)
                {
                    runStart = gameSeconds;
                    BeastCharge.ResetStats();
                    if (captureRun > 0 && !recordedWin && (captureOne
                            ? session.Level.id == levelId && session.DevBestBotAttemptCount == captureRun
                            : session.DevBestBotAttemptCount >= captureRun))
                    {
                        runFolder = captureAll ? $"{captureOutput}/run_{session.DevBestBotAttemptCount:D2}" : captureOutput;
                        if (!captureAll && Directory.Exists(captureOutput))
                        {
                            Directory.Delete(captureOutput, true);
                        }

                        Directory.CreateDirectory(runFolder);
                        // The level's own view now, not the one the test started on.
                        captureCamera.CopyFrom(Camera.main);
                        captureCamera.enabled = false;
                        captureCamera.targetTexture = captureTarget;
                        captureFrame = 0;
                        captureTick = 0;
                        recording = true;
                        Time.captureFramerate = 30;
                    }
                }

                if (!runningNow && wasRunning && session.Finished)
                {
                    var line = $"BOT {session.Level.id} run {session.DevBestBotAttemptCount}: {(session.Won ? "WON" : "lost")} after {gameSeconds - runStart:F1} s, " +
                               $"kills {session.EnemiesKilled}, towers {towers.TowerCount}, " +
                               $"Kill Essence {session.Profile.GetCurrency(CurrencyType.KillEssence)}, wall {(LevelWall.Active != null ? LevelWall.Active.CurrentHealth : -1f):F0}" +
                               (string.IsNullOrEmpty(session.LastChallengeResult) ? "" : $", challenge {session.LastChallengeResult}");
                    Debug.Log(line);
                    log.AppendLine(line);
                    if (BeastCharge.StatCharges > 0)
                    {
                        Debug.Log($"MAMMOTH run {session.DevBestBotAttemptCount}: charges {BeastCharge.StatCharges}, metres {BeastCharge.StatMetres:F1}, " +
                                  $"fight {BeastCharge.StatFightSeconds:F1} s, falls {BeastCharge.StatFalls}, scoops {BeastCharge.StatScoops}");
                    }

                    lastAttempt = session.DevBestBotAttemptCount;
                    // TARGET_ATTEMPTS=n (user, 2026-11-24): stop after n runs of the tested level.
                    if (targetAttempts > 0 && session.Level.id == levelId && lastAttempt >= targetAttempts)
                    {
                        stopAfterCapture = true;
                    }
                    if (recording)
                    {
                        // A lost run's frames go; the won one's stay.
                        recording = false;
                        recordedWin = session.Won;
                        stopAfterCapture = captureOne;
                        Time.captureFramerate = FramesPerGameSecond;
                        Debug.Log($"BOT recorded run {lastAttempt}: {(session.Won ? "won, kept" : "lost")} ({captureFrame} frames)");
                    }
                }

                wasRunning = runningNow;
                if (stopAfterCapture)
                {
                    break;
                }
            }

            var gaveUp = session.DevBestBotRunning;
            if (gaveUp)
            {
                session.StopDevBestBot();
                yield return null;
            }

            var summary = $"BOT {levelId}: {(gaveUp ? "gave up" : "finished")} after {lastAttempt} runs, " +
                          $"{gameSeconds:F0} game seconds ({gameSeconds / 60f:F1} min) in {Time.realtimeSinceStartup - realStart:F0} real seconds.";
            Debug.Log(summary);
            Directory.CreateDirectory(output);
            File.WriteAllText(output + "/report.txt",
                summary + "\n\n" + log + "\n" + session.DevBestBotReport + "\n\n" + session.DevBestBotPurchaseHistory);
            Debug.Log(session.DevBestBotReport);
            if (stopAfterCapture)
            {
                yield break;
            }

            Assert.That(gaveUp, Is.False, $"The bot did not beat {levelId} in {MaxAttempts} runs.");
        }
    }
}
