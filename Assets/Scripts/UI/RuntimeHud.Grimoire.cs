using System;
using System.Text;
using System.Collections.Generic;
using TowerDefense.Data;
using TowerDefense.Input;
using TowerDefense.Runtime;
using TowerDefense.Save;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TowerDefense.UI
{
    public sealed partial class RuntimeHud : MonoBehaviour
    {
        private Button codexToggleButton;

        private GameObject codexPanel;

        private RectTransform codexListContent;

        private RectTransform codexDetailContent;

        private Text codexDetailText;

        private CodexSector codexSector = CodexSector.Turrets;

        private string selectedCodexId;

        private float codexScroll;

        private float codexDetailScroll;

        private bool codexListDirty = true;

        private bool codexPanelVisible;

        private enum CodexSector
        {
            Turrets,
            ActiveWeapons,
            Enemies,
            Bosses,
            Levels
        }

        private void ToggleCodexPanel()
        {
            codexPanelVisible = !codexPanelVisible;
            if (codexPanelVisible)
            {
                CloseDevPanel();
                if (playtestPanelVisible)
                {
                    SetPlaytestPanelVisible(false);
                }
                statsPanelVisible = false;
                debugSpawnPanelVisible = false;
                codexListDirty = true;
            }

            if (codexPanel != null)
            {
                codexPanel.SetActive(codexPanelVisible && !IsUpgradePanelOpen());
            }

            if (statsPanel != null)
            {
                statsPanel.SetActive(false);
            }

            if (debugSpawnPanel != null)
            {
                debugSpawnPanel.SetActive(false);
            }

            UpdateModalBackdrop();
        }

        private void CreateCodexPanel(Transform parent)
        {
            codexPanel = CreatePanel("BreakerGrimoirePanel", parent, new Vector2(-8f, -36f), new Vector2(600f, 344f), new Vector2(1f, 1f), new Vector2(1f, 1f));
            input.RegisterBlockingUiRect(codexPanel.GetComponent<RectTransform>());
            var title = CreateText("CodexTitle", codexPanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 15);
            ConfigureCenteredRect(title.GetComponent<RectTransform>(), new Vector2(0f, -18f), new Vector2(480f, 24f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            title.text = "THE BREAKER'S GRIMOIRE";
            title.fontStyle = FontStyle.Bold;
            AddTopStripe(codexPanel, PtAccent);

            CreateButton("CodexTurrets", codexPanel.transform, "TURRETS", new Vector2(-240f, -50f), new Vector2(92f, 24f), 10)
                .onClick.AddListener(() => SetCodexSector(CodexSector.Turrets));
            CreateButton("CodexActive", codexPanel.transform, "ACTIVE", new Vector2(-120f, -50f), new Vector2(92f, 24f), 10)
                .onClick.AddListener(() => SetCodexSector(CodexSector.ActiveWeapons));
            CreateButton("CodexEnemies", codexPanel.transform, "ENEMIES", new Vector2(0f, -50f), new Vector2(92f, 24f), 10)
                .onClick.AddListener(() => SetCodexSector(CodexSector.Enemies));
            CreateButton("CodexBosses", codexPanel.transform, "BOSSES", new Vector2(120f, -50f), new Vector2(92f, 24f), 10)
                .onClick.AddListener(() => SetCodexSector(CodexSector.Bosses));
            CreateButton("CodexLevels", codexPanel.transform, "LEVELS", new Vector2(240f, -50f), new Vector2(92f, 24f), 10)
                .onClick.AddListener(() => SetCodexSector(CodexSector.Levels));

            var listViewport = CreatePanel("CodexListViewport", codexPanel.transform, new Vector2(-185f, -82f), new Vector2(190f, 250f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f));
            listViewport.GetComponent<Image>().color = PtCard;
            listViewport.AddComponent<Mask>().showMaskGraphic = false;
            var scrollInput = listViewport.AddComponent<CodexListScrollInput>();
            scrollInput.Initialize(OnCodexListScrolled);

            var listContentObject = new GameObject("CodexListContent");
            listContentObject.transform.SetParent(listViewport.transform, false);
            codexListContent = listContentObject.AddComponent<RectTransform>();
            codexListContent.anchorMin = new Vector2(0.5f, 1f);
            codexListContent.anchorMax = new Vector2(0.5f, 1f);
            codexListContent.pivot = new Vector2(0.5f, 1f);
            codexListContent.sizeDelta = new Vector2(178f, 250f);

            var detailPanel = CreatePanel("CodexDetails", codexPanel.transform, new Vector2(118f, -82f), new Vector2(366f, 250f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f));
            detailPanel.GetComponent<Image>().color = PtCard;
            detailPanel.AddComponent<Mask>().showMaskGraphic = false;
            var detailScrollInput = detailPanel.AddComponent<CodexListScrollInput>();
            detailScrollInput.Initialize(OnCodexDetailScrolled);

            var detailContentObject = new GameObject("CodexDetailContent");
            detailContentObject.transform.SetParent(detailPanel.transform, false);
            codexDetailContent = detailContentObject.AddComponent<RectTransform>();
            codexDetailContent.anchorMin = new Vector2(0.5f, 1f);
            codexDetailContent.anchorMax = new Vector2(0.5f, 1f);
            codexDetailContent.pivot = new Vector2(0.5f, 1f);
            codexDetailContent.anchoredPosition = Vector2.zero;
            codexDetailContent.sizeDelta = new Vector2(330f, 230f);

            codexDetailText = CreateText("CodexDetailText", codexDetailContent, Vector2.zero, TextAnchor.UpperLeft, 11);
            ConfigureCenteredRect(codexDetailText.GetComponent<RectTransform>(), new Vector2(0f, -14f), new Vector2(330f, 230f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f));
            codexDetailText.color = PlaceholderPalette.Grey(.917f, 1f);

            codexPanelVisible = false;
            codexPanel.SetActive(false);
        }

        private void UpdateCodexPanel()
        {
            if (codexPanel == null || !codexPanel.activeSelf || codexDetailText == null || codexListContent == null)
            {
                return;
            }

            if (codexListDirty)
            {
                RebuildCodexList();
                codexListDirty = false;
            }

            UpdateCodexDetails();
        }

        private void SetCodexSector(CodexSector sector)
        {
            codexSector = sector;
            selectedCodexId = null;
            codexScroll = 0f;
            codexDetailScroll = 0f;
            codexListDirty = true;
            UpdateCodexDetails();
        }

        private void RebuildCodexList()
        {
            for (var i = codexListContent.childCount - 1; i >= 0; i--)
            {
                Destroy(codexListContent.GetChild(i).gameObject);
            }

            var entries = GetCodexEntries();
            if (entries.Count == 0)
            {
                var empty = CreateText("EmptyCodexList", codexListContent, Vector2.zero, TextAnchor.MiddleCenter, 11);
                ConfigureCenteredRect(empty.GetComponent<RectTransform>(), new Vector2(0f, -18f), new Vector2(168f, 32f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
                empty.text = "Nothing catalogued";
                empty.color = PlaceholderPalette.Grey(.765f, 1f);
                selectedCodexId = null;
                ApplyCodexScroll(entries.Count);
                return;
            }

            if (string.IsNullOrEmpty(selectedCodexId))
            {
                selectedCodexId = entries[0].id;
            }

            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var button = CreateButton($"CodexEntry_{entry.id}", codexListContent, entry.displayName, new Vector2(0f, -18f - i * 30f), new Vector2(168f, 24f), 10);
                button.onClick.AddListener(() =>
                {
                    selectedCodexId = entry.id;
                    codexDetailScroll = 0f;
                    codexListDirty = true;
                    UpdateCodexDetails();
                });
                HighlightSpeedButton(button, entry.id == selectedCodexId);
            }

            ApplyCodexScroll(entries.Count);
        }

        private void UpdateCodexDetails()
        {
            var entries = GetCodexEntries();
            CodexEntry selected = null;
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i].id == selectedCodexId)
                {
                    selected = entries[i];
                    break;
                }
            }

            codexDetailText.text = selected?.details ?? "Select an entry.";
            ApplyCodexDetailScroll();
        }

        private List<CodexEntry> GetCodexEntries()
        {
            var entries = new List<CodexEntry>();
            switch (codexSector)
            {
                case CodexSector.Turrets:
                    AddTurretCodexEntries(entries);
                    break;
                case CodexSector.ActiveWeapons:
                    if (activeWeapon.KnockbackDistance > 0f)
                    {
                        entries.Add(new CodexEntry("shockwave_bomb", activeWeapon.DisplayName,
                            $"{activeWeapon.DisplayName}\n\nA physics-test explosive with a lethal damage-only core and a fast expanding knockback wave. Enemies outside the visible core take no damage.\n\nDamage: {activeWeapon.Damage:0.0}\nDamage radius: {activeWeapon.Radius:0.0}\nKnockback reach: +{activeWeapon.KnockbackPropagationRadius:0.0}\nTargets: all reached by the shockwave\nKnockback: {activeWeapon.KnockbackDistance:0.0}\nCooldown: {activeWeapon.CooldownSeconds:0.0}s\nRole: crowd physics test"));
                    }
                    else
                    {
                        entries.Add(new CodexEntry("volley_of_arrows", activeWeapon.DisplayName,
                            $"{activeWeapon.DisplayName}\n\nManual burst weapon. Fires into a target area and damages only a capped number of enemies inside it, so timing and target choice matter.\n\nWeakness: Limited by cooldown and pierce cap; wasted shots hurt when enemies are spread out or only a few targets are inside the radius.\n\nDamage: {activeWeapon.Damage:0.0} per target\nRadius: {activeWeapon.Radius:0.0}\nPierce cap: {activeWeapon.MaxTargets}\nCooldown: {activeWeapon.CooldownSeconds:0.0}s\nProjectile: area volley\nRole: manual burst damage"));
                    }
                    break;
                case CodexSector.Enemies:
                    AddEnemyCodexEntries(entries, includeBosses: false);
                    break;
                case CodexSector.Bosses:
                    AddEnemyCodexEntries(entries, includeBosses: true);
                    break;
                case CodexSector.Levels:
                    AddLevelCodexEntries(entries);
                    break;
            }

            return entries;
        }

        private void AddLevelCodexEntries(List<CodexEntry> entries)
        {
            var levels = session.ListedLevels;
            if (levels == null || levels.Count == 0)
            {
                return;
            }

            for (var i = 0; i < levels.Count; i++)
            {
                var level = levels[i];
                if (level != null)
                {
                    entries.Add(new CodexEntry(level.id, level.displayName, FormatLevelCodexDetails(level)));
                }
            }
        }

        private void AddTurretCodexEntries(List<CodexEntry> entries)
        {
            var towerDefinitions = session.UnlockedTowerDefinitions;
            if (towerDefinitions == null)
            {
                return;
            }

            for (var i = 0; i < towerDefinitions.Count; i++)
            {
                var tower = towerDefinitions[i];
                entries.Add(new CodexEntry(tower.id, tower.displayName,
                    $"{tower.displayName}\n\n{tower.shortDescription}\n\nWeakness: {tower.weaknessDescription}\n\n{FormatTowerCodexStats(tower)}"));
            }
        }

        private void AddEnemyCodexEntries(List<CodexEntry> entries, bool includeBosses)
        {
            var waveEntries = session.Level?.wave?.entries;
            if (waveEntries == null || waveEntries.Length == 0)
            {
                return;
            }

            var seen = new HashSet<string>();
            for (var i = 0; i < waveEntries.Length; i++)
            {
                var enemy = waveEntries[i].enemy;
                if (enemy == null || !seen.Add(enemy.id) || (enemy.role == EnemyRole.Boss) != includeBosses)
                {
                    continue;
                }

                if (!session.HasEncounteredEnemy(enemy))
                {
                    continue;
                }

                entries.Add(new CodexEntry(enemy.id, enemy.displayName,
                    $"{enemy.displayName}\n\n{enemy.shortDescription}\n\nWeakness: {enemy.weaknessDescription}\n\n{FormatEnemyCodexStats(enemy)}"));
            }
        }

        private string FormatLevelCodexDetails(LevelDefinition level)
        {
            var progress = session.GetLevelProgress(level.id);
            var firstClearClaimed = progress.firstClearClaimed || session.Profile.clearedLevelIds.Contains(level.id);
            var text = new StringBuilder();
            text.AppendLine(level.displayName);
            text.AppendLine();
            text.AppendLine("Wave");
            text.AppendLine($"Total enemies: {level.wave?.totalEnemyCount ?? 0}");
            text.AppendLine(FormatWaveComposition(level.wave));
            text.AppendLine($"Path length: {GetLevelPathLength(level):0.0}m");
            if (level.wave != null && level.wave.useEndpointSeeking)
            {
                text.AppendLine("Pathing: endpoint-seeking crowd flow");
            }
            text.AppendLine($"Estimated duration: {FormatWaveDuration(level.wave)}");
            text.AppendLine();
            text.AppendLine("Recommended tactics");
            text.AppendLine(string.IsNullOrWhiteSpace(level.recommendedTactics) ? "No tactical notes yet." : level.recommendedTactics);
            text.AppendLine();
            text.AppendLine("Progress");
            text.AppendLine($"Attempts: {progress.attempts}");
            text.AppendLine($"Victories: {progress.victories}");
            text.AppendLine(progress.firstVictoryAttempt > 0 ? $"First victory: attempt {progress.firstVictoryAttempt}" : "First victory: not yet");
            text.AppendLine(progress.bestLivesRemaining > 0 ? $"Best lives remaining: {progress.bestLivesRemaining}" : "Best lives remaining: none");
            text.AppendLine();
            text.AppendLine("Current Test Session");
            text.AppendLine($"Runs: {progress.testSessionAttempts}");
            text.AppendLine($"Victories: {progress.testSessionVictories}");
            text.AppendLine(progress.testSessionFirstVictoryAttempt > 0
                ? $"First victory: run {progress.testSessionFirstVictoryAttempt}"
                : "First victory: not yet");
            text.AppendLine(progress.testSessionEquivalentAttempts != progress.testSessionAttempts
                ? $"Equivalent normal runs: ~{progress.testSessionEquivalentAttempts}"
                : "Equivalent normal runs: same as runs");
            if (progress.testSessionFirstVictoryEquivalentAttempt > 0 && progress.testSessionFirstVictoryEquivalentAttempt != progress.testSessionFirstVictoryAttempt)
            {
                text.AppendLine($"First victory equivalent: ~{progress.testSessionFirstVictoryEquivalentAttempt} normal runs");
            }
            text.AppendLine();
            text.AppendLine("Rewards");
            text.AppendLine($"Normal: {FormatRewardStatus(progress.attempts > 0, "Started")}");
            text.AppendLine($"Essence: 2 {FormatCurrencySymbol(CurrencyType.KillEssence)} per 10 enemy mass killed");
            text.AppendLine($"Victory Sigil: {FormatRewardStatus(firstClearClaimed, FormatCurrencyAmount(level.firstClearReward))}");
            text.AppendLine($"Boss Sigil: {FormatRewardStatus(progress.bossClearClaimed, FormatCurrencyAmount(level.bossClearReward), "planned")}");
            text.Append($"Challenge Sigil: {FormatRewardStatus(progress.challengeClaimed, FormatCurrencyAmount(level.challengeReward), "planned")}");
            return text.ToString();
        }

        private static string HumanizeEnumName(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(value.Length + 4);
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (i > 0 && char.IsUpper(c) && !char.IsUpper(value[i - 1]))
                {
                    sb.Append(' ');
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static string FormatTowerCodexStats(TowerDefinition tower)
        {
            var text = new StringBuilder();
            text.AppendLine($"Role: {HumanizeEnumName(tower.role.ToString())}");
            text.AppendLine(tower.perTypeLimit > 0
                ? $"Starting limit: {tower.perTypeLimit}"
                : "Starting limit: Unlocked via Skill Tree");
            switch (tower.behavior)
            {
                case TowerBehavior.SlowAura:
                    text.AppendLine($"Range: {tower.range:0.0}");
                    text.AppendLine($"Slow: {tower.slowPercent:0}%");
                    text.AppendLine($"Slow capacity: {tower.slowCapacity:0.0} mass");
                    text.Append("Projectile: none");
                    break;
                case TowerBehavior.Barrier:
                    text.AppendLine($"Health: {tower.health:0}");
                    text.AppendLine($"Thorns: {tower.thornsDamage:0.0}");
                    text.Append("Projectile: none");
                    break;
                case TowerBehavior.Barracks:
                    text.AppendLine($"Unit: {tower.barracksUnitType}");
                    text.AppendLine($"Capacity: {tower.barracksCapacity} slots");
                    text.AppendLine($"Respawn: {tower.barracksRespawnSeconds:0.0}s");
                    text.AppendLine($"Unit health: {tower.alliedUnitHealth:0.0}");
                    text.AppendLine($"Unit damage: {tower.alliedUnitDamage:0.0}");
                    text.AppendLine($"Unit defense: {tower.alliedUnitDefense:0.0}");
                    text.AppendLine($"Unit range: {tower.alliedUnitRange:0.0}");
                    text.AppendLine($"Move speed: {tower.alliedUnitMoveSpeed:0.0}");
                    text.Append($"Block capacity: {tower.alliedUnitBlockCapacity:0.0} mass");
                    break;
                case TowerBehavior.Charge:
                    text.AppendLine($"Health: {tower.beastHealth:0}");
                    text.AppendLine($"Trample damage: {tower.damage:0.0} per enemy per charge");
                    text.AppendLine($"Range: {tower.range:0.0}");
                    text.AppendLine($"Charge: every {tower.fireInterval:0.0}s, {tower.chargeDistance:0} m at {tower.chargeSpeed:0} m/s");
                    text.AppendLine($"Width: {tower.chargeRadius * 2f:0.0} m");
                    text.Append($"Knockback: {tower.knockbackDistance:0.0}");
                    break;
                default:
                    var projectileLine = tower.projectilePattern == ProjectilePattern.ArcSplash
                        ? $"Projectile: arcing splash\nSplash radius: {tower.splashRadius:0.0}\nKnockback: {tower.knockbackDistance:0.0}"
                        : $"Projectile: single target\nPierce: {tower.pierce}";
                    var fireLine = tower.appliesFire
                        ? $"\nFire: {tower.fireDamagePerTick:0.0} damage/tick, {tower.fireTicksPerSecond:0.0} ticks/sec, {tower.fireMaxStacks} max stacks, {tower.fireDuration:0.0}s"
                        : string.Empty;
                    text.AppendLine($"Damage: {tower.damage:0.0} per hit");
                    text.AppendLine($"Range: {tower.range:0.0}");
                    text.AppendLine($"Fire rate: {1f / Mathf.Max(0.01f, tower.fireInterval):0.0}/sec");
                    text.AppendLine($"Can hit flying: {(tower.canHitFlying ? "yes" : "no")}");
                    text.Append($"{projectileLine}{fireLine}");
                    break;
            }

            return text.ToString();
        }

        private static string FormatEnemyCodexStats(EnemyDefinition enemy)
        {
            var text = new StringBuilder();
            text.AppendLine($"Role: {HumanizeEnumName(enemy.role.ToString())}");
            text.AppendLine($"Health: {enemy.maxHealth:0}");
            text.AppendLine($"Speed: {enemy.speed:0.0}");
            text.AppendLine($"Mass: {enemy.mass:0.0}");
            text.AppendLine($"Attack: {enemy.attackDamage:0.0} every {enemy.attackInterval:0.0}s");
            text.AppendLine($"Vs barriers: x{enemy.wallDamageMultiplier:0.0}");
            text.AppendLine($"Vs allied units: x{enemy.alliedDamageMultiplier:0.0}");
            text.AppendLine($"Life damage: {enemy.lifeDamage}");
            text.AppendLine($"Kill reward: 2 {FormatCurrencySymbol(CurrencyType.KillEssence)} per 10 reward mass");

            var abilities = new List<string>();
            if (enemy.isFlying)
            {
                abilities.Add("Flying");
            }
            if (enemy.healsEnemies)
            {
                abilities.Add($"Heals allies for {enemy.healAmount:0.0}");
            }
            if (enemy.drainsAllies)
            {
                abilities.Add("Drains allied units and can raise max health");
            }
            if (enemy.infectsAllies)
            {
                abilities.Add("Infects killed allied units");
            }
            if (enemy.revivesOnce)
            {
                abilities.Add("Revives once at 50% health");
            }

            if (abilities.Count > 0)
            {
                text.Append("\nAbilities: ");
                text.Append(string.Join(", ", abilities));
            }

            return text.ToString();
        }

        private void OnCodexListScrolled(float scrollDelta)
        {
            codexScroll -= scrollDelta * 28f;
            ApplyCodexScroll(GetCodexEntries().Count);
        }

        private void OnCodexDetailScrolled(float scrollDelta)
        {
            codexDetailScroll -= scrollDelta * 34f;
            ApplyCodexDetailScroll();
        }

        private void ApplyCodexScroll(int entryCount)
        {
            if (codexListContent == null)
            {
                return;
            }

            var contentHeight = Mathf.Max(250f, entryCount * 30f + 18f);
            codexListContent.sizeDelta = new Vector2(codexListContent.sizeDelta.x, contentHeight);
            var maxScroll = Mathf.Max(0f, contentHeight - 250f);
            codexScroll = Mathf.Clamp(codexScroll, 0f, maxScroll);
            codexListContent.anchoredPosition = new Vector2(0f, codexScroll);
        }

        private void ApplyCodexDetailScroll()
        {
            if (codexDetailContent == null || codexDetailText == null)
            {
                return;
            }

            var textRect = codexDetailText.GetComponent<RectTransform>();
            var contentHeight = Mathf.Max(230f, codexDetailText.preferredHeight + 34f);
            codexDetailContent.sizeDelta = new Vector2(codexDetailContent.sizeDelta.x, contentHeight);
            if (textRect != null)
            {
                textRect.sizeDelta = new Vector2(textRect.sizeDelta.x, contentHeight - 28f);
            }

            var maxScroll = Mathf.Max(0f, contentHeight - 230f);
            codexDetailScroll = Mathf.Clamp(codexDetailScroll, 0f, maxScroll);
            codexDetailContent.anchoredPosition = new Vector2(0f, codexDetailScroll);
        }

        private sealed class CodexListScrollInput : MonoBehaviour, IScrollHandler
        {
            private System.Action<float> onScrolled;

            public void Initialize(System.Action<float> scrolled)
            {
                onScrolled = scrolled;
            }

            public void OnScroll(PointerEventData eventData)
            {
                onScrolled?.Invoke(eventData.scrollDelta.y);
            }
        }

        private sealed class CodexEntry
        {
            public readonly string id;
            public readonly string displayName;
            public readonly string details;

            public CodexEntry(string id, string displayName, string details)
            {
                this.id = id;
                this.displayName = displayName;
                this.details = details;
            }
        }

    }
}
