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
    /// A tool, not a check (user, 2026-11-26: the HUD is hard to find one's way in): pictures of
    /// the game's screens at 1920x1080 with the HUD, to Logs/Captures/Hud/&lt;folder&gt;. Run it by name;
    /// HUD_SHOTS_FOLDER names the folder (default "now"). The player's saves are put back afterwards.
    /// </summary>
    public sealed class HudScreensCaptureTests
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

        [UnityTest, Explicit("Saves pictures of the HUD; run by name."), Timeout(600000)]
        public IEnumerator CaptureHudScreens()
        {
            PrehistoricTowerTests.RequireComputeShaders();
            foreach (var file in Directory.GetFiles(Application.persistentDataPath, "*.json"))
            {
                existedBefore.Add(file);
                savedFiles[file] = File.ReadAllBytes(file);
            }

            var folderName = System.Environment.GetEnvironmentVariable("HUD_SHOTS_FOLDER");
            var folder = Path.Combine(Application.dataPath, "..", "Logs", "Captures", "Hud", string.IsNullOrEmpty(folderName) ? "now" : folderName);
            Directory.CreateDirectory(folder);

            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            var session = Object.FindFirstObjectByType<GameSession>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            var hud = Object.FindFirstObjectByType<RuntimeHud>();
            router.enabled = false;
            typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, default(GameInputState));

            // A playthrough with level 1 won and a little bought, so the challenges and towers show.
            session.StartNewPlaythrough();
            session.Profile.clearedLevelIds.Add("level_01");
            session.AddCurrency(CurrencyType.KillEssence, 740);
            session.AddCurrency(CurrencyType.ChallengeToken, 2);
            var bought = 0;
            foreach (var node in session.UpgradeNodes)
            {
                if (bought < 4 && session.CanPurchaseUpgrade(node.id) && session.TryPurchaseUpgrade(node.id))
                {
                    bought++;
                }
            }

            session.ResetToPlanning();
            var shot = new HudShot(hud, folder);

            yield return shot.Take("01_planning");

            session.SelectChallenge(1);
            yield return null;
            yield return shot.Take("02_planning_challenge_picked");
            session.SelectChallenge(1);

            Invoke(hud, "ToggleStatsPanel");
            yield return shot.Take("03_stats_panel");
            Invoke(hud, "ToggleStatsPanel");

            Invoke(hud, "ToggleCodexPanel");
            yield return shot.Take("04_grimoire");
            Invoke(hud, "ToggleCodexPanel");

            Invoke(hud, "ToggleDevPanel");
            yield return shot.Take("05_dev_panel");
            Invoke(hud, "ToggleDevPanel");

            session.StartLevel();
            var until = Time.time + 6f;
            while (Time.time < until)
            {
                yield return null;
            }

            yield return shot.Take("06_running");

            typeof(RuntimeHud).GetMethod("SetPausePanelVisible", Private).Invoke(hud, new object[] { true });
            yield return shot.Take("07_paused");
            typeof(RuntimeHud).GetMethod("SetPausePanelVisible", Private).Invoke(hud, new object[] { false });

            session.SurrenderRun();
            yield return null;
            yield return shot.Take("08_defeat");

            session.ResetToPlanning();
            session.StartLevel();
            yield return null;
            typeof(GameSession).GetMethod("Finish", Private).Invoke(session, new object[] { true });
            yield return null;
            yield return shot.Take("09_victory");

            session.ResetToPlanning();
            Invoke(hud, "TogglePlaytestPanel");
            yield return shot.Take("10_playtest");
            Invoke(hud, "TogglePlaytestPanel");

            Invoke(hud, "ShowUpgradePanel");
            yield return shot.Take("11_upgrades");
            typeof(RuntimeHud).GetMethod("SetUpgradePanelVisible", Private).Invoke(hud, new object[] { false });
            shot.Dispose();
        }

        // The DEV panel adds the amount typed in, and a negative amount takes away down to zero
        // (user, 2026-12-01).
        [UnityTest, Timeout(300000)]
        public IEnumerator DevPanel_AddsTheTypedAmount()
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
            var hud = Object.FindFirstObjectByType<RuntimeHud>();
            session.StartNewPlaythrough();
            Invoke(hud, "ToggleDevPanel");
            yield return null;

            var field = GameObject.Find("DevAmountField").GetComponent<UnityEngine.UI.InputField>();
            var addSigils = GameObject.Find("AddChallengeToken").GetComponent<UnityEngine.UI.Button>();
            var before = session.Profile.GetCurrency(CurrencyType.ChallengeToken);
            field.text = "37";
            addSigils.onClick.Invoke();
            Assert.That(session.Profile.GetCurrency(CurrencyType.ChallengeToken), Is.EqualTo(before + 37));

            field.text = "-100000";
            addSigils.onClick.Invoke();
            Assert.That(session.Profile.GetCurrency(CurrencyType.ChallengeToken), Is.EqualTo(0));

            field.text = "5";
            var shotFolder = Path.Combine(Application.dataPath, "..", "Logs", "Captures", "Hud", "dev_amount");
            Directory.CreateDirectory(shotFolder);
            yield return new HudShot(hud, shotFolder).Take("dev_panel");
        }

        private static void Invoke(RuntimeHud hud, string method)
        {
            typeof(RuntimeHud).GetMethod(method, Private).Invoke(hud, null);
        }

        // Draws the game camera and the HUD over it into one 1920x1080 picture.
        public sealed class HudShot
        {
            private const int Width = 1920;
            private const int Height = 1080;
            private readonly RuntimeHud hud;
            private readonly string folder;
            private readonly RenderTexture target;
            private readonly Camera uiCamera;
            private readonly Canvas canvas;

            public HudShot(RuntimeHud hud, string folder)
            {
                this.hud = hud;
                this.folder = folder;
                target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                var cameraObject = new GameObject("HudShotCamera");
                uiCamera = cameraObject.AddComponent<Camera>();
                uiCamera.clearFlags = CameraClearFlags.Nothing;
                uiCamera.targetTexture = target;
                uiCamera.enabled = false;
                uiCamera.nearClipPlane = 0.1f;
                uiCamera.farClipPlane = 10f;
                cameraObject.transform.position = new Vector3(0f, -5000f, 0f);
                uiCamera.cullingMask = 1 << 5;
                canvas = hud.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = uiCamera;
                canvas.planeDistance = 1f;
            }

            public IEnumerator Take(string name)
            {
                foreach (var child in hud.GetComponentsInChildren<Transform>(true))
                {
                    child.gameObject.layer = 5;
                }

                yield return null;
                var game = Camera.main;
                var previous = game.targetTexture;
                game.targetTexture = target;
                game.Render();
                game.targetTexture = previous;
                Canvas.ForceUpdateCanvases();
                uiCamera.Render();
                var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                texture.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(folder, name + ".png"), texture.EncodeToPNG());
                Object.Destroy(texture);
            }

            public void Dispose()
            {
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                Object.Destroy(uiCamera.gameObject);
                target.Release();
            }
        }
    }
}
