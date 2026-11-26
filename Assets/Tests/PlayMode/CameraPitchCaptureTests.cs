using System.Collections;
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
    /// The camera's pitch (user, 2026-11-23: less from above, and a pitch that follows the zoom, 30
    /// degrees close to 80 far). Levels 1 and 2, 12 s into a run with one Slingers tower, through
    /// the game's own camera, Full HD:
    /// - pitch_&lt;angle&gt;.png: the level's start view at fixed pitches;
    /// - zoom_&lt;height&gt;m.png: heights with the pitch the zoom gives them.
    /// Writes Logs/Captures/CameraPitch/&lt;level&gt;/.
    /// </summary>
    public sealed class CameraPitchCaptureTests
    {
        private const string Output = "Logs/Captures/CameraPitch";

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator LevelOne_Pitches() => Capture("level_01", new Vector3(-6f, 0f, 1.5f), new Vector3(-4.5f, 0f, 1.5f));

        [UnityTest, Timeout(300000)]
        public IEnumerator LevelTwo_Pitches() => Capture("level_02", new Vector3(-3f, 0f, 2f), new Vector3(0f, 0f, 2f));

        private static IEnumerator Capture(string levelId, Vector3 tower, Vector3 closeFocus)
        {
            PrehistoricTowerTests.RequireComputeShaders();
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            yield return null;
            var session = Object.FindFirstObjectByType<GameSession>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            var towers = Object.FindFirstObjectByType<TowerManager>();
            var controller = Object.FindFirstObjectByType<TopDownCameraController>();
            session.SelectLevel(levelId);
            yield return null;
            yield return null;
            Assert.That(session.Level != null && session.Level.id == levelId, Is.True, $"{levelId} is not the selected level.");
            router.enabled = false;
            typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, default(GameInputState));
            towers.RemoveAll();
            foreach (var definition in session.AllTowerDefinitions)
            {
                if (definition.id == "slingers")
                {
                    towers.SetAvailableTowers(new[] { definition });
                    towers.SetPerTypeLimitBonus("slingers", 1);
                }
            }

            towers.TryPlace(towers.AvailableTowers[0], tower);
            var camera = Camera.main;
            var startHeight = camera.transform.position.y;
            var startFocus = Ground(camera);
            var startPitch = controller.CurrentPitch;
            Debug.Log($"PITCH {levelId}: start height {startHeight:F1} m, pitch {startPitch:F1}");
            controller.enabled = false;
            session.StartLevel();
            var weapon = Object.FindFirstObjectByType<ActiveWeaponController>();
            if (weapon != null)
            {
                weapon.DevAutoActiveEnabled = false;
            }

            var start = Time.time;
            while (Time.time - start < 12f)
            {
                yield return null;
            }

            var target = new RenderTexture(StyleLowPolyTests.Width, StyleLowPolyTests.Height, 24) { antiAliasing = 4 };
            var texture = new Texture2D(StyleLowPolyTests.Width, StyleLowPolyTests.Height, TextureFormat.RGB24, false);
            var previous = camera.targetTexture;
            camera.targetTexture = target;
            var folder = $"{Output}/{levelId}";
            Directory.CreateDirectory(folder);
            Time.timeScale = 0f;
            foreach (var pitch in new[] { 45f, 60f, 75f, 80f })
            {
                controller.ViewAt(startFocus, startHeight, pitch);
                yield return Shot(camera, target, texture, $"{folder}/pitch_{pitch:F0}.png");
            }

            foreach (var height in new[] { 5f, 10f, 20f, 35f })
            {
                controller.ViewAt(Vector3.Lerp(closeFocus, startFocus, Mathf.InverseLerp(5f, 35f, height)), height);
                Debug.Log($"PITCH {levelId}: {height:F0} m gives {controller.CurrentPitch:F1} degrees");
                yield return Shot(camera, target, texture, $"{folder}/zoom_{height:F0}m_{controller.CurrentPitch:F0}deg.png");
            }

            controller.ViewAt(startFocus, startHeight);
            Debug.Log($"PITCH {levelId}: start {startHeight:F0} m gives {controller.CurrentPitch:F1} degrees");
            yield return Shot(camera, target, texture, $"{folder}/zoom_start_{startHeight:F0}m_{controller.CurrentPitch:F0}deg.png");

            Time.timeScale = 1f;
            camera.targetTexture = previous;
            Object.Destroy(target);
            Object.Destroy(texture);
        }

        private static IEnumerator Shot(Camera camera, RenderTexture target, Texture2D texture, string path)
        {
            // Two frames: the horde picks each goblin's model for the camera of the frame before.
            yield return null;
            yield return null;
            CavemenLevelTwoCaptureTests.DrawHorde(Object.FindFirstObjectByType<HordeEnemyManager>());
            yield return StyleLowPolyTests.Capture(camera, target, texture, path);
        }

        private static Vector3 Ground(Camera camera)
        {
            var ray = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            return new Plane(Vector3.up, Vector3.zero).Raycast(ray, out var enter) ? ray.GetPoint(enter) : Vector3.zero;
        }
    }
}
