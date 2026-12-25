using System.Collections.Generic;
using System.Linq;
using TowerDefense.Data;
using TowerDefense.Save;
using TowerDefense.Simulation;
using UnityEngine;

namespace TowerDefense.Runtime
{
    public sealed class TowerManager : MonoBehaviour
    {
        private readonly List<TowerActor> towers = new();
        private readonly Dictionary<string, int> perTypeLimitBonuses = new();
        private readonly Dictionary<string, float> perTypeDamageMultipliers = new();
        private readonly Dictionary<string, float> perTypeFireRateMultipliers = new();
        private EnemyManager enemies;
        private PathRoute route;
        private float towerDamageMultiplier = 1f;
        private float towerFireRateMultiplier = 1f;
        private TowerActor selectedTower;
        private const float TowerPathClearance = 0.7f;

        public IReadOnlyList<TowerActor> Towers => towers;
        public IReadOnlyList<TowerDefinition> AvailableTowers { get; private set; }
        public int TowerCount => towers.Count;
        // A level challenge's cap on all towers (0: none). A saved layout still loads whole; the
        // run will not start until it fits (user, 2026-11-19).
        public int MaxTotalTowers { get; set; }
        public TowerActor SelectedTower => selectedTower;

        public void Initialize(EnemyManager enemyManager, PathRoute pathRoute, IReadOnlyList<TowerDefinition> towerDefinitions)
        {
            enemies = enemyManager;
            route = pathRoute;
            SetAvailableTowers(towerDefinitions);
        }

        public void SetAvailableTowers(IReadOnlyList<TowerDefinition> towerDefinitions)
        {
            AvailableTowers = towerDefinitions ?? System.Array.Empty<TowerDefinition>();
        }

        public void SetTowerDamageMultiplier(float multiplier)
        {
            towerDamageMultiplier = Mathf.Max(0.05f, multiplier);
            foreach (var tower in towers)
            {
                tower.SetDamageMultiplier(GetDamageMultiplier(tower.Definition));
            }
        }

        public void SetTowerFireRateMultiplier(float multiplier)
        {
            towerFireRateMultiplier = Mathf.Max(0.05f, multiplier);
            foreach (var tower in towers)
            {
                tower.SetFireRateMultiplier(GetFireRateMultiplier(tower.Definition));
            }
        }

        public void SetPerTypeDamageMultiplier(string towerId, float multiplier)
        {
            if (string.IsNullOrEmpty(towerId))
            {
                return;
            }

            perTypeDamageMultipliers[towerId] = Mathf.Max(0.05f, multiplier);
            foreach (var tower in towers)
            {
                if (tower.Definition != null && tower.Definition.id == towerId)
                {
                    tower.SetDamageMultiplier(GetDamageMultiplier(tower.Definition));
                }
            }
        }

        public void ClearPerTypeDamageMultipliers()
        {
            perTypeDamageMultipliers.Clear();
        }

        public void SetPerTypeFireRateMultiplier(string towerId, float multiplier)
        {
            if (string.IsNullOrEmpty(towerId))
            {
                return;
            }

            perTypeFireRateMultipliers[towerId] = Mathf.Max(0.05f, multiplier);
            foreach (var tower in towers)
            {
                if (tower.Definition != null && tower.Definition.id == towerId)
                {
                    tower.SetFireRateMultiplier(GetFireRateMultiplier(tower.Definition));
                }
            }
        }

        public void ClearPerTypeFireRateMultipliers()
        {
            perTypeFireRateMultipliers.Clear();
        }

        public void SetPerTypeLimitBonus(string towerId, int bonus)
        {
            if (string.IsNullOrEmpty(towerId))
            {
                return;
            }

            perTypeLimitBonuses[towerId] = Mathf.Max(0, bonus);
        }

        public void ClearPerTypeLimitBonuses()
        {
            perTypeLimitBonuses.Clear();
        }

        public int GetPerTypeLimit(TowerDefinition definition)
        {
            if (definition == null)
            {
                return 0;
            }

            return definition.perTypeLimit + (perTypeLimitBonuses.TryGetValue(definition.id, out var bonus) ? bonus : 0);
        }

        public bool CanPlace(TowerDefinition definition, Vector3 position)
        {
            return string.IsNullOrEmpty(GetPlacementBlockReason(definition, position));
        }

        public string GetPlacementBlockReason(TowerDefinition definition, Vector3 position)
        {
            return GetPlacementBlockReason(definition, position, true);
        }

        // checkGround false: a saved layout is put back as it was, even where the borders (2026-11-11)
        // would not let a tower be built now; only the limits still apply.
        private string GetPlacementBlockReason(TowerDefinition definition, Vector3 position, bool checkGround)
        {
            if (definition == null)
            {
                return "No tower selected.";
            }

            // Each tower's border is its real outline (TowerFootprints, user 2026-11-11).
            var border = TowerFootprints.World(definition, position, route);
            if (checkGround && OverlapsExistingTower(position, border))
            {
                return "Too close to another tower";
            }

            if (checkGround && definition.behavior != TowerBehavior.Barrier &&
                (border != null && border.Length >= 3
                    ? TowerFootprints.EntersRoad(border, route, position.y)
                    : IsTooCloseToPath(position)))
            {
                return "Too close to enemy path";
            }

            // Trees, big rocks and the river (LevelScenery, 2026-11-17).
            if (checkGround && LevelScenery.BlocksTower(route, border))
            {
                return "Blocked by trees, rocks or water";
            }

            if (checkGround && MaxTotalTowers > 0 && towers.Count >= MaxTotalTowers)
            {
                return $"Challenge: at most {MaxTotalTowers} towers";
            }

            if (towers.Count(tower => tower.Definition == definition) >= GetPerTypeLimit(definition))
            {
                return $"{definition.displayName} limit reached";
            }

            return string.Empty;
        }

        public bool TryPlace(TowerDefinition definition, Vector3 position)
        {
            return TryPlace(definition, position, true);
        }

        private bool TryPlace(TowerDefinition definition, Vector3 position, bool checkGround)
        {
            if (!string.IsNullOrEmpty(GetPlacementBlockReason(definition, position, checkGround)))
            {
                return false;
            }

            var go = TowerVisualFactory.CreateTowerVisual(definition, $"Tower_{definition.id}");
            go.transform.SetParent(transform);
            go.transform.position = position;
            if (definition.behavior == TowerBehavior.Barrier && route != null)
            {
                route.GetNearestRoadPoint(position, out var roadTangent);
                roadTangent.y = 0f;
                if (roadTangent.sqrMagnitude > 0.001f)
                {
                    go.transform.rotation = Quaternion.LookRotation(roadTangent.normalized, Vector3.up);
                }
            }
            var tower = go.AddComponent<TowerActor>();
            borders[tower] = TowerFootprints.World(definition, position, route);
            tower.Initialize(definition, enemies, GetDamageMultiplier(definition));
            tower.SetFireRateMultiplier(GetFireRateMultiplier(definition));
            towers.Add(tower);
            if (checkGround)
            {
                GameAudio.PlayTowerPlace(position);
            }
            return true;
        }

        public int CountOf(TowerDefinition definition)
        {
            return towers.Count(tower => tower.Definition == definition);
        }

        public bool RemoveNearest(Vector3 position, float radius = 1.15f)
        {
            var closest = GetTowerAt(position) ?? GetNearestTower(position, radius) ?? selectedTower;
            return RemoveTower(closest);
        }

        public bool RemoveTower(TowerActor tower)
        {
            if (tower == null || !towers.Contains(tower))
            {
                return false;
            }

            if (selectedTower == tower)
            {
                ClearSelectedTower();
            }

            var removedPos = tower.transform.position;
            towers.Remove(tower);
            borders.Remove(tower);
            Destroy(tower.gameObject);
            GameAudio.PlayTowerRemove(removedPos);
            return true;
        }

        public void RemoveAll()
        {
            foreach (var tower in towers)
            {
                if (tower != null)
                {
                    Destroy(tower.gameObject);
                }
            }

            towers.Clear();
            borders.Clear();
            selectedTower = null;
        }

        public List<TowerPlacementRecord> CaptureLayout()
        {
            return towers.Select(tower => new TowerPlacementRecord
            {
                towerId = tower.Definition.id,
                targetingMode = tower.TargetingMode,
                x = tower.transform.position.x,
                y = tower.transform.position.y,
                z = tower.transform.position.z,
                hasCustomRally = tower.HasCustomRallyPoint,
                rallyX = tower.RallyPoint.x,
                rallyY = tower.RallyPoint.y,
                rallyZ = tower.RallyPoint.z
            }).ToList();
        }

        public void LoadLayout(IEnumerable<TowerPlacementRecord> records)
        {
            RemoveAll();
            if (records == null || AvailableTowers == null)
            {
                return;
            }

            foreach (var record in records)
            {
                var definition = AvailableTowers.FirstOrDefault(tower => tower.id == record.towerId);
                if (definition != null)
                {
                    if (TryPlace(definition, new Vector3(record.x, record.y, record.z), checkGround: false))
                    {
                        var placed = towers[towers.Count - 1];
                        placed.SetTargetingMode(record.targetingMode);
                        if (record.hasCustomRally)
                        {
                            placed.ApplySavedRallyPoint(new Vector3(record.rallyX, record.rallyY, record.rallyZ));
                        }
                    }
                }
            }
        }

        public struct TowerDamageBreakdown
        {
            public float Health;
            public float Armor;
            public float Fire;
            public float Poison;
            public float Runners;
            public float Brutes;
            public float Shamans;

            public bool HasBreakdown => Health > 0.5f || Armor > 0.5f || Fire > 0.5f || Poison > 0.5f;
        }

        public float TotalDamageDealt => towers.Sum(tower => tower != null ? tower.DamageDealt : 0f);

        public float GetDamageDealt(TowerDefinition definition)
        {
            return towers.Where(tower => tower.Definition == definition).Sum(tower => tower.DamageDealt);
        }

        public TowerDamageBreakdown GetDamageBreakdown(TowerDefinition definition)
        {
            var breakdown = new TowerDamageBreakdown();
            for (var i = 0; i < towers.Count; i++)
            {
                var tower = towers[i];
                if (tower == null || tower.Definition != definition)
                {
                    continue;
                }

                breakdown.Health += tower.HealthDamageDealt;
                breakdown.Armor += tower.ArmorDamageDealt;
                breakdown.Fire += tower.FireDamageDealt;
                breakdown.Poison += tower.PoisonDamageDealt;
                breakdown.Runners += tower.RunnerDamageDealt;
                breakdown.Brutes += tower.BruteDamageDealt;
                breakdown.Shamans += tower.ShamanDamageDealt;
            }

            return breakdown;
        }

        public bool TrySelectNearest(Vector3 position, float radius = 1.15f)
        {
            var tower = GetTowerAt(position) ?? GetNearestTower(position, radius);
            SetSelectedTower(tower);
            return tower != null;
        }

        /// <summary>The tower whose border the point is inside, or null (a click on a tower, user 2026-11-18).</summary>
        public TowerActor GetTowerAt(Vector3 position)
        {
            var point = new Vector2(position.x, position.z);
            foreach (var tower in towers)
            {
                if (tower != null && tower.gameObject.activeSelf && borders.TryGetValue(tower, out var border) && Contains(border, point))
                {
                    return tower;
                }
            }

            return null;
        }

        private static bool Contains(Vector2[] polygon, Vector2 point)
        {
            var inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                if ((polygon[i].y > point.y) != (polygon[j].y > point.y) &&
                    point.x < (polygon[j].x - polygon[i].x) * (point.y - polygon[i].y) / (polygon[j].y - polygon[i].y) + polygon[i].x)
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        /// <summary>
        /// The tower a click would build: the one picked with 1-9, or, when that one is not there or
        /// all of its kind are built, the first that can still be built (user, 2026-11-18: a bought
        /// tower must go down with a click, no key first). Null when none can be.
        /// </summary>
        public TowerDefinition GetPlaceableTower(int selectedIndex)
        {
            if (AvailableTowers == null || AvailableTowers.Count == 0)
            {
                return null;
            }

            // Only the tower on the key pressed (user, 2026-11-26): a key with no tower leaves the mouse
            // free, with no ghost. A full tower shows no ghost either (TowerPlacementFeedback) and says its limit on a click.
            return selectedIndex >= 0 && selectedIndex < AvailableTowers.Count ? AvailableTowers[selectedIndex] : null;
        }

        public TowerActor GetNearestTower(Vector3 position, float radius = 1.15f)
        {
            TowerActor closest = null;
            var best = radius * radius;
            foreach (var tower in towers)
            {
                if (tower == null || !tower.gameObject.activeSelf)
                {
                    continue;
                }

                var dx = tower.transform.position.x - position.x;
                var dz = tower.transform.position.z - position.z;
                var distance = dx * dx + dz * dz;
                if (distance <= best)
                {
                    closest = tower;
                    best = distance;
                }
            }

            return closest;
        }

        public void ClearSelectedTower()
        {
            SetSelectedTower(null);
        }

        /// <summary>No tower selected (a click away from the towers, user 2026-11-18).</summary>
        public void ClearSelection() => SetSelectedTower(null);

        private void SetSelectedTower(TowerActor tower)
        {
            if (selectedTower == tower)
            {
                return;
            }

            if (selectedTower != null)
            {
                selectedTower.SetSelected(false);
            }

            selectedTower = tower;
            if (selectedTower != null)
            {
                selectedTower.SetSelected(true);
                GameAudio.PlayTowerSelect(selectedTower.transform.position);
            }
        }

        private float GetDamageMultiplier(TowerDefinition definition)
        {
            if (definition == null)
            {
                return towerDamageMultiplier;
            }

            return towerDamageMultiplier * (perTypeDamageMultipliers.TryGetValue(definition.id, out var multiplier) ? multiplier : 1f);
        }

        private float GetFireRateMultiplier(TowerDefinition definition)
        {
            if (definition == null)
            {
                return towerFireRateMultiplier;
            }

            return towerFireRateMultiplier * (perTypeFireRateMultipliers.TryGetValue(definition.id, out var multiplier) ? multiplier : 1f);
        }

        private bool IsTooCloseToPath(Vector3 position)
        {
            return route != null && route.IsInsideCorridor(position, TowerPathClearance);
        }

        // The borders of the towers standing, as placed.
        private readonly Dictionary<TowerActor, Vector2[]> borders = new();

        /// <summary>The towers a tower placed on `position` would overlap, border on border.</summary>
        public void GetOverlappingTowers(TowerDefinition definition, Vector3 position, List<TowerActor> into)
        {
            into.Clear();
            if (definition == null)
            {
                return;
            }

            var border = TowerFootprints.World(definition, position, route);
            foreach (var tower in towers)
            {
                if (tower != null && borders.TryGetValue(tower, out var other) && TowerFootprints.Overlap(border, other))
                {
                    into.Add(tower);
                }
            }
        }

        /// <summary>Where a tower is built when the player points at `pointer`: its middle under the pointer.</summary>
        public Vector3 SpotForPointer(TowerDefinition definition, Vector3 pointer) => TowerFootprints.SpotForCentre(definition, pointer, route);

        /// <summary>Which way a tower on `position` would face: to the road.</summary>
        public Vector3 FacingRoad(Vector3 position) => TowerFootprints.ToRoad(position, route);

        /// <summary>A placed tower's border on the map (x, z), or null.</summary>
        public Vector2[] BorderOf(TowerActor tower) => tower != null && borders.TryGetValue(tower, out var border) ? border : null;

        private bool OverlapsExistingTower(Vector3 position, Vector2[] border)
        {
            foreach (var tower in towers)
            {
                if (tower == null)
                {
                    continue;
                }

                if (borders.TryGetValue(tower, out var other) && border != null && border.Length >= 3)
                {
                    if (TowerFootprints.Overlap(border, other))
                    {
                        return true;
                    }

                    continue;
                }

                if ((tower.transform.position - position).sqrMagnitude < 1.1f)
                {
                    return true;
                }
            }

            return false;
        }

    }
}
