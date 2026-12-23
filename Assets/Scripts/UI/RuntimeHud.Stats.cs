using System.Collections.Generic;
using TowerDefense.Data;
using TowerDefense.Runtime;
using UnityEngine;
using UnityEngine.UI;

namespace TowerDefense.UI
{
    // Live and post-run breakdown of player damage, enemy threat (HP share, wall/defender damage,
    // leaks) and Shaman healing (total and per healed enemy type).
    public sealed partial class RuntimeHud
    {
        private static readonly Color StHeal = new Color32(78, 212, 168, 255);
        private static readonly Color StWall = new Color32(232, 168, 72, 255);
        private static readonly Color StDamageBar = new Color32(102, 168, 232, 255);
        private static readonly Color StFire = new Color32(244, 134, 66, 255);

        private const float StWidth = 448f;
        private const float StMaxHeight = 520f;
        private const float StRefreshInterval = 0.2f;

        private RectTransform statsDynamic;
        private RectTransform statsScrollContent;
        private float statsSavedScrollY;
        private int statsBuiltEnemyVersion = -1;
        private int statsBuiltTowerCount = -1;
        private float statsNextRefreshTime;
        private float statsLastTotalDamage = -1f;

        private void CreateStatsPanel(Transform parent)
        {
            statsPanel = CreatePanel("StatsPanel", parent, new Vector2(-8f, -36f), new Vector2(StWidth, 240f), new Vector2(1f, 1f), new Vector2(1f, 1f));
            var bg = statsPanel.GetComponent<Image>();
            if (bg != null)
            {
                bg.color = PtBackground;
            }

            var outline = statsPanel.AddComponent<Outline>();
            outline.effectColor = new Color(PtAccent.r, PtAccent.g, PtAccent.b, 0.35f);
            outline.effectDistance = new Vector2(1f, -1f);
            input.RegisterBlockingUiRect(statsPanel.GetComponent<RectTransform>());
            AddTopStripe(statsPanel, PtAccent);

            var content = new GameObject("StatsContent", typeof(RectTransform));
            content.transform.SetParent(statsPanel.transform, false);
            statsDynamic = content.GetComponent<RectTransform>();
            statsDynamic.anchorMin = Vector2.zero;
            statsDynamic.anchorMax = Vector2.one;
            statsDynamic.offsetMin = Vector2.zero;
            statsDynamic.offsetMax = Vector2.zero;

            statsPanelVisible = false;
            statsPanel.SetActive(false);
        }

        private void UpdateStatsPanel()
        {
            if (statsPanel == null || !statsPanel.activeSelf || statsDynamic == null)
            {
                return;
            }

            if (Time.unscaledTime < statsNextRefreshTime)
            {
                return;
            }

            var unlockedTowers = towers.AvailableTowers;
            var totalDamage = ComputeTotalPlayerDamage(unlockedTowers);
            var enemyStats = enemies != null ? enemies.RunStats : null;
            var enemyVersion = enemyStats != null ? enemyStats.Version : -1;

            if (statsBuiltEnemyVersion == enemyVersion &&
                statsBuiltTowerCount == unlockedTowers.Count &&
                Mathf.Abs(statsLastTotalDamage - totalDamage) < 0.5f)
            {
                return;
            }

            statsNextRefreshTime = Time.unscaledTime + StRefreshInterval;
            statsBuiltEnemyVersion = enemyVersion;
            statsBuiltTowerCount = unlockedTowers.Count;
            statsLastTotalDamage = totalDamage;
            RebuildStatsPanel(unlockedTowers, totalDamage, enemyStats);
        }

        private float ComputeTotalPlayerDamage(IReadOnlyList<TowerDefinition> unlockedTowers)
        {
            var total = activeWeapon != null ? activeWeapon.TotalDamageDealt : 0f;
            if (unlockedTowers != null)
            {
                for (var i = 0; i < unlockedTowers.Count; i++)
                {
                    total += towers.GetDamageDealt(unlockedTowers[i]);
                }
            }

            return total;
        }

        private void RebuildStatsPanel(IReadOnlyList<TowerDefinition> unlockedTowers, float totalDamage, EnemyRunStats enemyStats)
        {
            if (statsScrollContent != null)
            {
                statsSavedScrollY = statsScrollContent.anchoredPosition.y;
            }

            for (var i = statsDynamic.childCount - 1; i >= 0; i--)
            {
                Destroy(statsDynamic.GetChild(i).gameObject);
            }

            var root = statsDynamic;
            const float pad = 12f;
            const float innerWidth = StWidth - pad * 2f;

            // Header.
            PtLabel(root, pad, 8f, 260f, 20f, "RUN STATS", 13, PtText, TextAnchor.MiddleLeft, true);
            PtLabel(root, StWidth - pad - 80f, 8f, 80f, 20f, "[TAB]", 10, PtDim, TextAnchor.MiddleRight, true);

            // Scrollable body so it fits cleanly on any screen height.
            const float scrollTop = 32f;
            var maxViewportHeight = Mathf.Max(140f, StMaxHeight - scrollTop - 10f);
            var scrollContent = PtScroll(root, "StatsScroll", pad, scrollTop, innerWidth, maxViewportHeight);
            var y = 0f;

            // Section 1: Player damage.
            PtLabel(scrollContent, 0f, y, innerWidth, 16f,
                totalDamage > 0.5f ? $"YOUR DAMAGE  ·  {FormatStatNumber(totalDamage)} TOTAL" : "YOUR DAMAGE",
                10, PtDim, TextAnchor.MiddleLeft, true);
            y += 18f;

            var colGap = 8f;
            var colWidth = (innerWidth - colGap) * 0.5f;
            var towerRows = unlockedTowers != null ? unlockedTowers.Count : 0;

            if (activeWeapon != null)
            {
                var activeDmg = activeWeapon.TotalDamageDealt;
                var activeShare = totalDamage > 0.5f ? activeDmg / totalDamage : 0f;
                BuildDamageRow(scrollContent, colWidth + colGap, y, colWidth, activeWeapon.DisplayName, activeDmg, activeShare, StDamageBar);
            }

            if (towerRows == 0)
            {
                PtBox(scrollContent, 0f, y, colWidth, 22f, PtCard);
                PtLabel(scrollContent, 8f, y, colWidth - 16f, 22f, "No towers unlocked", 10, PtDim, TextAnchor.MiddleLeft);
                y += 24f;
            }
            else
            {
                var towerY = y;
                for (var i = 0; i < towerRows; i++)
                {
                    var tower = unlockedTowers[i];
                    var dmg = towers.GetDamageDealt(tower);
                    var share = totalDamage > 0.5f ? dmg / totalDamage : 0f;
                    var breakdown = towers.GetDamageBreakdown(tower);
                    var rowWidth = breakdown.HasBreakdown ? innerWidth : colWidth;
                    if (i == 0 && breakdown.HasBreakdown && activeWeapon != null)
                    {
                        towerY += 24f;
                    }
                    BuildDamageRow(scrollContent, 0f, towerY, rowWidth, tower.displayName, dmg, share, PtAccent);
                    towerY += 22f;

                    if (breakdown.HasBreakdown)
                    {
                        var hpArmParts = new List<string>();
                        if (breakdown.Health > 0.5f) hpArmParts.Add($"HP {FormatStatNumber(breakdown.Health)}");
                        if (breakdown.Armor > 0.5f) hpArmParts.Add($"Arm {FormatStatNumber(breakdown.Armor)}");

                        var enemyParts = new List<string>();
                        if (breakdown.Runners > 0.5f) enemyParts.Add($"Run {FormatStatNumber(breakdown.Runners)}");
                        if (breakdown.Brutes > 0.5f) enemyParts.Add($"Brute {FormatStatNumber(breakdown.Brutes)}");
                        if (breakdown.Shamans > 0.5f) enemyParts.Add($"Sham {FormatStatNumber(breakdown.Shamans)}");

                        var dotParts = new List<string>();
                        if (breakdown.Fire > 0.5f) dotParts.Add($"Fire {FormatStatNumber(breakdown.Fire)}");
                        if (breakdown.Poison > 0.5f) dotParts.Add($"Poison {FormatStatNumber(breakdown.Poison)}");

                        var line1 = string.Join("  ·  ", hpArmParts);
                        if (enemyParts.Count > 0)
                        {
                            line1 = string.IsNullOrEmpty(line1)
                                ? string.Join("  ·  ", enemyParts)
                                : $"{line1}   |   {string.Join("  ·  ", enemyParts)}";
                        }

                        var detailHeight = dotParts.Count > 0 ? 30f : 16f;
                        PtBox(scrollContent, 0f, towerY, innerWidth, detailHeight, PtCardCurrent);
                        PtLabel(scrollContent, 8f, towerY + 1f, innerWidth - 16f, 14f, line1, 9, PtDim, TextAnchor.MiddleLeft);
                        if (dotParts.Count > 0)
                        {
                            var dotColor = breakdown.Poison >= breakdown.Fire ? StHeal : StFire;
                            PtLabel(scrollContent, 8f, towerY + 15f, innerWidth - 16f, 14f, string.Join("  ·  ", dotParts), 9, dotColor, TextAnchor.MiddleLeft);
                        }
                        towerY += detailHeight + 3f;
                    }
                    else
                    {
                        towerY += 2f;
                    }
                }
                y = Mathf.Max(y + 24f, towerY);
            }

            y += 8f;

            // Section 2: Enemy impact & Shaman healing.
            PtBox(scrollContent, 0f, y, innerWidth, 1f, PtTrack);
            y += 8f;

            PtLabel(scrollContent, 0f, y, innerWidth, 16f, "ENEMY IMPACT", 10, PtDim, TextAnchor.MiddleLeft, true);
            y += 18f;

            if (enemyStats == null || !enemyStats.HasData)
            {
                PtBox(scrollContent, 0f, y, innerWidth, 34f, PtCard);
                PtLabel(scrollContent, 10f, y + 6f, innerWidth - 20f, 22f,
                    "Start a run to see enemy difficulty, wall/defender damage and Shaman healing.",
                    10, PtDim, TextAnchor.MiddleLeft);
                y += 40f;
            }
            else
            {
                // Wave-level summary strip.
                var summaryParts = new List<string>
                {
                    $"Wave HP: {FormatStatNumber(enemyStats.TotalEffectiveHealth)}"
                };
                if (enemyStats.TotalHealed > 0.5f)
                {
                    var extraPct = enemyStats.TotalBaseHealth > 0.5f
                        ? enemyStats.TotalHealed / enemyStats.TotalBaseHealth * 100f
                        : 0f;
                    summaryParts.Add($"Healed: +{FormatStatNumber(enemyStats.TotalHealed)} (+{extraPct:0}%)");
                }
                if (enemyStats.TotalWallDamage > 0.5f)
                {
                    summaryParts.Add($"Wall dmg: {FormatStatNumber(enemyStats.TotalWallDamage)}");
                }
                if (enemyStats.TotalAllyDamage > 0.5f)
                {
                    summaryParts.Add($"Allies dmg: {FormatStatNumber(enemyStats.TotalAllyDamage)}");
                }

                PtBox(scrollContent, 0f, y, innerWidth, 24f, PtCardCurrent);
                PtLabel(scrollContent, 8f, y, innerWidth - 16f, 24f, string.Join("  ·  ", summaryParts), 10, PtText, TextAnchor.MiddleLeft, true);
                y += 30f;

                var entries = enemyStats.Entries;
                for (var i = 0; i < entries.Count; i++)
                {
                    y += BuildEnemyImpactCard(scrollContent, entries[i], enemyStats, y, innerWidth) + 6f;
                }
            }

            var contentHeight = Mathf.Max(y, 10f);
            scrollContent.sizeDelta = new Vector2(scrollContent.sizeDelta.x, contentHeight);

            // Resize panel height to content (clamped to StMaxHeight) and adjust viewport height to match.
            var desiredHeight = Mathf.Min(StMaxHeight, scrollTop + y + 10f);
            statsPanel.GetComponent<RectTransform>().sizeDelta = new Vector2(StWidth, desiredHeight);
            var viewportRect = (RectTransform)scrollContent.parent;
            var viewportHeight = Mathf.Max(40f, desiredHeight - scrollTop - 10f);
            viewportRect.sizeDelta = new Vector2(innerWidth, viewportHeight);

            var maxScroll = Mathf.Max(0f, contentHeight - viewportHeight);
            scrollContent.anchoredPosition = new Vector2(0f, Mathf.Clamp(statsSavedScrollY, 0f, maxScroll));
            statsScrollContent = scrollContent;
        }

        private static void BuildDamageRow(RectTransform parent, float x, float y, float width, string name, float damage, float share, Color accent)
        {
            const float h = 21f;
            PtBox(parent, x, y, width, h, PtCard);
            if (share > 0.005f)
            {
                PtBox(parent, x, y + h - 2f, Mathf.Max(2f, width * Mathf.Clamp01(share)), 2f, accent);
            }

            PtLabel(parent, x + 6f, y, width - 86f, h - 2f, name, 10, PtText, TextAnchor.MiddleLeft);
            PtLabel(parent, x + width - 82f, y, 76f, h - 2f, $"{FormatStatNumber(damage)}  {share * 100f:0}%", 10, PtText, TextAnchor.MiddleRight, true);
        }

        private static float BuildEnemyImpactCard(RectTransform parent, EnemyTypeRunStats entry, EnemyRunStats total, float y, float width)
        {
            var def = entry.Definition;
            var isShaman = def != null && def.healsEnemies;
            var isHeavy = def != null && (def.role == EnemyRole.Heavy || def.cannotBePushed);
            var stripe = isShaman ? StHeal : isHeavy ? PtOpen : PtAccent;

            // Compute card height dynamically depending on whether Shaman healing breakdown is present.
            var hasHealBreakdown = isShaman || entry.HealingDone > 0.5f;
            var hasTargetBreakdown = hasHealBreakdown && entry.HealingDoneByTarget.Count > 0;
            var height = 56f + (hasHealBreakdown ? 17f : 0f) + (hasTargetBreakdown ? 16f : 0f);

            PtBox(parent, 0f, y, width, height, PtCard);
            PtBox(parent, 0f, y, 4f, height, stripe);

            // Row 1: Name + Killed/Spawned + Leaked badge.
            var name = def != null && !string.IsNullOrEmpty(def.displayName) ? def.displayName : "Enemy";
            PtLabel(parent, 12f, y + 4f, width - 190f, 16f, name, 11, PtText, TextAnchor.MiddleLeft, true);

            var countText = $"Killed {entry.Killed}/{entry.Spawned}";
            if (entry.Escaped > 0)
            {
                PtLabel(parent, width - 178f, y + 4f, 100f, 16f, countText, 10, PtDim, TextAnchor.MiddleRight);
                PtLabel(parent, width - 74f, y + 4f, 66f, 16f, $"LEAK {entry.Escaped}", 10, PtDanger, TextAnchor.MiddleRight, true);
            }
            else
            {
                PtLabel(parent, width - 178f, y + 4f, 170f, 16f, countText, 10, PtDim, TextAnchor.MiddleRight);
            }

            // Row 2: HP pool & share of total wave HP (+ bar).
            var hpShare = total.TotalEffectiveHealth > 0.5f ? entry.EffectiveHealth / total.TotalEffectiveHealth : 0f;
            var hpLine = entry.HealingReceived > 0.5f
                ? $"HP: {FormatStatNumber(entry.BaseHealthSpawned)} + {FormatStatNumber(entry.HealingReceived)} healed ({hpShare * 100f:0}% of wave)"
                : $"HP: {FormatStatNumber(entry.BaseHealthSpawned)} ({hpShare * 100f:0}% of wave)";
            PtLabel(parent, 12f, y + 20f, width - 22f, 15f, hpLine, 10, PtDim, TextAnchor.MiddleLeft);

            // Row 3: Wall & Defenders damage.
            var wallPct = total.TotalWallDamage > 0.5f ? $" ({entry.DamageToWall / total.TotalWallDamage * 100f:0}%)" : string.Empty;
            var allyKills = entry.AlliesKilled > 0 ? $", {entry.AlliesKilled} kills" : string.Empty;
            var threatLine = $"Wall dmg: {FormatStatNumber(entry.DamageToWall)}{wallPct}  ·  Defenders dmg: {FormatStatNumber(entry.DamageToAllies)}{allyKills}";
            var threatColor = entry.DamageToWall > 0.5f || entry.DamageToAllies > 0.5f ? StWall : PtDim;
            PtLabel(parent, 12f, y + 36f, width - 22f, 15f, threatLine, 10, threatColor, TextAnchor.MiddleLeft);

            // Row 4 & 5: Shaman healing summary & per-target breakdown.
            var nextY = y + 52f;
            if (hasHealBreakdown)
            {
                var waveBonusPct = total.TotalBaseHealth > 0.5f ? entry.HealingDone / total.TotalBaseHealth * 100f : 0f;
                var healLine = $"Healed total: {FormatStatNumber(entry.HealingDone)} HP (+{waveBonusPct:0.#}% wave HP)  ·  {entry.HealApplications} heals";
                PtLabel(parent, 12f, nextY, width - 22f, 15f, healLine, 10, StHeal, TextAnchor.MiddleLeft, true);
                nextY += 16f;

                if (hasTargetBreakdown)
                {
                    var parts = new List<string>();
                    foreach (var pair in entry.HealingDoneByTarget)
                    {
                        var targetName = pair.Key != null && !string.IsNullOrEmpty(pair.Key.displayName)
                            ? pair.Key.displayName
                            : "Enemy";
                        var pct = entry.HealingDone > 0.5f ? pair.Value / entry.HealingDone * 100f : 0f;
                        parts.Add($"{targetName}: {FormatStatNumber(pair.Value)} ({pct:0}%)");
                    }

                    PtLabel(parent, 12f, nextY, width - 22f, 15f, string.Join("  ·  ", parts), 10, StHeal, TextAnchor.MiddleLeft);
                }
            }

            // Thin share bar along the bottom of the card.
            PtBox(parent, 12f, y + height - 3f, width - 22f, 2f, PtTrack);
            if (hpShare > 0.005f)
            {
                PtBox(parent, 12f, y + height - 3f, Mathf.Max(3f, (width - 22f) * Mathf.Clamp01(hpShare)), 2f, stripe);
            }

            return height;
        }

        private static string FormatStatNumber(float value)
        {
            if (value >= 100000f)
            {
                return $"{value / 1000f:0}k";
            }

            if (value >= 10000f)
            {
                return $"{value / 1000f:0.#}k";
            }

            return $"{value:0}";
        }
    }
}
