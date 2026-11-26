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
    /// Level 2, the stone gorge (Handoff 2026-11-22): pictures of the empty map from the game's
    /// camera and of the horde 6, 12, 18 and 30 s (the brutes) into a run without towers, and when the first goblin
    /// reaches the wall (expected about 20 s: 80 m at 4 m/s). Both entrances must be used.
    /// Pictures in Logs/Captures/LevelTwo/. The player's saves are put back afterwards.
    /// </summary>
    public sealed class LevelTwoMapCaptureTests
    {
        private readonly Dictionary<string, byte[]> savedFiles = new();
        private readonly List<string> existedBefore = new();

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
        public IEnumerator StoneGorge_TwoEntrancesMergeAndReachTheWall()
        {
            PrehistoricTowerTests.RequireComputeShaders();
            foreach (var file in Directory.GetFiles(Application.persistentDataPath, "*.json"))
            {
                existedBefore.Add(file);
                savedFiles[file] = File.ReadAllBytes(file);
            }

            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            yield return null;
            var session = Object.FindFirstObjectByType<GameSession>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            Assert.That(session != null && router != null, Is.True, "The Main scene is missing a part.");
            router.enabled = false;
            typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, default(GameInputState));
            Assert.That(session.SelectLevel("level_02"), Is.True, "Level 2 could not be selected.");
            yield return null;
            yield return null;

            var shotCamera = new GameObject("Map Camera").AddComponent<Camera>();
            shotCamera.CopyFrom(Camera.main);
            shotCamera.enabled = false;
            var target = new RenderTexture(StyleLowPolyTests.Width, StyleLowPolyTests.Height, 24) { antiAliasing = 4 };
            var texture = new Texture2D(StyleLowPolyTests.Width, StyleLowPolyTests.Height, TextureFormat.RGB24, false);
            shotCamera.targetTexture = target;
            yield return StyleLowPolyTests.Capture(shotCamera, target, texture, "Logs/Captures/LevelTwo/stone_gorge_map.png");

            Time.captureFramerate = 20;
            Random.InitState(2026);
            session.StartLevel();
            Assert.That(session.IsRunning, Is.True, "Level 2 would not start.");
            var horde = Object.FindFirstObjectByType<HordeEnemyManager>();
            var wall = LevelWall.Active;
            var wallHealth = wall != null ? wall.CurrentHealth : 0f;
            var seconds = 0f;
            var firstWallHit = -1f;
            var shots = new[] { 6f, 12f, 18f, 30f };
            var next = 0;
            while (!session.Finished && seconds < 60f)
            {
                if (next < shots.Length && seconds >= shots[next])
                {
                    CavemenLevelTwoCaptureTests.DrawHorde(horde);
                    yield return StyleLowPolyTests.Capture(shotCamera, target, texture, $"Logs/Captures/LevelTwo/stone_gorge_{shots[next]:0}s.png");
                    next++;
                }
                else
                {
                    yield return null;
                }

                seconds += Time.deltaTime;
                if (firstWallHit < 0f && wall != null && wall.CurrentHealth < wallHealth)
                {
                    firstWallHit = seconds;
                }
            }

            Debug.Log($"GORGE first wall hit {firstWallHit:F1} s, finished {session.Finished} after {seconds:F1} s, kills {session.EnemiesKilled}");
            Assert.That(firstWallHit, Is.GreaterThan(15f).And.LessThan(30f), "The first goblin should reach the wall in about 20 s.");
        }
    }
}
