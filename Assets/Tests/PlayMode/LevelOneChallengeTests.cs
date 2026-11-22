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
