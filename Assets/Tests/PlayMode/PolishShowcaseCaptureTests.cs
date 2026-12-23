using System;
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
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TowerDefense.Tests
{
    /// <summary>
    /// Records 4 full 1280x720 30fps showcase clips WITH synchronized GameAudio WAV tracks
    /// into Logs/Captures/PolishShowcase (then muxed to MP4 via ffmpeg):
    ///   01_skill_tree_and_menus
    ///   02_prehistoric_map_and_cave
    ///   03_combat_reticle_and_effects
    ///   04_victory_and_defeat
    /// </summary>
    public sealed class PolishShowcaseCaptureTests
    {
        private const int Width = 1280;
        private const int Height = 720;
        private const int Fps = 30;
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private readonly Dictionary<string, byte[]> savedFiles = new();
        private readonly List<string> existedBefore = new();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            Time.captureFramerate = 0;
            EffectsQuality.Set(EffectsQuality.Level.Full);
            GameAudio.Muted = false;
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

        [UnityTest, Explicit("Records UI/UX & Polish showcase videos with audio."), Timeout(900000)]
        public IEnumerator RecordPolishShowcase()
        {
            PrehistoricTowerTests.RequireComputeShaders();
            foreach (var file in Directory.GetFiles(Application.persistentDataPath, "*.json"))
            {
                existedBefore.Add(file);
                savedFiles[file] = File.ReadAllBytes(file);
            }

            var rootDir = Path.Combine(Application.dataPath, "..", "Logs", "Captures", "PolishShowcase");
            if (Directory.Exists(rootDir))
            {
                Directory.Delete(rootDir, true);
            }
            Directory.CreateDirectory(rootDir);

            EffectsQuality.Set(EffectsQuality.Level.Full);
            GameAudio.Muted = false;

            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;

            var session = Object.FindFirstObjectByType<GameSession>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            var hud = Object.FindFirstObjectByType<RuntimeHud>();
            var activeWeapon = Object.FindFirstObjectByType<ActiveWeaponController>();
            var towers = Object.FindFirstObjectByType<TowerManager>();

            router.enabled = false;
            typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, default(GameInputState));

            // Fixed 30fps deterministic capture so animations and audio stay 100% locked in sync!
            Time.captureFramerate = Fps;
            var recorder = new VideoRecorder(hud, Width, Height, Fps);

            try
            {
                // =========================================================================
                // VIDEO 1: Skill Tree, Branch Unlock, Maxing, Error Shake & Top-Bar Controls
                // =========================================================================
                session.StartNewPlaythrough();
                session.Profile.clearedLevelIds.Add("level_01");
                session.AddCurrency(CurrencyType.KillEssence, 900);
                session.AddCurrency(CurrencyType.VictorySigil, 2);
                session.ResetToPlanning();
                yield return null;

                recorder.BeginClip(rootDir, "01_skill_tree_and_menus");
                yield return recorder.CaptureSeconds(0.5f);

                // Toggle top-bar FX button: FULL -> MED -> MIN -> FULL
                var fxBtn = FindButton("EffectsToggle");
                for (var i = 0; i < 3; i++)
                {
                    if (fxBtn != null)
                    {
                        GameAudio.PlayClick();
                        UiPunch.Ensure(fxBtn.gameObject)?.PunchScale(0.14f, 0.22f);
                        fxBtn.onClick.Invoke();
                    }
                    yield return recorder.CaptureSeconds(0.45f);
                }

                // Open and close Pause menu (animated panel + audio)
                Invoke(hud, "SetPausePanelVisible", true);
                yield return recorder.CaptureSeconds(0.65f);
                Invoke(hud, "SetPausePanelVisible", false);
                yield return recorder.CaptureSeconds(0.35f);

                // Open Skill Tree
                Invoke(hud, "SetUpgradePanelVisible", true);
                yield return recorder.CaptureSeconds(0.55f);

                // Buy consecutive ranks on the first affordable multi-rank node (Duolingo pitch progression + max burst!)
                var nodes = session.UpgradeNodes;
                SkillNodeDefinition statNode = null;
                SkillNodeDefinition unlockNode = null;
                SkillNodeDefinition expensiveNode = null;

                for (var i = 0; i < nodes.Count; i++)
                {
                    var n = nodes[i];
                    if (statNode == null && n.maxRanks >= 3 && session.CanPurchaseUpgrade(n.id))
                    {
                        statNode = n;
                    }
                    if (unlockNode == null && n.maxRanks == 1 && session.CanPurchaseUpgrade(n.id) &&
                        (n.id.Contains("unlock") || n.id.Contains("cave") || n.id.Contains("mammoth") || n.id.Contains("spear")))
                    {
                        unlockNode = n;
                    }
                }

                if (statNode != null)
                {
                    var clicks = Mathf.Min(statNode.maxRanks, 5);
                    for (var r = 0; r < clicks; r++)
                    {
                        Invoke(hud, "PurchaseUpgradeNode", statNode);
                        yield return recorder.CaptureSeconds(0.38f);
                    }
                }

                // Unlock a new branch / tower (energy waves along links + child nodes popping in!)
                if (unlockNode != null)
                {
                    Invoke(hud, "PurchaseUpgradeNode", unlockNode);
                    yield return recorder.CaptureSeconds(0.95f);
                }

                // Find a node we CANNOT afford to demonstrate error shake + knock!
                for (var i = 0; i < nodes.Count; i++)
                {
                    var n = nodes[i];
                    if (!session.CanPurchaseUpgrade(n.id) && session.GetUpgradeRank(n.id) < session.GetUpgradeMaxRank(n.id) &&
                        GameObject.Find($"Node_{n.id}") != null)
                    {
                        expensiveNode = n;
                        break;
                    }
                }

                if (expensiveNode != null)
                {
                    Invoke(hud, "PurchaseUpgradeNode", expensiveNode);
                    yield return recorder.CaptureSeconds(0.55f);
                }

                // Close Skill Tree
                Invoke(hud, "SetUpgradePanelVisible", false);
                yield return recorder.CaptureSeconds(0.45f);
                recorder.EndClip();

                // =========================================================================
                // VIDEO 2: Prehistoric Terrain, Organic Road, Teal River, Trees & Cave Hearth
                // =========================================================================
                session.StartNewPlaythrough();
                session.Profile.clearedLevelIds.Add("level_01");
                session.AddCurrency(CurrencyType.VictorySigil, 4);
                session.AddCurrency(CurrencyType.KillEssence, 2000);
                // Unlock Cave so we can showcase the Cave + glowing hearth fire on the map!
                foreach (var n in session.UpgradeNodes)
                {
                    if ((n.id.Contains("cave") || n.id.Contains("mammoth") || n.id.Contains("slinger")) && session.CanPurchaseUpgrade(n.id))
                    {
                        session.TryPurchaseUpgrade(n.id);
                    }
                }
                session.ResetToPlanning();
                yield return null;

                // Try placing a Cave beside the road if available
                Vector3 caveSpot = new Vector3(0f, 0f, 3.2f);
                if (towers != null && towers.AvailableTowers != null)
                {
                    for (var i = 0; i < towers.AvailableTowers.Count; i++)
                    {
                        var td = towers.AvailableTowers[i];
                        if (td.id.Contains("cave") || td.displayName.ToLowerInvariant().Contains("cave"))
                        {
                            for (var x = -6f; x <= 10f; x += 1.5f)
                            {
                                for (var z = 2.5f; z <= 7.5f; z += 1.2f)
                                {
                                    var candidate = new Vector3(x, 0f, z);
                                    if (towers.TryPlace(td, candidate))
                                    {
                                        caveSpot = candidate;
                                        x = 999f;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                }

                var mainCam = Camera.main;
                var origCamPos = mainCam.transform.position;
                var origCamRot = mainCam.transform.rotation;
                var camController = mainCam.GetComponent<TopDownCameraController>();
                if (camController != null) camController.enabled = false;

                recorder.BeginClip(rootDir, "02_prehistoric_map_and_cave");
                // 5.5s smooth camera sweep: river & steppe -> road & trees -> closeup of cave hearth fire
                const int mapFrames = 165;
                for (var f = 0; f < mapFrames; f++)
                {
                    var t = f / (float)(mapFrames - 1);
                    if (t < 0.55f)
                    {
                        var u = t / 0.55f;
                        var pos = Vector3.Lerp(new Vector3(-16f, 20f, -15f), new Vector3(6f, 24f, -8f), u);
                        var look = Vector3.Lerp(new Vector3(-10f, 0f, -6f), new Vector3(2f, 0f, 1f), u);
                        mainCam.transform.position = pos;
                        mainCam.transform.LookAt(look);
                    }
                    else
                    {
                        var u = (t - 0.55f) / 0.45f;
                        var smoothU = u * u * (3f - 2f * u);
                        var pos = Vector3.Lerp(new Vector3(6f, 24f, -8f), caveSpot + new Vector3(4.5f, 7.5f, -7.5f), smoothU);
                        var look = Vector3.Lerp(new Vector3(2f, 0f, 1f), caveSpot + Vector3.up * 0.8f, smoothU);
                        mainCam.transform.position = pos;
                        mainCam.transform.LookAt(look);
                    }
                    yield return recorder.CaptureFrame();
                }
                recorder.EndClip();

                mainCam.transform.SetPositionAndRotation(origCamPos, origCamRot);
                if (camController != null) camController.enabled = true;

                // =========================================================================
                // VIDEO 3: Battle Start, osu! Spear Reload Reticle, Combat Effects & Audio
                // =========================================================================
                // Buy heavy spear / crit upgrades if available for juicy effects
                foreach (var n in session.UpgradeNodes)
                {
                    if ((n.id.Contains("spear") || n.id.Contains("heavy") || n.id.Contains("crit")) && session.CanPurchaseUpgrade(n.id))
                    {
                        session.TryPurchaseUpgrade(n.id);
                    }
                }
                session.ResetToPlanning();
                yield return null;

                recorder.BeginClip(rootDir, "03_combat_reticle_and_effects");
                yield return recorder.CaptureSeconds(0.35f);

                // Trigger START BATTLE (war drum + horn!)
                GameAudio.PlayBattleStart();
                session.StartLevel();

                // Simulate active pointer aiming + rhythmic spear firing + combat VFX showcase for 6.0s
                const int combatFrames = 180;
                for (var f = 0; f < combatFrames; f++)
                {
                    var sec = f / (float)Fps;
                    var aimX = Mathf.Lerp(-12f, 6f, Mathf.PingPong(sec * 0.35f, 1f));
                    var aimZ = Mathf.Sin(sec * 1.4f) * 1.8f;
                    var aimWorld = new Vector3(aimX, 0f, aimZ);
                    var fireNow = f % 24 == 10;
                    var state = new GameInputState
                    {
                        PointerWorld = aimWorld,
                        FireActive = fireNow,
                        FireHeld = fireNow
                    };
                    typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, state);

                    // Trigger signature combat VFX + audio showcases at clear moments
                    if (f == 45)
                    {
                        SpecialEffectVisuals.SpawnSpearShock(new Vector3(-4f, 0f, 0f), 2.4f);
                        GameAudio.PlaySpearHit(true);
                    }
                    else if (f == 80)
                    {
                        SpecialEffectVisuals.SpawnCritBurst(new Vector3(-1f, 0f, 0.5f));
                        SpecialEffectVisuals.SpawnImpactFlash(new Vector3(-1f, 0f, 0.5f), true);
                        GameAudio.PlaySpearHit(true);
                    }
                    else if (f == 110)
                    {
                        GameAudio.PlayMammothCharge();
                        SpecialEffectVisuals.SpawnQuake(new Vector3(2f, 0f, -0.5f), 3.4f);
                    }
                    else if (f == 145)
                    {
                        SpecialEffectVisuals.SpawnHealPulse(new Vector3(-5f, 0f, 0.2f), 2.8f);
                    }

                    yield return recorder.CaptureFrame();
                }

                typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, default(GameInputState));
                recorder.EndClip();

                // =========================================================================
                // VIDEO 4: Life Lost, Defeat Screen & Staged Victory Celebration
                // =========================================================================
                recorder.BeginClip(rootDir, "04_victory_and_defeat");
                yield return recorder.CaptureSeconds(0.35f);

                // 1) Defeat sequence (crimson flash + shake + crunch)
                session.SurrenderRun();
                yield return recorder.CaptureSeconds(1.8f);

                // 2) Reset & Victory celebration (golden flash + sparks + fanfare + reward count-up)
                session.ResetToPlanning();
                yield return recorder.CaptureSeconds(0.35f);
                session.StartLevel();
                yield return recorder.CaptureSeconds(0.25f);
                typeof(GameSession).GetMethod("Finish", Private).Invoke(session, new object[] { true });
                yield return recorder.CaptureSeconds(2.4f);
                recorder.EndClip();
            }
            finally
            {
                Time.captureFramerate = 0;
                recorder.Dispose();
            }
        }

        private static void Invoke(RuntimeHud hud, string method, params object[] args)
        {
            typeof(RuntimeHud).GetMethod(method, Private)?.Invoke(hud, args);
        }

        private static Button FindButton(string name)
        {
            var go = GameObject.Find(name);
            return go != null ? go.GetComponent<Button>() : null;
        }

        private sealed class VideoRecorder : IDisposable
        {
            private readonly RuntimeHud hud;
            private readonly int width;
            private readonly int height;
            private readonly int fps;
            private readonly RenderTexture target;
            private readonly Camera uiCamera;
            private readonly Canvas canvas;
            private readonly Texture2D readback;

            private string framesDir;
            private string wavPath;
            private int frameIndex;

            public VideoRecorder(RuntimeHud hud, int width, int height, int fps)
            {
                this.hud = hud;
                this.width = width;
                this.height = height;
                this.fps = fps;

                target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
                var camObj = new GameObject("ShowcaseUiCamera");
                uiCamera = camObj.AddComponent<Camera>();
                uiCamera.clearFlags = CameraClearFlags.Nothing;
                uiCamera.targetTexture = target;
                uiCamera.enabled = false;
                uiCamera.nearClipPlane = 0.1f;
                uiCamera.farClipPlane = 10f;
                camObj.transform.position = new Vector3(0f, -5000f, 0f);
                uiCamera.cullingMask = 1 << 5;

                canvas = hud.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = uiCamera;
                canvas.planeDistance = 1f;

                readback = new Texture2D(width, height, TextureFormat.RGB24, false);
            }

            public void BeginClip(string rootDir, string clipName)
            {
                framesDir = Path.Combine(rootDir, clipName + "_frames");
                Directory.CreateDirectory(framesDir);
                wavPath = Path.Combine(rootDir, clipName + ".wav");
                frameIndex = 0;
                GameAudio.StartRecording();
                GameAudio.SetRecordingTime(0f);
            }

            public IEnumerator CaptureSeconds(float seconds)
            {
                var frames = Mathf.Max(1, Mathf.RoundToInt(seconds * fps));
                for (var i = 0; i < frames; i++)
                {
                    yield return CaptureFrame();
                }
            }

            public IEnumerator CaptureFrame()
            {
                GameAudio.SetRecordingTime(frameIndex / (float)fps);
                yield return null;

                foreach (var child in hud.GetComponentsInChildren<Transform>(true))
                {
                    child.gameObject.layer = 5;
                }

                var gameCam = Camera.main;
                if (gameCam != null)
                {
                    var prev = gameCam.targetTexture;
                    gameCam.targetTexture = target;
                    gameCam.Render();
                    gameCam.targetTexture = prev;
                }

                Canvas.ForceUpdateCanvases();
                uiCamera.Render();

                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                readback.Apply(false, false);
                RenderTexture.active = null;

                File.WriteAllBytes(Path.Combine(framesDir, $"frame_{frameIndex:D05}.jpg"), readback.EncodeToJPG(88));
                frameIndex++;
            }

            public void EndClip()
            {
                var duration = frameIndex / (float)fps;
                GameAudio.StopAndWriteWav(wavPath, duration);
            }

            public void Dispose()
            {
                if (canvas != null)
                {
                    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                }
                if (uiCamera != null) Object.Destroy(uiCamera.gameObject);
                if (readback != null) Object.Destroy(readback);
                if (target != null) target.Release();
            }
        }
    }
}
