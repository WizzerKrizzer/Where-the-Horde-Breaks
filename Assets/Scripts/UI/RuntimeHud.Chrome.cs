using System.Collections.Generic;
using System.Text;
using TowerDefense.Data;
using TowerDefense.Runtime;
using UnityEngine;
using UnityEngine.UI;

namespace TowerDefense.UI
{
    // The HUD's frame in the playtest panel's style (user, 2026-11-26: "hard to find one's way,
    // too crowded"): a level card top left, one menu row top right, the towers bottom left, the
    // spear bottom centre, the battle and the challenges bottom right. The canvas is about 800 x 450
    // units on a wide screen; everything here is laid out in those units.
    public sealed partial class RuntimeHud
    {
        private static readonly Color HudPanel = new Color32(17, 19, 24, 232);
        private static readonly Color HudGo = new Color32(70, 140, 64, 255);
        private static readonly Color HudEasy = new Color32(112, 204, 92, 255);
        private static readonly Color HudMedium = new Color32(232, 160, 46, 255);
        private static readonly Color HudHard = new Color32(214, 78, 66, 255);
        private static readonly Color HudSelected = new Color32(64, 58, 36, 255);

        private const float StatusCardWidth = 236f;
        private const float MenuButtonHeight = 22f;
        private const float ChallengeCardWidth = 252f;
        private const float TowerCardWidth = 176f;

        private GameObject statusCard;
        private Text statusLevelText;
        private Text statusLivesText;
        private Text statusCurrencyText;
        private GameObject statusWaveRow;
        private Text statusWaveText;
        private Image statusWaveFill;

        private GameObject towerCard;
        private RectTransform towerCardRect;

        private GameObject challengeCard;
        private readonly List<Text> challengeNameTexts = new();
        private readonly List<Text> challengeRewardTexts = new();
        private readonly List<Image> challengeStripes = new();
        private GameObject challengeDetailCard;
        private RectTransform challengeDetailRect;

        private readonly List<Button> menuButtons = new();

        // ---- Level card, top left ----

        private void CreateStatusCard(Transform parent)
        {
            statusCard = CreateCard("StatusCard", parent, new Vector2(8f, -8f), new Vector2(StatusCardWidth, 50f), new Vector2(0f, 1f));
            PtBox(statusCard.transform, 0f, 0f, 3f, 50f, PtAccent);
            statusLevelText = PtLabel(statusCard.transform, 12f, 6f, StatusCardWidth - 70f, 16f, string.Empty, 11, PtText, TextAnchor.MiddleLeft, true);
            statusLivesText = PtLabel(statusCard.transform, StatusCardWidth - 64f, 6f, 54f, 16f, string.Empty, 11, PtText, TextAnchor.MiddleRight, true);
            statusCurrencyText = PtLabel(statusCard.transform, 12f, 26f, StatusCardWidth - 22f, 16f, string.Empty, 11, PtText, TextAnchor.MiddleLeft);
            statusCurrencyText.supportRichText = true;

            statusWaveRow = new GameObject("WaveRow", typeof(RectTransform));
            PtPlace(statusWaveRow, statusCard.transform, 0f, 46f, StatusCardWidth, 22f);
            statusWaveText = PtLabel(statusWaveRow.transform, 12f, 0f, StatusCardWidth - 22f, 12f, string.Empty, 9, PtDim, TextAnchor.MiddleLeft);
            PtBox(statusWaveRow.transform, 12f, 14f, StatusCardWidth - 24f, 3f, PtTrack);
            statusWaveFill = PtBox(statusWaveRow.transform, 12f, 14f, StatusCardWidth - 24f, 3f, PtOpen);
            statusText = statusLevelText;
        }

        private void UpdateStatusCard()
        {
            var level = session.Level;
            var number = 0;
            var listed = session.ListedLevels;
            for (var i = 0; i < listed.Count; i++)
            {
                if (listed[i] == level)
                {
                    number = i + 1;
                }
            }

            statusLevelText.text = number > 0 ? $"LEVEL {number}  ·  {level.displayName}" : level.displayName;
            if (lastTrackedLives >= 0 && session.Lives < lastTrackedLives && !session.IsPlanning)
            {
                GameAudio.PlayLifeLost();
                TriggerScreenFlash(new Color(0.84f, 0.22f, 0.18f, 1f), 0.20f, 3.2f);
                if (statusLivesText != null) UiPunch.Ensure(statusLivesText.gameObject)?.ShakeHorizontal(4f, 0.22f);
            }
            lastTrackedLives = session.Lives;
            statusLivesText.text = $"<color=#D65A4E>♥</color> {session.Lives}";
            statusLivesText.supportRichText = true;

            var profile = session.Profile;
            var actualEssence = profile.GetCurrency(CurrencyType.KillEssence);
            if (displayedEssence < 0f || EffectsQuality.SkipAnimations)
            {
                displayedEssence = actualEssence;
            }
            else
            {
                if (lastTrackedEssence >= 0 && actualEssence > lastTrackedEssence && statusCurrencyText != null)
                {
                    UiPunch.Ensure(statusCurrencyText.gameObject)?.PunchScale(0.08f, 0.18f);
                }
                var dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                displayedEssence = Mathf.Lerp(displayedEssence, actualEssence, 1f - Mathf.Exp(-14f * dt));
                if (Mathf.Abs(displayedEssence - actualEssence) < 0.6f)
                {
                    displayedEssence = actualEssence;
                }
            }
            lastTrackedEssence = actualEssence;

            var currency = new StringBuilder();
            AppendCurrencyAmount(currency, CurrencyType.KillEssence, Mathf.RoundToInt(displayedEssence), "E8BC46", true);
            AppendCurrency(currency, profile, CurrencyType.VictorySigil, "6FB0E8", false);
            AppendCurrency(currency, profile, CurrencyType.ChallengeToken, "B07CE0", false);
            AppendCurrency(currency, profile, CurrencyType.BossCore, "D65A4E", false);
            statusCurrencyText.text = currency.ToString();

            // The horde's progress, during and after a run.
            var activeWave = session.ActiveWave;
            var showWave = !session.IsPlanning && activeWave != null && activeWave.totalEnemyCount > 0;
            statusWaveRow.SetActive(showWave);
            var height = showWave ? 70f : 50f;
            var rect = (RectTransform)statusCard.transform;
            if (!Mathf.Approximately(rect.sizeDelta.y, height))
            {
                rect.sizeDelta = new Vector2(StatusCardWidth, height);
                ((RectTransform)statusCard.transform.GetChild(0)).sizeDelta = new Vector2(3f, height);
                if (fpsText != null)
                {
                    fpsText.rectTransform.anchoredPosition = new Vector2(12f, -height - 12f);
                }
            }

            if (showWave)
            {
                var total = Mathf.Max(1, activeWave.totalEnemyCount);
                statusWaveText.text = $"GOBLINS  {session.EnemiesKilled} killed  ·  {enemies.ActiveEnemyCount} on the road  ·  {enemies.TotalSpawned}/{total} came";
                var targetWidth = Mathf.Max(2f, (StatusCardWidth - 24f) * Mathf.Clamp01(enemies.TotalSpawned / (float)total));
                var currentWidth = statusWaveFill.rectTransform.sizeDelta.x;
                var nextWidth = EffectsQuality.SkipAnimations
                    ? targetWidth
                    : Mathf.Lerp(currentWidth, targetWidth, 1f - Mathf.Exp(-12f * Mathf.Min(Time.unscaledDeltaTime, 0.05f)));
                statusWaveFill.rectTransform.sizeDelta = new Vector2(nextWidth, 3f);
            }
        }

        private static void AppendCurrency(StringBuilder text, Save.PlayerProfile profile, CurrencyType currency, string hex, bool always)
        {
            AppendCurrencyAmount(text, currency, profile.GetCurrency(currency), hex, always);
        }

        private static void AppendCurrencyAmount(StringBuilder text, CurrencyType currency, int amount, string hex, bool always)
        {
            if (amount == 0 && !always)
            {
                return;
            }

            if (text.Length > 0)
            {
                text.Append("     ");
            }

            text.Append($"<color=#{hex}>{FormatCurrencySymbol(currency)}</color> <b>{amount}</b>");
        }

        // ---- Menu row, top right ----

        // Right to left: the first is the rightmost.
        private void LayoutMenuRow(params (Button button, float width)[] entries)
        {
            var x = -8f;
            menuButtons.Clear();
            foreach (var (button, width) in entries)
            {
                var rect = button.GetComponent<RectTransform>();
                rect.anchorMin = rect.anchorMax = new Vector2(1f, 1f);
                rect.pivot = new Vector2(1f, 1f);
                rect.anchoredPosition = new Vector2(x, -8f);
                rect.sizeDelta = new Vector2(width, MenuButtonHeight);
                var label = button.GetComponentInChildren<Text>();
                if (label != null)
                {
                    label.rectTransform.sizeDelta = new Vector2(width, MenuButtonHeight);
                    label.fontSize = 9;
                    label.fontStyle = FontStyle.Bold;
                }

                x -= width + 4f;
                menuButtons.Add(button);
            }
        }

        // ---- Towers, bottom left ----

        private void CreateTowerCard(Transform parent)
        {
            towerCard = CreateCard("TowerCard", parent, new Vector2(8f, 8f), new Vector2(TowerCardWidth, 80f), new Vector2(0f, 0f));
            towerCardRect = (RectTransform)towerCard.transform;
            PtLabel(towerCard.transform, 10f, 6f, TowerCardWidth - 20f, 12f, "BUILD", 9, PtDim, TextAnchor.MiddleLeft, true);
            towerText = PtLabel(towerCard.transform, 10f, 20f, TowerCardWidth - 18f, 120f, string.Empty, 10, PtText, TextAnchor.UpperLeft);
            towerText.supportRichText = true;
            towerText.lineSpacing = 1.15f;
        }

        private void UpdateTowerCard()
        {
            if (towerCard == null || towers.AvailableTowers == null)
            {
                return;
            }

            var show = session.IsPlanning && !IsUpgradePanelOpen();
            towerCard.SetActive(show);
            if (!show)
            {
                return;
            }

            var text = new StringBuilder();
            var count = towers.AvailableTowers.Count;
            if (count == 0)
            {
                text.Append("<color=#969CA8>No towers yet: see UPGRADES.</color>");
            }

            for (var i = 0; i < count; i++)
            {
                var tower = towers.AvailableTowers[i];
                var selected = input.Current.SelectedTowerIndex == i;
                var built = towers.CountOf(tower);
                var limit = towers.GetPerTypeLimit(tower);
                var name = selected ? $"<color=#E8BC46><b>{tower.displayName}</b></color>" : tower.displayName;
                var key = selected ? "<color=#E8BC46>▶</color>" : $"<color=#969CA8>{i + 1}</color>";
                var full = built >= limit ? "969CA8" : "ECEEF2";
                text.Append($"{key}  {name}  <color=#{full}>{built}/{limit}</color>");
                if (i < count - 1)
                {
                    text.Append('\n');
                }
            }

            towerText.text = text.ToString();
            var height = 28f + Mathf.Max(1, count) * 14f;
            if (!Mathf.Approximately(towerCardRect.sizeDelta.y, height))
            {
                towerCardRect.sizeDelta = new Vector2(TowerCardWidth, height);
            }
        }

        // ---- Challenges, bottom right over START BATTLE ----

        private void CreateChallengeCard(Transform parent)
        {
            const float rowHeight = 24f;
            challengeCard = CreateCard("ChallengeCard", parent, new Vector2(-8f, 54f), new Vector2(ChallengeCardWidth, 24f + 4 * (rowHeight + 3f)), new Vector2(1f, 0f));
            input.RegisterBlockingUiRect((RectTransform)challengeCard.transform);
            PtLabel(challengeCard.transform, 10f, 5f, 200f, 12f, "CHALLENGES", 9, PtDim, TextAnchor.MiddleLeft, true);
            for (var i = 0; i < 4; i++)
            {
                var index = i;
                var button = CreateButton($"ChallengeButton{i}", challengeCard.transform, string.Empty, Vector2.zero, new Vector2(ChallengeCardWidth - 16f, rowHeight), 10);
                PtPlace(button.gameObject, challengeCard.transform, 8f, 20f + i * (rowHeight + 3f), ChallengeCardWidth - 16f, rowHeight);
                button.onClick.AddListener(() => session.SelectChallenge(index));
                challengeButtons.Add(button);
                challengeStripes.Add(PtBox(button.transform, 0f, 0f, 3f, rowHeight, HudEasy));
                challengeNameTexts.Add(PtLabel(button.transform, 10f, 0f, ChallengeCardWidth - 90f, rowHeight, string.Empty, 10, PtText, TextAnchor.MiddleLeft, true));
                var reward = PtLabel(button.transform, ChallengeCardWidth - 86f, 0f, 64f, rowHeight, string.Empty, 9, PtDim, TextAnchor.MiddleRight);
                reward.supportRichText = true;
                challengeRewardTexts.Add(reward);
            }

            challengeDetailCard = CreateCard("ChallengeDetailCard", parent, new Vector2(-8f, 164f), new Vector2(ChallengeCardWidth, 60f), new Vector2(1f, 0f));
            challengeDetailRect = (RectTransform)challengeDetailCard.transform;
            PtBox(challengeDetailCard.transform, 0f, 0f, ChallengeCardWidth, 2f, PtChallenge);
            challengeStatusText = PtLabel(challengeDetailCard.transform, 10f, 8f, ChallengeCardWidth - 20f, 200f, string.Empty, 9, PtText, TextAnchor.UpperLeft);
            challengeStatusText.supportRichText = true;
            challengeStatusText.lineSpacing = 1.1f;
            challengeCard.SetActive(false);
            challengeDetailCard.SetActive(false);
        }

        private void UpdateChallengeCard()
        {
            if (challengeCard == null)
            {
                return;
            }

            var hidden = IsUpgradePanelOpen() || session.DevBestBotRunning || pausePanelVisible ||
                         devPanelVisible || statsPanelVisible || codexPanelVisible || playtestPanelVisible || debugSpawnPanelVisible;
            var challenges = session.Challenges;
            var show = !hidden && session.IsPlanning && session.ChallengesUnlocked && challenges.Length > 0;
            challengeCard.SetActive(show);
            if (show)
            {
                var rows = Mathf.Min(challengeButtons.Count, challenges.Length);
                ((RectTransform)challengeCard.transform).sizeDelta = new Vector2(ChallengeCardWidth, 24f + rows * 27f);
                for (var i = 0; i < challengeButtons.Count; i++)
                {
                    var active = i < challenges.Length;
                    challengeButtons[i].gameObject.SetActive(active);
                    if (!active)
                    {
                        continue;
                    }

                    var rule = challenges[i];
                    var picked = session.SelectedChallenge == i;
                    challengeNameTexts[i].text = rule.displayName;
                    challengeStripes[i].color = DifficultyColor(rule.difficulty);
                    challengeRewardTexts[i].text = session.IsChallengeCompleted(i)
                        ? "<color=#70CC5C>✓ won</color>"
                        : $"+{rule.reward.amount} <color=#B07CE0>{FormatCurrencySymbol(CurrencyType.ChallengeToken)}</color>";
                    ((Image)challengeButtons[i].targetGraphic).color = Color.white;
                    var colors = challengeButtons[i].colors;
                    colors.normalColor = picked ? HudSelected : PtCard;
                    colors.highlightedColor = picked ? HudSelected : PtCardCurrent;
                    colors.selectedColor = colors.normalColor;
                    challengeButtons[i].colors = colors;
                    challengeNameTexts[i].color = picked ? PtAccent : PtText;
                }
            }

            // The picked challenge's rule while planning; its progress during and after the run.
            var status = hidden ? string.Empty : session.ChallengeStatus;
            if (!hidden && session.IsPlanning && session.SelectedChallenge >= 0)
            {
                var details = DescribePickedChallenge(session.SelectedChallenge);
                var block = session.ChallengeStartBlockReason;
                status = string.IsNullOrEmpty(block) ? details : $"{details}\n<color=#E8A02E>{block}</color>";
            }
            else if (!hidden && session.IsPlanning && session.Level != null && session.Level.id == "level_03" &&
                     session.Profile != null && session.Profile.GetCurrency(CurrencyType.VictorySigil) > 0)
            {
                status = "<color=#E8A02E>You have an unspent Victory Sigil! Open Upgrades to unlock your second major tower before starting Level 3.</color>";
            }

            var showDetail = !string.IsNullOrEmpty(status);
            challengeDetailCard.SetActive(showDetail);
            if (showDetail)
            {
                challengeStatusText.text = status;
                var height = challengeStatusText.preferredHeight + 16f;
                challengeDetailRect.sizeDelta = new Vector2(ChallengeCardWidth, height);
                var bottom = show ? 50f + ((RectTransform)challengeCard.transform).sizeDelta.y + 6f : 50f;
                challengeDetailRect.anchoredPosition = new Vector2(-8f, bottom);
            }
        }

        // The picked challenge, short: its name, its rule, what it gives to spend and what it pays.
        private string DescribePickedChallenge(int index)
        {
            var rule = session.Challenges[index];
            var colour = ColorUtility.ToHtmlStringRGB(DifficultyColor(rule.difficulty));
            var ruleLine = session.ChallengeRuleLine;
            var colon = ruleLine.IndexOf(": ", System.StringComparison.Ordinal);
            ruleLine = colon >= 0 ? ruleLine.Substring(colon + 2) : rule.description;
            var budget = new StringBuilder();
            foreach (var amount in rule.budget ?? System.Array.Empty<CurrencyAmount>())
            {
                budget.Append(budget.Length > 0 ? "  " : string.Empty);
                budget.Append($"<b>{amount.amount}</b> {FormatCurrencySymbol(amount.currency)}");
            }

            var reward = session.IsChallengeCompleted(index)
                ? "<color=#70CC5C>already won</color>"
                : $"<b>+{rule.reward.amount}</b> <color=#B07CE0>{FormatCurrencySymbol(CurrencyType.ChallengeToken)}</color>";
            return $"<b>{rule.displayName.ToUpperInvariant()}</b>   <color=#{colour}>{rule.difficulty?.ToUpperInvariant()}</color>\n" +
                   $"{ruleLine}\n" +
                   $"<color=#969CA8>Budget</color> {budget}   <color=#969CA8>on a fresh tree, spend it in UPGRADES</color>\n" +
                   $"<color=#969CA8>Reward</color> {reward}";
        }

        private void CloseDevPanel()
        {
            devPanelVisible = false;
            devPanel?.SetActive(false);
            SetDevLevelMapsDropdownVisible(false);
        }

        private void CloseRightPanelsExceptDev()
        {
            statsPanelVisible = false;
            codexPanelVisible = false;
            debugSpawnPanelVisible = false;
            statsPanel?.SetActive(false);
            codexPanel?.SetActive(false);
            debugSpawnPanel?.SetActive(false);
        }

        private static Color DifficultyColor(string difficulty)
        {
            switch (difficulty?.ToLowerInvariant())
            {
                case "easy":
                    return HudEasy;
                case "medium":
                    return HudMedium;
                default:
                    return HudHard;
            }
        }

        // ---- Shared ----

        // A dark card anchored at a screen corner (anchor 0/1 per axis), its pivot on that corner.
        private static GameObject CreateCard(string name, Transform parent, Vector2 position, Vector2 size, Vector2 corner)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = corner;
            rect.pivot = corner;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var image = go.AddComponent<Image>();
            image.color = HudPanel;
            return go;
        }

        // A coloured line across the top of a panel, as on the playtest panel.
        private static void AddTopStripe(GameObject panel, Color color)
        {
            var stripe = new GameObject("TopStripe", typeof(RectTransform));
            stripe.transform.SetParent(panel.transform, false);
            var rect = (RectTransform)stripe.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(0f, 3f);
            var image = stripe.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
        }

        private static void TintButton(Button button, Color fill)
        {
            if (button == null)
            {
                return;
            }

            var colors = button.colors;
            colors.normalColor = fill;
            colors.highlightedColor = Color.Lerp(fill, Color.white, 0.18f);
            colors.pressedColor = Color.Lerp(fill, Color.black, 0.25f);
            colors.selectedColor = fill;
            button.colors = colors;
            ((Image)button.targetGraphic).color = Color.white;
        }

        private void SetChromeVisible(bool visible)
        {
            statusCard?.SetActive(visible);
            towerCard?.SetActive(visible && session.IsPlanning);
            if (!visible)
            {
                challengeCard?.SetActive(false);
                challengeDetailCard?.SetActive(false);
            }

            foreach (var button in menuButtons)
            {
                if (button != null && button != upgradeToggleButton)
                {
                    button.gameObject.SetActive(visible);
                }
            }

            if (fpsText != null)
            {
                fpsText.gameObject.SetActive(visible);
            }
        }
    }
}
