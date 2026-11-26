using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TowerDefense.Data;
using TowerDefense.Input;
using TowerDefense.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TowerDefense.Tests
{
    /// <summary>
    /// How smoothly the Orc Brutes walk on level 2 without towers (user, 2026-11-23: they turn in
    /// circles, walk back and shoot forward). Every half second each brute's and goblin's step is
    /// compared with its last: a turn over 120 degrees is a reversal, a step over twice its walking
    /// speed a jump. Logs WALK lines for brutes and goblins, while away from the wall.
    /// </summary>
    public sealed class BruteWalkTests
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
        public IEnumerator StoneGorge_BrutesWalkSmoothly()
        {
            PrehistoricTowerTests.RequireComputeShaders();
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            yield return null;
            var session = Object.FindFirstObjectByType<GameSession>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            router.enabled = false;
            typeof(PlayerInputRouter).GetProperty("Current").SetValue(router, default(GameInputState));
            session.SelectLevel("level_02");
            yield return null;
            yield return null;
            Assert.That(session.Level != null && session.Level.id == "level_02", Is.True, "Level 2 is not the selected level.");
            Object.FindFirstObjectByType<TowerManager>().RemoveAll();
            Time.captureFramerate = 20;
            Random.InitState(2026);
            session.StartLevel();
            var weapon = Object.FindFirstObjectByType<ActiveWeaponController>();
            if (weapon != null)
            {
                weapon.DevAutoActiveEnabled = false;
            }

            var horde = Object.FindFirstObjectByType<HordeEnemyManager>();
            const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var simulationField = typeof(HordeEnemyManager).GetField("gpuSimulation", Flags);
            GpuHordeSimulation.AgentState[] states = null;
            var definitionsField = typeof(HordeEnemyManager).GetField("definitions", Flags);
            var aliveField = typeof(HordeEnemyManager).GetField("alive", Flags);
            var wall = LevelWall.Active;
            var wallPosition = wall != null ? ((Component)wall).transform.position : Vector3.zero;

            var last = new Dictionary<int, Vector3>();
            var lastStep = new Dictionary<int, Vector3>();
            var steps = new int[2];
            var reversals = new int[2];
            var jumps = new int[2];
            var stalls = new int[2];
            var spins = new int[2];
            var lastFacing = new Dictionary<int, Vector2>();
            var log = new System.Text.StringBuilder();
            var seconds = 0f;
            var nextSample = 0.5f;
            while (!session.Finished && seconds < 40f)
            {
                yield return null;
                seconds += Time.deltaTime;
                if (seconds < nextSample)
                {
                    continue;
                }

                nextSample += 0.5f;
                var simulation = (GpuHordeSimulation)simulationField.GetValue(horde);
                var definitions = (EnemyDefinition[])definitionsField.GetValue(horde);
                var alive = (bool[])aliveField.GetValue(horde);
                if (simulation == null || alive == null)
                {
                    continue;
                }

                if (states == null || states.Length != alive.Length)
                {
                    states = new GpuHordeSimulation.AgentState[alive.Length];
                }

                simulation.ReadStatesSynchronous(states, states.Length);

                for (var i = 0; i < alive.Length; i++)
                {
                    if (!alive[i] || definitions[i] == null)
                    {
                        last.Remove(i);
                        lastStep.Remove(i);
                        lastFacing.Remove(i);
                        continue;
                    }

                    var kind = definitions[i].id == "brute" ? 0 : 1;
                    var position = new Vector3(states[i].Position.x, 0f, states[i].Position.y);
                    if (wall != null && (position - wallPosition).magnitude < 8f)
                    {
                        last.Remove(i);
                        lastStep.Remove(i);
                        lastFacing.Remove(i);
                        continue;
                    }

                    var facing = states[i].Facing;
                    if (lastFacing.TryGetValue(i, out var facedBefore) && last.ContainsKey(i) && Vector2.Angle(facedBefore, facing) > 60f)
                    {
                        spins[kind]++;
                    }

                    lastFacing[i] = facing;
                    if (last.TryGetValue(i, out var before))
                    {
                        var step = position - before;
                        step.y = 0f;
                        var expected = definitions[i].speed * 0.5f * 1.5f;
                        steps[kind]++;
                        if (step.magnitude > 2f * expected + 0.3f)
                        {
                            jumps[kind]++;
                            if (kind == 0 && jumps[0] <= 20)
                            {
                                log.AppendLine($"WALK brute {i} jump {step.magnitude:F2} m at {seconds:F1} s, {position}");
                            }
                        }

                        if (step.magnitude < 0.15f * expected)
                        {
                            stalls[kind]++;
                        }

                        if (lastStep.TryGetValue(i, out var previous) && previous.magnitude > 0.2f * expected && step.magnitude > 0.2f * expected &&
                            Vector3.Angle(previous, step) > 120f)
                        {
                            reversals[kind]++;
                            if (kind == 0 && reversals[0] <= 20)
                            {
                                log.AppendLine($"WALK brute {i} reversal {Vector3.Angle(previous, step):F0} deg at {seconds:F1} s, {position}");
                            }
                        }

                        lastStep[i] = step;
                    }

                    last[i] = position;
                }
            }

            for (var kind = 0; kind < 2; kind++)
            {
                var name = kind == 0 ? "brutes" : "goblins";
                var n = Mathf.Max(1, steps[kind]);
                log.AppendLine($"WALK {name}: {steps[kind]} steps, reversals {100f * reversals[kind] / n:F1}%, jumps {100f * jumps[kind] / n:F1}%, stalls {100f * stalls[kind] / n:F1}%, turns over 60 deg in 0.5 s {100f * spins[kind] / n:F1}%");
            }

            Debug.Log(log.ToString());
            Assert.Pass(log.ToString());
        }
    }
}
