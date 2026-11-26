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
    /// The pointer stays in the middle of the tower it builds, whichever way the tower faces
    /// (user, 2026-11-26: it used to sit on the side towards the road). Slingers are built around
    /// level 1's road and each one's middle must be under the point clicked.
    /// The player's saves are put back afterwards.
    /// </summary>
    public sealed class TowerPointerCentreTests
    {
        private readonly Dictionary<string, byte[]> savedFiles = new();
        private readonly List<string> existedBefore = new();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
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

        // A number key with no tower on it leaves the mouse free: no tower to build, so no ghost
        // (user, 2026-11-26); before, the first tower that could still be built stood in for it.
        [UnityTest, Timeout(120000)]
        public IEnumerator KeyWithNoTower_BuildsNothing()
        {
            foreach (var file in Directory.GetFiles(Application.persistentDataPath, "*.json"))
            {
                existedBefore.Add(file);
                savedFiles[file] = File.ReadAllBytes(file);
            }

            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            var towers = Object.FindFirstObjectByType<TowerManager>();
            var count = towers.AvailableTowers.Count;
            Assert.That(towers.GetPlaceableTower(count), Is.Null, "The key after the last tower should build nothing.");
            Assert.That(towers.GetPlaceableTower(8), Is.Null);
            if (count > 0)
            {
                Assert.That(towers.GetPlaceableTower(0), Is.EqualTo(towers.AvailableTowers[0]));
            }
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator BuiltTower_IsCentredOnThePointer()
        {
            foreach (var file in Directory.GetFiles(Application.persistentDataPath, "*.json"))
            {
                existedBefore.Add(file);
                savedFiles[file] = File.ReadAllBytes(file);
            }

            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            var session = Object.FindFirstObjectByType<GameSession>();
            var towers = Object.FindFirstObjectByType<TowerManager>();
            var router = Object.FindFirstObjectByType<PlayerInputRouter>();
            router.enabled = false;
            session.SelectLevel("level_01");
            yield return null;
            towers.RemoveAll();
            var slingers = session.GetTowerDefinition("slingers");
            Assert.That(slingers, Is.Not.Null);

            var checkedTowers = 0;
            var facings = new List<Vector3>();
            // Spread over the map in a fixed shuffled order, so the towers face different ways.
            var pointers = new List<Vector3>();
            for (var x = -40f; x <= 40f; x += 6f)
            {
                for (var z = -40f; z <= 40f; z += 6f)
                {
                    pointers.Add(new Vector3(x, 0f, z));
                }
            }

            var random = new System.Random(2026);
            for (var i = pointers.Count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (pointers[i], pointers[j]) = (pointers[j], pointers[i]);
            }

            foreach (var pointer in pointers)
            {
                {
                    if (checkedTowers >= 12)
                    {
                        break;
                    }

                    var spot = towers.SpotForPointer(slingers, pointer);
                    var reason = towers.GetPlacementBlockReason(slingers, spot);
                    // Only where it could stand; the tower limits of the profile do not matter here.
                    if (reason.Contains("path") || reason.Contains("trees"))
                    {
                        continue;
                    }

                    // The tower's own building, as TowerActor puts it up on its spot.
                    var actor = new GameObject("Probe tower").AddComponent<TowerActor>();
                    actor.transform.position = spot;
                    var facing = towers.FacingRoad(spot);
                    var visual = SlingerTowerVisual.TryCreate(actor, facing, slingers.crewSize > 0 ? slingers.crewSize : 8);
                    Assert.That(visual, Is.Not.Null, "The slinger tower's models are missing.");
                    yield return null;
                    var centre = visual.Center;
                    var miss = new Vector2(centre.x - pointer.x, centre.z - pointer.z).magnitude;
                    Debug.Log($"POINTER {pointer} spot {spot} centre {centre} miss {miss:F2} m facing {facing}");
                    Assert.That(miss, Is.LessThan(0.5f), $"The tower built at {pointer} has its middle {miss:F2} m away from the pointer.");
                    facings.Add(facing);
                    checkedTowers++;
                    Object.Destroy(visual.gameObject);
                    Object.Destroy(actor.gameObject);
                }
            }

            Assert.That(checkedTowers, Is.GreaterThanOrEqualTo(4), "Too few places to build on.");
            var spread = 0f;
            foreach (var a in facings)
            {
                foreach (var b in facings)
                {
                    spread = Mathf.Max(spread, Vector3.Angle(a, b));
                }
            }

            Assert.That(spread, Is.GreaterThan(90f), "The towers checked should face different ways.");
        }
    }
}
