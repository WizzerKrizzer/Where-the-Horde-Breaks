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
        private Button upgradeToggleButton;

        private Button resultUpgradesButton;

        private GameObject upgradePanel;

        private RectTransform upgradeTreeContent;

        private RectTransform upgradeTreeViewport;

        private readonly Dictionary<string, Vector2> upgradeTreeNodePositions = new();

        private GameObject upgradeDetailPanel;

        private SkillTreeIconGraphic upgradeDetailIcon;

        private RawImage upgradeDetailPixelIcon;

        private Text upgradeCurrencyText;

        private Text upgradeDetailTitle;

        private Text upgradeDetailRank;

        private Text upgradeDetailBody;

        private Text upgradeDetailCost;

        private SkillNodeDefinition selectedUpgradeNode;

        private SkillNodeDefinition hoveredUpgradeNode;

        private SkillNodeDefinition pendingHoveredUpgradeNode;

        private float pendingUpgradeHoverStartedAt;

        private readonly List<RectTransform> upgradeTreeRankBadges = new();

        private Vector2 upgradeTreePan;

        private Vector2 upgradeTreePanVelocity;

        private float upgradeTreeZoom = 1f;

        private float upgradeTreeTargetZoom = 1f;

        private UiBurstEffect upgradeTreeEffects;

        private UiPanelAnimator upgradeDetailAnimator;

        private const float UpgradeHoverDelay = 0.3f;

        private const float MaximumUpgradeTreeZoom = 1.35f;

        private const float UpgradeTreeHorizontalPanFreedom = 160f;

        private const float UpgradeTreeVerticalPanFreedom = 90f;

        private void CreateUpgradePanel(Transform parent)
        {
            upgradePanel = CreatePanel("UpgradePanel", parent, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            var panelRect = upgradePanel.GetComponent<RectTransform>();
            panelRect.anchorMin = Vector2.zero;
            panelRect.anchorMax = Vector2.one;
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;
            upgradePanel.GetComponent<Image>().color = PlaceholderPalette.Grey(.019f, 1f);

            var title = CreateText("UpgradeTitle", upgradePanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 22);
            ConfigureCenteredRect(title.GetComponent<RectTransform>(), new Vector2(0f, -22f), new Vector2(460f, 32f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            title.text = "SKILL TREE";

            upgradeCurrencyText = CreateText("UpgradeCurrencies", upgradePanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 13);
            ConfigureCenteredRect(upgradeCurrencyText.GetComponent<RectTransform>(), new Vector2(0f, -50f), new Vector2(680f, 24f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            // A challenge's rule goes in front of the balances and may run wider than the panel's middle.
            upgradeCurrencyText.horizontalOverflow = HorizontalWrapMode.Overflow;

            var hint = CreateText("UpgradeHint", upgradePanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 11);
            ConfigureCenteredRect(hint.GetComponent<RectTransform>(), new Vector2(0f, -72f), new Vector2(680f, 20f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            hint.color = PlaceholderPalette.Grey(.759f, 1f);
            hint.text = "Hover for 0.3 seconds to inspect. Click a node to buy its next rank, Shift+click to buy as many as you can. Right-click refunds one rank, Shift+right-click refunds the whole branch. Drag to pan. Mouse wheel zooms.";

            var viewport = CreatePanel("UpgradeTreeViewport", upgradePanel.transform, new Vector2(0f, -94f), Vector2.zero, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f));
            viewport.GetComponent<Image>().color = PlaceholderPalette.Grey(.0f, 0.18f);
            upgradeTreeViewport = viewport.GetComponent<RectTransform>();
            upgradeTreeViewport.anchorMin = new Vector2(0f, 0f);
            upgradeTreeViewport.anchorMax = new Vector2(1f, 1f);
            upgradeTreeViewport.offsetMin = new Vector2(36f, 54f);
            upgradeTreeViewport.offsetMax = new Vector2(-36f, -92f);
            viewport.AddComponent<Mask>().showMaskGraphic = false;
            var treeInput = viewport.AddComponent<SkillTreeViewportInput>();
            treeInput.Initialize(OnUpgradeTreeDragged, OnUpgradeTreeScrolled);

            var contentObject = new GameObject("UpgradeTreeContent");
            contentObject.transform.SetParent(viewport.transform, false);
            upgradeTreeContent = contentObject.AddComponent<RectTransform>();
            upgradeTreeContent.anchorMin = new Vector2(0.5f, 0.5f);
            upgradeTreeContent.anchorMax = new Vector2(0.5f, 0.5f);
            upgradeTreeContent.pivot = new Vector2(0.5f, 0.5f);
            var nodes = session.UpgradeNodes;
            BuildUpgradeTreeLayout(nodes);
            upgradeTreeContent.sizeDelta = CalculateUpgradeTreeContentSize(nodes, upgradeTreeNodePositions);
            upgradeTreePan = Vector2.zero;
            upgradeTreePanVelocity = Vector2.zero;
            upgradeTreeZoom = 1f;
            upgradeTreeTargetZoom = 1f;

            CreateUpgradeLinks(upgradeTreeContent, nodes);
            for (var i = 0; i < nodes.Count; i++)
            {
                CreateUpgradeNode(upgradeTreeContent, nodes[i]);
            }
            upgradeTreeEffects = UiBurstEffect.Ensure(upgradeTreeContent);
            ApplyUpgradeTreeTransform();

            var panelAnim = upgradePanel.AddComponent<UiPanelAnimator>();
            panelAnim.StartScale = 0.97f;
            panelAnim.SlideY = 0f;
            panelAnim.Speed = 18f;
            panelAnim.PlayOpenSound = true;

            upgradeDetailPanel = CreatePanel("UpgradeDetails", upgradePanel.transform, new Vector2(-14f, 44f), new Vector2(300f, 150f), new Vector2(1f, 0f), new Vector2(1f, 0f));
            var upgradeDetailImage = upgradeDetailPanel.GetComponent<Image>();
            upgradeDetailImage.color = PlaceholderPalette.Grey(.032f, 0.96f);
            upgradeDetailImage.raycastTarget = false;
            var detailOutline = upgradeDetailPanel.AddComponent<Outline>();
            detailOutline.effectColor = PlaceholderPalette.Grey(.542f, 0.78f);
            detailOutline.effectDistance = new Vector2(2f, -2f);
            var detailIconObject = new GameObject("DetailIcon");
            detailIconObject.transform.SetParent(upgradeDetailPanel.transform, false);
            var detailIconRect = detailIconObject.AddComponent<RectTransform>();
            ConfigureCenteredRect(detailIconRect, new Vector2(-131f, 60f), new Vector2(24f, 24f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            upgradeDetailIcon = detailIconObject.AddComponent<SkillTreeIconGraphic>();
            upgradeDetailIcon.color = PlaceholderPalette.Grey(.875f, 1f);
            upgradeDetailIcon.raycastTarget = false;
            var detailPixelObject = new GameObject("DetailPixelIcon");
            detailPixelObject.transform.SetParent(upgradeDetailPanel.transform, false);
            ConfigureCenteredRect(detailPixelObject.AddComponent<RectTransform>(), new Vector2(-131f, 60f), new Vector2(32f, 32f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            upgradeDetailPixelIcon = detailPixelObject.AddComponent<RawImage>();
            upgradeDetailPixelIcon.raycastTarget = false;
            upgradeDetailTitle = CreateText("DetailTitle", upgradeDetailPanel.transform, Vector2.zero, TextAnchor.MiddleLeft, 11);
            upgradeDetailTitle.raycastTarget = false;
            upgradeDetailTitle.fontStyle = FontStyle.Bold;
            ConfigureCenteredRect(upgradeDetailTitle.GetComponent<RectTransform>(), new Vector2(0f, 60f), new Vector2(218f, 22f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            upgradeDetailRank = CreateText("DetailRank", upgradeDetailPanel.transform, Vector2.zero, TextAnchor.MiddleRight, 10);
            upgradeDetailRank.raycastTarget = false;
            upgradeDetailRank.fontStyle = FontStyle.Bold;
            upgradeDetailRank.color = PlaceholderPalette.Grey(.875f, 1f);
            ConfigureCenteredRect(upgradeDetailRank.GetComponent<RectTransform>(), new Vector2(128f, 60f), new Vector2(40f, 22f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));

            var detailDivider = CreateImage("DetailDivider", upgradeDetailPanel.transform, new Vector2(0f, 44f), new Vector2(276f, 1f), PlaceholderPalette.Grey(.857f, 0.9f));
            detailDivider.raycastTarget = false;
            upgradeDetailBody = CreateText("DetailBody", upgradeDetailPanel.transform, Vector2.zero, TextAnchor.MiddleLeft, 10);
            upgradeDetailBody.raycastTarget = false;
            upgradeDetailBody.color = PlaceholderPalette.Grey(.875f, 1f);
            upgradeDetailBody.verticalOverflow = VerticalWrapMode.Truncate;
            ConfigureCenteredRect(upgradeDetailBody.GetComponent<RectTransform>(), new Vector2(0f, 2f), new Vector2(272f, 74f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            upgradeDetailCost = CreateText("DetailCost", upgradeDetailPanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 11);
            upgradeDetailCost.raycastTarget = false;
            upgradeDetailCost.fontStyle = FontStyle.Bold;
            ConfigureCenteredRect(upgradeDetailCost.GetComponent<RectTransform>(), new Vector2(0f, -61f), new Vector2(210f, 22f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            upgradeDetailAnimator = upgradeDetailPanel.AddComponent<UiPanelAnimator>();
            upgradeDetailAnimator.StartScale = 0.94f;
            upgradeDetailAnimator.SlideY = -6f;
            upgradeDetailAnimator.Speed = 22f;
            upgradeDetailPanel.SetActive(false);

            CreateAnchoredButton("ResetUpgradeButton", upgradePanel.transform, "RESET", new Vector2(-140f, 18f), new Vector2(120f, 28f), new Vector2(0.5f, 0f), 13)
                .onClick.AddListener(() => session.RefundAndResetUpgrades());
            CreateAnchoredButton("BuyAllUpgradeButton", upgradePanel.transform, "BUY ALL", new Vector2(0f, 18f), new Vector2(120f, 28f), new Vector2(0.5f, 0f), 13)
                .onClick.AddListener(BuyAllAffordableUpgrades);
            CreateAnchoredButton("CloseUpgradeButton", upgradePanel.transform, "BACK", new Vector2(140f, 18f), new Vector2(120f, 28f), new Vector2(0.5f, 0f), 13)
                .onClick.AddListener(() => SetUpgradePanelVisible(false));

            input.RegisterBlockingUiRect(upgradePanel.GetComponent<RectTransform>());
            upgradePanel.SetActive(false);
        }

        private void CreateUpgradeLinks(Transform parent, IReadOnlyList<SkillNodeDefinition> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.prerequisiteNodeIds == null)
                {
                    continue;
                }

                foreach (var prerequisiteId in node.prerequisiteNodeIds)
                {
                    var prerequisite = FindNode(nodes, prerequisiteId);
                    if (prerequisite != null)
                    {
                        CreateUpgradeLink(parent, prerequisite, node);
                    }
                }
            }
        }

        private static Vector2 CalculateUpgradeTreeContentSize(IReadOnlyList<SkillNodeDefinition> nodes, IReadOnlyDictionary<string, Vector2> positions)
        {
            if (nodes == null || nodes.Count == 0)
            {
                return new Vector2(900f, 580f);
            }

            var maxAbsX = 0f;
            var maxAbsY = 0f;
            for (var i = 0; i < nodes.Count; i++)
            {
                var position = positions != null && positions.TryGetValue(nodes[i].id, out var resolved)
                    ? resolved
                    : nodes[i].radialPosition;
                maxAbsX = Mathf.Max(maxAbsX, Mathf.Abs(position.x));
                maxAbsY = Mathf.Max(maxAbsY, Mathf.Abs(position.y));
            }

            return new Vector2(
                Mathf.Max(900f, maxAbsX * 2f + 360f),
                Mathf.Max(580f, maxAbsY * 2f + 300f));
        }

        private void BuildUpgradeTreeLayout(IReadOnlyList<SkillNodeDefinition> nodes)
        {
            upgradeTreeNodePositions.Clear();
            upgradeTreeRankBadges.Clear();
            if (nodes == null)
            {
                return;
            }

            for (var i = 0; i < nodes.Count; i++)
            {
                upgradeTreeNodePositions[nodes[i].id] = nodes[i].radialPosition * 1.22f;
            }

            // Authored positions define the overall branches. This small deterministic
            // relaxation only resolves local collisions, including a few nearly
            // identical positions in the original data, without turning the tree into
            // an unpredictable force-directed graph.
            for (var iteration = 0; iteration < 80; iteration++)
            {
                var changed = false;
                for (var a = 0; a < nodes.Count; a++)
                {
                    for (var b = a + 1; b < nodes.Count; b++)
                    {
                        var first = nodes[a];
                        var second = nodes[b];
                        var firstPosition = upgradeTreeNodePositions[first.id];
                        var secondPosition = upgradeTreeNodePositions[second.id];
                        var delta = secondPosition - firstPosition;
                        var distance = delta.magnitude;
                        var minimumDistance = first.isMajorUnlock || second.isMajorUnlock ? 112f : 94f;
                        if (distance >= minimumDistance)
                        {
                            continue;
                        }

                        if (distance < 0.001f)
                        {
                            var angle = StableTreeAngle(first.id, second.id);
                            delta = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                            distance = 1f;
                        }

                        var correction = delta / distance * ((minimumDistance - distance) * 0.52f);
                        var firstPinned = first.startsUnlocked || first.radialPosition.sqrMagnitude < 0.01f;
                        var secondPinned = second.startsUnlocked || second.radialPosition.sqrMagnitude < 0.01f;
                        if (!firstPinned && !secondPinned)
                        {
                            upgradeTreeNodePositions[first.id] = firstPosition - correction * 0.5f;
                            upgradeTreeNodePositions[second.id] = secondPosition + correction * 0.5f;
                        }
                        else if (firstPinned && !secondPinned)
                        {
                            upgradeTreeNodePositions[second.id] = secondPosition + correction;
                        }
                        else if (!firstPinned)
                        {
                            upgradeTreeNodePositions[first.id] = firstPosition - correction;
                        }
                        changed = true;
                    }
                }

                if (!changed)
                {
                    break;
                }
            }
        }

        private Vector2 GetUpgradeTreeNodePosition(SkillNodeDefinition node)
        {
            return node != null && upgradeTreeNodePositions.TryGetValue(node.id, out var position)
                ? position
                : node != null ? node.radialPosition : Vector2.zero;
        }

        private void CreateUpgradeLink(Transform parent, SkillNodeDefinition prerequisite, SkillNodeDefinition target)
        {
            var from = GetUpgradeTreeNodePosition(prerequisite);
            var to = GetUpgradeTreeNodePosition(target);
            var delta = to - from;
            if (delta.sqrMagnitude < 0.001f)
            {
                return;
            }

            var direction = delta.normalized;
            from += direction * (NodeTileSize(prerequisite) * 0.5f - 2f);
            to -= direction * (NodeTileSize(target) * 0.5f - 2f);
            delta = to - from;
            // Thick, from the colour of the node it starts at to the colour of the one it leads to.
            var go = new GameObject($"Link_{target.id}");
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<RawImage>();
            image.texture = LinkGradient(NodeKindColor(prerequisite), NodeKindColor(target));
            image.uvRect = new Rect(0.25f, 0f, 0.5f, 1f);
            image.raycastTarget = false;
            var rect = go.GetComponent<RectTransform>();
            rect.anchoredPosition = (from + to) * 0.5f;
            rect.sizeDelta = new Vector2(Mathf.Max(1f, delta.magnitude), LinkWidth);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            go.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
        }

        private void CreateUpgradeNode(Transform parent, SkillNodeDefinition node)
        {
            var position = GetUpgradeTreeNodePosition(node);
            var tile = NodeTileSize(node);
            var button = CreateAnchoredButton($"Node_{node.id}", parent, string.Empty, position, new Vector2(tile, tile), new Vector2(0.5f, 0.5f), 10);
            var tactile = button.GetComponent<UiTactileButton>();
            if (tactile != null)
            {
                tactile.HoverScale = 1.06f;
                tactile.PressScale = 0.92f;
                tactile.PlayClickSound = false;
            }
            button.onClick.AddListener(() => PurchaseUpgradeNode(node));
            // The tile shows its own colour; the button only darkens it a little when pressed.
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = Color.white;
            colors.selectedColor = Color.white;
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 1f);
            button.colors = colors;
            var nodeOutline = button.gameObject.AddComponent<Outline>();
            nodeOutline.effectColor = NodeFrameLocked;
            nodeOutline.effectDistance = new Vector2(3f, -3f);
            nodeOutline.useGraphicAlpha = false;

            // The rank as "4/10" on a dark tag over the tile's bottom edge, on every node (user,
            // 2026-11-27: the bar did not say how many were bought; it was 2026-11-18's).
            var label = button.GetComponentInChildren<Text>();
            label.gameObject.SetActive(false);
            var badge = CreateImage("RankBadge", button.transform, Vector2.zero, new Vector2(40f, 16f), new Color(0.06f, 0.05f, 0.04f, 0.92f));
            badge.raycastTarget = false;
            badge.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            badge.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            badge.rectTransform.anchoredPosition = new Vector2(0f, -tile * 0.5f);
            var rankText = CreateText("Rank", badge.transform, Vector2.zero, TextAnchor.MiddleCenter, 12);
            ConfigureCenteredRect(rankText.rectTransform, Vector2.zero, new Vector2(40f, 16f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            rankText.fontStyle = FontStyle.Bold;
            rankText.raycastTarget = false;

            var geminiPicture = SkillTreePixelIcons.TryGetGeminiPicture(node.iconKey, out var pixelIcon);
            if (geminiPicture || SkillTreePixelIcons.TryGetSilhouette(node.iconKey, out pixelIcon))
            {
                // The picture in three tones (dark, a shade of the tile, cream), lifted a little
                // above the rank bar.
                var pixelObject = new GameObject("PixelIcon");
                pixelObject.transform.SetParent(button.transform, false);
                var pixelRect = pixelObject.AddComponent<RectTransform>();
                // Three times a 16x16 picture, one and a half times a 32x32 one: big in the tile.
                // Gemini's pictures fill a little more of it.
                var iconSize = geminiPicture ? 54f : 48f;
                ConfigureCenteredRect(pixelRect, new Vector2(0f, 4f), new Vector2(iconSize, iconSize),
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
                var pixelImage = pixelObject.AddComponent<RawImage>();
                pixelImage.texture = pixelIcon;
                pixelImage.raycastTarget = false;
            }
            else
            {
                CreateVectorNodeIcon(button, node);
            }

            AddNodeEvents(button, node);
        }

        private void ShowUpgradePanel()
        {
            if (session.IsRunning)
            {
                return;
            }

            SetUpgradePanelVisible(true);
            ApplyUpgradeTreeTransform();
            ClearUpgradeDetails();
        }

        private void HoverUpgradeNode(SkillNodeDefinition node)
        {
            pendingHoveredUpgradeNode = node;
            pendingUpgradeHoverStartedAt = Time.unscaledTime;
        }

        private void StopHoveringUpgradeNode(SkillNodeDefinition node)
        {
            if (pendingHoveredUpgradeNode == node)
            {
                pendingHoveredUpgradeNode = null;
            }

            if (hoveredUpgradeNode == node)
            {
                hoveredUpgradeNode = null;
                UpdateSelectedUpgradeDetails();
            }
        }

        private void UpdateUpgradeHoverDelay()
        {
            if (pendingHoveredUpgradeNode == null || upgradePanel == null || !upgradePanel.activeSelf)
            {
                return;
            }

            if (Time.unscaledTime - pendingUpgradeHoverStartedAt < UpgradeHoverDelay)
            {
                return;
            }

            hoveredUpgradeNode = pendingHoveredUpgradeNode;
            pendingHoveredUpgradeNode = null;
            UpdateSelectedUpgradeDetails();
        }

        private void ClearUpgradeDetails(SkillNodeDefinition node = null)
        {
            if (node != null && selectedUpgradeNode != node && hoveredUpgradeNode != node)
            {
                return;
            }

            selectedUpgradeNode = null;
            hoveredUpgradeNode = null;
            pendingHoveredUpgradeNode = null;
            if (upgradeDetailPanel != null)
            {
                upgradeDetailPanel.SetActive(false);
            }

            if (upgradeDetailTitle != null)
            {
                upgradeDetailTitle.text = string.Empty;
            }

            if (upgradeDetailBody != null)
            {
                upgradeDetailBody.text = string.Empty;
            }

            if (upgradeDetailRank != null)
            {
                upgradeDetailRank.text = string.Empty;
            }

            if (upgradeDetailCost != null)
            {
                upgradeDetailCost.text = string.Empty;
            }
        }

        private void PurchaseUpgradeNode(SkillNodeDefinition node)
        {
            selectedUpgradeNode = null;
            pendingHoveredUpgradeNode = null;
            hoveredUpgradeNode = node;

            var allNodes = session.UpgradeNodes;
            var revealedBefore = new HashSet<string>();
            for (var i = 0; i < allNodes.Count; i++)
            {
                if (IsUpgradeNodeRevealed(allNodes[i]))
                {
                    revealedBefore.Add(allNodes[i].id);
                }
            }

            var branchRoot = FindBranchRoot(allNodes, node);
            var branchMaxedBefore = branchRoot != null && IsBranchFullyMaxed(allNodes, branchRoot);

            // Shift+click buys as many ranks as the currencies allow, up to all of them (user,
            // 2026-11-27). The level is rebuilt once, when the tree closes.
            var buyMax = UnityEngine.Input.GetKey(KeyCode.LeftShift) || UnityEngine.Input.GetKey(KeyCode.RightShift);
            var bought = 0;
            while (session.TryPurchaseUpgrade(node.id, deferReset: true))
            {
                bought++;
                if (!buyMax)
                {
                    break;
                }
            }

            var nodeObj = upgradeTreeContent != null ? upgradeTreeContent.Find($"Node_{node.id}") : null;
            if (bought == 0)
            {
                GameAudio.PlayError();
                if (nodeObj != null) UiPunch.Ensure(nodeObj.gameObject)?.ShakeHorizontal(5f, 0.20f);
                if (upgradeDetailCost != null) UiPunch.Ensure(upgradeDetailCost.gameObject)?.ShakeHorizontal(4f, 0.20f);
                UpdateSelectedUpgradeDetails();
                return;
            }

            var newRank = session.GetUpgradeRank(node.id);
            var maxRank = session.GetUpgradeMaxRank(node.id);
            var maxedNow = maxRank > 0 && newRank >= maxRank;
            var nodePos = GetUpgradeTreeNodePosition(node);
            var kindColor = NodeKindColor(node);

            UpdateUpgradePanel();

            // Duolingo + osu!lazer tactile feedback on the node and its rank badge.
            if (nodeObj != null)
            {
                UiPunch.Ensure(nodeObj.gameObject)?.PunchScale(maxedNow ? 0.24f : 0.16f, maxedNow ? 0.32f : 0.24f);
                var badge = nodeObj.Find("RankBadge");
                if (badge != null) UiPunch.Ensure(badge.gameObject)?.PunchScale(0.26f, 0.26f);
            }

            if (upgradeTreeEffects != null)
            {
                var tile = NodeTileSize(node);
                var ringColor = maxedNow ? NodeFrameMaxed : Color.Lerp(kindColor, Color.white, 0.35f);
                upgradeTreeEffects.SpawnRing(nodePos, ringColor, tile * 0.85f, tile * (maxedNow ? 2.15f : 1.55f), maxedNow ? 0.42f : 0.28f);
                if (maxedNow)
                {
                    upgradeTreeEffects.SpawnSparks(nodePos, NodeFrameMaxed, 12, 145f, 7.5f, 0.48f);
                }
                else
                {
                    upgradeTreeEffects.SpawnSparks(nodePos, ringColor, 5, 95f, 5.5f, 0.30f);
                }
            }

            // Detect newly unlocked child nodes / new branch!
            var newlyRevealed = new List<SkillNodeDefinition>();
            for (var i = 0; i < allNodes.Count; i++)
            {
                var candidate = allNodes[i];
                if (!revealedBefore.Contains(candidate.id) && IsUpgradeNodeRevealed(candidate))
                {
                    newlyRevealed.Add(candidate);
                }
            }

            if (newlyRevealed.Count > 0)
            {
                for (var i = 0; i < newlyRevealed.Count; i++)
                {
                    var child = newlyRevealed[i];
                    var childPos = GetUpgradeTreeNodePosition(child);
                    var delay = i * 0.055f;
                    upgradeTreeEffects?.SpawnLinkWave(nodePos, childPos, Color.Lerp(kindColor, Color.white, 0.45f), 0.24f, delay);
                    var childObj = upgradeTreeContent != null ? upgradeTreeContent.Find($"Node_{child.id}") : null;
                    if (childObj != null)
                    {
                        UiPunch.Ensure(childObj.gameObject)?.PunchScale(0.24f, 0.32f);
                    }
                }
            }

            // Detect full branch mastery!
            var branchMaxedNow = branchRoot != null && !branchMaxedBefore && IsBranchFullyMaxed(allNodes, branchRoot);
            if (branchMaxedNow)
            {
                GameAudio.PlayBranchMaxed();
                if (upgradeTreeEffects != null)
                {
                    var rootPos = GetUpgradeTreeNodePosition(branchRoot);
                    upgradeTreeEffects.SpawnRing(rootPos, NodeFrameMaxed, 72f, 220f, 0.60f);
                    upgradeTreeEffects.SpawnSparks(rootPos, NodeFrameMaxed, 20, 210f, 9f, 0.65f);
                }
            }
            else if (newlyRevealed.Count > 0 && (maxRank <= 1 || newlyRevealed.Count >= 2))
            {
                GameAudio.PlayBranchUnlocked();
            }
            else
            {
                GameAudio.PlayUpgradePurchase(newRank, maxRank);
            }

            UpdateSelectedUpgradeDetails();
        }

        private SkillNodeDefinition FindBranchRoot(IReadOnlyList<SkillNodeDefinition> nodes, SkillNodeDefinition node)
        {
            if (node == null) return null;
            var current = node;
            var guard = 0;
            while (current.prerequisiteNodeIds != null && current.prerequisiteNodeIds.Length > 0 && guard++ < 16)
            {
                var parent = FindNode(nodes, current.prerequisiteNodeIds[0]);
                if (parent == null || parent.startsUnlocked)
                {
                    break;
                }
                current = parent;
            }
            return current;
        }

        private bool IsBranchFullyMaxed(IReadOnlyList<SkillNodeDefinition> nodes, SkillNodeDefinition root)
        {
            if (root == null) return false;
            var count = 0;
            for (var i = 0; i < nodes.Count; i++)
            {
                var candidate = nodes[i];
                if (!session.IsUpgradeNodeAvailable(candidate)) continue;
                if (FindBranchRoot(nodes, candidate) != root) continue;
                count++;
                var max = session.GetUpgradeMaxRank(candidate.id);
                if (max > 0 && session.GetUpgradeRank(candidate.id) < max)
                {
                    return false;
                }
            }
            return count >= 2;
        }

        private void RefundUpgradeNode(SkillNodeDefinition node)
        {
            selectedUpgradeNode = null;
            pendingHoveredUpgradeNode = null;
            hoveredUpgradeNode = node;
            var refundBranch = UnityEngine.Input.GetKey(KeyCode.LeftShift) || UnityEngine.Input.GetKey(KeyCode.RightShift);
            var refunded = refundBranch
                ? session.TryRefundUpgradeBranch(node.id, deferReset: true)
                : session.TryRefundUpgrade(node.id, deferReset: true);
            if (refunded)
            {
                var remaining = session.GetUpgradeRank(node.id);
                GameAudio.PlayUpgradeRefund(remaining);
                var nodeObj = upgradeTreeContent != null ? upgradeTreeContent.Find($"Node_{node.id}") : null;
                if (nodeObj != null) UiPunch.Ensure(nodeObj.gameObject)?.PunchScale(-0.12f, 0.20f);
                UpdateUpgradePanel();
            }
            else
            {
                GameAudio.PlayError();
            }

            UpdateSelectedUpgradeDetails();
        }

        private void BuyAllAffordableUpgrades()
        {
            var nodes = session.UpgradeNodes;
            var remainingRanks = 0;
            for (var i = 0; i < nodes.Count; i++)
            {
                remainingRanks += Mathf.Max(0, session.GetUpgradeMaxRank(nodes[i].id) - session.GetUpgradeRank(nodes[i].id));
            }

            var purchasedRanks = 0;
            var purchasedDuringPass = true;
            while (purchasedDuringPass && purchasedRanks < remainingRanks)
            {
                purchasedDuringPass = false;
                for (var i = 0; i < nodes.Count && purchasedRanks < remainingRanks; i++)
                {
                    var node = nodes[i];
                    if (!session.CanPurchaseUpgrade(node.id) || !session.TryPurchaseUpgrade(node.id, deferReset: true))
                    {
                        continue;
                    }

                    purchasedRanks++;
                    purchasedDuringPass = true;
                }
            }

            if (purchasedRanks > 0)
            {
                GameAudio.PlayUpgradePurchase(10, 10);
                upgradeTreeEffects?.SpawnSparks(Vector2.zero, NodeFrameMaxed, 16, 180f, 8f, 0.5f);
            }
            else
            {
                GameAudio.PlayError();
            }

            UpdateUpgradePanel();
            UpdateSelectedUpgradeDetails();
        }

        private void OnUpgradeTreeDragged(Vector2 delta)
        {
            upgradeTreePan += delta;
            var dt = Mathf.Max(0.008f, Time.unscaledDeltaTime);
            upgradeTreePanVelocity = Vector2.Lerp(upgradeTreePanVelocity, delta / dt, 0.5f);
            ApplyUpgradeTreeTransform();
        }

        private void OnUpgradeTreeScrolled(float scrollDelta)
        {
            upgradeTreeTargetZoom = Mathf.Clamp(upgradeTreeTargetZoom + scrollDelta * 0.14f, GetMinimumUpgradeTreeZoom(), MaximumUpgradeTreeZoom);
        }

        private void TickUpgradeTreeMotion()
        {
            if (upgradePanel == null || !upgradePanel.activeSelf || EffectsQuality.SkipAnimations)
            {
                return;
            }

            var dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            var changed = false;

            if (!UnityEngine.Input.GetMouseButton(0) && upgradeTreePanVelocity.sqrMagnitude > 4f)
            {
                upgradeTreePan += upgradeTreePanVelocity * dt;
                upgradeTreePanVelocity *= Mathf.Exp(-9.5f * dt);
                changed = true;
            }
            else if (!UnityEngine.Input.GetMouseButton(0))
            {
                upgradeTreePanVelocity = Vector2.zero;
            }

            if (Mathf.Abs(upgradeTreeZoom - upgradeTreeTargetZoom) > 0.0005f)
            {
                upgradeTreeZoom = Mathf.Lerp(upgradeTreeZoom, upgradeTreeTargetZoom, 1f - Mathf.Exp(-16f * dt));
                changed = true;
            }

            if (changed)
            {
                ApplyUpgradeTreeTransform();
            }
        }

        private void ApplyUpgradeTreeTransform()
        {
            if (upgradeTreeContent == null)
            {
                return;
            }

            upgradeTreeZoom = Mathf.Clamp(upgradeTreeZoom, GetMinimumUpgradeTreeZoom(), MaximumUpgradeTreeZoom);
            upgradeTreePan = ClampUpgradeTreePan(upgradeTreePan);
            upgradeTreeContent.anchoredPosition = upgradeTreePan;
            upgradeTreeContent.localScale = Vector3.one * upgradeTreeZoom;

            var badgeScale = Mathf.Clamp(1f / upgradeTreeZoom, 1f, 2.4f);
            for (var i = 0; i < upgradeTreeRankBadges.Count; i++)
            {
                if (upgradeTreeRankBadges[i] != null)
                {
                    upgradeTreeRankBadges[i].localScale = Vector3.one * badgeScale;
                }
            }
        }

        private Vector2 ClampUpgradeTreePan(Vector2 pan)
        {
            if (upgradeTreeViewport == null || upgradeTreeContent == null)
            {
                return pan;
            }

            var viewportSize = upgradeTreeViewport.rect.size;
            var contentSize = upgradeTreeContent.rect.size * upgradeTreeZoom;
            var maxPanX = Mathf.Max(UpgradeTreeHorizontalPanFreedom, (contentSize.x - viewportSize.x) * 0.5f + UpgradeTreeHorizontalPanFreedom);
            var maxPanY = Mathf.Max(UpgradeTreeVerticalPanFreedom, (contentSize.y - viewportSize.y) * 0.5f + UpgradeTreeVerticalPanFreedom);
            return new Vector2(
                Mathf.Clamp(pan.x, -maxPanX, maxPanX),
                Mathf.Clamp(pan.y, -maxPanY, maxPanY));
        }

        private float GetMinimumUpgradeTreeZoom()
        {
            if (upgradeTreeViewport == null || upgradeTreeContent == null)
            {
                return 0.35f;
            }

            var viewportSize = upgradeTreeViewport.rect.size;
            var contentSize = upgradeTreeContent.rect.size;
            if (viewportSize.x <= 0f || viewportSize.y <= 0f || contentSize.x <= 0f || contentSize.y <= 0f)
            {
                return 0.35f;
            }

            var fitX = viewportSize.x / contentSize.x;
            var fitY = viewportSize.y / contentSize.y;
            return Mathf.Clamp(Mathf.Min(fitX, fitY) * 0.92f, 0.15f, 0.55f);
        }

        private void SetUpgradePanelVisible(bool visible)
        {
            var wasVisible = upgradePanel != null && upgradePanel.activeSelf;
            if (upgradePanel != null)
            {
                upgradePanel.SetActive(visible);
            }

            GameAudio.UpgradeMenuOpen = visible;

            if (wasVisible && !visible)
            {
                GameAudio.PlayPanelClose();
            }

            upgradeTreePanVelocity = Vector2.zero;
            upgradeTreeTargetZoom = upgradeTreeZoom;

            if (!visible)
            {
                session?.ApplyPendingUpgradeChanges();
            }

            if (input != null)
            {
                input.GameplayInputBlocked = visible;
            }

            SetMainHudVisible(!visible);

            if (devPanel != null)
            {
                devPanel.SetActive(!visible && devPanelVisible);
            }

            if (statsPanel != null)
            {
                statsPanel.SetActive(!visible && statsPanelVisible);
            }

            if (codexPanel != null)
            {
                codexPanel.SetActive(!visible && codexPanelVisible);
            }

            if (debugSpawnPanel != null)
            {
                debugSpawnPanel.SetActive(!visible && debugSpawnPanelVisible);
            }

            if (playtestPanel != null)
            {
                playtestPanel.SetActive(!visible && playtestPanelVisible);
            }

            UpdateModalBackdrop();
        }

        private void UpdateUpgradeShortcutButton()
        {
            if (upgradeToggleButton == null || IsUpgradePanelOpen())
            {
                return;
            }

            upgradeToggleButton.gameObject.SetActive(!session.IsRunning);
        }

        private bool IsUpgradePanelOpen()
        {
            return upgradePanel != null && upgradePanel.activeSelf;
        }

        private void UpdateUpgradePanel()
        {
            if (upgradePanel == null || !upgradePanel.activeSelf)
            {
                return;
            }

            var profile = session.Profile;
            upgradeCurrencyText.text = $"{FormatCurrencyBalance(profile, CurrencyType.KillEssence)}   {FormatCurrencyBalance(profile, CurrencyType.VictorySigil)}   {FormatCurrencyBalance(profile, CurrencyType.ChallengeToken)}   {FormatCurrencyBalance(profile, CurrencyType.BossCore)}";
            // In a challenge the tree is its budget's, and its rule is written over it (user, 2026-11-19).
            if (session.InChallenge)
            {
                upgradeCurrencyText.text = session.ChallengeRuleLine + "   |   budget left: " + upgradeCurrencyText.text;
            }

            UpdateUpgradeTreeVisibility();

            foreach (var button in upgradePanel.GetComponentsInChildren<Button>(true))
            {
                if (!button.name.StartsWith("Node_"))
                {
                    continue;
                }

                var nodeId = button.name.Substring(5);
                var node = FindNode(session.UpgradeNodes, nodeId);
                var image = button.targetGraphic as Image;
                if (node == null)
                {
                    continue;
                }

                var rank = session.GetUpgradeRank(nodeId);
                var maxRank = session.GetUpgradeMaxRank(nodeId);
                var icon = button.GetComponentInChildren<SkillTreeIconGraphic>();
                var pixelIcon = button.transform.Find("PixelIcon")?.GetComponent<RawImage>();
                var outline = button.GetComponent<Outline>();
                var isInspected = selectedUpgradeNode == node || hoveredUpgradeNode == node;
                // A tile in its kind's colour: bright once bought or when it can be bought, dark
                // while it cannot; a gold frame when it is full, white while looked at. The same for
                // nodes with a picture and those without (user, 2026-11-27).
                button.interactable = true;
                var maxed = rank >= maxRank;
                var affordable = !maxed && session.CanPurchaseUpgrade(nodeId);
                var kind = NodeKindColor(node);
                if (image != null)
                {
                    image.color = maxed || rank > 0 ? kind
                        : affordable ? Color.Lerp(kind, Color.black, 0.18f)
                        : Color.Lerp(kind, Color.black, 0.62f);
                }

                var iconColor = maxed || affordable || rank > 0 ? Color.white : new Color(1f, 1f, 1f, 0.55f);
                if (pixelIcon != null)
                {
                    pixelIcon.color = iconColor;
                }

                if (icon != null)
                {
                    icon.color = iconColor;
                }

                var rankText = button.transform.Find("RankBadge/Rank")?.GetComponent<Text>();
                if (rankText != null)
                {
                    rankText.text = $"{rank}/{maxRank}";
                    rankText.color = maxed ? NodeFrameMaxed : rank > 0 ? Color.white : new Color(0.75f, 0.72f, 0.66f, 1f);
                }

                if (outline != null)
                {
                    // The frame keeps saying whether it can be bought while it is looked at (user,
                    // 2026-11-18: it turned white on hover, hiding that); looked at, it is only
                    // brighter and thicker.
                    var frame = maxed ? NodeFrameMaxed
                        : affordable ? NodeFrameAffordable
                        : isInspected ? new Color(0.55f, 0.55f, 0.55f, 1f)
                        : new Color(0f, 0f, 0f, 0.6f);
                    outline.effectColor = isInspected && (maxed || affordable) ? Color.Lerp(frame, Color.white, 0.35f) : frame;
                    outline.effectDistance = isInspected ? new Vector2(5f, -5f) : new Vector2(3f, -3f);
                }
            }

            UpdateSelectedUpgradeDetails();
        }

        private void UpdateUpgradeTreeVisibility()
        {
            if (upgradeTreeContent == null)
            {
                return;
            }

            var nodes = session.UpgradeNodes;
            var transforms = upgradeTreeContent.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < transforms.Length; i++)
            {
                var child = transforms[i];
                if (child == null || child == upgradeTreeContent)
                {
                    continue;
                }

                if (child.name.StartsWith("Node_"))
                {
                    var node = FindNode(nodes, child.name.Substring(5));
                    child.gameObject.SetActive(node != null && IsUpgradeNodeRevealed(node));
                }
                else if (child.name.StartsWith("NodeLabel_"))
                {
                    var node = FindNode(nodes, child.name.Substring(10));
                    child.gameObject.SetActive(node != null && IsUpgradeNodeRevealed(node));
                }
                else if (child.name.StartsWith("Link_"))
                {
                    var node = FindNode(nodes, child.name.Substring(5));
                    var visible = node != null && IsUpgradeNodeRevealed(node) && HasAnyPurchasedPrerequisite(node);
                    child.gameObject.SetActive(visible);
                    if (visible && child.TryGetComponent<RawImage>(out var linkImage))
                    {
                        // Full colour once bought, a little dimmer when it can be bought, dark when not.
                        linkImage.color = session.IsUpgradePurchased(node.id)
                            ? Color.white
                            : session.CanPurchaseUpgrade(node.id)
                                ? new Color(0.8f, 0.8f, 0.8f, 1f)
                                : new Color(0.38f, 0.38f, 0.38f, 1f);
                    }
                }
            }
        }

        private bool IsUpgradeNodeRevealed(SkillNodeDefinition node)
        {
            if (node == null || !session.IsUpgradeNodeAvailable(node))
            {
                return false;
            }

            if (node.startsUnlocked || session.IsUpgradePurchased(node.id))
            {
                return true;
            }

            return !MissingPrerequisites(node);
        }

        private void UpdateSelectedUpgradeDetails()
        {
            var inspectedNode = hoveredUpgradeNode ?? selectedUpgradeNode;
            if (inspectedNode == null || upgradeDetailTitle == null || upgradeDetailBody == null || upgradeDetailCost == null)
            {
                if (upgradeDetailPanel != null)
                {
                    upgradeDetailPanel.SetActive(false);
                }
                return;
            }

            if (upgradeDetailPanel != null)
            {
                upgradeDetailPanel.SetActive(true);
            }

            var rank = session.GetUpgradeRank(inspectedNode.id);
            var maxRank = session.GetUpgradeMaxRank(inspectedNode.id);
            var missingPrerequisites = MissingPrerequisites(inspectedNode);
            var statNames = FormatUpgradeStatNames(inspectedNode);
            upgradeDetailTitle.text = statNames == inspectedNode.displayName || inspectedNode.maxRanks <= 1
                ? inspectedNode.displayName
                : $"{inspectedNode.displayName} — {statNames}";
            if (upgradeDetailRank != null)
            {
                upgradeDetailRank.text = $"{rank}/{maxRank}";
            }
            var hasPixelIcon = SkillTreePixelIcons.TryGet(inspectedNode.iconKey, out var detailTexture);
            if (upgradeDetailPixelIcon != null)
            {
                upgradeDetailPixelIcon.gameObject.SetActive(hasPixelIcon);
                upgradeDetailPixelIcon.texture = detailTexture;
            }
            if (upgradeDetailIcon != null)
            {
                upgradeDetailIcon.gameObject.SetActive(!hasPixelIcon);
                upgradeDetailIcon.Kind = ResolveSkillTreeIcon(inspectedNode);
                upgradeDetailIcon.SetVerticesDirty();
            }

            PlaceUpgradeDetailsBeside(inspectedNode);
            if (missingPrerequisites)
            {
                upgradeDetailBody.text = FormatUpgradeDetailBody(inspectedNode, rank, maxRank);
                upgradeDetailCost.text = $"LOCKED · {FormatTooltipCosts(session.GetUpgradeNextCosts(inspectedNode.id), false)}";
                return;
            }

            if (rank >= maxRank)
            {
                upgradeDetailBody.text = FormatUpgradeDetailBody(inspectedNode, rank, maxRank);
                upgradeDetailCost.text = "MAXED";
            }
            else
            {
                upgradeDetailBody.text = FormatUpgradeDetailBody(inspectedNode, rank, maxRank);
                upgradeDetailCost.text = FormatTooltipCosts(
                    session.GetUpgradeNextCosts(inspectedNode.id),
                    session.CanPurchaseUpgrade(inspectedNode.id));
            }
        }

        // The details sit beside the node they describe (right of it, or left near the right edge),
        // kept inside the panel.
        private void PlaceUpgradeDetailsBeside(SkillNodeDefinition node)
        {
            if (upgradeDetailPanel == null || upgradeTreeContent == null)
            {
                return;
            }

            var nodeTransform = upgradeTreeContent.Find($"Node_{node.id}") as RectTransform;
            var panelRect = upgradeDetailPanel.GetComponent<RectTransform>();
            var parentRect = upgradePanel.GetComponent<RectTransform>();
            if (nodeTransform == null || panelRect == null || parentRect == null)
            {
                return;
            }

            panelRect.anchorMin = panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            var local = (Vector2)parentRect.InverseTransformPoint(nodeTransform.position);
            var nodeHalf = nodeTransform.rect.width * 0.5f * upgradeTreeZoom + 14f;
            var size = panelRect.sizeDelta;
            var bounds = parentRect.rect;
            var fitsRight = local.x + nodeHalf + size.x <= bounds.xMax - 8f;
            var fitsLeft = local.x - nodeHalf - size.x >= bounds.xMin + 8f;
            var onRight = fitsRight || (!fitsLeft && local.x <= 0f);
            panelRect.pivot = new Vector2(0f, 0.5f);
            var desiredX = onRight ? local.x + nodeHalf : local.x - nodeHalf - size.x;
            var minX = bounds.xMin + 8f;
            var maxX = Mathf.Max(minX, bounds.xMax - size.x - 8f);
            var x = Mathf.Clamp(desiredX, minX, maxX);
            var minY = bounds.yMin + 54f + size.y * 0.5f + 8f;
            var maxY = bounds.yMax - 92f - size.y * 0.5f - 8f;
            var y = minY <= maxY
                ? Mathf.Clamp(local.y, minY, maxY)
                : (minY + maxY) * 0.5f;
            panelRect.anchoredPosition = new Vector2(x, y);
            if (upgradeDetailAnimator != null)
            {
                upgradeDetailAnimator.SetBasePosition(new Vector2(x, y));
            }
        }

        private string FormatUpgradeDetailBody(SkillNodeDefinition node, int rank, int maxRank)
        {
            // A one-off node (a tower, a special) is said by its description; ranked ones also show
            // the numbers they change.
            var progression = maxRank > 1 ? FormatUpgradeProgression(node, rank, maxRank) : string.Empty;
            if (string.IsNullOrWhiteSpace(node.description))
            {
                return progression;
            }

            return string.IsNullOrWhiteSpace(progression) ? node.description : $"{node.description}\n{progression}";
        }

        private static string FormatUpgradeStatNames(SkillNodeDefinition node)
        {
            if (node?.effects == null || node.effects.Length == 0)
            {
                return "Milestone";
            }

            var names = new List<string>();
            for (var i = 0; i < node.effects.Length; i++)
            {
                var name = FormatEffectStatName(node.effects[i]);
                if (!string.IsNullOrWhiteSpace(name) && !names.Contains(name))
                {
                    names.Add(name);
                }
            }

            if (names.Count == 0)
            {
                return "Upgrade";
            }

            return names.Count <= 2 ? string.Join(" + ", names) : names[0] + " + More";
        }

        private string FormatUpgradeProgression(SkillNodeDefinition node, int rank, int maxRank)
        {
            if (node?.effects == null || node.effects.Length == 0)
            {
                return rank < maxRank ? "+1 milestone\n(Locked → Unlocked)" : "+1 milestone\n(Unlocked)";
            }

            var remainingRanks = Mathf.Max(0, maxRank - rank);
            var hasNextRank = remainingRanks > 0;
            var text = new StringBuilder();
            for (var i = 0; i < node.effects.Length; i++)
            {
                var displayEffect = node.effects[i];
                if (rank == 0 && displayEffect.firstRankValue != 0f)
                {
                    displayEffect.value = displayEffect.firstRankValue;
                }
                var increase = FormatEffectRankIncrease(displayEffect);
                var transition = FormatEffectProgression(node.effects[i], remainingRanks, hasNextRank);
                var line = string.IsNullOrWhiteSpace(transition)
                    ? increase
                    : node.effects.Length > 1
                        ? $"{increase} {transition}"
                        : $"{increase}\n{transition}";
                if (node.effects.Length > 1)
                {
                    line = line?.Replace("\n", " ");
                }
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                if (text.Length > 0)
                {
                    text.AppendLine();
                }
                text.Append(line);
            }

            return text.Length > 0 ? text.ToString() : "Upgrade";
        }

        private string FormatEffectProgression(UpgradeEffect effect, int remainingRanks, bool hasNextRank)
        {
            var currentBonus = session.GetUpgradeEffectTotal(effect.type, effect.targetId);
            var nextBonus = hasNextRank ? currentBonus + effect.value : currentBonus;
            var maxBonus = currentBonus + effect.value * remainingRanks;
            var tower = session.GetTowerDefinition(effect.targetId);

            switch (effect.type)
            {
                case UpgradeEffectType.UnlockTower:
                    return string.Empty;
                case UpgradeEffectType.PerTypeTowerLimitFlat:
                {
                    // The towers that can be built now: the tower's own limit and all bought so far.
                    var currentValue = (tower != null ? tower.perTypeLimit : 0) + currentBonus;
                    return FormatProgressionValues(currentValue, currentValue + (hasNextRank ? effect.value : 0f), currentValue + effect.value * remainingRanks, "towers");
                }
                case UpgradeEffectType.UnlockWall:
                    return FormatUnlockProgression(currentBonus > 0f, hasNextRank, "No wall", $"Wall of {session.Level.wallHealth:0} health");
                case UpgradeEffectType.WallHealthFlat:
                {
                    var wallHealth = session.Level.wallHealth;
                    return FormatProgressionValues(wallHealth + currentBonus, wallHealth + nextBonus, wallHealth + maxBonus, "wall health");
                }
                case UpgradeEffectType.TowerCrewFlat:
                {
                    // tower.crewSize already holds the bought throwers.
                    var crew = tower != null ? tower.crewSize : 2;
                    return FormatProgressionValues(crew, crew + (hasNextRank ? effect.value : 0f), crew + effect.value * remainingRanks, "throwers a tower");
                }
                case UpgradeEffectType.TowerDamagePercent:
                {
                    var baseDamage = session.GetTowerBaseDamage(effect.targetId);
                    var flatBonus = session.GetUpgradeEffectTotal(UpgradeEffectType.TowerDamageFlat, effect.targetId);
                    return FormatProgressionValues(
                        baseDamage * (1f + currentBonus / 100f) + flatBonus,
                        baseDamage * (1f + nextBonus / 100f) + flatBonus,
                        baseDamage * (1f + maxBonus / 100f) + flatBonus,
                        "damage/hit");
                }
                case UpgradeEffectType.TowerDamageFlat:
                {
                    var baseDamage = session.GetTowerBaseDamage(effect.targetId);
                    var percentBonus = session.GetUpgradeEffectTotal(UpgradeEffectType.TowerDamagePercent, effect.targetId);
                    var percentDamage = baseDamage * (1f + percentBonus / 100f);
                    return FormatProgressionValues(percentDamage + currentBonus, percentDamage + nextBonus, percentDamage + maxBonus, "damage/hit");
                }
                case UpgradeEffectType.TowerFireRatePercent:
                {
                    var baseRate = session.GetTowerBaseFireRate(effect.targetId);
                    var flatBonus = session.GetUpgradeEffectTotal(UpgradeEffectType.TowerFireRateFlat, effect.targetId);
                    var rCur = baseRate * (1f + currentBonus / 100f) + flatBonus;
                    var rNext = baseRate * (1f + nextBonus / 100f) + flatBonus;
                    var rMax = baseRate * (1f + maxBonus / 100f) + flatBonus;
                    if (effect.targetId == "mammoth"){
                        var cSec = 1f / Mathf.Max(0.01f, rCur);
                        var nSec = 1f / Mathf.Max(0.01f, rNext);
                        return Mathf.Approximately(cSec, nSec) ? $"({cSec:0.#}s between mammoths)" : $"({cSec:0.#}s -> {nSec:0.#}s between mammoths)";
                    }
                    return FormatProgressionValues(rCur, rNext, rMax, "shots/sec");
                }
                case UpgradeEffectType.TowerFireRateFlat:
                {
                    var baseRate = session.GetTowerBaseFireRate(effect.targetId);
                    var percentBonus = session.GetUpgradeEffectTotal(UpgradeEffectType.TowerFireRatePercent, effect.targetId);
                    var percentRate = baseRate * (1f + percentBonus / 100f);
                    return FormatProgressionValues(percentRate + currentBonus, percentRate + nextBonus, percentRate + maxBonus, "shots/sec");
                }
                case UpgradeEffectType.TowerProjectileSpeedPercent:
                {
                    var baseSpeed = session.GetTowerBaseProjectileSpeed(effect.targetId);
                    return FormatProgressionValues(
                        baseSpeed * (1f + currentBonus / 100f),
                        baseSpeed * (1f + nextBonus / 100f),
                        baseSpeed * (1f + maxBonus / 100f),
                        "projectile speed");
                }
                case UpgradeEffectType.TowerAimAssistPercent:
                    return FormatProgressionValues(currentBonus, nextBonus, maxBonus, "aim assist", "%");
                case UpgradeEffectType.TowerPierceFlat:
                    return FormatProgressionValues(currentBonus, nextBonus, maxBonus, "pierce");
                case UpgradeEffectType.TowerPierceFalloffPercent:
                {
                    var keptCurrent = 100f - Mathf.Clamp(currentBonus, 0f, 90f);
                    var keptNext = 100f - Mathf.Clamp(nextBonus, 0f, 90f);
                    var keptMax = 100f - Mathf.Clamp(maxBonus, 0f, 90f);
                    return FormatProgressionValues(keptCurrent, keptNext, keptMax, "damage kept", "%");
                }
                case UpgradeEffectType.TowerDoubleShotChancePercent:
                    return FormatProgressionValues(currentBonus, nextBonus, maxBonus, "double-shot chance", "%");
                case UpgradeEffectType.TowerSlowPercentFlat:
                    return FormatProgressionValues(currentBonus, nextBonus, maxBonus, "slow", "%");
                case UpgradeEffectType.TowerSlowCapacityFlat:
                    return FormatProgressionValues(currentBonus, nextBonus, maxBonus, "slow capacity");
                case UpgradeEffectType.TowerRangeFlat:
                {
                    var currentValue = tower != null ? tower.range : currentBonus;
                    return FormatProgressionValues(currentValue, currentValue + (hasNextRank ? effect.value : 0f), currentValue + effect.value * remainingRanks, "range");
                }
                case UpgradeEffectType.TowerHealthFlat:
                {
                    var currentValue = tower != null
                        ? (tower.behavior == TowerBehavior.Charge ? tower.beastHealth + tower.beastExtraHealth : tower.health)
                        : currentBonus;
                    return FormatProgressionValues(currentValue, currentValue + (hasNextRank ? effect.value : 0f), currentValue + effect.value * remainingRanks, "health");
                }
                case UpgradeEffectType.TowerThornsDamageFlat:
                {
                    var currentValue = tower != null ? tower.thornsDamage : currentBonus;
                    return FormatProgressionValues(currentValue, currentValue + (hasNextRank ? effect.value : 0f), currentValue + effect.value * remainingRanks, "thorns damage");
                }
                case UpgradeEffectType.BarracksUnitCapacityFlat:
                {
                    var currentValue = tower != null ? tower.barracksCapacity : Mathf.RoundToInt(currentBonus);
                    return FormatProgressionValues(currentValue, currentValue + (hasNextRank ? effect.value : 0f), currentValue + effect.value * remainingRanks, "troop slots");
                }
                case UpgradeEffectType.BarracksUnitDamagePercent:
                {
                    var currentValue = tower != null ? tower.alliedUnitDamage : 0f;
                    return FormatPercentScaledProgression(currentValue, currentBonus, nextBonus, maxBonus, "troop damage");
                }
                case UpgradeEffectType.BarracksUnitHealthPercent:
                {
                    var currentValue = tower != null ? tower.alliedUnitHealth : 0f;
                    return FormatPercentScaledProgression(currentValue, currentBonus, nextBonus, maxBonus, "troop health");
                }
                case UpgradeEffectType.BarracksRespawnCooldownPercent:
                {
                    var currentValue = tower != null ? tower.barracksRespawnSeconds : 0f;
                    var currentFactor = Mathf.Max(0.1f, 1f - currentBonus / 100f);
                    var nextValue = currentValue * Mathf.Max(0.1f, 1f - nextBonus / 100f) / currentFactor;
                    var maxValue = currentValue * Mathf.Max(0.1f, 1f - maxBonus / 100f) / currentFactor;
                    return FormatProgressionValues(currentValue, nextValue, maxValue, "seconds respawn");
                }
                case UpgradeEffectType.EnableTowerFire:
                    return FormatUnlockProgression(currentBonus > 0f, hasNextRank, "Fire locked", "Fire enabled");
                case UpgradeEffectType.TowerFireDamagePerTickFlat:
                {
                    var currentValue = tower != null ? tower.fireDamagePerTick : currentBonus;
                    return FormatProgressionValues(currentValue, currentValue + (hasNextRank ? effect.value : 0f), currentValue + effect.value * remainingRanks, "burn damage/tick");
                }
                case UpgradeEffectType.TowerFireTicksPerSecondFlat:
                {
                    var currentValue = tower != null ? tower.fireTicksPerSecond : currentBonus;
                    return FormatProgressionValues(currentValue, currentValue + (hasNextRank ? effect.value : 0f), currentValue + effect.value * remainingRanks, "burn ticks/sec");
                }
                case UpgradeEffectType.TowerFireMaxStacksFlat:
                {
                    var currentValue = tower != null ? tower.fireMaxStacks : Mathf.RoundToInt(currentBonus);
                    return FormatProgressionValues(currentValue, currentValue + (hasNextRank ? effect.value : 0f), currentValue + effect.value * remainingRanks, "burn stacks");
                }
                case UpgradeEffectType.TowerFireDurationFlat:
                {
                    var currentValue = tower != null ? tower.fireDuration : currentBonus;
                    return FormatProgressionValues(currentValue, currentValue + (hasNextRank ? effect.value : 0f), currentValue + effect.value * remainingRanks, "seconds burn");
                }
                case UpgradeEffectType.ActiveWeaponDamagePercent:
                    return FormatProgressionValues(
                        session.BaseActiveWeaponDamage * (1f + currentBonus / 100f),
                        session.BaseActiveWeaponDamage * (1f + nextBonus / 100f),
                        session.BaseActiveWeaponDamage * (1f + maxBonus / 100f),
                        "damage/hit");
                case UpgradeEffectType.ActiveWeaponCooldownPercent:
                    return FormatProgressionValues(
                        session.BaseActiveWeaponCooldown * Mathf.Max(0.1f, 1f - currentBonus / 100f),
                        session.BaseActiveWeaponCooldown * Mathf.Max(0.1f, 1f - nextBonus / 100f),
                        session.BaseActiveWeaponCooldown * Mathf.Max(0.1f, 1f - maxBonus / 100f),
                        "seconds cooldown");
                case UpgradeEffectType.ActiveWeaponRadiusFlat:
                    return FormatProgressionValues(session.BaseActiveWeaponRadius + currentBonus, session.BaseActiveWeaponRadius + nextBonus, session.BaseActiveWeaponRadius + maxBonus, "radius");
                case UpgradeEffectType.ActiveWeaponPierceFlat:
                    return FormatProgressionValues(session.BaseActiveWeaponMaxTargets + currentBonus, session.BaseActiveWeaponMaxTargets + nextBonus, session.BaseActiveWeaponMaxTargets + maxBonus, "max targets");
                case UpgradeEffectType.ActiveWeaponCritMultiplierFlat:
                {
                    var spearDamage = session.BaseActiveWeaponDamage * (1f + session.GetUpgradeEffectTotal(UpgradeEffectType.ActiveWeaponDamagePercent) / 100f);
                    return FormatProgressionValues(
                        spearDamage * (3f + currentBonus),
                        spearDamage * (3f + nextBonus),
                        spearDamage * (3f + maxBonus),
                        "total crit damage");
                }
                case UpgradeEffectType.ActiveWeaponAutoFireUnlock:
                    return FormatUnlockProgression(currentBonus > 0f, hasNextRank, "Auto-fire locked", "Auto-fire enabled");
                case UpgradeEffectType.BaseLivesFlat:
                    return FormatProgressionValues(session.Level.startingLives + currentBonus, session.Level.startingLives + nextBonus, session.Level.startingLives + maxBonus, "base lives");
                case UpgradeEffectType.LevelEndKillEssenceFlat:
                    return FormatProgressionValues(currentBonus, nextBonus, maxBonus, $"{FormatCurrencySymbol(CurrencyType.KillEssence)} after each run");
                case UpgradeEffectType.UnlockEra:
                    return FormatUnlockProgression(currentBonus > 0f, hasNextRank, "Era locked", "Era unlocked");
                default:
                    return FormatProgressionValues(currentBonus, nextBonus, maxBonus, "value");
            }
        }

        private static string FormatEffectStatName(UpgradeEffect effect)
        {
            var target = FormatTargetName(effect.targetId);
            switch (effect.type)
            {
                case UpgradeEffectType.ActiveWeaponDamagePercent: return "Active Weapon Damage";
                case UpgradeEffectType.ActiveWeaponCooldownPercent: return "Active Weapon Cooldown";
                case UpgradeEffectType.ActiveWeaponRadiusFlat: return "Active Weapon Radius";
                case UpgradeEffectType.ActiveWeaponPierceFlat: return "Active Weapon Targets";
                case UpgradeEffectType.ActiveWeaponAutoFireUnlock: return "Active Weapon Auto-Fire";
                case UpgradeEffectType.PerTypeTowerLimitFlat: return $"{target} Limit";
                case UpgradeEffectType.TowerDamageFlat:
                case UpgradeEffectType.TowerDamagePercent: return $"{target} Damage";
                case UpgradeEffectType.TowerFireRateFlat:
                case UpgradeEffectType.TowerFireRatePercent: return effect.targetId == "mammoth" ? "Mammoth Spawn" : $"{target} Fire Rate";
                case UpgradeEffectType.TowerProjectileSpeedPercent: return $"{target} Projectile Speed";
                case UpgradeEffectType.TowerAimAssistPercent: return $"{target} Aim Assist";
                case UpgradeEffectType.TowerPierceFlat: return $"{target} Pierce";
                case UpgradeEffectType.TowerDoubleShotChancePercent: return $"{target} Double Shot";
                case UpgradeEffectType.TowerSlowPercentFlat: return $"{target} Slow";
                case UpgradeEffectType.TowerSlowCapacityFlat: return $"{target} Slow Capacity";
                case UpgradeEffectType.TowerRangeFlat: return $"{target} Range";
                case UpgradeEffectType.TowerHealthFlat: return $"{target} Health";
                case UpgradeEffectType.TowerThornsDamageFlat: return $"{target} Thorns";
                case UpgradeEffectType.BarracksUnitCapacityFlat: return $"{target} Troop Slots";
                case UpgradeEffectType.BarracksUnitDamagePercent: return $"{target} Troop Damage";
                case UpgradeEffectType.BarracksUnitHealthPercent: return $"{target} Troop Health";
                case UpgradeEffectType.BarracksRespawnCooldownPercent: return $"{target} Respawn";
                case UpgradeEffectType.EnableTowerFire: return $"{target} Fire";
                case UpgradeEffectType.TowerFireDamagePerTickFlat: return $"{target} Burn Damage";
                case UpgradeEffectType.TowerFireTicksPerSecondFlat: return $"{target} Burn Rate";
                case UpgradeEffectType.TowerFireMaxStacksFlat: return $"{target} Burn Stacks";
                case UpgradeEffectType.TowerFireDurationFlat: return $"{target} Burn Duration";
                case UpgradeEffectType.BaseLivesFlat: return "Base Lives";
                case UpgradeEffectType.LevelEndKillEssenceFlat: return "Level Essence";
                case UpgradeEffectType.UnlockTower: return $"{target} Unlock";
                case UpgradeEffectType.UnlockEra: return $"{effect.targetId} Era";
                case UpgradeEffectType.TowerStunChancePercent: return $"{target} Stun Chance %";
                case UpgradeEffectType.TowerStunSecondsFlat: return $"{target} Stun Seconds";
                case UpgradeEffectType.TowerRicochetBouncesFlat: return $"{target} Ricochet Bounces";
                case UpgradeEffectType.TowerRicochetDamagePercent: return $"{target} Ricochet Damage %";
                case UpgradeEffectType.TowerShrapnelTargetsFlat: return $"{target} Shrapnel Targets";
                case UpgradeEffectType.TowerShrapnelDamagePercent: return $"{target} Shrapnel Damage %";
                case UpgradeEffectType.TowerRicochetChancePercent: return $"{target} Ricochet Chance %";
                case UpgradeEffectType.TowerShrapnelChancePercent: return $"{target} Shrapnel Chance %";
                case UpgradeEffectType.TowerStunTargetsFlat: return $"{target} Stunned Together";
                case UpgradeEffectType.TowerStunShockPercent: return $"{target} Stun Shock %";
                case UpgradeEffectType.TowerPoisonCloudTargetsFlat: return $"{target} Poison Cloud Goblins";
                case UpgradeEffectType.TowerTorchTargetsFlat: return $"{target} Goblins Set Alight";
                case UpgradeEffectType.ActiveWeaponCritPierceFlat: return "Precise Strike Pierce";
                case UpgradeEffectType.ActiveWeaponCritMultiplierFlat: return "Precise Strike Damage";
                case UpgradeEffectType.ActiveWeaponRollDistanceFlat: return "Rock Roll Distance";
                case UpgradeEffectType.ActiveWeaponFireTrailUnlock: return "Fire Rock";
                case UpgradeEffectType.ActiveWeaponFireDamagePercent: return "Rock Burn Damage %";
                case UpgradeEffectType.ActiveWeaponFireTicksPerSecondFlat: return "Rock Burn Ticks/sec";
                case UpgradeEffectType.ActiveWeaponShatterShardsFlat: return "Rock Shards";
                case UpgradeEffectType.ActiveWeaponShatterDamagePercent: return "Rock Shard Damage %";
                case UpgradeEffectType.ActiveWeaponQuakeRadiusFlat: return "Quake Radius";
                case UpgradeEffectType.ActiveWeaponQuakeSecondsFlat: return "Quake Stun Seconds";
                case UpgradeEffectType.TowerPierceFalloffPercent: return $"{target} Pierce Damage Kept";
                case UpgradeEffectType.TowerHeavyDamagePercent: return $"{target} Damage vs Heavy %";
                case UpgradeEffectType.TowerArmorDamagePercent: return $"{target} Armoured Damage %";
                case UpgradeEffectType.TowerPoisonDamagePerSecondFlat: return $"{target} Poison Damage/sec";
                case UpgradeEffectType.TowerPoisonSecondsFlat: return $"{target} Poison Seconds";
                case UpgradeEffectType.TowerPoisonSlowPercent: return $"{target} Poison Slow %";
                case UpgradeEffectType.TowerPoisonDamageReductionPercent: return $"{target} Poison Weaken %";
                case UpgradeEffectType.TowerBeastArmorFlat: return $"{target} Armour";
                case UpgradeEffectType.TowerBeastArmorDamagePercent: return $"{target} Armoured Damage %";
                case UpgradeEffectType.TowerBeastMeleeDamagePercent: return $"{target} Melee Damage %";
                case UpgradeEffectType.TowerBeastMaxActiveFlat: return $"{target} Active per Pen";
                case UpgradeEffectType.TowerBeastCrowdPercent: return $"{target} Crowd Push %";
                case UpgradeEffectType.TowerBeastRidersFlat: return $"{target} Riders";
                case UpgradeEffectType.TowerBeastRiderDamageFlat: return $"{target} Rider Damage";
                case UpgradeEffectType.TowerBeastSlamTargetsFlat: return $"{target} Slam Goblins";
                case UpgradeEffectType.TowerBeastSlamRadiusFlat: return $"{target} Slam Reach";
                case UpgradeEffectType.TowerBeastSlamStunSecondsFlat: return $"{target} Slam Stun";
                case UpgradeEffectType.TowerBeastRagePercent: return $"{target} Rage %";
                case UpgradeEffectType.TowerBeastRageThresholdPercent: return $"{target} Rage Below Health %";
                case UpgradeEffectType.TowerUnitDamageReductionPercent: return effect.targetId == "mammoth" ? $"{target} Armoured Reduction %" : $"{target} Shield %";
                case UpgradeEffectType.TowerUnitArmorFlat: return $"{target} Troop Armour";
                case UpgradeEffectType.TowerUnitThornsPercent: return $"{target} Spikes %";
                case UpgradeEffectType.BarracksUnitBlockFlat: return $"{target} Goblins Held";
                case UpgradeEffectType.ActiveWeaponSplashDamagePercent: return "Shake Damage %";
                case UpgradeEffectType.ActiveWeaponSplashTargetsFlat: return "Shake Goblins";
                case UpgradeEffectType.TowerChiefAuraPercent: return $"{target} Chief Aura %";
                case UpgradeEffectType.TowerChiefHealthPercent: return $"{target} Chief Health %";
                case UpgradeEffectType.TowerTorchBurnDamagePerSecondFlat: return $"{target} Torch Burn/sec";
                case UpgradeEffectType.TowerTorchBurnSecondsFlat: return $"{target} Torch Burn Seconds";
                default: return "Upgrade";
            }
        }

        private static string FormatEffectRankIncrease(UpgradeEffect effect)
        {
            switch (effect.type)
            {
                case UpgradeEffectType.ActiveWeaponDamagePercent: return $"+{effect.value:0.#}% damage";
                case UpgradeEffectType.ActiveWeaponCooldownPercent: return $"-{effect.value:0.#}% cooldown";
                case UpgradeEffectType.ActiveWeaponRadiusFlat: return $"+{effect.value:0.#} radius";
                case UpgradeEffectType.ActiveWeaponPierceFlat: return $"+{effect.value:0.#} targets";
                case UpgradeEffectType.ActiveWeaponAutoFireUnlock: return "Enable auto-fire";
                case UpgradeEffectType.PerTypeTowerLimitFlat: return $"+{effect.value:0.#} tower";
                case UpgradeEffectType.TowerDamageFlat: return $"+{effect.value:0.#} damage";
                case UpgradeEffectType.TowerDamagePercent: return $"+{effect.value:0.#}% damage";
                case UpgradeEffectType.TowerFireRateFlat: return $"+{effect.value:0.#} shots / second";
                case UpgradeEffectType.TowerFireRatePercent: return effect.targetId == "mammoth" ? $"{effect.value:0.#}% sooner" : $"+{effect.value:0.#}% fire rate";
                case UpgradeEffectType.TowerProjectileSpeedPercent: return $"+{effect.value:0.#}% speed";
                case UpgradeEffectType.TowerAimAssistPercent: return $"+{effect.value:0.#}% aim assist";
                case UpgradeEffectType.TowerPierceFlat: return $"+{effect.value:0.#} pierce";
                case UpgradeEffectType.TowerDoubleShotChancePercent: return $"+{effect.value:0.#}% double shot";
                case UpgradeEffectType.TowerSlowPercentFlat: return $"+{effect.value:0.#}% slow";
                case UpgradeEffectType.TowerSlowCapacityFlat: return $"+{effect.value:0.#} capacity";
                case UpgradeEffectType.TowerRangeFlat: return $"+{effect.value:0.#} range";
                case UpgradeEffectType.TowerHealthFlat: return $"+{effect.value:0.#} health";
                case UpgradeEffectType.TowerThornsDamageFlat: return $"+{effect.value:0.#} thorns";
                case UpgradeEffectType.BarracksUnitCapacityFlat: return $"+{effect.value:0.#} slot";
                case UpgradeEffectType.BarracksUnitDamagePercent: return $"+{effect.value:0.#}% troop damage";
                case UpgradeEffectType.BarracksUnitHealthPercent: return $"+{effect.value:0.#}% troop health";
                case UpgradeEffectType.BarracksRespawnCooldownPercent: return $"-{effect.value:0.#}% respawn";
                case UpgradeEffectType.EnableTowerFire: return "Enable fire";
                case UpgradeEffectType.TowerFireDamagePerTickFlat: return $"+{effect.value:0.#} burn damage";
                case UpgradeEffectType.TowerFireTicksPerSecondFlat: return $"+{effect.value:0.#} ticks/sec";
                case UpgradeEffectType.TowerFireMaxStacksFlat: return $"+{effect.value:0.#} stack";
                case UpgradeEffectType.TowerFireDurationFlat: return $"+{effect.value:0.#}s duration";
                case UpgradeEffectType.BaseLivesFlat: return $"+{effect.value:0.#} life";
                case UpgradeEffectType.LevelEndKillEssenceFlat: return $"+{effect.value:0.#} essence";
                case UpgradeEffectType.WallHealthFlat: return $"+{effect.value:0.#} wall health";
                case UpgradeEffectType.TowerCrewFlat: return $"+{effect.value:0.#} thrower";
                case UpgradeEffectType.TowerUnitThornsPercent: return $"+{effect.value:0.#}% blow back";
                case UpgradeEffectType.BarracksUnitBlockFlat: return $"+{effect.value:0.#} held";
                case UpgradeEffectType.ActiveWeaponSplashDamagePercent: return $"+{effect.value:0.#}% shake damage";
                case UpgradeEffectType.ActiveWeaponSplashTargetsFlat: return $"+{effect.value:0.#} goblins shaken";
                case UpgradeEffectType.TowerArmorDamagePercent: return $"+{effect.value:0.#}% armoured damage";
                case UpgradeEffectType.TowerBeastArmorDamagePercent: return $"+{effect.value:0.#}% armoured damage";
                case UpgradeEffectType.TowerBeastMeleeDamagePercent: return $"+{effect.value:0.#}% melee damage";
                case UpgradeEffectType.TowerBeastMaxActiveFlat: return $"+{effect.value:0} active mammoth";
                case UpgradeEffectType.UnlockTower: return FormatTowerUnlockText(effect.targetId);
                case UpgradeEffectType.UnlockEra: return "Unlock era";
                default: return string.Empty;
            }
        }

        private static SkillTreeIconKind ResolveSkillTreeIcon(SkillNodeDefinition node)
        {
            if (node == null)
            {
                return SkillTreeIconKind.Generic;
            }

            if (!string.IsNullOrWhiteSpace(node.iconKey) && TryParseSkillTreeIcon(node.iconKey, out var explicitIcon))
            {
                return explicitIcon;
            }

            var id = (node.id ?? string.Empty).ToLowerInvariant();
            if (id.Contains("barracks") || id.Contains("chapter") || id.Contains("quarters") || id.Contains("muster") || id.Contains("bunks"))
            {
                return SkillTreeIconKind.Barracks;
            }
            if (id.Contains("barrier") || id.Contains("timber")) return SkillTreeIconKind.Wall;
            if (id.Contains("fire") || id.Contains("flame") || id.Contains("pitch") || id.Contains("tar")) return SkillTreeIconKind.Fire;
            if (id.Contains("slow") || id.Contains("bell")) return SkillTreeIconKind.Slow;
            if (id.Contains("health") || id.Contains("mail") || id.Contains("jack") || id.Contains("vow")) return SkillTreeIconKind.Health;
            if (id.Contains("range") || id.Contains("perch") || id.Contains("aim")) return SkillTreeIconKind.Range;
            if (id.Contains("cooldown") || id.Contains("respawn") || id.Contains("ready")) return SkillTreeIconKind.Cooldown;
            if (id.Contains("speed") || id.Contains("swift") || id.Contains("quick")) return SkillTreeIconKind.Speed;
            if (id.Contains("pierce") || id.Contains("bolt") || id.Contains("skewer")) return SkillTreeIconKind.Pierce;
            if (id.Contains("damage") || id.Contains("steel") || id.Contains("arrow")) return SkillTreeIconKind.Damage;
            if (id.Contains("capacity") || id.Contains("additional") || id.Contains("limit")) return SkillTreeIconKind.Capacity;
            if (id.Contains("tithe") || id.Contains("essence")) return SkillTreeIconKind.Economy;

            if (node.effects != null)
            {
                for (var i = 0; i < node.effects.Length; i++)
                {
                    switch (node.effects[i].type)
                    {
                        case UpgradeEffectType.UnlockEra: return SkillTreeIconKind.Era;
                        case UpgradeEffectType.BaseLivesFlat:
                        case UpgradeEffectType.TowerHealthFlat:
                        case UpgradeEffectType.BarracksUnitHealthPercent: return SkillTreeIconKind.Health;
                        case UpgradeEffectType.LevelEndKillEssenceFlat: return SkillTreeIconKind.Economy;
                        case UpgradeEffectType.TowerRangeFlat:
                        case UpgradeEffectType.TowerAimAssistPercent:
                        case UpgradeEffectType.ActiveWeaponRadiusFlat: return SkillTreeIconKind.Range;
                        case UpgradeEffectType.ActiveWeaponCooldownPercent:
                        case UpgradeEffectType.BarracksRespawnCooldownPercent: return SkillTreeIconKind.Cooldown;
                        case UpgradeEffectType.TowerProjectileSpeedPercent:
                        case UpgradeEffectType.TowerFireRateFlat:
                        case UpgradeEffectType.TowerFireRatePercent: return SkillTreeIconKind.Speed;
                        case UpgradeEffectType.TowerPierceFlat:
                        case UpgradeEffectType.ActiveWeaponPierceFlat: return SkillTreeIconKind.Pierce;
                        case UpgradeEffectType.TowerSlowPercentFlat:
                        case UpgradeEffectType.TowerSlowCapacityFlat: return SkillTreeIconKind.Slow;
                        case UpgradeEffectType.TowerThornsDamageFlat:
                        case UpgradeEffectType.TowerUnitThornsPercent: return SkillTreeIconKind.Defense;
                        case UpgradeEffectType.EnableTowerFire:
                        case UpgradeEffectType.TowerFireDamagePerTickFlat:
                        case UpgradeEffectType.TowerFireTicksPerSecondFlat:
                        case UpgradeEffectType.TowerFireMaxStacksFlat:
                        case UpgradeEffectType.TowerFireDurationFlat: return SkillTreeIconKind.Fire;
                        case UpgradeEffectType.PerTypeTowerLimitFlat:
                        case UpgradeEffectType.BarracksUnitCapacityFlat: return SkillTreeIconKind.Capacity;
                        case UpgradeEffectType.BarracksUnitDamagePercent:
                        case UpgradeEffectType.TowerDamageFlat:
                        case UpgradeEffectType.TowerDamagePercent:
                        case UpgradeEffectType.ActiveWeaponDamagePercent: return SkillTreeIconKind.Damage;
                        case UpgradeEffectType.UnlockTower:
                        {
                            var target = (node.effects[i].targetId ?? string.Empty).ToLowerInvariant();
                            if (target.Contains("barracks")) return SkillTreeIconKind.Barracks;
                            if (target.Contains("barrier")) return SkillTreeIconKind.Wall;
                            if (target.Contains("archer")) return SkillTreeIconKind.Bow;
                            return SkillTreeIconKind.Tower;
                        }
                    }
                }
            }

            return id.Contains("volley") ? SkillTreeIconKind.Bow : node.isMajorUnlock ? SkillTreeIconKind.Tower : SkillTreeIconKind.Generic;
        }

        private static bool TryParseSkillTreeIcon(string key, out SkillTreeIconKind kind)
        {
            switch (key.Trim().ToLowerInvariant())
            {
                case "bow": kind = SkillTreeIconKind.Bow; return true;
                case "tower": kind = SkillTreeIconKind.Tower; return true;
                case "damage": kind = SkillTreeIconKind.Damage; return true;
                case "speed": kind = SkillTreeIconKind.Speed; return true;
                case "range": kind = SkillTreeIconKind.Range; return true;
                case "capacity": kind = SkillTreeIconKind.Capacity; return true;
                case "health": kind = SkillTreeIconKind.Health; return true;
                case "cooldown": kind = SkillTreeIconKind.Cooldown; return true;
                case "fire": kind = SkillTreeIconKind.Fire; return true;
                case "slow": kind = SkillTreeIconKind.Slow; return true;
                case "defense": kind = SkillTreeIconKind.Defense; return true;
                case "economy": kind = SkillTreeIconKind.Economy; return true;
                case "barracks": kind = SkillTreeIconKind.Barracks; return true;
                case "wall": kind = SkillTreeIconKind.Wall; return true;
                case "splash": kind = SkillTreeIconKind.Splash; return true;
                case "pierce": kind = SkillTreeIconKind.Pierce; return true;
                case "era": kind = SkillTreeIconKind.Era; return true;
                default: kind = SkillTreeIconKind.Generic; return false;
            }
        }

        private static string FormatTooltipCosts(CurrencyAmount[] costs, bool affordable)
        {
            if (costs == null || costs.Length == 0)
            {
                return "FREE";
            }

            var text = new StringBuilder();
            for (var i = 0; i < costs.Length; i++)
            {
                if (i > 0)
                {
                    text.Append("   ");
                }

                text.Append(affordable ? "<color=#ffffff>" : "<color=#ff3d38>");
                text.Append(costs[i].amount);
                text.Append("</color> <color=#ffb52e>");
                text.Append(FormatCurrencySymbol(costs[i].currency));
                text.Append("</color>");
            }

            return text.ToString();
        }

        private string FormatUpgradePreview(SkillNodeDefinition node)
        {
            if (node?.effects == null || node.effects.Length == 0)
            {
                return "Unlock or milestone";
            }

            if (TryFormatCatapultFireUnlock(node.effects, out var groupedText))
            {
                return groupedText;
            }

            var text = new StringBuilder();
            for (var i = 0; i < node.effects.Length; i++)
            {
                var line = FormatEffectPreview(node.effects[i]);
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                if (text.Length > 0)
                {
                    text.AppendLine();
                }

                text.Append(line);
            }

            return text.Length == 0 ? FormatEffects(node.effects) : text.ToString();
        }

        private string FormatCurrentUpgradeStats(SkillNodeDefinition node)
        {
            if (node?.effects == null || node.effects.Length == 0)
            {
                return "Unlocked";
            }

            var text = new StringBuilder();
            for (var i = 0; i < node.effects.Length; i++)
            {
                var line = FormatEffectCurrentValue(node.effects[i]);
                if (node.effects.Length > 1)
                {
                    line = line?.Replace("\n", " · ");
                }
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                if (text.Length > 0)
                {
                    text.AppendLine();
                }

                text.Append(line);
            }

            return text.Length == 0 ? "Unlocked" : text.ToString();
        }

        private string FormatEffectCurrentValue(UpgradeEffect effect)
        {
            var current = session.GetUpgradeEffectTotal(effect.type, effect.targetId);
            var tower = session.GetTowerDefinition(effect.targetId);

            switch (effect.type)
            {
                case UpgradeEffectType.UnlockTower:
                    return current > 0f ? "Unlocked" : "Not unlocked";
                case UpgradeEffectType.PerTypeTowerLimitFlat:
                {
                    var baseLimit = tower != null ? tower.perTypeLimit : 0;
                    return $"+{Mathf.RoundToInt(current)} total\n{baseLimit + Mathf.RoundToInt(current)} placement limit";
                }
                case UpgradeEffectType.TowerDamagePercent:
                {
                    var baseDamage = session.GetTowerBaseDamage(effect.targetId);
                    var flatBonus = session.GetUpgradeEffectTotal(UpgradeEffectType.TowerDamageFlat, effect.targetId);
                    var currentDamage = baseDamage * (1f + current / 100f) + flatBonus;
                    return $"+{current:0}% total\n{currentDamage:0.#} damage/hit";
                }
                case UpgradeEffectType.TowerDamageFlat:
                {
                    var baseDamage = session.GetTowerBaseDamage(effect.targetId);
                    var percentBonus = session.GetUpgradeEffectTotal(UpgradeEffectType.TowerDamagePercent, effect.targetId);
                    var currentDamage = baseDamage * (1f + percentBonus / 100f) + current;
                    return $"+{current:0.#} damage total\n{currentDamage:0.#} damage/hit";
                }
                case UpgradeEffectType.TowerFireRatePercent:
                {
                    var baseRate = session.GetTowerBaseFireRate(effect.targetId);
                    var flatBonus = session.GetUpgradeEffectTotal(UpgradeEffectType.TowerFireRateFlat, effect.targetId);
                    var currentRate = baseRate * (1f + current / 100f) + flatBonus;
                    if (effect.targetId == "mammoth"){
                        return $"{current:0}% sooner total\n{1f / Mathf.Max(0.01f, currentRate):0.#}s between mammoths";
                    }
                    return $"+{current:0}% total\n{currentRate:0.#} shots/sec";
                }
                case UpgradeEffectType.TowerFireRateFlat:
                {
                    var baseRate = session.GetTowerBaseFireRate(effect.targetId);
                    var percentBonus = session.GetUpgradeEffectTotal(UpgradeEffectType.TowerFireRatePercent, effect.targetId);
                    var currentRate = baseRate * (1f + percentBonus / 100f) + current;
                    return $"+{current:0.#} shots/sec total\n{currentRate:0.#} shots/sec";
                }
                case UpgradeEffectType.TowerProjectileSpeedPercent:
                {
                    var baseSpeed = session.GetTowerBaseProjectileSpeed(effect.targetId);
                    var currentSpeed = baseSpeed * (1f + current / 100f);
                    return $"+{current:0}% total\n{currentSpeed:0.#} projectile speed";
                }
                case UpgradeEffectType.TowerAimAssistPercent:
                    return $"+{current:0}% total\n{current:0}% attraction";
                case UpgradeEffectType.TowerPierceFlat:
                    return $"+{Mathf.RoundToInt(current)} total\n{Mathf.RoundToInt(current)} extra pierce";
                case UpgradeEffectType.TowerDoubleShotChancePercent:
                    return $"+{current:0}% total\n{current:0}% double-shot chance";
                case UpgradeEffectType.TowerSlowPercentFlat:
                    return $"+{current:0}% total\n{current:0}% slow";
                case UpgradeEffectType.TowerSlowCapacityFlat:
                    return $"+{current:0.#} total\n{current:0.#} slow capacity";
                case UpgradeEffectType.TowerRangeFlat:
                    return $"+{current:0.#} range total\n{(tower != null ? tower.range : current):0.#} range";
                case UpgradeEffectType.TowerHealthFlat:
                    return $"+{current:0.#} health total\n{(tower != null ? tower.health : current):0.#} health";
                case UpgradeEffectType.TowerThornsDamageFlat:
                    return $"+{current:0.#} damage total\n{current:0.#} thorns damage";
                case UpgradeEffectType.BarracksUnitCapacityFlat:
                    return $"+{Mathf.RoundToInt(current)} slots total\n{(tower != null ? tower.barracksCapacity : Mathf.RoundToInt(current))} troop slots";
                case UpgradeEffectType.BarracksUnitDamagePercent:
                    return $"+{current:0}% total\n{(tower != null ? tower.alliedUnitDamage : 0f):0.#} troop damage";
                case UpgradeEffectType.BarracksUnitHealthPercent:
                    return $"+{current:0}% total\n{(tower != null ? tower.alliedUnitHealth : 0f):0.#} troop health";
                case UpgradeEffectType.BarracksRespawnCooldownPercent:
                    return $"-{current:0}% total\n{(tower != null ? tower.barracksRespawnSeconds : 0f):0.#}s respawn";
                case UpgradeEffectType.EnableTowerFire:
                    return current > 0f ? "Fire unlocked" : "Fire locked";
                case UpgradeEffectType.TowerFireDamagePerTickFlat:
                    return $"+{current:0.#} total\n{current:0.#} burn damage/tick";
                case UpgradeEffectType.TowerFireTicksPerSecondFlat:
                    return $"+{current:0.#} total\n{current:0.#} burn ticks/sec";
                case UpgradeEffectType.TowerFireMaxStacksFlat:
                    return $"+{Mathf.RoundToInt(current)} total\n{Mathf.RoundToInt(current)} burn stacks";
                case UpgradeEffectType.TowerFireDurationFlat:
                    return $"+{current:0.#}s total\n{current:0.#}s burn duration";
                case UpgradeEffectType.ActiveWeaponDamagePercent:
                    return $"+{current:0}% total\n{session.BaseActiveWeaponDamage * (1f + current / 100f):0.#} damage/hit";
                case UpgradeEffectType.ActiveWeaponCooldownPercent:
                    return $"-{current:0}% total\n{session.BaseActiveWeaponCooldown * Mathf.Max(0.1f, 1f - current / 100f):0.#}s cooldown";
                case UpgradeEffectType.ActiveWeaponRadiusFlat:
                    return $"+{current:0.#} radius total\n{session.BaseActiveWeaponRadius + current:0.#} radius";
                case UpgradeEffectType.ActiveWeaponPierceFlat:
                    return $"+{Mathf.RoundToInt(current)} targets total\n{session.BaseActiveWeaponMaxTargets + Mathf.RoundToInt(current)} max targets";
                case UpgradeEffectType.ActiveWeaponAutoFireUnlock:
                    return current > 0f ? "Auto-fire unlocked" : "Auto-fire locked";
                case UpgradeEffectType.BaseLivesFlat:
                    return $"+{Mathf.RoundToInt(current)} lives total\n{session.Level.startingLives + Mathf.RoundToInt(current)} base lives";
                case UpgradeEffectType.LevelEndKillEssenceFlat:
                    return $"+{Mathf.RoundToInt(current)} total\n{Mathf.RoundToInt(current)} {FormatCurrencySymbol(CurrencyType.KillEssence)} after each level";
                case UpgradeEffectType.UnlockEra:
                    return current > 0f ? "Era unlocked" : "Era locked";
                default:
                    return FormatEffect(effect);
            }
        }

        private string FormatEffectPreview(UpgradeEffect effect)
        {
            var current = session.GetUpgradeEffectTotal(effect.type, effect.targetId);
            var next = current + effect.value;
            var target = FormatTargetName(effect.targetId);
            var tower = session.GetTowerDefinition(effect.targetId);

            switch (effect.type)
            {
                case UpgradeEffectType.UnlockTower:
                    return $"Unlock {target}";
                case UpgradeEffectType.PerTypeTowerLimitFlat:
                {
                    var baseLimit = tower != null ? tower.perTypeLimit : 0;
                    return $"{target} limit: {baseLimit + Mathf.RoundToInt(current)} -> {baseLimit + Mathf.RoundToInt(next)}";
                }
                case UpgradeEffectType.TowerDamagePercent:
                {
                    var baseDamage = session.GetTowerBaseDamage(effect.targetId);
                    var flatBonus = session.GetUpgradeEffectTotal(UpgradeEffectType.TowerDamageFlat, effect.targetId);
                    var currentDamage = baseDamage * (1f + current / 100f) + flatBonus;
                    var nextDamage = baseDamage * (1f + next / 100f) + flatBonus;
                    return $"{target} bonus damage: {current:0}% -> {next:0}%\nDamage/hit: {currentDamage:0.#} -> {nextDamage:0.#}";
                }
                case UpgradeEffectType.TowerDamageFlat:
                {
                    var baseDamage = session.GetTowerBaseDamage(effect.targetId);
                    var percentBonus = session.GetUpgradeEffectTotal(UpgradeEffectType.TowerDamagePercent, effect.targetId);
                    var currentDamage = baseDamage * (1f + percentBonus / 100f) + current;
                    var nextDamage = baseDamage * (1f + percentBonus / 100f) + next;
                    return $"{target} damage/hit: {currentDamage:0.#} -> {nextDamage:0.#}";
                }
                case UpgradeEffectType.TowerFireRatePercent:
                {
                    var baseRate = session.GetTowerBaseFireRate(effect.targetId);
                    var flatBonus = session.GetUpgradeEffectTotal(UpgradeEffectType.TowerFireRateFlat, effect.targetId);
                    var currentRate = baseRate * (1f + current / 100f) + flatBonus;
                    var nextRate = baseRate * (1f + next / 100f) + flatBonus;
                    if (effect.targetId == "mammoth"){
                        return $"Next mammoth: {current:0}% -> {next:0}% sooner\nWait: {1f / Mathf.Max(0.01f, currentRate):0.#}s -> {1f / Mathf.Max(0.01f, nextRate):0.#}s";
                    }
                    return $"{target} fire rate bonus: {current:0}% -> {next:0}%\nShots/sec: {currentRate:0.#} -> {nextRate:0.#}";
                }
                case UpgradeEffectType.TowerFireRateFlat:
                {
                    var baseRate = session.GetTowerBaseFireRate(effect.targetId);
                    var percentBonus = session.GetUpgradeEffectTotal(UpgradeEffectType.TowerFireRatePercent, effect.targetId);
                    var currentRate = baseRate * (1f + percentBonus / 100f) + current;
                    var nextRate = baseRate * (1f + percentBonus / 100f) + next;
                    return $"{target} shots/sec: {currentRate:0.#} -> {nextRate:0.#}";
                }
                case UpgradeEffectType.TowerProjectileSpeedPercent:
                {
                    var baseSpeed = session.GetTowerBaseProjectileSpeed(effect.targetId);
                    var currentSpeed = baseSpeed * (1f + current / 100f);
                    var nextSpeed = baseSpeed * (1f + next / 100f);
                    return $"{target} projectile speed: {current:0}% -> {next:0}%\nSpeed: {currentSpeed:0.#} -> {nextSpeed:0.#}";
                }
                case UpgradeEffectType.TowerAimAssistPercent:
                    return $"Projectile aim assist: {current:0}% -> {next:0}%";
                case UpgradeEffectType.TowerPierceFlat:
                    return $"{target} pierce: {Mathf.RoundToInt(current)} -> {Mathf.RoundToInt(next)}";
                case UpgradeEffectType.TowerDoubleShotChancePercent:
                    return $"{target} double shot chance: {current:0}% -> {next:0}%";
                case UpgradeEffectType.TowerSlowPercentFlat:
                    return $"{target} slow: {current:0}% -> {next:0}%";
                case UpgradeEffectType.TowerSlowCapacityFlat:
                    return $"{target} slow capacity: {current:0.#} -> {next:0.#} mass";
                case UpgradeEffectType.TowerRangeFlat:
                {
                    var currentRange = tower != null ? tower.range : current;
                    return $"{target} range: {currentRange:0.#} -> {currentRange + effect.value:0.#}";
                }
                case UpgradeEffectType.TowerHealthFlat:
                {
                    var currentHealth = tower != null ? tower.health : current;
                    return $"{target} health: {currentHealth:0.#} -> {currentHealth + effect.value:0.#}";
                }
                case UpgradeEffectType.TowerThornsDamageFlat:
                    return $"{target} thorns damage: {current:0.#} -> {next:0.#}";
                case UpgradeEffectType.BarracksUnitCapacityFlat:
                {
                    var currentCapacity = tower != null ? tower.barracksCapacity : Mathf.RoundToInt(current);
                    return $"{target} troop slots: {currentCapacity} -> {currentCapacity + Mathf.RoundToInt(effect.value)}";
                }
                case UpgradeEffectType.BarracksUnitDamagePercent:
                {
                    var currentDamage = tower != null ? tower.alliedUnitDamage : 0f;
                    var nextDamage = currentDamage * (1f + effect.value / Mathf.Max(1f, 100f + current));
                    return $"{target} troop damage bonus: {current:0}% -> {next:0}%\nTroop damage: {currentDamage:0.#} -> {nextDamage:0.#}";
                }
                case UpgradeEffectType.BarracksUnitHealthPercent:
                {
                    var currentHealth = tower != null ? tower.alliedUnitHealth : 0f;
                    var nextHealth = currentHealth * (1f + effect.value / Mathf.Max(1f, 100f + current));
                    return $"{target} troop health bonus: {current:0}% -> {next:0}%\nTroop health: {currentHealth:0.#} -> {nextHealth:0.#}";
                }
                case UpgradeEffectType.BarracksRespawnCooldownPercent:
                {
                    var currentRespawn = tower != null ? tower.barracksRespawnSeconds : 0f;
                    var nextRespawn = currentRespawn * Mathf.Max(0.1f, (100f - next) / Mathf.Max(1f, 100f - current));
                    return $"{target} respawn reduction: {current:0}% -> {next:0}%\nRespawn: {currentRespawn:0.#}s -> {nextRespawn:0.#}s";
                }
                case UpgradeEffectType.EnableTowerFire:
                    return $"Unlock {target} fire";
                case UpgradeEffectType.TowerFireDamagePerTickFlat:
                    return $"{target} burn damage/tick: {current:0.#} -> {next:0.#}";
                case UpgradeEffectType.TowerFireTicksPerSecondFlat:
                    return $"{target} burn ticks/sec: {current:0.#} -> {next:0.#}";
                case UpgradeEffectType.TowerFireMaxStacksFlat:
                    return $"{target} burn stacks: {Mathf.RoundToInt(current)} -> {Mathf.RoundToInt(next)}";
                case UpgradeEffectType.TowerFireDurationFlat:
                    return $"{target} burn duration: {current:0.#}s -> {next:0.#}s";
                case UpgradeEffectType.ActiveWeaponDamagePercent:
                {
                    var baseDamage = session.BaseActiveWeaponDamage;
                    return $"Active weapon bonus damage: {current:0}% -> {next:0}%\nDamage/hit: {baseDamage * (1f + current / 100f):0.#} -> {baseDamage * (1f + next / 100f):0.#}";
                }
                case UpgradeEffectType.ActiveWeaponCooldownPercent:
                    return $"Active weapon cooldown reduction: {current:0}% -> {next:0}%\nCooldown: {session.BaseActiveWeaponCooldown * Mathf.Max(0.1f, 1f - current / 100f):0.#}s -> {session.BaseActiveWeaponCooldown * Mathf.Max(0.1f, 1f - next / 100f):0.#}s";
                case UpgradeEffectType.ActiveWeaponRadiusFlat:
                    return $"Active weapon radius: {session.BaseActiveWeaponRadius + current:0.#} -> {session.BaseActiveWeaponRadius + next:0.#}";
                case UpgradeEffectType.ActiveWeaponPierceFlat:
                    return $"Active weapon targets: {session.BaseActiveWeaponMaxTargets + Mathf.RoundToInt(current)} -> {session.BaseActiveWeaponMaxTargets + Mathf.RoundToInt(next)}";
                case UpgradeEffectType.ActiveWeaponAutoFireUnlock:
                    return "Unlock active weapon auto-fire toggle";
                case UpgradeEffectType.BaseLivesFlat:
                    return $"Base lives: {session.Level.startingLives + Mathf.RoundToInt(current)} -> {session.Level.startingLives + Mathf.RoundToInt(next)}";
                case UpgradeEffectType.LevelEndKillEssenceFlat:
                    return $"Bonus after each level: {Mathf.RoundToInt(current)} -> {Mathf.RoundToInt(next)} {FormatCurrencySymbol(CurrencyType.KillEssence)}";
                case UpgradeEffectType.UnlockEra:
                    return $"Unlock {effect.targetId} era";
                default:
                    return FormatEffect(effect);
            }
        }

        private static string FormatEffects(UpgradeEffect[] effects)
        {
            if (effects == null || effects.Length == 0)
            {
                return "Unlock or milestone";
            }

            if (TryFormatGroupedBarracksEffect(effects, out var groupedText))
            {
                return groupedText;
            }

            if (TryFormatCatapultFireUnlock(effects, out groupedText))
            {
                return groupedText;
            }

            var text = new StringBuilder();
            for (var i = 0; i < effects.Length; i++)
            {
                if (i > 0)
                {
                    text.Append(", ");
                }

                text.Append(FormatEffect(effects[i]));
            }

            return text.ToString();
        }

        private static string FormatEffect(UpgradeEffect effect)
        {
            switch (effect.type)
            {
                case UpgradeEffectType.UnlockTower:
                    return $"Unlock {FormatTargetName(effect.targetId)}";
                case UpgradeEffectType.PerTypeTowerLimitFlat:
                    return $"+{effect.value:0} {FormatTargetName(effect.targetId)} limit";
                case UpgradeEffectType.TowerDamageFlat:
                    return $"+{effect.value:0.0} {FormatTargetName(effect.targetId)} damage";
                case UpgradeEffectType.TowerDamagePercent:
                    return $"+{effect.value:0}% {FormatTargetName(effect.targetId)} damage";
                case UpgradeEffectType.TowerFireRateFlat:
                    return $"+{effect.value:0.0} {FormatTargetName(effect.targetId)} shots/sec";
                case UpgradeEffectType.TowerFireRatePercent:
                    return string.IsNullOrWhiteSpace(effect.targetId)
                        ? $"+{effect.value:0}% tower fire rate"
                        : $"+{effect.value:0}% {FormatTargetName(effect.targetId)} fire rate";
                case UpgradeEffectType.TowerProjectileSpeedPercent:
                    return $"+{effect.value:0}% {FormatTargetName(effect.targetId)} projectile speed";
                case UpgradeEffectType.TowerAimAssistPercent:
                    return $"+{effect.value:0}% projectile aim assist";
                case UpgradeEffectType.TowerPierceFlat:
                    return $"+{effect.value:0} {FormatTargetName(effect.targetId)} pierce";
                case UpgradeEffectType.TowerDoubleShotChancePercent:
                    return $"+{effect.value:0}% {FormatTargetName(effect.targetId)} double shot chance";
                case UpgradeEffectType.TowerSlowPercentFlat:
                    return $"+{effect.value:0}% {FormatTargetName(effect.targetId)} slow";
                case UpgradeEffectType.TowerSlowCapacityFlat:
                    return $"+{effect.value:0} {FormatTargetName(effect.targetId)} slow capacity";
                case UpgradeEffectType.TowerRangeFlat:
                    return $"+{effect.value:0.0} {FormatTargetName(effect.targetId)} range";
                case UpgradeEffectType.TowerHealthFlat:
                    return $"+{effect.value:0} {FormatTargetName(effect.targetId)} health";
                case UpgradeEffectType.TowerThornsDamageFlat:
                    return $"+{effect.value:0.0} {FormatTargetName(effect.targetId)} thorns damage";
                case UpgradeEffectType.BarracksUnitCapacityFlat:
                    return $"+{effect.value:0} troop slot for {FormatTargetName(effect.targetId)}";
                case UpgradeEffectType.BarracksUnitDamagePercent:
                    return $"+{effect.value:0}% troop damage for {FormatTargetName(effect.targetId)}";
                case UpgradeEffectType.BarracksUnitHealthPercent:
                    return $"+{effect.value:0}% troop health for {FormatTargetName(effect.targetId)}";
                case UpgradeEffectType.BarracksRespawnCooldownPercent:
                    return $"-{effect.value:0}% respawn time for {FormatTargetName(effect.targetId)}";
                case UpgradeEffectType.EnableTowerFire:
                    return $"Enable {FormatTargetName(effect.targetId)} fire";
                case UpgradeEffectType.TowerFireDamagePerTickFlat:
                    return $"+{effect.value:0.0} {FormatTargetName(effect.targetId)} fire damage/tick";
                case UpgradeEffectType.TowerFireTicksPerSecondFlat:
                    return $"+{effect.value:0.0} {FormatTargetName(effect.targetId)} fire ticks/sec";
                case UpgradeEffectType.TowerFireMaxStacksFlat:
                    return $"+{effect.value:0} {FormatTargetName(effect.targetId)} fire stacks";
                case UpgradeEffectType.TowerFireDurationFlat:
                    return $"+{effect.value:0.0}s {FormatTargetName(effect.targetId)} fire duration";
                case UpgradeEffectType.ActiveWeaponDamagePercent:
                    return $"+{effect.value:0}% active weapon damage";
                case UpgradeEffectType.ActiveWeaponCooldownPercent:
                    return $"-{effect.value:0}% active weapon cooldown";
                case UpgradeEffectType.ActiveWeaponRadiusFlat:
                    return $"+{effect.value:0.0} active weapon radius";
                case UpgradeEffectType.ActiveWeaponPierceFlat:
                    return $"+{effect.value:0} active weapon targets";
                case UpgradeEffectType.ActiveWeaponAutoFireUnlock:
                    return "Unlock active weapon auto-fire";
                case UpgradeEffectType.BaseLivesFlat:
                    return $"+{effect.value:0} base lives";
                case UpgradeEffectType.LevelEndKillEssenceFlat:
                    return $"+{effect.value:0} essence after each level";
                case UpgradeEffectType.UnlockEra:
                    return $"Unlock {effect.targetId} era";
                default:
                    return effect.type.ToString();
            }
        }

        private static bool TryFormatGroupedBarracksEffect(UpgradeEffect[] effects, out string text)
        {
            text = null;
            if (effects.Length < 2)
            {
                return false;
            }

            var type = effects[0].type;
            var value = effects[0].value;
            if (!IsBarracksUnitEffect(type))
            {
                return false;
            }

            for (var i = 0; i < effects.Length; i++)
            {
                if (effects[i].type != type || !Mathf.Approximately(effects[i].value, value) || !IsBarracksTarget(effects[i].targetId))
                {
                    return false;
                }
            }

            switch (type)
            {
                case UpgradeEffectType.BarracksUnitCapacityFlat:
                    text = $"+{value:0} troop slot for every barracks";
                    return true;
                case UpgradeEffectType.BarracksUnitDamagePercent:
                    text = $"+{value:0}% damage for all barracks troops";
                    return true;
                case UpgradeEffectType.BarracksUnitHealthPercent:
                    text = $"+{value:0}% health for all barracks troops";
                    return true;
                case UpgradeEffectType.BarracksRespawnCooldownPercent:
                    text = $"-{value:0}% respawn time for every barracks";
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryFormatCatapultFireUnlock(UpgradeEffect[] effects, out string text)
        {
            text = null;
            if (effects == null || effects.Length == 0)
            {
                return false;
            }

            var enablesCatapultFire = false;
            for (var i = 0; i < effects.Length; i++)
            {
                if (effects[i].type == UpgradeEffectType.EnableTowerFire && effects[i].targetId == "catapult")
                {
                    enablesCatapultFire = true;
                    break;
                }
            }

            if (!enablesCatapultFire)
            {
                return false;
            }

            text = "Catapult boulders ignite enemies on impact";
            return true;
        }

        private static bool IsBarracksUnitEffect(UpgradeEffectType type)
        {
            return type == UpgradeEffectType.BarracksUnitCapacityFlat
                || type == UpgradeEffectType.BarracksUnitDamagePercent
                || type == UpgradeEffectType.BarracksUnitHealthPercent
                || type == UpgradeEffectType.BarracksRespawnCooldownPercent;
        }

        private sealed class SkillTreeViewportInput : MonoBehaviour, IDragHandler, IScrollHandler
        {
            private System.Action<Vector2> onDragged;
            private System.Action<float> onScrolled;

            public void Initialize(System.Action<Vector2> dragged, System.Action<float> scrolled)
            {
                onDragged = dragged;
                onScrolled = scrolled;
            }

            public void OnDrag(PointerEventData eventData)
            {
                onDragged?.Invoke(eventData.delta);
            }

            public void OnScroll(PointerEventData eventData)
            {
                onScrolled?.Invoke(eventData.scrollDelta.y);
            }
        }

    }
}
