using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using TowerDefense.Data;
using TowerDefense.Runtime;
using UnityEngine;
using UnityEngine.TestTools;
using static TowerDefense.Tests.PrehistoricTowerTests;

namespace TowerDefense.Tests
{
    /// <summary>
    /// The prehistoric era from docs/Handoff.md: its enemies, the empty Level 1, and who can be
    /// pushed (the mammoth stops at an Orc Brute until upgraded; nothing pushes the boss).
    /// </summary>
    public sealed class PrehistoricEraTests
    {
        private readonly List<Object> cleanup = new();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            foreach (var item in cleanup)
            {
                if (item != null)
                {
                    Object.Destroy(item);
                }
            }

            cleanup.Clear();
            yield return null;
        }

        [Test]
        public void Enemies_BelongToTheirEras()
        {
            var content = SampleContent.Create();
            var enemies = new Dictionary<string, EnemyDefinition>();
            foreach (var level in content.Levels)
            {
                foreach (var entry in level.wave.entries)
                {
                    enemies[entry.enemy.id] = entry.enemy;
                }
            }

            foreach (var entry in content.LevelOneTestWave.entries)
            {
                enemies[entry.enemy.id] = entry.enemy;
            }

            foreach (var id in new[] { "harpy", "vampire", "zombie" })
            {
                Assert.That(enemies[id].eraIndex, Is.EqualTo((int)EraId.Medieval), id);
            }

            foreach (var id in new[] { "runner", "brute", "shaman" })
            {
                Assert.That(enemies[id].eraIndex, Is.EqualTo((int)EraId.Prehistoric), id);
            }

            Assert.That(enemies["shaman"].displayName, Is.EqualTo("Shaman"));
            Assert.That(enemies["shaman"].healsEnemies, Is.True);
            Assert.That(enemies["brute"].attackDamage * enemies["brute"].alliedDamageMultiplier,
                Is.GreaterThan(enemies["runner"].attackDamage * enemies["runner"].alliedDamageMultiplier),
                "The Orc Brute must hit harder than the Goblin Runner.");
        }

        [Test]
        public void SkillTree_HasTheRockAndFourTowersWithStatsSpecialsAndTheirUpgrades()
        {
            var nodes = SampleContent.Create().SkillTree.nodes;
            var byId = new Dictionary<string, SkillNodeDefinition>();
            foreach (var node in nodes)
            {
                byId[node.id] = node;
            }

            // The thrown spear with its 7 upgrades (the rock's are hidden for now, user 2026-11-12),
            // four towers with 13 nodes each, and the mammoth's Brute Tosser.
            // +5 (2026-11-18): More Towers, Gatherers, the wall, its health and Extra Slinger.
            // +1 (2026-11-19): Auto Throw, a special for 2 Challenge Sigils.
            // +2 (2026-11-24): Wider Shake and More Spears, the heavy spear's and volley's own upgrades.
            // +5 (2026-11-27): More Caves, Stand Firm, Quick Tribe, Harder Shake and Rolling Quake.
            // +1 (2026-11-28): Ready Hands, the volley's chance.
            // +2 (2026-12-01): Steady Hands and Cracked Flint, second chance windows of Volley and Shrapnel.
            // -1 (2026-12-01): More Riders removed, the mammoth keeps 2 riders.
            // +2 (2026-12-02): Brute Tosser out, Rearing Slam and its two upgrades in.
            Assert.That(nodes.Length, Is.EqualTo(79));
            // The heavy spear and the volley are specials, for Challenge Sigils (user, 2026-11-18).
            foreach (var id in new[] { "spear_heavy", "spear_volley" })
            {
                Assert.That(byId[id].costs[0].currency, Is.EqualTo(CurrencyType.ChallengeToken), id);
            }
            foreach (var hidden in TowerDefense.Runtime.SampleContent.RockNodesForLater())
            {
                Assert.That(byId.ContainsKey(hidden.id), Is.False, hidden.id);
            }
            foreach (var id in new[] { "spear_unlock", "mammoth_unlock", "cave_unlock" })
            {
                Assert.That(byId[id].costs[0].currency, Is.EqualTo(CurrencyType.VictorySigil), id);
            }
            // The mammoth also costs 3 Challenge Sigils (user, 2026-11-12).
            Assert.That(byId["mammoth_unlock"].costs.Length, Is.EqualTo(2));
            Assert.That(byId["mammoth_unlock"].costs[1].currency, Is.EqualTo(CurrencyType.ChallengeToken));
            Assert.That(byId["mammoth_unlock"].costs[1].amount, Is.EqualTo(3));
            // The first Slingers tower costs 1 Kill Essence, ten goblins (user, 2026-11-18); More Towers
            // brings up to four, each dearer than the last.
            Assert.That(byId["volley_core"].startsUnlocked, Is.True);
            Assert.That(byId["slingers_unlock"].startsUnlocked, Is.False);
            Assert.That(byId["slingers_unlock"].costs[0].currency, Is.EqualTo(CurrencyType.KillEssence));
            Assert.That(byId["slingers_unlock"].costs[0].amount, Is.EqualTo(1));
            Assert.That(byId["slingers_towers"].maxRanks, Is.EqualTo(5), "Up to six towers.");
            // Each extra slinger is a Challenge Sigil (user, 2026-11-18), from 2 up to 8.
            Assert.That(byId["slingers_crew"].maxRanks, Is.EqualTo(3));
            Assert.That(byId["slingers_crew"].costs[0].currency, Is.EqualTo(CurrencyType.ChallengeToken));
            Assert.That(byId["slingers_crew"].costs[0].amount, Is.EqualTo(1));
            Assert.That(byId["slingers_crew"].costGrowthMultiplier, Is.EqualTo(1f));
            Assert.That(byId["slingers_crew"].rankCosts, Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(byId["slingers_crew"].costs[1].currency, Is.EqualTo(CurrencyType.KillEssence));
            Assert.That(byId["slingers_crew"].rankExtraCosts, Is.EqualTo(new[] { 100, 200, 300 }));
            Assert.That(byId["slingers_crew"].effects[0].value, Is.EqualTo(2f));
            Assert.That(byId["spear_crew"].maxRanks, Is.EqualTo(3));
            Assert.That(byId["spear_crew"].costs[0].currency, Is.EqualTo(CurrencyType.ChallengeToken));
            Assert.That(byId["spear_crew"].rankCosts, Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(byId["spear_crew"].costs[1].currency, Is.EqualTo(CurrencyType.KillEssence));
            Assert.That(byId["spear_crew"].rankExtraCosts, Is.EqualTo(new[] { 100, 200, 300 }));
            Assert.That(byId["spear_crew"].effects[0].value, Is.EqualTo(1f));
            Assert.That(byId["slingers_towers"].costGrowthMultiplier, Is.GreaterThan(1.5f));

            // With nothing bought no tower is unlocked.
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            cleanup.Add(tree);
            tree.nodes = nodes;
            var progression = new TowerDefense.Progression.ProgressionService(tree, new TowerDefense.Save.PlayerProfile());
            Assert.That(progression.GetEffectTotal(UpgradeEffectType.UnlockTower, "slingers"), Is.Zero);
            Assert.That(progression.GetEffectTotal(UpgradeEffectType.UnlockTower, "mammoth"), Is.Zero);

            // Every mammoth throws the Orc Brutes (user, 2026-12-02): Brute Tosser is gone, Rearing
            // Slam took its place.
            Assert.That(byId.ContainsKey("mammoth_push_brutes"), Is.False);
            var slam = byId["mammoth_slam"];
            Assert.That(slam.prerequisiteNodeIds, Is.EqualTo(new[] { "mammoth_unlock" }));
            Assert.That(System.Array.Exists(slam.effects, e => e.type == UpgradeEffectType.TowerBeastSlamTargetsFlat && e.targetId == "mammoth"), Is.True);

            // Three Kill Essence stats each: damage, speed and range or roll.
            foreach (var id in new[] { "slingers_damage", "slingers_speed", "slingers_range", "rock_damage", "rock_cooldown",
                         "spear_damage", "spear_speed", "spear_range", "mammoth_damage", "mammoth_health", "mammoth_herd",
                         "cave_damage", "cave_health", "cave_capacity" })
            {
                Assert.That(byId[id].costs[0].currency, Is.EqualTo(CurrencyType.KillEssence), id);
            }

            // Specials for Challenge Sigils (prices balanced to equal power per sigil, 2026-11-28), each with two Kill
            // Essence upgrades of its own.
            var specials = new[]
            {
                "slingers_stun", "slingers_ricochet", "slingers_shrapnel", "spear_precise",
                "spear_poison", "spear_pierce", "spear_big_game", "mammoth_rage", "mammoth_riders", "mammoth_armor", "mammoth_slam",
                "cave_shields", "cave_chief", "cave_torches"
            };
            var sigils = 0;
            foreach (var id in specials)
            {
                Assert.That(byId[id].costs[0].currency, Is.EqualTo(CurrencyType.ChallengeToken), id);
                sigils += byId[id].costs[0].amount;
                var upgrades = 0;
                foreach (var node in nodes)
                {
                    if (node.prerequisiteNodeIds != null && System.Array.IndexOf(node.prerequisiteNodeIds, id) >= 0)
                    {
                        Assert.That(node.costs[0].currency, Is.EqualTo(CurrencyType.KillEssence), node.id);
                        upgrades++;
                    }
                }

                // Slingers on its Back keeps only Riders' Stones: no More Riders, 2 at most (user, 2026-12-01).
                Assert.That(upgrades, Is.EqualTo(id == "mammoth_riders" ? 1 : 2), id);
            }

            Assert.That(sigils, Is.EqualTo(32)); // Mammoth: Rage 2, Riders 2, Armour 1, Slam 2; Big Game 1, Pierce 4, Shields 1 (2026-12-03)
        }

        [Test]
        public void LevelOne_IsOneContinuousWaveOfRunnersWithAWall()
        {
            // User, 2026-11-17: about 200 Goblin Runners over about 30 s, a wall with 20 health, and
            // the first goblin through the broken wall loses.
            var content = SampleContent.Create();
            var level = content.Level;
            Assert.That(level.id, Is.EqualTo("level_01"));
            Assert.That(level.wave.totalEnemyCount, Is.EqualTo(200));
            Assert.That(level.wave.entries, Has.Length.EqualTo(1));
            Assert.That(level.wave.entries[0].enemy.id, Is.EqualTo("runner"));
            Assert.That(level.wave.continuousSpawnRate, Is.EqualTo(10f), "A steady stream of about 10 goblins a second.");
            Assert.That(level.wave.enemySpeedMultiplier, Is.EqualTo(1.5f));
            Assert.That(level.wallHealth, Is.EqualTo(20f));
            Assert.That(level.startingLives, Is.EqualTo(1));
            Assert.That(level.roadWidth, Is.EqualTo(4f));
            Assert.That(level.useSquarePathCorners, Is.True);
            Assert.That(content.LevelOneTestWave.totalEnemyCount, Is.EqualTo(215));
        }

        [UnityTest]
        public IEnumerator EmptyWave_IsCompleteAtOnce()
        {
            var world = CreateWorld(cleanup);
            var empty = ScriptableObject.CreateInstance<WaveDefinition>();
            cleanup.Add(empty);
            empty.totalEnemyCount = 0;
            empty.entries = System.Array.Empty<WaveEntry>();
            world.Enemies.BeginWave(empty, world.Route);
            yield return null;
            Assert.That(world.Enemies.IsWaveComplete, Is.True, "A wave without enemies must end at once.");
        }

        [UnityTest]
        public IEnumerator Mammoth_StopsAtAnOrcBruteUntilUpgraded()
        {
            RequireComputeShaders();
            var (stopped, thrownBefore) = default((float, int));
            yield return ChargeIntoBrutes(false, result => (stopped, thrownBefore) = result);
            yield return Clean();
            var (ran, thrownAfter) = default((float, int));
            yield return ChargeIntoBrutes(true, result => (ran, thrownAfter) = result);
            Debug.Log($"Mammoth into Orc Brutes: stopped after {stopped:F1} m with {thrownBefore} thrown; upgraded it ran {ran:F1} m and threw {thrownAfter}.");
            Assert.That(thrownBefore, Is.Zero, "The mammoth threw an Orc Brute without the upgrade.");
            // Each run starts when the Brutes come near, so the first one is a few metres ahead.
            Assert.That(stopped, Is.LessThan(ran - 4f), "The mammoth did not stop at the first Orc Brute.");
            Assert.That(thrownAfter, Is.GreaterThan(0), "The upgraded mammoth threw no Orc Brute.");
        }

        [UnityTest]
        public IEnumerator Blast_DoesNotMoveAnUnpushableEnemy()
        {
            RequireComputeShaders();
            var world = CreateWorld(cleanup);
            var wave = OnlyEnemy(world, "runner", 30, out var runner);
            runner.cannotBePushed = true;
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            yield return WaitForSpawned(world, 30);
            yield return new WaitForSeconds(1.5f);
            var center = world.Route.Sample(6f);
            Assert.That(AgentsWithin(world, center, 6f), Is.GreaterThan(3), "Too few goblins near the blast.");
            world.Enemies.DamageAndKnockbackInRadius(center, 6f, 0f, 3f, 200, out _, launch: 1.2f);
            var thrown = 0;
            var fastest = 0f;
            for (var frame = 0; frame < 60; frame++)
            {
                thrown = Mathf.Max(thrown, AirborneCount(world));
                fastest = Mathf.Max(fastest, FastestAgent(world));
                yield return null;
            }

            Assert.That(thrown, Is.Zero, "A blast threw an enemy that cannot be pushed.");
            Assert.That(fastest, Is.LessThan(runner.speed * 1.3f), "A blast pushed an enemy that cannot be pushed.");
        }

        [UnityTest]
        public IEnumerator Shaman_HealsTheGoblinsAroundIt()
        {
            RequireComputeShaders();
            var world = CreateWorld(cleanup);
            var wave = OnlyEnemy(world, "runner", 24, out var runner);
            var shaman = Object.Instantiate(LevelEnemies().shaman);
            cleanup.Add(shaman);
            Assert.That(shaman.healsEnemies && shaman.healAmount > 0f, Is.True, "The Shaman does not heal.");
            // Same speed as the runners, so it stays among them.
            shaman.speed = runner.speed;
            wave.totalEnemyCount = 25;
            wave.entries = new[] { new WaveEntry { enemy = shaman, count = 1 }, new WaveEntry { enemy = runner, count = 24 } };
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            yield return WaitForSpawned(world, 25);
            yield return new WaitForSeconds(0.5f);
            // Wound everyone without killing: runners have 12 health.
            world.Enemies.DamageAndKnockbackInRadius(world.Route.Sample(6f), 12f, 5f, 0f, 200, out _);
            var start = Time.realtimeSinceStartup;
            while (world.Horde.TotalHealed <= 0f && Time.realtimeSinceStartup - start < 6f)
            {
                yield return null;
            }

            Debug.Log($"Shaman healed {world.Horde.TotalHealed:F0} health in {Time.realtimeSinceStartup - start:F1} s.");
            Assert.That(world.Horde.TotalHealed, Is.GreaterThan(0f), "The Shaman healed no goblin in the GPU horde.");
        }

        [UnityTest]
        public IEnumerator Slingers_KillGoblinsOnTheRoad()
        {
            RequireComputeShaders();
            var world = CreateWorld(cleanup);
            var slingers = FindTower("slingers");
            world.Towers.SetAvailableTowers(new[] { slingers });
            // None can be built until bought (user, 2026-11-18): this test has bought one.
            world.Towers.SetPerTypeLimitBonus("slingers", 1);
            Assert.That(world.Towers.TryPlace(slingers, new Vector3(-25f, 0f, 4.6f)), Is.True, "The Slingers could not be placed.");
            var kills = 0;
            world.Enemies.EnemyKilled += _ => kills++;
            world.Enemies.BeginWave(world.Wave, world.Route, useDataHordePrototype: true);
            // A tower of 2 slingers (user, 2026-11-18) throws every 1.3 s and a goblin takes 3
            // stones, spread over whichever goblin leads: one kill shows they work.
            var deadline = Time.realtimeSinceStartup + 45f;
            while (kills < 1 && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(kills, Is.GreaterThanOrEqualTo(1), "The Slingers did not kill goblins.");
        }

        [UnityTest]
        public IEnumerator Cave_BringsTheNextCavemanOnlyAfterOneFalls()
        {
            var world = CreateWorld(cleanup);
            var cave = FindTower("cave");
            cave.barracksCapacity = 2;
            cave.barracksRespawnSeconds = 1f;
            world.Towers.SetAvailableTowers(new[] { cave });
            Assert.That(world.Towers.TryPlace(cave, new Vector3(-17.6f, 0f, 2f)), Is.True, "The Cave could not be placed.");
            var tower = world.Towers.Towers[0];
            yield return new WaitForSeconds(2.5f);
            Assert.That(Alive(tower), Is.EqualTo(2), "The Cave did not fill up to its two cavemen.");

            // All out for a while: the timer must not have run in the meantime.
            yield return new WaitForSeconds(2f);
            Kill(tower);
            yield return new WaitForSeconds(0.5f);
            Assert.That(Alive(tower), Is.EqualTo(1), "A new caveman came out at once: the timer ran while the cave was full.");
            yield return new WaitForSeconds(0.8f);
            Assert.That(Alive(tower), Is.EqualTo(2), "No caveman came out after the respawn time.");

            // Two fall: they come back one at a time on the shared timer.
            Kill(tower);
            Kill(tower);
            yield return new WaitForSeconds(1.3f);
            Assert.That(Alive(tower), Is.EqualTo(1), "The cavemen did not come back one at a time.");
            yield return new WaitForSeconds(1.1f);
            Assert.That(Alive(tower), Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator Rocks_ShowTheirModelsAsWideAsTheBall()
        {
            if (!RollingRock.ModelsInstalled)
            {
                Assert.Ignore("The rocks are not installed (Tools/Animation/install_rocks.sh).");
            }

            foreach (var fire in new[] { false, true })
            {
                var rock = RollingRock.Throw(null, new Vector3(5f, 0f, 5f), Vector3.zero, new RollingRock.Settings { FireTrail = fire });
                cleanup.Add(rock.gameObject);
                yield return null;
                var ball = rock.transform.Find("Rock");
                Assert.That(ball, Is.Not.Null, "The rock has no ball.");
                var renderers = ball.GetComponentsInChildren<Renderer>();
                Assert.That(renderers.Length, Is.GreaterThan(0), "The ball draws nothing.");
                var bounds = renderers[0].bounds;
                foreach (var renderer in renderers)
                {
                    bounds.Encapsulate(renderer.bounds);
                    Assert.That(renderer.enabled && renderer.gameObject.activeInHierarchy, Is.True, $"{renderer.name} is hidden.");
                }

                Debug.Log($"ROCK MODEL ({(fire ? "burning" : "plain")}): {renderers.Length} renderers, " +
                          $"centre {bounds.center - ball.position}, size {bounds.size}, material {renderers[0].sharedMaterial.name}");
                var widest = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
                Assert.That(widest, Is.InRange(1.1f, 1.5f), "The model is not as wide as the ball.");
                Assert.That((bounds.center - ball.position).magnitude, Is.LessThan(0.2f), "The model is not centred on the ball.");
                Assert.That(rock.GetComponentInChildren<RockFireVisual>() != null, Is.EqualTo(fire), "Only the fire rock burns.");
            }
        }

        [UnityTest]
        public IEnumerator Rock_BurstsIntoChipsAtItsEndAndItsFireWithIt()
        {
            // No roll: it ends where it lands.
            var chips = RockDebris.BurstsShown;
            var fires = RockFireVisual.BurstsShown;
            var rock = RollingRock.Throw(null, new Vector3(5f, 0f, 5f), Vector3.zero, new RollingRock.Settings { FireTrail = true });
            cleanup.Add(rock.gameObject);
            yield return new WaitForSeconds(0.6f);
            Assert.That(RockDebris.BurstsShown, Is.EqualTo(chips + 1), "The rock did not burst.");
            Assert.That(RockFireVisual.BurstsShown, Is.EqualTo(fires + 1), "Its fire did not burst with it.");
            var debris = Object.FindFirstObjectByType<RockDebris>();
            Assert.That(debris != null && debris.transform.childCount > 0, Is.True, "No chips flew.");
            cleanup.Add(debris.gameObject);
            Assert.That(rock == null || rock.transform.Find("Rock").localScale == Vector3.zero, Is.True, "The rock is still there.");
        }

        // The thrown spear, the first active weapon (user, 2026-11-12): it flies at the goblin nearest
        // the click, hurts only that one, stands in the ground a while, then sinks away.
        // User, 2026-11-18: a spear thrown into empty ground hit nobody, yet counted its full damage.
        [UnityTest]
        public IEnumerator Spear_InEmptyGroundCountsNoDamage()
        {
            RequireComputeShaders();
            var world = CreateWorld(cleanup);
            var wave = OnlyEnemy(world, "runner", 10, out _);
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            yield return WaitForSpawned(world, 10);
            var dealt = 0f;
            // Far from the road and from every goblin.
            var spear = ThrownSpear.Throw(world.Enemies, new Vector3(30f, 0f, -20f), 12f, 0.6f, amount => dealt += amount);
            cleanup.Add(spear.gameObject);
            yield return new WaitForSeconds(2f);
            Assert.That(dealt, Is.Zero, "A spear in empty ground counted damage.");
        }


        [UnityTest]
        public IEnumerator Spear_HitsOneGoblinThenStandsInTheGroundAndSinks()
        {
            RequireComputeShaders();
            var world = CreateWorld(cleanup);
            var wave = OnlyEnemy(world, "runner", 30, out var runner);
            runner.maxHealth = 400f;
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            yield return WaitForSpawned(world, 30);
            yield return new WaitForSeconds(1f);
            // A goblin to click: the horde answers a frame or two after it is asked.
            var aim = Vector3.zero;
            var found = false;
            // By time, not frames: uncapped, 30 frames can pass before the horde's next step (2026-11-18).
            for (var searchEnd = Time.realtimeSinceStartup + 2f; Time.realtimeSinceStartup < searchEnd && !found;)
            {
                found = world.Enemies.TryGetHordeTargetSnapshot(world.Route.Sample(0f), 60f, true, TowerTargetingMode.First, out _, out aim, out _);
                yield return null;
            }

            Assert.That(found, Is.True, "No goblin to aim at.");
            var dealt = 0f;
            var hits = 0;
            var spear = ThrownSpear.Throw(world.Enemies, aim, 12f, 0.6f, amount => { dealt += amount; hits++; });
            cleanup.Add(spear.gameObject);
            var deadline = Time.realtimeSinceStartup + 3f;
            while (spear != null && !spear.IsStuck && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(spear != null && spear.IsStuck, Is.True, "The spear never landed.");
            Assert.That(spear.HasTarget, Is.True, "The spear picked no goblin near the click.");
            Assert.That(hits, Is.EqualTo(1), "The spear should hit exactly one goblin.");
            Assert.That(dealt, Is.GreaterThan(0f).And.LessThanOrEqualTo(12.01f), "The spear's damage went to more than one goblin.");
            // The tip is in the ground and the shaft stands up out of it.
            var tip = spear.transform.position;
            var butt = tip - spear.transform.forward * SpearModel.Length;
            Assert.That(tip.y, Is.LessThan(0f), "The tip is not in the ground.");
            Assert.That(butt.y, Is.GreaterThan(0.8f), "The spear does not stand up.");
            yield return new WaitForSeconds(0.3f);
            Assert.That(spear != null, Is.True, "The spear left too soon.");
            yield return new WaitForSeconds(1f);
            Assert.That(spear == null, Is.True, "The spear did not sink away.");
        }

        // The spear's upgrades (user, 2026-11-12): the heavy spear's blow hurts the goblins around
        // its target, a precise strike deals 3 times the damage, and the volley throws more spears.
        [UnityTest]
        public IEnumerator Spear_HeavyBlowPreciseStrikeAndVolley()
        {
            RequireComputeShaders();
            var world = CreateWorld(cleanup);
            var wave = OnlyEnemy(world, "runner", 60, out var runner);
            runner.maxHealth = 400f;
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            yield return WaitForSpawned(world, 60);
            yield return new WaitForSeconds(1.5f);
            var aim = Vector3.zero;
            var found = false;
            // By time, not frames: uncapped, 30 frames can pass before the horde's next step (2026-11-18).
            for (var searchEnd = Time.realtimeSinceStartup + 2f; Time.realtimeSinceStartup < searchEnd && !found;)
            {
                found = world.Enemies.TryGetHordeTargetSnapshot(world.Route.Sample(0f), 60f, true, TowerTargetingMode.First, out _, out aim, out _);
                yield return null;
            }

            Assert.That(found, Is.True, "No goblin to aim at.");
            ThrownSpear.ResetCounters();
            var dealt = new List<float>();
            var settings = new ThrownSpear.Settings
            {
                Damage = 12f, StuckSeconds = 0.5f, SplashRadius = 2f, SplashFraction = 0.4f, SplashTargets = 24, CritChance = 1f, CritMultiplier = 3f,
                // A precise strike also passes through the goblins around (user, 2026-11-28).
                CritPierce = 4
            };
            var spear = ThrownSpear.Throw(world.Enemies, aim, settings, dealt.Add);
            cleanup.Add(spear.gameObject);
            var deadline = Time.realtimeSinceStartup + 3f;
            while (spear != null && !spear.IsStuck && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(spear != null && spear.IsStuck && spear.WasCrit, Is.True, "The precise strike did not land.");
            Assert.That(ThrownSpear.Crits, Is.EqualTo(1));
            Assert.That(dealt[0], Is.EqualTo(36f).Within(0.01f), "A precise strike should deal 3 times the damage.");
            Assert.That(ThrownSpear.Shocks, Is.EqualTo(1), "The heavy spear's blow did not shake the ground.");
            // The blow's damage is counted when the horde reports it, a few frames later (2026-11-18).
            for (var reportEnd = Time.realtimeSinceStartup + 1f; dealt.Count < 3 && Time.realtimeSinceStartup < reportEnd;)
            {
                yield return null;
            }

            // The target, then the precise strike's pierce and the blow, each reported by the horde.
            Assert.That(dealt.Count, Is.EqualTo(3), "The pierce or the blow hurt no goblin around the target.");
            Assert.That(dealt[1], Is.GreaterThan(0f));
            Assert.That(dealt[2], Is.GreaterThan(0f));
            Assert.That(dealt[1] + dealt[2], Is.GreaterThanOrEqualTo(36f), "The precise strike's pierce did not deal its full damage.");

            // The volley: two more spears, a moment apart, each at its own goblin when there is one.
            var weapon = new GameObject("Weapon").AddComponent<ActiveWeaponController>();
            cleanup.Add(weapon.gameObject);
            weapon.Initialize(world.Enemies, null, null);
            weapon.Damage = 12f;
            weapon.SpearExtraSpears = 2;
            ThrownSpear.ResetCounters();
            typeof(ActiveWeaponController).GetMethod("ThrowSpear", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(weapon, new object[] { aim });
            Assert.That(ThrownSpear.Thrown, Is.EqualTo(3), "The volley did not throw 3 spears.");
            yield return new WaitForSeconds(0.8f);
            Assert.That(ThrownSpear.Stuck, Is.EqualTo(3), "Not all the volley's spears landed.");
            Assert.That(ThrownSpear.Hits, Is.GreaterThanOrEqualTo(2), "The volley's spears hit too few goblins.");
            foreach (var other in Object.FindObjectsByType<ThrownSpear>(FindObjectsSortMode.None))
            {
                cleanup.Add(other.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator Rock_FallsThenRollsAgainstTheHordeAndBurnsAsAFireRock()
        {
            RequireComputeShaders();
            var world = CreateWorld(cleanup);
            var wave = OnlyEnemy(world, "runner", 60, out var runner);
            runner.maxHealth = 400f;
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            yield return WaitForSpawned(world, 60);
            yield return new WaitForSeconds(1f);
            var point = world.Route.Sample(10f);
            var dealt = 0f;
            var settings = new RollingRock.Settings
            {
                ImpactRadius = 2.5f, ImpactDamage = 30f, ImpactKnockback = 2f, ImpactLaunch = 0.9f, ImpactMaxTargets = 40,
                RollDistance = 8f, RollSpeed = 6f, RollRadius = 1.3f, RollDamage = 15f, RollKnockback = 1.2f,
                FireTrail = true, FireDamagePerTick = 3f
            };
            var rock = RollingRock.Throw(world.Enemies, point, Vector3.zero, settings, amount => dealt += amount);
            cleanup.Add(rock.gameObject);
            var thrown = 0;
            var rolledStart = Vector3.zero;
            var deadline = Time.realtimeSinceStartup + 6f;
            while (rock != null && !rock.IsRolling && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(rock != null && rock.IsRolling, Is.True, "The rock never started rolling.");
            rolledStart = rock.BallPosition;
            while (rock != null && rock.IsRolling && Time.realtimeSinceStartup < deadline)
            {
                thrown = Mathf.Max(thrown, AirborneCount(world));
                yield return null;
            }

            var end = rock != null ? rock.BallPosition : rolledStart;
            var burning = Burning(world);
            Debug.Log($"Rock: dealt {dealt:F0}, threw {thrown} at most at once, rolled from path distance {world.Enemies.EstimatePathDistance(rolledStart):F1} to {world.Enemies.EstimatePathDistance(end):F1}, {burning} goblins burning.");
            Assert.That(dealt, Is.GreaterThan(0f), "The rock hurt no goblin.");
            Assert.That(world.Enemies.EstimatePathDistance(end), Is.LessThan(world.Enemies.EstimatePathDistance(rolledStart) - 5f),
                "The rock did not roll back along the road, against the horde.");
            Assert.That(burning, Is.GreaterThan(0), "The fire rock left no burning goblins.");
        }

        // User, 2026-11-08: the rock's blast must push the goblins away from where it fell, not pull
        // them in. The goblins around the landing point are followed through the blast.
        [UnityTest]
        public IEnumerator Rock_ImpactPushesTheGoblinsAwayFromWhereItFalls()
        {
            RequireComputeShaders();
            var world = CreateWorld(cleanup);
            var wave = OnlyEnemy(world, "runner", 120, out var runner);
            runner.maxHealth = 4000f;
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            yield return WaitForSpawned(world, 120);
            var point = world.Route.Sample(10f);
            var deadline = Time.realtimeSinceStartup + 20f;
            while (AgentsWithin(world, point, 2.5f) < 8 && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            var settings = new RollingRock.Settings
            {
                ImpactRadius = 2.5f, ImpactDamage = 30f, ImpactKnockback = 2f, ImpactLaunch = 0.9f, ImpactMaxTargets = 40,
                RollDistance = 0f
            };
            var rock = RollingRock.Throw(world.Enemies, point, Vector3.zero, settings);
            cleanup.Add(rock.gameObject);
            // The rock lands 0.35 s after the throw; take the crowd just before it lands.
            yield return new WaitForSeconds(0.3f);
            var simulation = PrehistoricTowerTests.Simulation(world);
            var count = world.Enemies.TotalSpawned;
            var before = new GpuHordeSimulation.AgentState[count];
            simulation.ReadStatesSynchronous(before, count);
            var center = new Vector2(point.x, point.z);
            yield return new WaitForSeconds(0.6f);
            var after = new GpuHordeSimulation.AgentState[count];
            simulation.ReadStatesSynchronous(after, count);
            var followed = 0;
            var pushedOut = 0;
            var change = 0f;
            for (var i = 0; i < count; i++)
            {
                var start = Vector2.Distance(before[i].Position, center);
                if (before[i].Status != 1u || start > 2.5f || after[i].Status != 1u)
                {
                    continue;
                }

                var end = Vector2.Distance(after[i].Position, center);
                followed++;
                change += end - start;
                pushedOut += end > start + 0.3f ? 1 : 0;
            }

            Debug.Log($"Rock blast: {followed} goblins under it, {pushedOut} pushed out, mean change {(followed > 0 ? change / followed : 0f):F2} m.");
            Assert.That(followed, Is.GreaterThanOrEqualTo(5), "Too few goblins were under the rock.");
            Assert.That(change / followed, Is.GreaterThan(0.5f), "The blast did not push the goblins away from where the rock fell.");
            Assert.That(pushedOut, Is.GreaterThan(followed / 2), "Most goblins under the rock were not pushed out.");
        }

        [UnityTest]
        public IEnumerator Slingers_SpecialsStunAndHitMoreGoblins()
        {
            RequireComputeShaders();
            var plain = 0;
            var special = 0;
            var stunned = 0;
            yield return SlingersAgainstRunners(false, (wounded, stuns) => plain = wounded);
            yield return Clean();
            yield return SlingersAgainstRunners(true, (wounded, stuns) =>
            {
                special = wounded;
                stunned = stuns;
            });
            Debug.Log($"Slingers: {plain} goblins wounded plain, {special} with ricochet and shrapnel; {stunned} stunned at most at once.");
            // A stun takes the goblins around with it (user, 2026-11-28).
            Assert.That(stunned, Is.GreaterThanOrEqualTo(5), "The stunning stones stunned no group of goblins.");
            Assert.That(special, Is.GreaterThan(plain), "Ricochet and shrapnel hit no more goblins than plain stones.");
        }

        private IEnumerator SlingersAgainstRunners(bool specials, System.Action<int, int> done)
        {
            var world = CreateWorld(cleanup);
            var slingers = FindTower("slingers");
            // Stones that wound but never kill, so every hit goblin stays countable.
            slingers.damage = 1f;
            if (specials)
            {
                slingers.stunChance = 1f;
                slingers.stunSeconds = 3f;
                slingers.stunTargets = 6;
                slingers.ricochetBounces = 2;
                slingers.ricochetDamageFraction = 0.6f;
                slingers.shrapnelTargets = 3;
                slingers.shrapnelDamageFraction = 0.4f;
                slingers.ricochetChance = 1f;
                slingers.shrapnelChance = 1f;
            }

            world.Towers.SetAvailableTowers(new[] { slingers });
            // None can be built until bought (user, 2026-11-18): this test has bought one.
            world.Towers.SetPerTypeLimitBonus("slingers", 1);
            Assert.That(world.Towers.TryPlace(slingers, new Vector3(-25f, 0f, 4.6f)), Is.True, "The Slingers could not be placed.");
            var wave = OnlyEnemy(world, "runner", 80, out var runner);
            runner.maxHealth = 400f;
            UnityEngine.Random.InitState(4242);
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            yield return WaitForSpawned(world, 80);
            var stunned = 0;
            var until = Time.realtimeSinceStartup + 8f;
            while (Time.realtimeSinceStartup < until)
            {
                stunned = Mathf.Max(stunned, Stunned(world));
                yield return new WaitForSeconds(0.25f);
            }

            done(Wounded(world), stunned);
        }

        [UnityTest]
        public IEnumerator Rock_QuakeStunsWhereItLandsAndShattersAtTheEnd()
        {
            RequireComputeShaders();
            var world = CreateWorld(cleanup);
            var wave = OnlyEnemy(world, "runner", 60, out var runner);
            runner.maxHealth = 400f;
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            yield return WaitForSpawned(world, 60);
            yield return new WaitForSeconds(1f);
            var settings = new RollingRock.Settings
            {
                ImpactRadius = 2.5f, ImpactDamage = 1f, ImpactMaxTargets = 40,
                RollDistance = 4f, RollSpeed = 6f, RollRadius = 1.3f, RollDamage = 1f,
                QuakeRadius = 5f, QuakeSeconds = 3f,
                ShatterShards = 6, ShatterDamage = 5f
            };
            var dealtAfterRoll = 0f;
            var rolling = false;
            RollingRock rock = null;
            rock = RollingRock.Throw(world.Enemies, world.Route.Sample(10f), Vector3.zero, settings, amount =>
            {
                if (rock != null && !rock.IsRolling && rolling)
                {
                    dealtAfterRoll += amount;
                }
            });
            cleanup.Add(rock.gameObject);
            var deadline = Time.realtimeSinceStartup + 6f;
            while (rock != null && !rock.IsRolling && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            rolling = true;
            yield return new WaitForSeconds(0.3f);
            var stunned = Stunned(world);
            var shards = 0;
            while (rock != null && Time.realtimeSinceStartup < deadline)
            {
                var count = 0;
                foreach (Transform child in rock.transform)
                {
                    count += child.name == "RockShard" ? 1 : 0;
                }

                shards = Mathf.Max(shards, count);
                yield return null;
            }

            Debug.Log($"Rock: {stunned} goblins stunned by the quake, {shards} shards, {dealtAfterRoll:F0} dealt after the roll.");
            Assert.That(stunned, Is.GreaterThan(0), "The quake stunned no goblin.");
            Assert.That(shards, Is.EqualTo(6), "The rock did not burst into its shards.");
            Assert.That(dealtAfterRoll, Is.GreaterThan(0f), "The shards hit nothing.");
        }

        [UnityTest]
        public IEnumerator Spear_SpecialsPierceHitHeavyHarderAndPoison()
        {
            RequireComputeShaders();
            var plain = (wounded: 0, lost: 0f, burning: 0);
            var special = (wounded: 0, lost: 0f, burning: 0);
            yield return SpearsAgainstBrutes(false, result => plain = result);
            yield return Clean();
            yield return SpearsAgainstBrutes(true, result => special = result);
            Debug.Log($"Spears: plain wounded {plain.wounded}, took {plain.lost:F0}; special wounded {special.wounded}, took {special.lost:F0}, {special.burning} poisoned.");
            Assert.That(special.wounded, Is.GreaterThan(plain.wounded), "Piercing spears hit no more goblins.");
            Assert.That(special.lost, Is.GreaterThan(plain.lost * 1.5f), "Big-game hunters did not hit the brutes much harder.");
            // The cloud poisons the goblins around the one hit too (user, 2026-11-28).
            Assert.That(special.burning, Is.GreaterThanOrEqualTo(4), "The poisoned tips' cloud poisoned too few goblins.");
        }

        private IEnumerator SpearsAgainstBrutes(bool specials, System.Action<(int, float, int)> done)
        {
            var world = CreateWorld(cleanup);
            var spear = Object.Instantiate(world.Spear);
            cleanup.Add(spear);
            spear.damage = 20f;
            if (specials)
            {
                spear.pierce = 3;
                spear.pierceDamageKeep = 0.7f;
                spear.heavyDamageMultiplier = 2f;
                spear.poisonDamagePerSecond = 1f;
                spear.poisonSeconds = 5f;
                spear.poisonCloudTargets = 3;
            }

            world.Towers.SetAvailableTowers(new[] { spear });
            Assert.That(world.Towers.TryPlace(spear, new Vector3(-25f, 0f, 4.6f)), Is.True, "The Spear Throwers could not be placed.");
            var wave = OnlyEnemy(world, "brute", 40, out var brute);
            brute.maxHealth = 600f;
            UnityEngine.Random.InitState(4242);
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            yield return WaitForSpawned(world, 40);
            var burning = 0;
            var until = Time.realtimeSinceStartup + 9f;
            while (Time.realtimeSinceStartup < until)
            {
                burning = Mathf.Max(burning, Burning(world));
                yield return new WaitForSeconds(0.25f);
            }

            done((Wounded(world), HealthLost(world), burning));
        }

        // User, 2026-11-08: three hunters on the rock take turns, each throw raises dust, they aim at
        // the heaviest goblin first, the spears stick in the ground where they stop, big-game hits
        // flash red and poisoned goblins are marked as poisoned (drawn green).
        [UnityTest]
        public IEnumerator Spear_HuntersTakeTurnsAimAtTheHeaviestAndLeaveSpears()
        {
            RequireComputeShaders();
            SpearVisuals.ResetCounters();
            var world = CreateWorld(cleanup);
            var spear = Object.Instantiate(world.Spear);
            cleanup.Add(spear);
            spear.crewSize = 3;
            spear.heavyDamageMultiplier = 1.5f;
            spear.poisonDamagePerSecond = 1f;
            spear.poisonSeconds = 5f;
            world.Towers.SetAvailableTowers(new[] { spear });
            Assert.That(world.Towers.TryPlace(spear, new Vector3(-25f, 0f, 4.6f)), Is.True, "The Spear Throwers could not be placed.");
            var tower = world.Towers.Towers[0];
            Assert.That(tower.TargetingMode, Is.EqualTo(TowerTargetingMode.Heaviest), "A new spear rock does not aim at the heaviest goblin.");
            // The greybox markers, or the hunters' models when they are installed (2026-11-11).
            var hunters = 0;
            foreach (Transform child in tower.CrewVisual != null ? tower.CrewVisual.transform : tower.transform)
            {
                hunters += child.name.StartsWith("Hunter_") || child.name == "Thrower" ? 1 : 0;
            }
            Assert.That(hunters, Is.EqualTo(3), "The rock does not hold three hunters.");

            var wave = OnlyEnemy(world, "runner", 30, out var runner);
            runner.maxHealth = 400f;
            OnlyEnemy(world, "brute", 3, out var brute);
            brute.maxHealth = 600f;
            wave.totalEnemyCount = 33;
            wave.entries = new[] { new WaveEntry { enemy = runner, count = 30 }, new WaveEntry { enemy = brute, count = 3 } };
            UnityEngine.Random.InitState(4242);
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            yield return WaitForSpawned(world, 33);

            var simulation = PrehistoricTowerTests.Simulation(world);
            var checks = 0;
            var wrongPicks = 0;
            var poisoned = 0;
            var until = Time.realtimeSinceStartup + 12f;
            while (Time.realtimeSinceStartup < until)
            {
                var count = world.Enemies.TotalSpawned;
                var states = new GpuHordeSimulation.AgentState[count];
                simulation.ReadStatesSynchronous(states, count);
                var bruteInRange = false;
                var poisonedNow = 0;
                foreach (var state in states)
                {
                    if (state.Status != 1u)
                    {
                        continue;
                    }

                    var offset = new Vector2(state.Position.x - tower.RangeCenter.x, state.Position.y - tower.RangeCenter.z);
                    bruteInRange |= state.Mass >= 2.5f && offset.magnitude < spear.range - 0.5f;
                    poisonedNow += state.BurnTimer > 0f && (state.Flags & 8u) != 0u ? 1 : 0;
                }

                poisoned = Mathf.Max(poisoned, poisonedNow);
                // A GPU target answer counts as fresh for only a few frames, and a batch run can go
                // through thousands of frames a second, so ask again each frame until one is fresh.
                var index = -1;
                var answered = false;
                for (var attempt = 0; bruteInRange && !answered && attempt < 120; attempt++)
                {
                    answered = world.Enemies.TryGetHordeTargetSnapshot(tower.RangeCenter, spear.range, spear.canHitFlying,
                        TowerTargetingMode.Heaviest, out index, out _, out _);
                    if (!answered)
                    {
                        yield return null;
                    }
                }

                if (answered && index >= 0 && index < count)
                {
                    checks++;
                    wrongPicks += states[index].Mass >= 2.5f ? 0 : 1;
                }

                yield return new WaitForSeconds(0.25f);
            }

            Debug.Log($"Spear rock: {checks} heaviest checks, {wrongPicks} wrong; {SpearVisuals.DustCloudsSpawned} dust clouds, " +
                      $"{SpearVisuals.SpearsStuck} spears stuck, {world.Horde.HeavyHits} heavy hits, {poisoned} poisoned.");
            Assert.That(checks, Is.GreaterThan(0), "No brute ever came in range of the rock.");
            Assert.That(wrongPicks, Is.LessThanOrEqualTo(checks / 5), "The hunters did not aim at the brutes first.");
            Assert.That(SpearVisuals.DustCloudsSpawned, Is.GreaterThanOrEqualTo(3), "The throws raised no dust.");
            Assert.That(SpearVisuals.SpearsStuck, Is.GreaterThanOrEqualTo(1), "No spear stuck in the ground.");
            Assert.That(world.Horde.HeavyHits, Is.GreaterThan(0), "No big-game hit on a brute.");
            Assert.That(SpearVisuals.HeavyFlashesSpawned, Is.GreaterThan(0), "Big-game hits did not flash.");
            Assert.That(poisoned, Is.GreaterThan(0), "No goblin was marked as poisoned.");
        }

        [UnityTest]
        public IEnumerator Mammoth_SpecialsArmourRidersAndRage()
        {
            RequireComputeShaders();
            var world = CreateWorld(cleanup);
            var mammoth = Object.Instantiate(world.Mammoth);
            cleanup.Add(mammoth);
            mammoth.beastArmor = 100f;
            mammoth.riderCount = 2;
            mammoth.riderDamage = 3f;
            mammoth.rageBonus = 0.3f;
            mammoth.slamTargets = 20;
            mammoth.slamRadius = 4f;
            // Raging from the first blow, so the test need not wait for it to be worn down.
            mammoth.rageThreshold = 1f;
            world.Towers.SetAvailableTowers(new[] { mammoth });
            Assert.That(world.Towers.TryPlace(mammoth, new Vector3(-17.6f, 0f, 2f)), Is.True);
            var charge = world.Towers.Towers[0].GetComponent<BeastCharge>();
            Assert.That(charge.MaximumHealth, Is.EqualTo(mammoth.beastHealth + 100f), "The armour did not add to the mammoth's health.");
            var wave = OnlyEnemy(world, "runner", 200, out var runner);
            runner.maxHealth = 400f;
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            var raged = false;
            var deadline = Time.realtimeSinceStartup + 45f;
            while (!(raged && charge.RiderVolleys >= 3) && Time.realtimeSinceStartup < deadline)
            {
                raged |= charge.IsRaging;
                yield return null;
            }

            Debug.Log($"Mammoth: {charge.RiderVolleys} rider volleys, raged {raged}, {charge.Slams} slams.");
            Assert.That(charge.Slams, Is.GreaterThanOrEqualTo(1), "The mammoth never slammed as its charge ended.");
            Assert.That(charge.RiderVolleys, Is.GreaterThanOrEqualTo(3), "The slingers on its back never threw.");
            Assert.That(raged, Is.True, "The mammoth never raged.");
        }

        [UnityTest]
        public IEnumerator Cave_SpecialsChiefShieldsAndTorches()
        {
            RequireComputeShaders();
            var world = CreateWorld(cleanup);
            var cave = FindTower("cave");
            // Five cavemen at once: the first out is the chief (user, 2026-11-27; was the fifth).
            cave.barracksCapacity = 5;
            cave.barracksRespawnSeconds = 0.5f;
            cave.alliedUnitDamageReduction = 0.25f;
            cave.chiefAuraBonus = 0.25f;
            cave.chiefHealthBonus = 1f;
            cave.torchBurnDamagePerSecond = 1f;
            cave.torchBurnSeconds = 5f;
            cave.torchTargets = 7;
            world.Towers.SetAvailableTowers(new[] { cave });
            Assert.That(world.Towers.TryPlace(cave, new Vector3(-25f, 0f, 4.6f)), Is.True, "The Cave could not be placed.");
            var tower = world.Towers.Towers[0];
            yield return new WaitForSeconds(2.5f);
            var units = tower.GetComponentsInChildren<AlliedUnitActor>();
            var chiefs = 0;
            foreach (var unit in units)
            {
                chiefs += unit.IsChief ? 1 : 0;
                Assert.That(unit.PhysicalResistance, Is.EqualTo(0.25f), "The cavemen carry no shields.");
                Assert.That(unit.MaximumHealth, Is.EqualTo(unit.IsChief ? cave.alliedUnitHealth * 2f : cave.alliedUnitHealth), "Wrong health.");
                // Each caveman holds five goblins, the chief fifteen (user, 2026-11-27).
                Assert.That(unit.BlockCapacity, Is.EqualTo(unit.IsChief ? 15f : 5f), "Wrong number of goblins held.");
                Assert.That(unit.IsChief, Is.EqualTo(unit.Slot == 0), "The chief must come out first.");
            }

            // With the cave's model installed it stands in for the greybox (user, 2026-11-11).
            if (Resources.Load<GameObject>("Meshy/cave") != null)
            {
                Assert.That(GameObject.Find("Cave"), Is.Not.Null, "The cave's model is missing.");
            }

            Assert.That(units.Length, Is.EqualTo(5), "The cavemen did not come out.");
            Assert.That(chiefs, Is.EqualTo(1), "There must be exactly one chief.");

            var wave = OnlyEnemy(world, "runner", 60, out var runner);
            runner.maxHealth = 400f;
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            var burning = 0;
            var deadline = Time.realtimeSinceStartup + 30f;
            while (burning < 4 && Time.realtimeSinceStartup < deadline)
            {
                burning = Burning(world);
                yield return new WaitForSeconds(0.25f);
            }

            Debug.Log($"Cave: {burning} goblins burning from the torches; the cavemen dealt {tower.DamageDealt:F0}.");
            Assert.That(tower.DamageDealt, Is.GreaterThan(0f), "The cavemen never struck a goblin.");
            // A torch blow sets the goblins around alight too (user, 2026-11-28).
            Assert.That(burning, Is.GreaterThanOrEqualTo(4), "The torches set too few goblins burning.");
        }

        private static float HealthLost(World world)
        {
            var simulation = PrehistoricTowerTests.Simulation(world);
            var count = world.Enemies.TotalSpawned;
            var states = new GpuHordeSimulation.AgentState[count];
            simulation.ReadStatesSynchronous(states, count);
            var lost = 0f;
            foreach (var state in states)
            {
                lost += state.Status == 1u ? Mathf.Max(0f, state.MaxHealth - state.Health) : 0f;
            }

            return lost;
        }

        // Goblins slowed to a near stop: a stun.
        private static int Stunned(World world)
        {
            var simulation = PrehistoricTowerTests.Simulation(world);
            var count = world.Enemies.TotalSpawned;
            var states = new GpuHordeSimulation.AgentState[count];
            simulation.ReadStatesSynchronous(states, count);
            var stunned = 0;
            foreach (var state in states)
            {
                stunned += state.Status == 1u && state.SlowTimer > 0f && state.SlowMultiplier < 0.1f ? 1 : 0;
            }

            return stunned;
        }

        private static int Wounded(World world)
        {
            var simulation = PrehistoricTowerTests.Simulation(world);
            var count = world.Enemies.TotalSpawned;
            var states = new GpuHordeSimulation.AgentState[count];
            simulation.ReadStatesSynchronous(states, count);
            var wounded = 0;
            foreach (var state in states)
            {
                wounded += state.Status == 1u && state.Health < state.MaxHealth - 0.01f ? 1 : 0;
            }

            return wounded;
        }

        [UnityTest]
        public IEnumerator Boss_WalksThroughCavemenSlowedAndStopsTheMammoth()
        {
            RequireComputeShaders();
            var world = CreateWorld(cleanup);
            var boss = Object.Instantiate(SampleContent.Create().PrehistoricBoss);
            cleanup.Add(boss);
            var cave = FindTower("cave");
            cave.barracksCapacity = 3;
            world.Towers.SetAvailableTowers(new[] { cave, world.Mammoth });
            // The cave near the first bend; the mammoth's pen further down the road.
            Assert.That(world.Towers.TryPlace(cave, new Vector3(-25f, 0f, 4.6f)), Is.True, "The Cave could not be placed.");
            Assert.That(PrehistoricTowerTests.PlaceNear(world.Towers, world.Mammoth, new Vector3(-17.6f, 0f, 2f)), Is.True, "No room for the mammoth's pen beside the cave.");
            var caveTower = world.Towers.Towers[0];
            var charge = world.Towers.Towers[1].GetComponent<BeastCharge>();
            var wave = Object.Instantiate(world.Wave);
            cleanup.Add(wave);
            wave.totalEnemyCount = 1;
            wave.entries = new[] { new WaveEntry { enemy = boss, count = 1 } };
            yield return new WaitForSeconds(2.5f);
            Assert.That(Alive(caveTower), Is.EqualTo(3), "The cavemen did not come out.");
            // The boss spawns on a random lane of the road; a fixed seed puts it on the lane that
            // runs through the cavemen, so the test does not depend on luck.
            UnityEngine.Random.InitState(12345);
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);

            var simulation = PrehistoricTowerTests.Simulation(world);
            var states = new GpuHordeSimulation.AgentState[1];
            var freeSpeed = 0f;
            var slowest = float.MaxValue;
            var cavemenHurt = false;
            var mammothFought = false;
            var bossThrown = false;
            var previous = Vector2.zero;
            var previousTime = -1f;
            var spawnedAt = -1f;
            var deadline = Time.realtimeSinceStartup + 45f;
            // The boss strikes every 1.2 s, so it may pass the cavemen before its first blow lands:
            // keep watching until it has hit them and met the mammoth.
            while (Time.realtimeSinceStartup < deadline && !(mammothFought && cavemenHurt))
            {
                yield return null;
                if (world.Enemies.TotalSpawned < 1)
                {
                    continue;
                }

                simulation.ReadStatesSynchronous(states, 1);
                var position = states[0].Position;
                if (spawnedAt < 0f)
                {
                    spawnedAt = Time.time;
                }

                if (Time.time - spawnedAt < 1f)
                {
                    continue;
                }
                bossThrown |= states[0].AirHeight > 0f;
                if (previousTime > 0f && Time.time - previousTime > 0.25f)
                {
                    var speed = (position - previous).magnitude / (Time.time - previousTime);
                    var nearCavemen = NearestCaveman(caveTower, new Vector3(position.x, 0f, position.y)) < 1.2f;
                    if (nearCavemen && !mammothFought)
                    {
                        slowest = Mathf.Min(slowest, speed);
                    }
                    else if (charge.ChargeCount == 0)
                    {
                        freeSpeed = Mathf.Max(freeSpeed, speed);
                    }

                    previous = position;
                    previousTime = Time.time;
                }
                else if (previousTime < 0f)
                {
                    previous = position;
                    previousTime = Time.time;
                }

                foreach (var unit in caveTower.GetComponentsInChildren<AlliedUnitActor>())
                {
                    cavemenHurt |= unit.CurrentHealth < unit.MaximumHealth;
                }

                mammothFought |= charge.IsFighting;
            }

            Debug.Log($"Boss: free speed {freeSpeed:F2} m/s, slowest among cavemen {slowest:F2} m/s, cavemen hurt {cavemenHurt}; mammoth ran {charge.LastRunDistance:F1} m and fought {mammothFought}.");
            Assert.That(cavemenHurt, Is.True, "The boss did not strike the cavemen.");
            Assert.That(slowest, Is.LessThan(freeSpeed * 0.9f), "The cavemen did not slow the boss.");
            Assert.That(slowest, Is.GreaterThan(0.05f), "The cavemen stopped the boss.");
            Assert.That(mammothFought, Is.True, "The mammoth did not stop at the boss.");
            Assert.That(charge.LastRunDistance, Is.LessThan(world.Mammoth.chargeDistance - 1f), "The mammoth ran its whole charge through the boss.");
            Assert.That(bossThrown, Is.False, "The mammoth threw the boss.");
        }

        private static float NearestCaveman(TowerActor cave, Vector3 position)
        {
            var nearest = float.MaxValue;
            foreach (var unit in cave.GetComponentsInChildren<AlliedUnitActor>())
            {
                if (unit.IsAlive)
                {
                    var offset = unit.Position - position;
                    offset.y = 0f;
                    nearest = Mathf.Min(nearest, offset.magnitude);
                }
            }

            return nearest;
        }

        private static int Burning(World world)
        {
            var simulation = PrehistoricTowerTests.Simulation(world);
            var count = world.Enemies.TotalSpawned;
            var states = new GpuHordeSimulation.AgentState[count];
            simulation.ReadStatesSynchronous(states, count);
            var burning = 0;
            foreach (var state in states)
            {
                burning += state.Status == 1u && state.BurnTimer > 0f ? 1 : 0;
            }

            return burning;
        }

        private static int Alive(TowerActor tower)
        {
            var alive = 0;
            foreach (var unit in tower.GetComponentsInChildren<AlliedUnitActor>())
            {
                alive += unit.IsAlive ? 1 : 0;
            }

            return alive;
        }

        private static void Kill(TowerActor tower)
        {
            foreach (var unit in tower.GetComponentsInChildren<AlliedUnitActor>())
            {
                if (unit.IsAlive)
                {
                    unit.ApplyGpuCombatState(0f, true, null);
                    return;
                }
            }
        }

        private TowerDefinition FindTower(string id)
        {
            foreach (var tower in SampleContent.Create().Towers)
            {
                if (tower.id == id)
                {
                    cleanup.Add(tower);
                    return tower;
                }
            }

            Assert.Fail($"No tower {id} in the game.");
            return null;
        }

        // The Shaman and the Brute as the levels use them.
        private static (EnemyDefinition shaman, EnemyDefinition brute) LevelEnemies()
        {
            var content = SampleContent.Create();
            EnemyDefinition shaman = null;
            EnemyDefinition brute = null;
            foreach (var level in content.Levels)
            {
                foreach (var entry in level.wave.entries)
                {
                    if (entry.enemy.id == "shaman") shaman = entry.enemy;
                    if (entry.enemy.id == "brute") brute = entry.enemy;
                }
            }

            return (shaman, brute);
        }

        private IEnumerator ChargeIntoBrutes(bool upgraded, System.Action<(float, int)> done)
        {
            var world = CreateWorld(cleanup);
            world.Mammoth.pushesHeavy = upgraded;
            var wave = OnlyEnemy(world, "brute", 24, out _);
            Assert.That(world.Towers.TryPlace(world.Mammoth, new Vector3(-17.6f, 0f, 2f)), Is.True);
            var charge = world.Towers.Towers[0].GetComponent<BeastCharge>();
            world.Enemies.BeginWave(wave, world.Route, useDataHordePrototype: true);
            var thrown = 0;
            var deadline = Time.realtimeSinceStartup + 45f;
            while (!charge.IsFighting && Time.realtimeSinceStartup < deadline)
            {
                if (charge.IsCharging)
                {
                    thrown = Mathf.Max(thrown, AirborneCount(world));
                }

                yield return null;
            }

            Assert.That(charge.IsFighting, Is.True, "The mammoth never charged into the Orc Brutes.");
            done((charge.LastRunDistance, thrown));
        }

        private WaveDefinition OnlyEnemy(World world, string id, int count, out EnemyDefinition enemy)
        {
            enemy = null;
            foreach (var entry in world.Wave.entries)
            {
                if (entry.enemy.id == id)
                {
                    enemy = Object.Instantiate(entry.enemy);
                    cleanup.Add(enemy);
                    break;
                }
            }

            Assert.That(enemy, Is.Not.Null, id);
            var wave = Object.Instantiate(world.Wave);
            cleanup.Add(wave);
            wave.totalEnemyCount = count;
            wave.entries = new[] { new WaveEntry { enemy = enemy, count = count } };
            return wave;
        }

        private static IEnumerator WaitForSpawned(World world, int count)
        {
            var deadline = Time.realtimeSinceStartup + 20f;
            while (world.Enemies.TotalSpawned < count && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
        }

        private IEnumerator Clean()
        {
            foreach (var item in cleanup)
            {
                if (item != null)
                {
                    Object.Destroy(item);
                }
            }

            cleanup.Clear();
            yield return null;
        }
    }
}
