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
    /// Clips of the camera's pitch on level 1 with one Slingers tower, 30 frames a second, Full HD
    /// (user, 2026-11-23). Frames go to Logs/Captures/CameraPitchClips/; ffmpeg makes the videos.
    /// - zoom/: the game's controller eases the pitch while the height changes in wheel steps,
    ///   in to 5 m, out to 60 m, and back;
    /// - angle_&lt;pitch&gt;/: the same 3.5 s of the horde, every frame drawn at 20 to 90 degrees.
    /// </summary>
    public sealed class CameraPitchClipTests
    {
        private const string Output = "Logs/Captures/CameraPitchClips";
        private static readonly Vector3 Tower = new(-6f, 0f, 1.5f);
        private static readonly Vector3 Focus = new(-4.5f, 0f, 2.5f);

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureFramerate = 0;
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
        }

        [UnityTest, Timeout(900000)]
        public IEnumerator LevelOne_ZoomAndAngles() => Run(new[] { 20f, 30f, 40f, 50f, 60f, 70f, 80f, 90f }, 105, true);

        // Only the zoom clip (the wheel's glide, 2026-11-23).
        [UnityTest, Timeout(900000)]
        public IEnumerator LevelOne_Zoom() => Run(new float[0], 0, true);

        // 10 s at the three pitches the user is choosing between (2026-11-23), a little higher so
        // more of the road shows. Folders long_<pitch>.
        [UnityTest, Timeout(900000)]
        public IEnumerator LevelOne_LongAngles() => Run(new[] { 50f, 60f, 70f }, 300, false, "long", 18f);

        private static IEnumerator Run(float[] pitches, int frames, bool zoom, string prefix = "angle", float viewHeight = 14f)
        {
            PrehistoricTowerTests.RequireComputeShaders();
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            yield return null;
            var session = Object.FindFirstObjectByType<GameSession>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            var towers = Object.FindFirstObjectByType<TowerManager>();
            var controller = Object.FindFirstObjectByType<TopDownCameraController>();
            session.SelectLevel("level_01");
            yield return null;
            yield return null;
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

            Assert.That(towers.TryPlace(towers.AvailableTowers[0], Tower), Is.True, "The Slingers could not be placed.");
            var camera = Camera.main;
            session.StartLevel();
            var weapon = Object.FindFirstObjectByType<ActiveWeaponController>();
            if (weapon != null)
            {
                weapon.DevAutoActiveEnabled = false;
            }

            var start = Time.time;
            while (Time.time - start < 6f)
            {
                yield return null;
            }

            Time.captureFramerate = 30;
            var target = new RenderTexture(StyleLowPolyTests.Width, StyleLowPolyTests.Height, 24) { antiAliasing = 4 };
            var texture = new Texture2D(StyleLowPolyTests.Width, StyleLowPolyTests.Height, TextureFormat.RGB24, false);
            camera.targetTexture = target;
            var horde = Object.FindFirstObjectByType<HordeEnemyManager>();

            controller.enabled = false;
            // The same moments at every pitch: each frame is drawn eight times.
            foreach (var pitch in pitches)
            {
                Directory.CreateDirectory($"{Output}/{prefix}_{pitch:F0}");
            }

            for (var frame = 0; frame < frames; frame++)
            {
                yield return null;
                CavemenLevelTwoCaptureTests.DrawHorde(horde);
                foreach (var pitch in pitches)
                {
                    controller.ViewAt(Focus, viewHeight, pitch);
                    camera.Render();
                    RenderTexture.active = target;
                    texture.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                    RenderTexture.active = null;
                    File.WriteAllBytes($"{Output}/{prefix}_{pitch:F0}/frame_{frame:D4}.png", texture.EncodeToPNG());
                }
            }


            // The controller back on for the zoom.
            controller.enabled = true;
            if (!zoom)
            {
                Time.captureFramerate = 0;
                camera.targetTexture = null;
                Object.Destroy(target);
                Object.Destroy(texture);
                yield break;
            }

            // Flicks of the wheel as a hand makes them: 8 notches, one every other frame, then a
            // pause. Positive zooms in. The controller glides the height and the pitch.
            var zoomFolder = $"{Output}/zoom";
            Directory.CreateDirectory(zoomFolder);
            controller.ViewAt(Focus, 30f);
            var wheel = new System.Collections.Generic.List<float>();
            void Pause(int frames) { for (var i = 0; i < frames; i++) wheel.Add(0f); }
            void Flick(float direction, int notches) { for (var i = 0; i < notches; i++) { wheel.Add(direction); wheel.Add(0f); } }
            Pause(20);
            Flick(1f, 4); Pause(30);
            Flick(1f, 8); Pause(40);
            Flick(-1f, 8); Pause(30);
            Flick(-1f, 8); Pause(40);
            Flick(1f, 2); Pause(20);
            Flick(1f, 2); Pause(40);
            var screenCentre = new Vector3(camera.pixelWidth * 0.5f, camera.pixelHeight * 0.5f, 0f);
            for (var frame = 0; frame < wheel.Count; frame++)
            {
                controller.Zoom(wheel[frame], screenCentre);
                yield return null;
                Debug.Log($"ZOOMCLIP {frame} height {camera.transform.position.y:F2} pitch {controller.CurrentPitch:F2}");
                CavemenLevelTwoCaptureTests.DrawHorde(horde);
                yield return StyleLowPolyTests.Capture(camera, target, texture, $"{zoomFolder}/frame_{frame:D4}.png");
            }

            Time.captureFramerate = 0;
            camera.targetTexture = null;
            Object.Destroy(target);
            Object.Destroy(texture);
        }

        private static Vector3 Ground(Camera camera)
        {
            var ray = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            return new Plane(Vector3.up, Vector3.zero).Raycast(ray, out var enter) ? ray.GetPoint(enter) : Vector3.zero;
        }
    }
}
