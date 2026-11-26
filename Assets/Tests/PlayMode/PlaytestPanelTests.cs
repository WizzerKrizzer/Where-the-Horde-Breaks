using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TowerDefense.Data;
using TowerDefense.Input;
using TowerDefense.Runtime;
using TowerDefense.Save;
using TowerDefense.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TowerDefense.Tests
{
    /// <summary>
    /// The playtest panel (user, 2026-11-26): a new playthrough starts from nothing, tries are
    /// counted per level and challenge, going back to "before level 2" keeps what was bought
    /// before it, undo takes the reset back. Pictures in Logs/Captures/Playtest/.
    /// The player's saves are put back afterwards.
    /// </summary>
    public sealed class PlaytestPanelTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly Dictionary<string, byte[]> savedFiles = new();
        private readonly List<string> existedBefore = new();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            PlaytestLogStore.ForceEnabled = false;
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

        [UnityTest, Timeout(300000)]
        public IEnumerator Playthrough_CountsTriesAndGoesBackBeforeLevelTwo()
        {
            PrehistoricTowerTests.RequireComputeShaders();
            foreach (var file in Directory.GetFiles(Application.persistentDataPath, "*.json"))
            {
                existedBefore.Add(file);
                savedFiles[file] = File.ReadAllBytes(file);
            }

            File.Delete(Path.Combine(Application.persistentDataPath, PlaytestLogStore.FileName));
            PlaytestLogStore.ForceEnabled = true;
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            var session = Object.FindFirstObjectByType<GameSession>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            var hud = Object.FindFirstObjectByType<RuntimeHud>();
            router.enabled = false;
            typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, default(GameInputState));

            Assert.That(session.StartNewPlaythrough(), Is.True);
            Assert.That(session.Level.id, Is.EqualTo("level_01"));
            Assert.That(session.Profile.purchasedUpgradeIds, Is.Empty, "A new playthrough starts with nothing bought.");

            // Level 1: two losses, then a win.
            yield return Lose(session);
            yield return Lose(session);
            yield return Win(session);
            BuyAnything(session, 3);

            // The first challenge: a loss and a win; then back to the level.
            var challengeKey = $"level_01/{session.Challenges[0].id}";
            session.SelectChallenge(0);
            Assert.That(session.InChallenge, Is.True, "The challenge did not open.");
            yield return Lose(session);
            yield return Win(session);
            session.ContinueAfterWin();
            Assert.That(session.InChallenge, Is.False);

            // Level 2: three losses.
            BuyAnything(session, 2);
            var boughtBeforeLevelTwo = new List<string>(session.Profile.purchasedUpgradeIds);
            Assert.That(session.SelectLevel("level_02"), Is.True);
            yield return Lose(session);
            yield return Lose(session);
            yield return Lose(session);

            var log = session.Playtest;
            Assert.That(log.FindStage("level_01").attempts, Is.EqualTo(3));
            Assert.That(log.FindStage("level_01").firstWinAttempt, Is.EqualTo(3));
            Assert.That(log.FindStage(challengeKey)?.firstWinAttempt, Is.EqualTo(2), "The challenge's tries are counted on their own.");
            Assert.That(log.FindStage("level_02").attempts, Is.EqualTo(3));
            Assert.That(log.checkpoints.Count, Is.EqualTo(3), "One point before each stage.");
            yield return CapturePanel(hud, "1_after_level_two_tries");

            // Buy more, then go back to before level 2: what was bought before it stays, the rest goes.
            BuyAnything(session, 4);
            var boughtAfter = new List<string>(session.Profile.purchasedUpgradeIds);
            Assert.That(boughtAfter.Count, Is.GreaterThan(boughtBeforeLevelTwo.Count));
            Assert.That(session.RestorePlaytestCheckpoint("level_02"), Is.True);
            Assert.That(session.Level.id, Is.EqualTo("level_02"));
            Assert.That(session.Profile.purchasedUpgradeIds, Is.EqualTo(boughtBeforeLevelTwo));
            Assert.That(session.Profile.clearedLevelIds, Does.Contain("level_01"));
            Assert.That(log.FindStage("level_02"), Is.Null, "Level 2's tries start again.");
            Assert.That(log.FindStage("level_01").attempts, Is.EqualTo(3), "Level 1's tries are kept.");
            Assert.That(log.FindPreviousStage("level_02")?.attempts, Is.EqualTo(3), "The old tries are kept as last time.");
            yield return Lose(session);
            yield return CapturePanel(hud, "2_after_going_back_to_level_two");

            // Undo puts the bought ranks and level 2's tries back.
            Assert.That(session.UndoPlaytestReset(), Is.True);
            Assert.That(session.Profile.purchasedUpgradeIds, Is.EqualTo(boughtAfter));
            Assert.That(session.Playtest.FindStage("level_02").attempts, Is.EqualTo(3));

            // Back before the challenge: it is picked again, with its setup as it was.
            Assert.That(session.RestorePlaytestCheckpoint(challengeKey), Is.True);
            Assert.That(session.InChallenge, Is.True);
            Assert.That(session.Playtest.FindStage(challengeKey), Is.Null);

            // Back before level 1 is a clean start.
            Assert.That(session.RestorePlaytestCheckpoint("level_01"), Is.True);
            Assert.That(session.InChallenge, Is.False);
            Assert.That(session.Level.id, Is.EqualTo("level_01"));
            Assert.That(session.Profile.purchasedUpgradeIds, Is.Empty);
            Assert.That(session.Profile.clearedLevelIds, Is.Empty);
            Assert.That(Directory.GetFiles(Application.persistentDataPath, PlaytestLogStore.ChallengeFilePattern), Is.Empty);
            yield return CapturePanel(hud, "3_back_to_the_start");
        }

        private static IEnumerator Lose(GameSession session)
        {
            if (!session.IsPlanning)
            {
                session.ResetToPlanning();
            }

            session.StartLevel();
            Assert.That(session.IsRunning, Is.True, $"{session.Level.id} would not start.");
            yield return null;
            session.SurrenderRun();
            yield return null;
            session.ResetToPlanning();
        }

        private static IEnumerator Win(GameSession session)
        {
            if (!session.IsPlanning)
            {
                session.ResetToPlanning();
            }

            session.StartLevel();
            Assert.That(session.IsRunning, Is.True, $"{session.Level.id} would not start.");
            yield return null;
            typeof(GameSession).GetMethod("Finish", Private).Invoke(session, new object[] { true });
            Assert.That(session.Won, Is.True);
            yield return null;
        }

        private static void BuyAnything(GameSession session, int ranks)
        {
            session.AddCurrency(CurrencyType.KillEssence, 2000);
            for (var bought = 0; bought < ranks;)
            {
                var any = false;
                foreach (var node in session.UpgradeNodes)
                {
                    if (bought < ranks && session.CanPurchaseUpgrade(node.id) && session.TryPurchaseUpgrade(node.id))
                    {
                        bought++;
                        any = true;
                    }
                }

                Assert.That(any, Is.True, "Nothing could be bought.");
            }
        }

        private static IEnumerator CapturePanel(RuntimeHud hud, string name)
        {
            const int width = 1920;
            const int height = 1080;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var cameraObject = new GameObject("PlaytestShotCamera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.1f, 0.08f);
            camera.targetTexture = target;
            camera.enabled = false;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 10f;
            const int uiLayer = 5;
            cameraObject.transform.position = new Vector3(0f, -5000f, 0f);
            camera.cullingMask = 1 << uiLayer;
            var canvas = hud.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1f;
            foreach (var child in hud.GetComponentsInChildren<Transform>(true))
            {
                child.gameObject.layer = uiLayer;
            }

            yield return null;
            typeof(RuntimeHud).GetMethod("SetPlaytestPanelVisible", Private).Invoke(hud, new object[] { true });
            foreach (var child in hud.GetComponentsInChildren<Transform>(true))
            {
                child.gameObject.layer = uiLayer;
            }

            yield return null;
            Canvas.ForceUpdateCanvases();
            camera.Render();
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            texture.Apply();
            RenderTexture.active = null;
            var folder = Path.Combine(Application.dataPath, "..", "Logs", "Captures", "Playtest");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, name + ".png"), texture.EncodeToPNG());
            Object.Destroy(texture);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            Object.Destroy(cameraObject);
            target.Release();
            typeof(RuntimeHud).GetMethod("SetPlaytestPanelVisible", Private).Invoke(hud, new object[] { false });
        }
    }
}
