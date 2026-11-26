using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TowerDefense.Data;
using TowerDefense.Input;
using TowerDefense.Runtime;
using TowerDefense.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TowerDefense.Tests
{
    /// <summary>
    /// SPAWN before the battle (user, 2026-11-26): goblins sent down the road while planning walk
    /// it, pay nothing and take no lives, and CLEAR THE ROAD removes them. A picture of the panel
    /// goes to Logs/Captures/Hud/now/spawn_panel.png. The player's saves are put back afterwards.
    /// </summary>
    public sealed class SpawnBeforeBattleTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly Dictionary<string, byte[]> savedFiles = new();
        private readonly List<string> existedBefore = new();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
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

        [UnityTest, Timeout(240000)]
        public IEnumerator SpawnedWhilePlanning_WalkButPayNothing()
        {
            PrehistoricTowerTests.RequireComputeShaders();
            foreach (var file in Directory.GetFiles(Application.persistentDataPath, "*.json"))
            {
                existedBefore.Add(file);
                savedFiles[file] = File.ReadAllBytes(file);
            }

            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            var session = Object.FindFirstObjectByType<GameSession>();
            var enemies = Object.FindFirstObjectByType<EnemyManager>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            var hud = Object.FindFirstObjectByType<RuntimeHud>();
            router.enabled = false;
            typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, default(GameInputState));
            session.SelectLevel("level_01");
            session.ResetToPlanning();
            yield return null;

            var goblin = session.GetDebugSpawnableEnemies()[0];
            var essence = session.Profile.GetCurrency(CurrencyType.KillEssence);
            var lives = session.Lives;
            for (var i = 0; i < 10; i++)
            {
                session.SpawnDebugEnemy(goblin);
            }

            Time.timeScale = 4f;
            var until = Time.time + 8f;
            var seen = 0;
            while (Time.time < until)
            {
                seen = Mathf.Max(seen, enemies.ActiveEnemyCount);
                yield return null;
            }

            Assert.That(session.IsPlanning, Is.True, "Spawning must not start the battle.");
            Assert.That(seen, Is.GreaterThanOrEqualTo(10), "The goblins sent should be on the road.");

            typeof(RuntimeHud).GetMethod("ToggleDebugSpawnPanel", Private).Invoke(hud, null);
            var shot = new HudScreensCaptureTests.HudShot(hud, Path.Combine(Application.dataPath, "..", "Logs", "Captures", "Hud", "now"));
            Directory.CreateDirectory(Path.Combine(Application.dataPath, "..", "Logs", "Captures", "Hud", "now"));
            yield return shot.Take("spawn_panel");
            shot.Dispose();

            // Long enough for all of them to reach the end of the road.
            until = Time.time + 60f;
            while (Time.time < until && enemies.ActiveEnemyCount > 0)
            {
                yield return null;
            }

            Time.timeScale = 1f;
            Debug.Log($"SPAWN PLANNING seen {seen}, left {enemies.ActiveEnemyCount}, lives {lives} -> {session.Lives}, essence {essence} -> {session.Profile.GetCurrency(CurrencyType.KillEssence)}");
            Assert.That(session.Lives, Is.EqualTo(lives), "Before the battle no lives are lost.");
            Assert.That(session.Profile.GetCurrency(CurrencyType.KillEssence), Is.EqualTo(essence), "Before the battle kills pay nothing.");
            Assert.That(session.IsPlanning, Is.True);

            session.SpawnDebugEnemy(goblin);
            yield return null;
            yield return null;
            session.ResetToPlanning();
            yield return null;
            Assert.That(enemies.ActiveEnemyCount, Is.EqualTo(0), "CLEAR THE ROAD should remove them.");
        }

        [UnityTest, Timeout(240000)]
        public IEnumerator SpawnedWhilePlanning_TowersShootThem()
        {
            PrehistoricTowerTests.RequireComputeShaders();
            foreach (var file in Directory.GetFiles(Application.persistentDataPath, "*.json"))
            {
                existedBefore.Add(file);
                savedFiles[file] = File.ReadAllBytes(file);
            }

            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            var session = Object.FindFirstObjectByType<GameSession>();
            var enemies = Object.FindFirstObjectByType<EnemyManager>();
            var towers = Object.FindFirstObjectByType<TowerManager>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            router.enabled = false;
            typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, default(GameInputState));
            session.SelectLevel("level_01");
            session.ResetToPlanning();
            yield return null;

            // A few of the first tower along the road, placed the way the dev tools place them.
            var place = typeof(GameSession).GetMethod("TryPlaceDevTowerAtBestCandidate", Private);
            var tower = session.GetTowerDefinition("slingers");
            // A fresh profile has no slinger towers yet.
            towers.SetPerTypeLimitBonus(tower.id, 6);
            var placed = 0;
            for (var i = 0; i < 6; i++)
            {
                if ((bool)place.Invoke(session, new object[] { tower }))
                {
                    placed++;
                }
            }

            Assert.That(placed, Is.GreaterThan(0), "No tower could be placed.");
            var kills = 0;
            enemies.EnemyKilled += _ => kills++;
            var essence = session.Profile.GetCurrency(CurrencyType.KillEssence);
            var goblin = session.GetDebugSpawnableEnemies()[0];
            for (var i = 0; i < 10; i++)
            {
                session.SpawnDebugEnemy(goblin);
            }

            Time.timeScale = 4f;
            var until = Time.time + 60f;
            while (Time.time < until && (kills == 0 || enemies.ActiveEnemyCount > 0))
            {
                yield return null;
            }

            Time.timeScale = 1f;
            Debug.Log($"SPAWN SHOOT towers {placed} ({tower.id}), kills {kills}/10, essence {essence} -> {session.Profile.GetCurrency(CurrencyType.KillEssence)}");
            Assert.That(kills, Is.GreaterThan(0), "Towers should shoot goblins sent before the battle.");
            Assert.That(session.Profile.GetCurrency(CurrencyType.KillEssence), Is.EqualTo(essence), "Before the battle kills pay nothing.");
            Assert.That(session.IsPlanning, Is.True);
        }
    }
}
