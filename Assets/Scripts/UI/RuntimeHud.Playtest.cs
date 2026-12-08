using System;
using System.Collections.Generic;
using TowerDefense.Save;
using UnityEngine;
using UnityEngine.UI;

namespace TowerDefense.UI
{
    // The playtest panel (user, 2026-11-26): how many tries each level and challenge took in this
    // playthrough, and the points to go back to with everything bought before them kept.
    public sealed partial class RuntimeHud
    {
        private static readonly Color PtBackground = new Color32(17, 19, 24, 246);
        private static readonly Color PtCard = new Color32(29, 33, 41, 255);
        private static readonly Color PtCardCurrent = new Color32(38, 43, 54, 255);
        private static readonly Color PtTrack = new Color32(46, 51, 62, 255);
        private static readonly Color PtAccent = new Color32(232, 188, 70, 255);
        private static readonly Color PtWin = new Color32(112, 204, 92, 255);
        private static readonly Color PtOpen = new Color32(232, 140, 46, 255);
        private static readonly Color PtChallenge = new Color32(160, 92, 216, 255);
        private static readonly Color PtText = new Color32(236, 238, 242, 255);
        private static readonly Color PtDim = new Color32(150, 156, 168, 255);
        private static readonly Color PtButtonFill = new Color32(58, 64, 78, 255);
        private static readonly Color PtDanger = new Color32(196, 70, 62, 255);

        private const float PtWidth = 940f;
        private const float PtHeight = 640f;
        private const float PtConfirmSeconds = 4f;

        private GameObject playtestPanel;
        private RectTransform playtestDynamic;
        private Button playtestToggleButton;
        private bool playtestPanelVisible;
        private int playtestBuiltVersion = -1;
        private string playtestBuiltStageKey;
        private bool playtestBuiltCanChange;
        private string playtestConfirmKey;
        private float playtestConfirmUntil;

        private void CreatePlaytestPanel(Transform parent)
        {
            playtestPanel = new GameObject("PlaytestPanel");
            playtestPanel.transform.SetParent(parent, false);
            var rect = playtestPanel.AddComponent<RectTransform>();
            ConfigureCenteredRect(rect, Vector2.zero, new Vector2(PtWidth, PtHeight), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            playtestPanel.AddComponent<Image>().color = PtBackground;
            var outline = playtestPanel.AddComponent<Outline>();
            outline.effectColor = new Color(PtAccent.r, PtAccent.g, PtAccent.b, 0.35f);
            outline.effectDistance = new Vector2(1f, -1f);
            input.RegisterBlockingUiRect(rect);

            var dynamic = new GameObject("PlaytestContent");
            dynamic.transform.SetParent(playtestPanel.transform, false);
            playtestDynamic = dynamic.AddComponent<RectTransform>();
            playtestDynamic.anchorMin = Vector2.zero;
            playtestDynamic.anchorMax = Vector2.one;
            playtestDynamic.offsetMin = Vector2.zero;
            playtestDynamic.offsetMax = Vector2.zero;

            playtestPanelVisible = false;
            playtestPanel.SetActive(false);
        }

        private void TogglePlaytestPanel()
        {
            SetPlaytestPanelVisible(!playtestPanelVisible);
        }

        private void SetPlaytestPanelVisible(bool visible)
        {
            playtestPanelVisible = visible;
            playtestConfirmKey = null;
            if (playtestPanel == null)
            {
                return;
            }

            playtestPanel.SetActive(visible);
            if (visible)
            {
                if (codexPanelVisible)
                {
                    codexPanelVisible = false;
                    if (codexPanel != null)
                    {
                        codexPanel.SetActive(false);
                    }
                }
                RebuildPlaytestPanel();
            }

            UpdateModalBackdrop();

            if (playtestToggleButton != null)
            {
                HighlightSpeedButton(playtestToggleButton, visible);
            }
        }

        private void UpdatePlaytestPanel()
        {
            if (!playtestPanelVisible || playtestPanel == null)
            {
                return;
            }

            if (playtestConfirmKey != null && Time.unscaledTime > playtestConfirmUntil)
            {
                playtestConfirmKey = null;
                RebuildPlaytestPanel();
                return;
            }

            FitPlaytestPanel();
            if (playtestBuiltVersion != session.PlaytestVersion ||
                playtestBuiltStageKey != session.PlaytestCurrentStageKey ||
                playtestBuiltCanChange != session.CanChangePlaytest)
            {
                RebuildPlaytestPanel();
            }
        }

        // The HUD's canvas is about 800 x 450 units on a wide screen: the panel is shrunk to fit it.
        private void FitPlaytestPanel()
        {
            var canvasSize = ((RectTransform)transform).rect.size;
            var scale = Mathf.Min(1f, (canvasSize.x - 24f) / PtWidth, (canvasSize.y - 24f) / PtHeight);
            playtestPanel.transform.localScale = Vector3.one * Mathf.Max(0.3f, scale);
        }

        private void RebuildPlaytestPanel()
        {
            FitPlaytestPanel();
            playtestBuiltVersion = session.PlaytestVersion;
            playtestBuiltStageKey = session.PlaytestCurrentStageKey;
            playtestBuiltCanChange = session.CanChangePlaytest;
            for (var i = playtestDynamic.childCount - 1; i >= 0; i--)
            {
                Destroy(playtestDynamic.GetChild(i).gameObject);
            }

            var log = session.Playtest;
            var root = playtestDynamic;

            // Header.
            PtLabel(root, 28f, 22f, 400f, 30f, "PLAYTEST", 24, PtText, TextAnchor.MiddleLeft, true);
            var started = log.startedUtcTicks > 0
                ? $"started {new DateTime(log.startedUtcTicks, DateTimeKind.Utc).ToLocalTime():d MMM, HH:mm}"
                : "not started yet";
            PtLabel(root, 28f, 52f, 600f, 18f, $"Playthrough #{log.playthroughNumber}  ·  {started}", 12, PtDim, TextAnchor.MiddleLeft);
            var close = PtButton(root, "PlaytestClose", PtWidth - 122f, 24f, 96f, 30f, "CLOSE  [P]", 11, PtButtonFill);
            close.onClick.AddListener(() => SetPlaytestPanelVisible(false));

            // Summary tiles.
            var won = 0;
            foreach (var stage in log.stages)
            {
                if (stage.firstWinAttempt > 0)
                {
                    won++;
                }
            }

            var tiles = new[]
            {
                ("TOTAL TRIES", log.TotalAttempts.ToString(), PtAccent),
                ("STAGES WON", $"{won} / {log.stages.Count}", PtWin),
                ("TIME IN RUNS", FormatPlaytestTime(log.TotalSeconds), PtText),
                ("RESETS KEPT", log.archived.Count.ToString(), PtDim)
            };
            const float tileGap = 12f;
            var tileWidth = (PtWidth - 56f - tileGap * 3f) / 4f;
            for (var i = 0; i < tiles.Length; i++)
            {
                var x = 28f + i * (tileWidth + tileGap);
                PtBox(root, x, 84f, tileWidth, 64f, PtCard);
                PtBox(root, x, 84f, tileWidth, 3f, tiles[i].Item3);
                PtLabel(root, x + 14f, 94f, tileWidth - 28f, 16f, tiles[i].Item1, 10, PtDim, TextAnchor.MiddleLeft, true);
                PtLabel(root, x + 14f, 112f, tileWidth - 28f, 30f, tiles[i].Item2, 22, PtText, TextAnchor.MiddleLeft, true);
            }

            // Left: the tries.
            const float listTop = 170f;
            const float leftWidth = 560f;
            PtLabel(root, 28f, listTop, leftWidth, 18f, "TRIES PER STAGE", 11, PtDim, TextAnchor.MiddleLeft, true);
            var left = PtScroll(root, "PlaytestStages", 28f, listTop + 24f, leftWidth, PtHeight - listTop - 24f - 70f);
            var y = 0f;
            if (log.stages.Count == 0)
            {
                PtLabel(left, 16f, 16f, leftWidth - 32f, 60f,
                    "No tries yet. Press NEW PLAYTHROUGH to start from nothing, or just play: every try of a level or challenge is counted here.",
                    13, PtDim, TextAnchor.UpperLeft);
                y = 80f;
            }

            var maxAttempts = 1;
            foreach (var stage in log.stages)
            {
                maxAttempts = Mathf.Max(maxAttempts, stage.attempts);
            }

            foreach (var stage in log.stages)
            {
                y += BuildPlaytestStageCard(left, stage, y, leftWidth, maxAttempts, log) + 8f;
            }

            left.sizeDelta = new Vector2(left.sizeDelta.x, Mathf.Max(y, 10f));

            // Right: the points to go back to.
            const float rightX = 28f + leftWidth + 20f;
            var rightWidth = PtWidth - rightX - 28f;
            PtLabel(root, rightX, listTop, rightWidth, 18f, "GO BACK TO", 11, PtDim, TextAnchor.MiddleLeft, true);
            var right = PtScroll(root, "PlaytestCheckpoints", rightX, listTop + 24f, rightWidth, PtHeight - listTop - 24f - 70f);
            var ry = 0f;
            if (log.checkpoints.Count == 0)
            {
                PtLabel(right, 12f, 12f, rightWidth - 24f, 80f,
                    "A point is kept before the first try of each level and challenge. Going back keeps everything bought before it.",
                    12, PtDim, TextAnchor.UpperLeft);
                ry = 90f;
            }

            for (var i = 0; i < log.checkpoints.Count; i++)
            {
                ry += BuildPlaytestCheckpointCard(right, log.checkpoints[i], ry, rightWidth) + 8f;
            }

            right.sizeDelta = new Vector2(right.sizeDelta.x, Mathf.Max(ry, 10f));

            // Footer.
            var footerY = PtHeight - 52f;
            PtBox(root, 28f, footerY - 12f, PtWidth - 56f, 1f, PtTrack);
            var canChange = session.CanChangePlaytest;
            var confirmingNew = playtestConfirmKey == "#new";
            var newButton = PtButton(root, "PlaytestNew", 28f, footerY, 210f, 32f,
                confirmingNew ? "CLICK AGAIN: ALL IS RESET" : "NEW PLAYTHROUGH", 11, confirmingNew ? PtDanger : PtButtonFill);
            newButton.interactable = canChange;
            newButton.onClick.AddListener(() => ConfirmPlaytest("#new", () => session.StartNewPlaythrough()));

            if (log.hasUndo)
            {
                var undoButton = PtButton(root, "PlaytestUndo", 250f, footerY, 170f, 32f, "UNDO LAST RESET", 11, PtButtonFill);
                undoButton.interactable = canChange;
                undoButton.onClick.AddListener(() =>
                {
                    playtestConfirmKey = null;
                    session.UndoPlaytestReset();
                });
            }

            var note = canChange
                ? "Bot runs and test runs are not counted. A reset keeps the old numbers as \"last time\"."
                : "Finish or leave the run to go back or reset.";
            PtLabel(root, 436f, footerY, PtWidth - 464f, 32f, note, 11, canChange ? PtDim : PtOpen, TextAnchor.MiddleRight);
        }

        private float BuildPlaytestStageCard(RectTransform parent, PlaytestStage stage, float y, float width, int maxAttempts, PlaytestLog log)
        {
            const float height = 78f;
            var current = stage.key == session.PlaytestCurrentStageKey;
            var won = stage.firstWinAttempt > 0;
            var stripe = won ? PtWin : stage.isChallenge ? PtChallenge : PtOpen;
            PtBox(parent, 0f, y, width, height, current ? PtCardCurrent : PtCard);
            PtBox(parent, 0f, y, 4f, height, stripe);
            if (current)
            {
                PtLabel(parent, width - 196f, y + 8f, 80f, 14f, "PLAYING", 9, PtAccent, TextAnchor.MiddleRight, true);
            }

            PtLabel(parent, 18f, y + 8f, width - 220f, 20f, stage.label, 14, PtText, TextAnchor.MiddleLeft, true);
            var status = won
                ? $"Won on try {stage.firstWinAttempt}" + (stage.wins > 1 ? $"  ·  {stage.wins} wins" : string.Empty)
                : current && session.IsRunning ? "Playing now..." : "Not won yet";
            PtLabel(parent, 18f, y + 30f, width - 220f, 16f, status, 12, won ? PtWin : PtOpen, TextAnchor.MiddleLeft, true);

            var details = new List<string>();
            if (stage.enemies > 0)
            {
                details.Add($"best {stage.bestKills}/{stage.enemies} kills");
            }

            if (stage.playSeconds > 0f)
            {
                details.Add(FormatPlaytestTime(stage.playSeconds));
            }

            var previous = log.FindPreviousStage(stage.key, stage);
            if (previous != null)
            {
                details.Add(previous.firstWinAttempt > 0
                    ? $"last time: won on try {previous.firstWinAttempt}"
                    : $"last time: {previous.attempts} tries, not won");
            }

            PtLabel(parent, 18f, y + 48f, width - 220f, 16f, string.Join("  ·  ", details), 11, PtDim, TextAnchor.MiddleLeft);

            // The tries, big, with a bar against the stage that took the most.
            PtLabel(parent, width - 110f, y + 10f, 92f, 36f, stage.attempts.ToString(), 30, PtText, TextAnchor.MiddleRight, true);
            PtLabel(parent, width - 110f, y + 44f, 92f, 14f, stage.attempts == 1 ? "TRY" : "TRIES", 9, PtDim, TextAnchor.MiddleRight, true);
            const float barWidth = 120f;
            var barX = width - 260f;
            PtBox(parent, barX, y + height - 14f, barWidth, 4f, PtTrack);
            PtBox(parent, barX, y + height - 14f, Mathf.Max(4f, barWidth * stage.attempts / Mathf.Max(1, maxAttempts)), 4f, stripe);
            if (stage.enemies > 0)
            {
                // Best run as a thin line under the text: how close it came.
                var fraction = Mathf.Clamp01(stage.bestKills / (float)stage.enemies);
                PtBox(parent, 18f, y + height - 8f, width - 300f, 2f, PtTrack);
                PtBox(parent, 18f, y + height - 8f, Mathf.Max(2f, (width - 300f) * fraction), 2f, won ? PtWin : PtOpen);
            }

            return height;
        }

        private float BuildPlaytestCheckpointCard(RectTransform parent, PlaytestCheckpoint checkpoint, float y, float width)
        {
            const float height = 84f;
            PtBox(parent, 0f, y, width, height, PtCard);
            PtBox(parent, 0f, y, 4f, height, checkpoint.isChallenge ? PtChallenge : PtAccent);
            PtLabel(parent, 16f, y + 8f, width - 28f, 16f, "BEFORE", 9, PtDim, TextAnchor.MiddleLeft, true);
            PtLabel(parent, 16f, y + 22f, width - 28f, 18f, checkpoint.label, 13, PtText, TextAnchor.MiddleLeft, true);
            PtLabel(parent, 16f, y + 42f, width - 120f, 34f, checkpoint.summary, 10, PtDim, TextAnchor.UpperLeft);
            var confirming = playtestConfirmKey == checkpoint.key;
            var button = PtButton(parent, $"PlaytestBack_{checkpoint.key}", width - 104f, y + height - 38f, 92f, 28f,
                confirming ? "CONFIRM?" : "GO BACK", 10, confirming ? PtDanger : PtButtonFill);
            button.interactable = session.CanChangePlaytest;
            var key = checkpoint.key;
            button.onClick.AddListener(() => ConfirmPlaytest(key, () => session.RestorePlaytestCheckpoint(key)));
            return height;
        }

        // A reset needs two clicks: the first turns the button red for a few seconds.
        private void ConfirmPlaytest(string key, Func<bool> action)
        {
            if (playtestConfirmKey == key && Time.unscaledTime <= playtestConfirmUntil)
            {
                playtestConfirmKey = null;
                action();
                RebuildPlaytestPanel();
                return;
            }

            playtestConfirmKey = key;
            playtestConfirmUntil = Time.unscaledTime + PtConfirmSeconds;
            RebuildPlaytestPanel();
        }

        private static string FormatPlaytestTime(float seconds)
        {
            var total = Mathf.Max(0, Mathf.RoundToInt(seconds));
            if (total >= 3600)
            {
                return $"{total / 3600}h {total % 3600 / 60:00}m";
            }

            return total >= 60 ? $"{total / 60}m {total % 60:00}s" : $"{total}s";
        }

        // Small layout helpers: everything is placed from the parent's top-left corner, y down.
        private static RectTransform PtPlace(GameObject go, Transform parent, float x, float y, float width, float height)
        {
            go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        private static Image PtBox(Transform parent, float x, float y, float width, float height, Color color)
        {
            var go = new GameObject("Box", typeof(RectTransform));
            PtPlace(go, parent, x, y, width, height);
            var image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static Text PtLabel(Transform parent, float x, float y, float width, float height, string value, int size, Color color, TextAnchor anchor, bool bold = false)
        {
            var text = CreateText("Label", parent, Vector2.zero, anchor, size);
            PtPlace(text.gameObject, parent, x, y, width, height);
            text.text = value;
            text.color = color;
            text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            return text;
        }

        private static Button PtButton(Transform parent, string name, float x, float y, float width, float height, string label, int size, Color color)
        {
            var button = CreateButton(name, parent, label, Vector2.zero, new Vector2(width, height), size);
            PtPlace(button.gameObject, parent, x, y, width, height);
            var colors = button.colors;
            colors.normalColor = color;
            colors.highlightedColor = Color.Lerp(color, Color.white, 0.18f);
            colors.pressedColor = Color.Lerp(color, Color.black, 0.25f);
            colors.selectedColor = color;
            button.colors = colors;
            ((Image)button.targetGraphic).color = Color.white;
            var text = button.GetComponentInChildren<Text>();
            if (text != null)
            {
                text.fontStyle = FontStyle.Bold;
                text.color = PtText;
            }

            return button;
        }

        // A vertical scroll list; returns its content, whose height the caller sets.
        private static RectTransform PtScroll(Transform parent, string name, float x, float y, float width, float height)
        {
            var viewport = new GameObject(name, typeof(RectTransform));
            var viewportRect = PtPlace(viewport, parent, x, y, width, height);
            viewport.AddComponent<RectMask2D>();
            var hit = viewport.AddComponent<Image>();
            hit.color = new Color(0f, 0f, 0f, 0f);

            var content = new GameObject("Content", typeof(RectTransform));
            var contentRect = PtPlace(content, viewport.transform, 0f, 0f, width, height);

            var scroll = viewport.AddComponent<ScrollRect>();
            scroll.viewport = viewportRect;
            scroll.content = contentRect;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            return contentRect;
        }
    }
}
