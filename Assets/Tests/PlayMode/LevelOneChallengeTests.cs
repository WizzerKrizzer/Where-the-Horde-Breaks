using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using TowerDefense.Input;
using TowerDefense.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TowerDefense.Tests
{
    /// <summary>
    /// How hard level 1's challenges are on their budgets (user, 2026-11-19: easy in under 3 tries,
    /// medium in 3 to 4, hard in 5 to 9). The budget is spent as the Smart bot would, then each
    /// challenge is played RUNS times (20 by default) on different seeds, the towers where the Smart
    /// bot puts them and the spear thrown at the front goblin whenever it is ready. The win rate p means about 1/p tries. Logged as CHALLENGE lines;
    /// CHALLENGE_ONLY=n plays only the n-th (0-2). The player's profile and the challenges' saved
    /// layouts are put back afterwards.
    /// </summary>
    public sealed class LevelOneChallengeTests
    {
        private const int FramesPerGameSecond = 20;
        private readonly Dictionary<string, byte[]> savedFiles = new();
        private readonly List<string> existedBefore = new();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureFramerate = 0;
            GameSession.DevChallengeSigilPlan = null;
            GameSession.DevSmartJitter = 0f;
            GameSession.DevSmartJitterSeed = 0;
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            foreach (var file in Directory.GetFiles(Application.persistentDataPath, "challenge_*.json"))
            {
                if (!existedBefore.Contains(file))
                {
                    File.Delete(file);
                }
            }

            foreach (var saved in savedFiles)
            {
                File.WriteAllBytes(saved.Key, saved.Value);
            }
        }

        // The tries each challenge gets (user, 2026-11-24): easy 3, medium 5, hard 10.
        private static readonly int[] LadderTries = { 3, 5, 10 };

        // What the sigils go on in each try: null lets the Smart bot choose (Extra Slingers).
        private static readonly string[][][] LadderSigilPlans =
        {
            new[] { (string[])null },
            new[] { null, new[] { "slingers_stun" } },
            new[] { null, new[] { "slingers_ricochet" }, new[] { "slingers_stun", "slingers_crew" } }
        };

        /// <summary>
        /// Can level 1's challenges be beaten on their budgets (user, 2026-11-24)? Each is tried
        /// until the first win, at most 3, 5 and 10 times. The first try spends the whole budget as
        /// the Smart bot would; each later one changes it a little: the sigils go on another special
        /// and the upgrades and tower spots are picked with a small, seeded change. Logged as LADDER lines.
        /// </summary>
        [UnityTest, Timeout(7200000), Explicit("Plays level 1's challenges until each is won; takes minutes.")]
        public IEnumerator ChallengeLadder_TriesToWin()
        {
            PrehistoricTowerTests.RequireComputeShaders();
            var profilePath = Path.Combine(Application.persistentDataPath, "profile.json");
            var files = new List<string>(Directory.GetFiles(Application.persistentDataPath, "challenge_*.json"));
            existedBefore.AddRange(files);
            if (File.Exists(profilePath))
            {
                files.Add(profilePath);
            }

            foreach (var file in files)
            {
                savedFiles[file] = File.ReadAllBytes(file);
            }

            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            yield return null;
            var session = Object.FindFirstObjectByType<GameSession>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            Assert.That(session != null && router != null, Is.True, "The Main scene is missing a part.");
            session.SelectLevel("level_01");
            yield return null;
            router.enabled = false;
            typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, default(GameInputState));
            if (!session.Profile.clearedLevelIds.Contains("level_01"))
            {
                session.Profile.clearedLevelIds.Add("level_01");
            }

            Assert.That(session.ChallengesUnlocked, Is.True);
            if (!session.DevAutoActiveEnabled)
            {
                session.ToggleDevAutoActive();
            }

            Time.captureFramerate = FramesPerGameSecond;
            var only = int.TryParse(System.Environment.GetEnvironmentVariable("CHALLENGE_ONLY"), out var parsedOnly) ? parsedOnly : -1;
            // LADDER_REPEAT=n plays each ladder n times with other seeds; LADDER_MAX=n allows n tries
            // per ladder instead of 3/5/10, so the bot balances on a mean try (2026-11-24).
            var repeats = int.TryParse(System.Environment.GetEnvironmentVariable("LADDER_REPEAT"), out var parsedRepeats) ? parsedRepeats : 1;
            var maxTries = (int[])LadderTries.Clone();
            if (int.TryParse(System.Environment.GetEnvironmentVariable("LADDER_MAX"), out var parsedMax))
            {
                for (var i = 0; i < maxTries.Length; i++)
                {
                    maxTries[i] = parsedMax;
                }
            }

            var summary = new List<string>();
            // LADDER_SWEEP="1:130,115;2:195,205" (2026-11-24): plays each challenge listed once per
            // Kill Essence budget given, instead of once on its own budget.
            var cases = new List<(int challenge, int essence)>();
            var sweep = System.Environment.GetEnvironmentVariable("LADDER_SWEEP");
            if (!string.IsNullOrEmpty(sweep))
            {
                foreach (var part in sweep.Split(';'))
                {
                    var pieces = part.Split(':');
                    foreach (var value in pieces[1].Split(','))
                    {
                        cases.Add((int.Parse(pieces[0]), int.Parse(value)));
                    }
                }
            }
            else
            {
                for (var challenge = 0; challenge < session.Challenges.Length && challenge < LadderTries.Length; challenge++)
                {
                    if (only < 0 || challenge == only)
                    {
                        cases.Add((challenge, -1));
                    }
                }
            }

            foreach (var (challenge, essence) in cases)
            {
                if (essence > 0)
                {
                    var budget = (TowerDefense.Data.CurrencyAmount[])session.Challenges[challenge].budget.Clone();
                    for (var i = 0; i < budget.Length; i++)
                    {
                        if (budget[i].currency == TowerDefense.Data.CurrencyType.KillEssence)
                        {
                            budget[i].amount = essence;
                        }
                    }

                    session.Challenges[challenge].budget = budget;
                }

                var name = session.Challenges[challenge].displayName + (essence > 0 ? $" [{essence} KE]" : "");
                session.SelectChallenge(challenge);
                yield return null;
                Assert.That(session.InChallenge, Is.True);
                var wonOns = new List<int>();
                for (var ladder = 0; ladder < repeats; ladder++)
                {
                var wonOn = 0;
                for (var attempt = 0; attempt < maxTries[challenge]; attempt++)
                {
                    var plans = LadderSigilPlans[challenge];
                    GameSession.DevChallengeSigilPlan = plans[attempt % plans.Length];
                    GameSession.DevSmartJitter = attempt == 0 ? 0f : 0.3f;
                    GameSession.DevSmartJitterSeed = 101 + attempt + ladder * 1000;
                    session.RefundAndResetUpgrades();
                    yield return null;
                    session.DevSpendBudgetSmartly();
                    session.DevPlaceSmartTowers();
                    yield return null;
                    var towerSpots = new List<string>();
                    foreach (var tower in Object.FindFirstObjectByType<TowerManager>().Towers)
                    {
                        towerSpots.Add($"({tower.transform.position.x:F0}, {tower.transform.position.z:F0})");
                    }

                    Debug.Log($"LADDER {name} try {attempt + 1}: bought {session.DevPurchasedSummary()}; towers {string.Join(" ", towerSpots)}");
                    Random.InitState(1000 + attempt * 7919 + ladder * 104729);
                    session.StartLevel();
                    Assert.That(session.IsRunning, Is.True, $"{name} would not start: {session.ChallengeStartBlockReason}");
                    var seconds = 0f;
                    while (!session.Finished && seconds < 240f)
                    {
                        yield return null;
                        seconds += Time.deltaTime;
                    }

                    var won = session.Won;
                    Debug.Log($"LADDER {name} ladder {ladder + 1} try {attempt + 1}: {(won ? "WON" : "lost")} after {seconds:F1} s, kills {session.EnemiesKilled}, {session.LastChallengeResult}");
                    session.ResetToPlanning();
                    yield return null;
                    if (won)
                    {
                        wonOn = attempt + 1;
                        break;
                    }
                }

                wonOns.Add(wonOn);
                Debug.Log($"LADDER {name} ladder {ladder + 1}: {(wonOn > 0 ? $"won on try {wonOn}" : $"not won in {maxTries[challenge]} tries")}");
                }

                // A ladder that is never won counts as one try past the last.
                var mean = 0f;
                foreach (var value in wonOns)
                {
                    mean += value > 0 ? value : maxTries[challenge] + 1;
                }

                mean /= wonOns.Count;
                summary.Add($"{name}: tries {string.Join(",", wonOns.ConvertAll(v => v > 0 ? v.ToString() : "x"))}, mean {mean:F1}");
                session.SelectChallenge(challenge);
                yield return null;
            }

            Debug.Log($"LADDER RESULT: {string.Join("; ", summary)}");
        }

        [UnityTest, Timeout(3600000), Explicit("Plays every level 1 challenge many times; takes minutes.")]
        public IEnumerator ChallengeSetups_WinRate()
        {
            PrehistoricTowerTests.RequireComputeShaders();
            var profilePath = Path.Combine(Application.persistentDataPath, "profile.json");
            var files = new List<string>(Directory.GetFiles(Application.persistentDataPath, "challenge_*.json"));
            existedBefore.AddRange(files);
            if (File.Exists(profilePath))
            {
                files.Add(profilePath);
            }

            foreach (var file in files)
            {
                savedFiles[file] = File.ReadAllBytes(file);
            }

            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            yield return null;
            var session = Object.FindFirstObjectByType<GameSession>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            Assert.That(session != null && router != null, Is.True, "The Main scene is missing a part.");
            session.SelectLevel("level_01");
            yield return null;
            router.enabled = false;
            typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, default(GameInputState));
            if (!session.Profile.clearedLevelIds.Contains("level_01"))
            {
                session.Profile.clearedLevelIds.Add("level_01");
            }

            Assert.That(session.ChallengesUnlocked, Is.True);
            if (!session.DevAutoActiveEnabled)
            {
                session.ToggleDevAutoActive();
            }

            Time.captureFramerate = FramesPerGameSecond;
            var runs = int.TryParse(System.Environment.GetEnvironmentVariable("RUNS"), out var parsedRuns) ? parsedRuns : 20;
            var only = int.TryParse(System.Environment.GetEnvironmentVariable("CHALLENGE_ONLY"), out var parsedOnly) ? parsedOnly : -1;
            for (var challenge = 0; challenge < session.Challenges.Length; challenge++)
            {
                if (only >= 0 && challenge != only)
                {
                    continue;
                }

                session.SelectChallenge(challenge);
                yield return null;
                Assert.That(session.InChallenge, Is.True);
                // A fresh plan each time: refund what an earlier run left, then spend like the bot.
                session.RefundAndResetUpgrades();
                yield return null;
                session.DevSpendBudgetSmartly();
                Debug.Log($"CHALLENGE {session.Challenges[challenge].displayName} bought: {session.DevPurchasedSummary()}");
                session.DevPlaceSmartTowers();
                yield return null;
                var name = session.Challenges[challenge].displayName;
                // CAPTURE_LAYOUT=1: where the bot put its towers, as a picture and as TOWER lines,
                // and a second picture 25 s into the first run (user, 2026-11-19).
                var captureLayout = System.Environment.GetEnvironmentVariable("CAPTURE_LAYOUT") == "1";
                Camera shotCamera = null;
                RenderTexture shotTarget = null;
                Texture2D shotTexture = null;
                if (captureLayout)
                {
                    foreach (var tower in Object.FindFirstObjectByType<TowerManager>().Towers)
                    {
                        Debug.Log($"TOWER {name}: {tower.transform.position.x:F1}, {tower.transform.position.z:F1}");
                    }

                    shotCamera = new GameObject("Layout Camera").AddComponent<Camera>();
                    shotCamera.CopyFrom(Camera.main);
                    shotCamera.enabled = false;
                    shotTarget = new RenderTexture(StyleLowPolyTests.Width, StyleLowPolyTests.Height, 24) { antiAliasing = 4 };
                    shotTexture = new Texture2D(StyleLowPolyTests.Width, StyleLowPolyTests.Height, TextureFormat.RGB24, false);
                    shotCamera.targetTexture = shotTarget;
                    yield return StyleLowPolyTests.Capture(shotCamera, shotTarget, shotTexture, $"Logs/Captures/Challenges/{session.Challenges[challenge].id}_layout.png");
                }

                var wins = 0;
                var kills = 0;
                for (var run = 0; run < runs; run++)
                {
                    Random.InitState(1000 + run * 7919);
                    session.StartLevel();
                    Assert.That(session.IsRunning, Is.True, $"{name} would not start: {session.ChallengeStartBlockReason}");
                    var seconds = 0f;
                    var shotTaken = false;
                    while (!session.Finished && seconds < 240f)
                    {
                        if (shotCamera != null && run == 0 && !shotTaken && seconds >= 25f)
                        {
                            shotTaken = true;
                            CavemenLevelTwoCaptureTests.DrawHorde(Object.FindFirstObjectByType<HordeEnemyManager>());
                            yield return StyleLowPolyTests.Capture(shotCamera, shotTarget, shotTexture, $"Logs/Captures/Challenges/{session.Challenges[challenge].id}_run.png");
                        }
                        else
                        {
                            yield return null;
                        }

                        seconds += Time.deltaTime;
                    }

                    wins += session.Won ? 1 : 0;
                    kills += session.EnemiesKilled;
                    Debug.Log($"CHALLENGE {name} run {run + 1}: {(session.Won ? "WON" : "lost")} after {seconds:F1} s, kills {session.EnemiesKilled}");
                    session.ResetToPlanning();
                    yield return null;
                }

                var rate = wins / (float)runs;
                Debug.Log($"CHALLENGE {name}: won {wins} of {runs} ({rate * 100f:F0}%), about {(wins > 0 ? (1f / rate).ToString("F1") : "never")} tries, " +
                          $"{kills / (float)runs:F0} kills a run");
                session.SelectChallenge(challenge);
                yield return null;
            }
        }
    }
}
