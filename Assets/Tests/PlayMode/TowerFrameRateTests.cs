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
    /// One Slingers tower on level 2 must throw as often at 20, 30 and 60 frames a second (2026-11-23:
    /// the level 2 bot lost a run at 20 frames a second that it won when recorded at 30).
    /// Counts the throws in 15 game seconds while the horde is in range.
    /// </summary>
    public sealed class TowerFrameRateTests
    {
        private readonly Dictionary<string, byte[]> savedFiles = new();
        private readonly List<string> existedBefore = new();

        // The player's saves are put back afterwards.
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            foreach (var file in Directory.GetFiles(Application.persistentDataPath, "*.json"))
            {
                existedBefore.Add(file);
                savedFiles[file] = File.ReadAllBytes(file);
            }

            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureFramerate = 0;
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            foreach (var file in Directory.GetFiles(Application.persistentDataPath, "*.json"))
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

        [UnityTest, Timeout(600000)]
        public IEnumerator Slingers_ThrowAsOftenAtAnyFrameRate()
        {
            var report = new System.Text.StringBuilder();
            foreach (var multiplier in new[] { 1f, 1.64f })
            {
                var rates = new[] { 20, 30, 60 };
                var counts = new int[rates.Length];
                for (var i = 0; i < rates.Length; i++)
                {
                    var result = new int[2];
                    yield return CountThrows(rates[i], multiplier, result);
                    counts[i] = result[0];
                    report.AppendLine($"FRAMERATE x{multiplier:F2} at {rates[i]} fps: {result[0]} throws, {result[1]} kills");
                }

                // One throw either way for the window's ends (before the fix 20 frames a second
                // threw 32 to 30 frames' 39, at Quick Slings 8/8).
                var most = Mathf.Max(counts[0], Mathf.Max(counts[1], counts[2]));
                var least = Mathf.Min(counts[0], Mathf.Min(counts[1], counts[2]));
                Assert.That(most - least, Is.LessThanOrEqualTo(Mathf.Max(1, Mathf.RoundToInt(most * 0.04f))), report.ToString());
            }

            Debug.Log(report.ToString());
        }

        // Extra Slinger (2026-11-27): the level 2 bot dealt the same damage with 3 more slingers on
        // every tower as without them, with Quick Slings 8/8. More throwers must mean more throws.
        [UnityTest, Timeout(600000)]
        public IEnumerator Slingers_ExtraCrewThrowsMore()
        {
            var report = new System.Text.StringBuilder();
            var counts = new int[2];
            var crews = new[] { 0, 3 };
            for (var i = 0; i < crews.Length; i++)
            {
                var result = new int[2];
                yield return CountThrows(20, 1f, result, crews[i], 8);
                counts[i] = result[0];
                report.AppendLine($"CREW +{crews[i]} (Quick Slings 8/8): {result[0]} throws, {result[1]} kills in 15 s");
            }

            Debug.Log(report.ToString());
            Assert.That(counts[1], Is.GreaterThan(counts[0] * 1.8f), report.ToString());
        }

        private static IEnumerator CountThrows(int framesPerSecond, float multiplier, int[] result, int extraCrew = -1, int quickSlings = 0)
        {
            PrehistoricTowerTests.RequireComputeShaders();
            Time.captureFramerate = 0;
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            yield return null;
            var session = Object.FindFirstObjectByType<GameSession>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            var towers = Object.FindFirstObjectByType<TowerManager>();
            session.SelectLevel("level_02");
            yield return null;
            yield return null;
            Assert.That(session.Level != null && session.Level.id == "level_02", Is.True, "Level 2 is not the selected level.");
            router.enabled = false;
            typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, default(GameInputState));
            if (extraCrew >= 0)
            {
                // Bought the way a player does, on a fresh profile.
                session.Profile.purchasedUpgradeIds.Clear();
                session.AddCurrency(TowerDefense.Data.CurrencyType.KillEssence, 100000);
                session.AddCurrency(TowerDefense.Data.CurrencyType.ChallengeToken, 100);
                Assert.That(session.TryPurchaseUpgrade("slingers_unlock"), Is.True, "slingers_unlock");
                for (var rank = 0; rank < quickSlings; rank++)
                {
                    Assert.That(session.TryPurchaseUpgrade("slingers_speed"), Is.True, "slingers_speed");
                }

                // CREW_MAXED=1: Heavier Stones and Long Cords maxed too, as in the bot's snapshot.
                if (System.Environment.GetEnvironmentVariable("CREW_MAXED") == "1")
                {
                    while (session.TryPurchaseUpgrade("slingers_damage")) { }
                    while (session.TryPurchaseUpgrade("slingers_range")) { }
                }

                if (System.Environment.GetEnvironmentVariable("CREW_AFTER") != "1")
                {
                    for (var rank = 0; rank < extraCrew; rank++)
                    {
                        Assert.That(session.TryPurchaseUpgrade("slingers_crew"), Is.True, "slingers_crew");
                    }
                }

                yield return null;
            }

            towers.RemoveAll();
            foreach (var definition in session.AllTowerDefinitions)
            {
                if (definition.id == "slingers")
                {
                    towers.SetAvailableTowers(new[] { definition });
                    towers.SetPerTypeLimitBonus("slingers", 1);
                }
            }

            Assert.That(towers.TryPlace(towers.AvailableTowers[0], new Vector3(-3f, 0f, 2f)), Is.True, "The Slingers could not be placed.");
            // CREW_AFTER=1: the slingers are bought with the tower already standing, as with a saved layout.
            if (extraCrew > 0 && System.Environment.GetEnvironmentVariable("CREW_AFTER") == "1")
            {
                for (var rank = 0; rank < extraCrew; rank++)
                {
                    Assert.That(session.TryPurchaseUpgrade("slingers_crew"), Is.True, "slingers_crew");
                }

                yield return null;
            }
            Time.captureFramerate = framesPerSecond;
            session.StartLevel();
            var weapon = Object.FindFirstObjectByType<ActiveWeaponController>();
            if (weapon != null)
            {
                weapon.DevAutoActiveEnabled = false;
            }

            var tower = Object.FindFirstObjectByType<TowerActor>();
            var start = Time.time;
            var counting = false;
            var killsAtStart = 0;
            while (Time.time - start < 23f)
            {
                tower.SetFireRateMultiplier(multiplier);
                if (!counting && Time.time - start >= 8f)
                {
                    counting = true;
                    TowerActor.TestThrowStarts = 0;
                    killsAtStart = session.EnemiesKilled;
                }

                yield return null;
            }

            result[0] = TowerActor.TestThrowStarts;
            result[1] = session.EnemiesKilled - killsAtStart;
            Time.captureFramerate = 0;
        }
    }
}
