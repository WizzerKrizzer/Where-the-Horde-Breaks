using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using TowerDefense.Data;
using TowerDefense.Runtime;
using TowerDefense.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace TowerDefense.Tests
{
    /// <summary>
    /// Records 5 in-game showcase videos of the 3D Prehistoric Shaman to Logs/Captures/ShamanShowcase:
    ///   01_walk_and_crowd      - Monster Walk + jostling inside a crowd of Goblins & Brutes
    ///   02_heal_explosion      - Stopping in place, Sword Shout cast, and green healing explosion
    ///   03_laser_attack        - Ranged shaman_attack firing light-blue laser beams at Cavemen
    ///   04_deaths_and_staff    - All 3 directional deaths (back, forward, blown) + 3D staff drop
    ///   05_closeup_orbit       - Low close-up orbiting view of the stylized Shaman & 3D staff
    /// </summary>
    public sealed class ShamanShowcaseCaptureTests
    {
        private const string Output = "Logs/Captures/ShamanShowcase";
        private readonly List<Object> cleanup = new();
        private readonly List<Renderer> hidden = new();

        private sealed class Shot
        {
            public string Name;
            public float Width = 5.2f;
            public int Runners;
            public int Brutes;
            public int Shamans = 2;
            public float SpawnInterval = 0.08f;
            public int Burst = 4;
            public float WarmUp = 2.0f;
            public float Seconds = 5.5f;
            public bool FollowShamans = true;
            public float FollowUntil = float.MaxValue;
            public float FixedAt = 16f;
            public Func<float, float> Height;
            public Func<float, Vector3, Vector3, (Vector3 from, Vector3 look)> Free;
            public Action<PrehistoricTowerTests.World, TowerDefinition> Setup;
            public Action<PrehistoricTowerTests.World, float, Vector3> Each;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            AlliedUnitActor.TestHealthMultiplier = 1f;
            ShamanVisual.ClearAll();
            yield return Clean();
            foreach (var r in hidden)
            {
                if (r != null) r.enabled = true;
            }
            hidden.Clear();
        }

        [UnityTest, Timeout(1800000), Explicit("Records Shaman showcase videos to Logs/Captures/ShamanShowcase.")]
        public IEnumerator RecordShamanShowcase()
        {
            PrehistoricTowerTests.RequireComputeShaders();
            Assert.That(ShamanVisual.IsAvailable, Is.True, "Resources/Mixamo/shaman.fbx is missing.");

            foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            {
                foreach (var r in root.GetComponentsInChildren<Renderer>())
                {
                    if (r.enabled)
                    {
                        r.enabled = false;
                        hidden.Add(r);
                    }
                }
            }

            foreach (var other in Camera.allCameras)
            {
                other.enabled = false;
            }

            var camObj = new GameObject("ShamanShowcaseCamera");
            var cam = camObj.AddComponent<Camera>();
            cam.enabled = false;
            cam.fieldOfView = CavemenLevelTwoCaptureTests.GameFieldOfView();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = PlaceholderPalette.Background;
            cam.farClipPlane = 1000f;
            camObj.tag = "MainCamera";

            var target = new RenderTexture(1280, 720, 24) { antiAliasing = 4 };
            var texture = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            cam.targetTexture = target;

            foreach (var shot in BuildShots())
            {
                yield return Record(shot, cam, target, texture);
                yield return Clean();
            }

            Object.Destroy(target);
            Object.Destroy(texture);
            Object.Destroy(camObj);
        }

        private static List<Shot> BuildShots()
        {
            var shots = new List<Shot>();

            // 1. Walking & jostling inside a mixed horde crowd
            shots.Add(new Shot
            {
                Name = "01_walk_and_crowd",
                Width = 4.6f,
                Runners = 45,
                Brutes = 5,
                Shamans = 4,
                Burst = 8,
                WarmUp = 2.6f,
                Seconds = 5.0f,
                Height = _ => 5.6f
            });

            // 2. Stopping in place + Sword Shout + spectacular green heal explosion
            var healedWound1 = false;
            var healedWound2 = false;
            shots.Add(new Shot
            {
                Name = "02_heal_explosion",
                Width = 5.0f,
                Runners = 22,
                Brutes = 4,
                Shamans = 2,
                Burst = 10,
                WarmUp = 1.6f,
                Seconds = 5.5f,
                Height = _ => 5.8f,
                Each = (world, t, focus) =>
                {
                    if (!healedWound1 && t >= 0.35f)
                    {
                        healedWound1 = true;
                        // Non-lethal wound right around the Shamans so nearby Goblins & Brutes stay alive and trigger a big heal!
                        world.Enemies.DamageInRadius(focus, 6.0f, 10f, 40, out _);
                    }
                    if (!healedWound2 && t >= 2.8f)
                    {
                        healedWound2 = true;
                        world.Enemies.DamageInRadius(focus, 6.0f, 10f, 40, out _);
                    }
                }
            });

            // 3. Ranged laser attack against Cavemen defenders
            shots.Add(new Shot
            {
                Name = "03_laser_attack",
                Width = 5.2f,
                Runners = 10,
                Brutes = 2,
                Shamans = 4,
                Burst = 16,
                WarmUp = 4.6f,
                Seconds = 6.0f,
                FollowShamans = false,
                FixedAt = 11.5f,
                Height = _ => 6.2f,
                Setup = (world, cave) =>
                {
                    AlliedUnitActor.TestHealthMultiplier = 10f;
                    var spot = world.Route.Sample(13.0f) + Vector3.forward * 4.2f;
                    world.Towers.TryPlace(cave, spot);
                }
            });

            // 4. All 3 directional deaths (back, forward, blown back) + 3D staff drop
            var wave1Done = false;
            var wave2Done = false;
            var wave3Done = false;
            shots.Add(new Shot
            {
                Name = "04_deaths_and_staff",
                Width = 5.0f,
                Runners = 0,
                Brutes = 0,
                Shamans = 6,
                Burst = 6,
                WarmUp = 1.8f,
                Seconds = 6.2f,
                FollowShamans = true,
                FollowUntil = 3.2f,
                Height = _ => 4.8f,
                Each = (world, t, focus) =>
                {
                    if (!wave1Done && t >= 0.7f)
                    {
                        wave1Done = true;
                        // Hit from ahead (+X) -> falls backward (DeathBack) + drops staff
                        world.Horde.DamageTarget(0, 5000f, focus + Vector3.right * 20f);
                        world.Horde.DamageTarget(1, 5000f, focus + Vector3.right * 20f);
                    }
                    if (!wave2Done && t >= 2.0f)
                    {
                        wave2Done = true;
                        // Hit from behind (-X) -> falls forward (DeathForward) + drops staff
                        world.Horde.DamageTarget(2, 5000f, focus + Vector3.left * 20f);
                        world.Horde.DamageTarget(3, 5000f, focus + Vector3.left * 20f);
                    }
                    if (!wave3Done && t >= 3.3f)
                    {
                        wave3Done = true;
                        // Heavy blast right in front -> blown back (DeathBlown) + flying staff!
                        world.Enemies.Bomb(focus + Vector3.right * 0.8f, 4.5f, 15f, 5000f, 500f, 6f, 7f);
                    }
                }
            });

            // 5. Low close-up orbiting view of the stylized Shaman + Brute + Goblins
            shots.Add(new Shot
            {
                Name = "05_closeup_orbit",
                Width = 4.6f,
                Runners = 6,
                Brutes = 1,
                Shamans = 2,
                Burst = 9,
                WarmUp = 1.6f,
                Seconds = 4.8f,
                FollowShamans = true,
                Free = (t, focus, _) =>
                {
                    var angle = t * (Mathf.PI * 2f / 4.8f) - 0.6f;
                    var offset = new Vector3(Mathf.Cos(angle) * 3.6f, 1.85f, Mathf.Sin(angle) * 3.6f);
                    return (focus + offset, focus + Vector3.up * 0.85f);
                }
            });

            return shots;
        }

        private IEnumerator Record(Shot shot, Camera camera, RenderTexture target, Texture2D texture)
        {
            var (world, cave) = Build(shot);
            if (shot.Setup != null && cave != null)
            {
                shot.Setup(world, cave);
            }

            world.Enemies.BeginWave(world.Wave, world.Route, useDataHordePrototype: true);
            var started = Time.time;
            while (Time.time - started < shot.WarmUp || world.Enemies.TotalSpawned == 0)
            {
                if (Time.time - started > shot.WarmUp + 20f) break;
                yield return null;
            }

            var folder = $"{Output}/{shot.Name}";
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);

            var simulation = PrehistoricTowerTests.Simulation(world);
            var total = Mathf.Max(1, shot.Runners + shot.Brutes + shot.Shamans);
            var states = new GpuHordeSimulation.AgentState[total];
            var focus = world.Route.Sample(shot.FixedAt);
            focus.y = 0f;
            var forward = Vector3.right;
            var first = true;

            const float frameSeconds = 1f / 30f;
            Time.timeScale = 0.25f;
            var next = Time.time;
            var frames = Mathf.RoundToInt(shot.Seconds * 30f);

            for (var frame = 0; frame < frames; frame++)
            {
                while (Time.time < next)
                {
                    yield return null;
                }
                next += frameSeconds;
                var t = frame * frameSeconds;

                if (shot.FollowShamans && t < shot.FollowUntil && simulation != null)
                {
                    var count = Mathf.Min(states.Length, world.Enemies.TotalSpawned);
                    simulation.ReadStatesSynchronous(states, count);
                    var sum = Vector2.zero;
                    var alive = 0;
                    for (var i = 0; i < count; i++)
                    {
                        if (states[i].Status == 1u && (states[i].CombatFlags & GpuHordeSimulation.ShamanFlag) != 0u)
                        {
                            sum += states[i].Position;
                            alive++;
                        }
                    }
                    if (alive > 0)
                    {
                        var mid = new Vector3(sum.x / alive, 0f, sum.y / alive);
                        focus = first ? mid : Vector3.Lerp(focus, mid, 0.35f);
                        first = false;
                    }
                }

                if (shot.Height != null)
                {
                    CavemenLevelTwoCaptureTests.PlaceGameCamera(camera, focus, shot.Height(t));
                }
                else
                {
                    var (from, look) = shot.Free(t, focus, forward);
                    camera.transform.position = from;
                    camera.transform.LookAt(look);
                }

                shot.Each?.Invoke(world, t, focus);
                PrehistoricTowerTests.DrawHorde(world);
                yield return StyleLowPolyTests.Capture(camera, target, texture, $"{folder}/frame_{frame:D4}.png");
            }

            Time.timeScale = 1f;
            AlliedUnitActor.TestHealthMultiplier = 1f;
            Debug.Log($"SHAMAN SHOWCASE {shot.Name}: {frames} frames captured.");
        }

        private (PrehistoricTowerTests.World world, TowerDefinition cave) Build(Shot shot)
        {
            var content = SampleContent.Create();
            var level = Object.Instantiate(content.Level);
            cleanup.Add(level);
            var road = new[] { new Vector3(-40f, 0f, 0f), new Vector3(40f, 0f, 0f) };
            var widths = new[] { shot.Width, shot.Width };
            level.pathWaypoints = road;
            level.pathWaypointWidths = widths;
            level.secondaryPathWaypoints = null;
            level.tertiaryPathWaypoints = null;
            level.roadWidth = shot.Width;
            level.useSquarePathCorners = false;
            level.groundCenter = new Vector3(0f, -0.08f, 0f);
            level.groundSize = new Vector3(300f, 0.1f, 300f);

            EnemyDefinition runner = null;
            EnemyDefinition brute = null;
            EnemyDefinition shaman = null;
            foreach (var lvl in content.Levels)
            {
                var w = lvl?.wave;
                if (w?.entries == null) continue;
                foreach (var e in w.entries)
                {
                    if (e.enemy == null) continue;
                    if (e.enemy.id == "runner") runner ??= e.enemy;
                    else if (e.enemy.id.StartsWith("brute")) brute ??= e.enemy;
                    else if (e.enemy.healsEnemies) shaman ??= e.enemy;
                }
            }
            if (runner == null || brute == null)
            {
                foreach (var e in content.LevelOneTestWave.entries)
                {
                    if (e.enemy.id == "runner") runner ??= e.enemy;
                    else if (e.enemy.id == "brute") brute ??= e.enemy;
                }
            }

            Assert.That(shaman, Is.Not.Null, "No Shaman EnemyDefinition found in SampleContent.");
            var shamanCopy = Object.Instantiate(shaman);
            cleanup.Add(shamanCopy);
            // Slightly faster heal cadence for the showcase video so heal explosion is guaranteed on camera.
            shamanCopy.healInterval = 1.9f;

            var entries = new List<WaveEntry>();
            if (shot.Brutes > 0 && brute != null) entries.Add(new WaveEntry { enemy = brute, count = shot.Brutes });
            if (shot.Runners > 0 && runner != null) entries.Add(new WaveEntry { enemy = runner, count = shot.Runners });
            if (shot.Shamans > 0) entries.Add(new WaveEntry { enemy = shamanCopy, count = shot.Shamans });

            var wave = Object.Instantiate(content.LevelOneTestWave);
            cleanup.Add(wave);
            wave.entries = entries.ToArray();
            wave.totalEnemyCount = shot.Runners + shot.Brutes + shot.Shamans;
            wave.spawnInterval = shot.SpawnInterval;
            wave.randomSpawnBurstMin = shot.Burst;
            wave.randomSpawnBurstMax = shot.Burst;
            wave.spawnBurstPattern = null;
            wave.roadHalfWidth = shot.Width * 0.5f;

            var world = new PrehistoricTowerTests.World { Level = level, Wave = wave };
            var routeObj = new GameObject("ShamanShowcaseRoute");
            cleanup.Add(routeObj);
            world.Route = routeObj.AddComponent<PathRoute>();
            world.Route.SetWaypoints(road, widths);
            world.Route.SetSquareCorners(false);
            RoadSurface.Create(routeObj.transform, world.Route, level);

            var hordeObj = new GameObject("ShamanShowcaseHorde");
            cleanup.Add(hordeObj);
            world.Horde = hordeObj.AddComponent<HordeEnemyManager>();
            var enemiesObj = new GameObject("ShamanShowcaseEnemies");
            cleanup.Add(enemiesObj);
            world.Enemies = enemiesObj.AddComponent<EnemyManager>();
            world.Enemies.SetHordePrototype(world.Horde);
            world.Enemies.SetLevelRoute(world.Route);

            TowerDefinition cave = null;
            if (shot.Setup != null)
            {
                foreach (var def in content.Towers)
                {
                    if (def.id == "cave")
                    {
                        cave = Object.Instantiate(def);
                        cleanup.Add(cave);
                        cave.barracksCapacity = 4;
                    }
                }
                var towersObj = new GameObject("ShamanShowcaseTowers");
                cleanup.Add(towersObj);
                world.Towers = towersObj.AddComponent<TowerManager>();
                world.Towers.Initialize(world.Enemies, world.Route, new[] { cave });
            }

            return (world, cave);
        }

        private IEnumerator Clean()
        {
            ShamanVisual.ClearAll();
            foreach (var item in cleanup)
            {
                if (item != null) Object.Destroy(item);
            }
            cleanup.Clear();
            yield return null;
            yield return null;
        }
    }
}
