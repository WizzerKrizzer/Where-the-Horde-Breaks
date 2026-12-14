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
        private GameSession session;
        private PlayerInputRouter input;
        private TowerManager towers;
        private EnemyManager enemies;
        private ActiveWeaponController activeWeapon;
        private Text statusText;
        private Text fpsText;
        private Text perfText;
        private GameObject performancePanel;
        private Button performanceToggleButton;
        private bool performancePanelVisible;
        private readonly FrameTiming[] frameTimings = new FrameTiming[1];
        private float smoothedCpuFrameMs;
        private float smoothedGpuFrameMs;
        private float latestFps;
        private System.Diagnostics.Process currentProcess;
        private TimeSpan previousProcessCpuTime;
        private double previousProcessSampleTime;
        private float processCpuPercent;
        private float nextFpsRefreshTime;
        private float nextPerfRefreshTime;
        private float fpsAccumulatedTime;
        private int fpsAccumulatedFrames;
        private Text towerText;
        private GameObject activeWeaponSlot;
        private Image activeWeaponIcon;
        private Image activeWeaponCooldownFill;
        private Text activeWeaponCooldownText;
        private Text activeWeaponLabel;
        // Beside the pointer while the rock is being aimed, so the player knows to pick a direction.
        private Text rockAimHint;
        private GameObject selectedTowerPanel;
        private Text selectedTowerTitle;
        private Text selectedTowerBody;
        private readonly Button[] selectedTowerTargetButtons = new Button[5];
        private Button startBattleButton;
        private readonly List<Button> challengeButtons = new();
        private Text challengeStatusText;
        private float selectedTestSpeed = 1f;
        private readonly Button[] devLoadSlotButtons = new Button[4];
        private GameObject resultPanel;
        private Button resultRetryButton;
        private Button resultContinueButton;
        private Text resultTitle;
        private Text resultBody;
        private GameObject pausePanel;
        private bool pausePanelVisible;
        private float timeScaleBeforePause = 1f;
        // Node frames by state (user, 2026-11-08): the frame's colour tells what can be done.
        private static readonly Color NodeFrameLocked = new Color32(78, 78, 84, 255);
        private static readonly Color NodeFrameAffordable = new Color32(112, 204, 92, 255);
        private static readonly Color NodeFrameStarted = new Color32(196, 196, 186, 255);
        private static readonly Color NodeFrameMaxed = new Color32(232, 188, 70, 255);
        private static readonly Color NodeFill = new Color32(30, 30, 34, 255);
        private static readonly Color NodeFillMaxed = new Color32(48, 42, 28, 255);
        // The tree's look (user, 2026-11-12, after the tree of a game they like): every node is the
        // same small coloured tile, its colour tells its kind, its picture is a dark silhouette, and
        // the links are thick and take the colours of the tiles they join.
        private static readonly Color TileStat = new Color32(66, 146, 214, 255);
        private static readonly Color TileSpecial = new Color32(160, 92, 216, 255);
        private static readonly Color TileUnlock = new Color32(232, 140, 46, 255);
        private const float TileSize = 64f;
        private const float RootTileSize = 72f;
        private const float LinkWidth = 6f;
        private static readonly Dictionary<long, Texture2D> LinkGradients = new();
        private Button statsToggleButton;
        private Button debugSpawnToggleButton;
        private GameObject debugSpawnPanel;
        private bool debugSpawnPanelVisible;
        private GameObject statsPanel;
        private readonly Dictionary<TowerDefinition, Text> statsRows = new();
        private readonly Dictionary<TowerDefinition, Button> statsRowButtons = new();
        private Text statsEmptyTowerText;
        private Button activeWeaponStatsButton;
        private bool statsPanelVisible;
        private GameObject modalBackdrop;

        public static RuntimeHud Create(GameSession gameSession, PlayerInputRouter inputRouter, TowerManager towerManager, EnemyManager enemyManager, ActiveWeaponController activeWeaponController)
        {
            var canvasObject = new GameObject("RuntimeHud");
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasObject.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            canvasObject.AddComponent<GraphicRaycaster>();
            EnsureEventSystem();

            var hud = canvasObject.AddComponent<RuntimeHud>();
            hud.session = gameSession;
            hud.input = inputRouter;
            hud.towers = towerManager;
            hud.enemies = enemyManager;
            hud.activeWeapon = activeWeaponController;
            hud.Build(canvasObject.transform);
            return hud;
        }

        private void Build(Transform parent)
        {
            CreateStatusCard(parent);
            fpsText = CreateText("FpsCounter", parent, new Vector2(12f, -62f), TextAnchor.UpperLeft, 9);
            fpsText.GetComponent<RectTransform>().sizeDelta = new Vector2(120f, 14f);
            fpsText.text = "FPS: --";
            CreatePerformancePanel(parent);
            CreateTowerCard(parent);
            CreateActiveWeaponSlot(parent);
            CreateSelectedTowerPanel(parent);
            CreateStartBattleButton(parent);
            CreateChallengeCard(parent);
            CreateResultPanel(parent);
            CreateDevAutoPurchasePanel(parent);
            CreateDevBestBotReportPanel(parent);
            CreatePausePanel(parent);
            CreateUpgradePanel(parent);
            CreateStatsPanel(parent);
            CreateDebugSpawnPanel(parent);
            CreateModalBackdrop(parent);
            CreateCodexPanel(parent);
            CreateDevPanel(parent);
            CreateBotControlPanel(parent);
            CreatePlaytestPanel(parent);
            CreateTopRightToggles(parent);
            currentProcess = System.Diagnostics.Process.GetCurrentProcess();
            previousProcessCpuTime = currentProcess.TotalProcessorTime;
            previousProcessSampleTime = Time.realtimeSinceStartupAsDouble;
        }

        private void Update()
        {
            if (session == null || statusText == null)
            {
                return;
            }

            HandleHudShortcuts();
            UpdateUpgradeHoverDelay();
            FrameTimingManager.CaptureFrameTimings();

            UpdateStatusCard();
            UpdateFpsCounter();
            UpdatePerformanceCounter();
            UpdateTowerCard();
            UpdateSelectedTowerPanel();
            UpdateActiveWeaponSlot();
            UpdateDevSpeedButtons();
            UpdateBotControlPanel();
            UpdateResultPanel();
            UpdateDevAutoPurchasePanel();
            UpdateDevBestBotReportPanel();
            UpdateStartBattleButton();
            UpdateChallengeCard();
            UpdateUpgradeShortcutButton();
            UpdateUpgradePanel();
            UpdateStatsPanel();
            UpdateCodexPanel();
            UpdatePlaytestPanel();
            ApplyCleanScreen();
        }

        private void UpdateFpsCounter()
        {
            if (fpsText == null)
            {
                return;
            }

            var delta = Time.unscaledDeltaTime;
            if (delta > 0.25f)
            {
                // Scene and GPU initialization can produce one long frame. Do not let
                // that stale sample keep the FPS display red after gameplay is smooth.
                fpsAccumulatedTime = 0f;
                fpsAccumulatedFrames = 0;
                nextFpsRefreshTime = Time.realtimeSinceStartup + 0.5f;
                return;
            }

            fpsAccumulatedTime += delta;
            fpsAccumulatedFrames++;
            if (Time.realtimeSinceStartup < nextFpsRefreshTime)
            {
                return;
            }

            var fps = fpsAccumulatedTime > 0.0001f ? fpsAccumulatedFrames / fpsAccumulatedTime : 0f;
            latestFps = fps;
            fpsText.text = $"FPS: {fps:0}";
            fpsText.color = fps >= 55f
                ? PlaceholderPalette.Grey(.82f, 0.95f)
                : fps >= 30f
                    ? PlaceholderPalette.Grey(.838f, 0.95f)
                    : PlaceholderPalette.Grey(.539f, 0.95f);
            nextFpsRefreshTime = Time.realtimeSinceStartup + 1f;
            fpsAccumulatedTime = 0f;
            fpsAccumulatedFrames = 0;
        }

        private void UpdatePerformanceCounter()
        {
            if (perfText == null || enemies == null)
            {
                return;
            }

            if (Time.realtimeSinceStartup < nextPerfRefreshTime)
            {
                return;
            }

            var perf = enemies.HordePerformance;
            var timingCount = FrameTimingManager.GetLatestTimings((uint)frameTimings.Length, frameTimings);
            if (timingCount > 0)
            {
                var timing = frameTimings[0];
                if (timing.cpuFrameTime > 0d)
                {
                    smoothedCpuFrameMs = Mathf.Lerp(smoothedCpuFrameMs, (float)timing.cpuFrameTime, 0.35f);
                }

                if (timing.gpuFrameTime > 0d)
                {
                    smoothedGpuFrameMs = Mathf.Lerp(smoothedGpuFrameMs, (float)timing.gpuFrameTime, 0.35f);
                }
            }

            UpdateProcessCpuUsage();
            var frameBudgetMs = Application.targetFrameRate > 0 ? 1000f / Application.targetFrameRate : 1000f / 60f;
            var cpuFrameLoad = smoothedCpuFrameMs > 0f ? smoothedCpuFrameMs / frameBudgetMs * 100f : 0f;
            var gpuFrameLoad = smoothedGpuFrameMs > 0f ? smoothedGpuFrameMs / frameBudgetMs * 100f : 0f;
            var backend = string.IsNullOrEmpty(perf.ShaderName)
                ? "Waiting for horde"
                : perf.ShaderName.Contains("GPU Compute") ? "GPU COMPUTE" : "CPU FALLBACK";
            var bottleneck = smoothedGpuFrameMs <= 0f
                ? "GPU timing unavailable"
                : smoothedCpuFrameMs > smoothedGpuFrameMs * 1.15f
                    ? "CPU limited"
                    : smoothedGpuFrameMs > smoothedCpuFrameMs * 1.15f ? "GPU limited" : "Balanced";
            var gpuTiming = smoothedGpuFrameMs > 0f
                ? $"{smoothedGpuFrameMs:0.00} ms   {gpuFrameLoad:0}% budget"
                : "not reported by graphics API";
            var overflowWarning = perf.OverflowCells > 0 || perf.DroppedAgents > 0
                ? "<color=#ff9a62>WARNING: GRID OVERFLOW — EMERGENCY PRESSURE ACTIVE</color>\n"
                : string.Empty;
            perfText.text =
                $"PERF  {latestFps:0} FPS   {backend}   {bottleneck}\n" +
                $"CPU  {smoothedCpuFrameMs:0.00} ms  {cpuFrameLoad:0}%   process {processCpuPercent:0.0}%\n" +
                $"GPU  {gpuTiming}\n" +
                $"HORDE  {enemies.ActiveEnemyCount} active   {perf.VisibleDrawn} in camera (unique)\n" +
                $"GRID  {perf.MaxCellOccupancy}/96 max   {perf.OverflowCells} overflow   {perf.DroppedAgents} dropped   {perf.GridCapacityFailures} failures\n" +
                $"PHYSICAL  {perf.ShallowContactPairs} shallow   {perf.DeepOverlapPairs}/{perf.PersistentDeepContactBodies} deep   {perf.DeepContactDurationSeconds:0.00}s persistent\n" +
                $"OVERLAP  {perf.OverlapPairs} pairs >0.5%   {perf.MaximumOverlapFraction * 100f:0.0}% deepest\n" +
                $"FLOW  {perf.OrdinaryBackwardSteps} reverse steps   {perf.MaximumOrdinaryBacktrack:0.000} max backtrack   " +
                $"{perf.NormalizedNeighborSpacing:0.00} spacing   {perf.ActiveContactPairs} contacts\n" +
                overflowWarning +
                $"CPU SUBMIT  sim {perf.SimMs:0.00}   move {perf.MovementMs:0.00}   draw {perf.DrawMs:0.00} ms\n" +
                $"{SystemInfo.graphicsDeviceName}";
            nextPerfRefreshTime = Time.realtimeSinceStartup + 0.5f;
        }

        private void UpdateProcessCpuUsage()
        {
            if (currentProcess == null)
            {
                return;
            }

            currentProcess.Refresh();
            var now = Time.realtimeSinceStartupAsDouble;
            var elapsed = now - previousProcessSampleTime;
            if (elapsed <= 0.05d)
            {
                return;
            }

            var cpuTime = currentProcess.TotalProcessorTime;
            var cpuSeconds = (cpuTime - previousProcessCpuTime).TotalSeconds;
            processCpuPercent = Mathf.Clamp((float)(cpuSeconds / elapsed / Mathf.Max(1, Environment.ProcessorCount) * 100d), 0f, 100f);
            previousProcessCpuTime = cpuTime;
            previousProcessSampleTime = now;
        }

        private void CreatePerformancePanel(Transform parent)
        {
            performancePanel = CreatePanel("PerformancePanel", parent, new Vector2(-8f, -36f), new Vector2(390f, 142f), new Vector2(1f, 1f), new Vector2(1f, 1f));
            if (performancePanel.TryGetComponent<Image>(out var image))
            {
                image.color = new Color(HudPanel.r, HudPanel.g, HudPanel.b, 0.82f);
                image.raycastTarget = false;
            }

            perfText = CreateText("HordePerformance", performancePanel.transform, Vector2.zero, TextAnchor.UpperLeft, 9);
            ConfigureCenteredRect(perfText.GetComponent<RectTransform>(), new Vector2(10f, -8f), new Vector2(370f, 128f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            perfText.text = "PERFORMANCE MONITOR\nCollecting frame timings...";
            perfText.color = PlaceholderPalette.Grey(.905f, 0.9f);
            perfText.lineSpacing = 0.9f;
            performancePanel.SetActive(performancePanelVisible);
        }

        private void HandleHudShortcuts()
        {
            if (TowerDefense.Input.PlayerInputRouter.TypingInField)
            {
                return;
            }

            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape) && CloseCurrentOverlay())
            {
                return;
            }

            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape) && session.IsRunning)
            {
                SetPausePanelVisible(true);
                return;
            }

            if (UnityEngine.Input.GetKeyDown(KeyCode.F3))
            {
                TogglePerformancePanel();
            }

            if (UnityEngine.Input.GetKeyDown(KeyCode.F11))
            {
                ToggleCleanScreen();
            }

            if (UnityEngine.Input.GetKeyDown(KeyCode.P) && !IsUpgradePanelOpen())
            {
                TogglePlaytestPanel();
            }

            if (IsUpgradePanelOpen())
            {
                return;
            }

            if (UnityEngine.Input.GetKeyDown(KeyCode.Tab))
            {
                ToggleStatsPanel();
            }

            if (UnityEngine.Input.GetKeyDown(KeyCode.U))
            {
                ShowUpgradePanel();
            }

            if (UnityEngine.Input.GetKeyDown(KeyCode.G))
            {
                ToggleCodexPanel();
            }

            if (UnityEngine.Input.GetKeyDown(KeyCode.N))
            {
                ToggleDebugSpawnPanel();
            }

            if (UnityEngine.Input.GetKeyDown(KeyCode.BackQuote))
            {
                ToggleDevPanel();
            }

            if (UnityEngine.Input.GetKeyDown(KeyCode.B))
            {
                ToggleBotControlPanel();
            }
        }

        private bool CloseCurrentOverlay()
        {
            if (devLevelMapsDropdownVisible)
            {
                SetDevLevelMapsDropdownVisible(false);
                return true;
            }

            if (pausePanelVisible)
            {
                SetPausePanelVisible(false);
                return true;
            }

            if (botControlPanelVisible)
            {
                botControlPanelVisible = false;
                if (botControlPanel != null)
                {
                    botControlPanel.SetActive(false);
                }
                return true;
            }

            if (playtestPanelVisible)
            {
                SetPlaytestPanelVisible(false);
                return true;
            }

            if (IsUpgradePanelOpen())
            {
                SetUpgradePanelVisible(false);
                return true;
            }

            if (debugSpawnPanelVisible)
            {
                debugSpawnPanelVisible = false;
                if (debugSpawnPanel != null)
                {
                    debugSpawnPanel.SetActive(false);
                }
                return true;
            }

            if (statsPanelVisible)
            {
                statsPanelVisible = false;
                if (statsPanel != null)
                {
                    statsPanel.SetActive(false);
                }
                return true;
            }

            if (codexPanelVisible)
            {
                codexPanelVisible = false;
                if (codexPanel != null)
                {
                    codexPanel.SetActive(false);
                }
                UpdateModalBackdrop();
                return true;
            }

            if (devPanelVisible)
            {
                devPanelVisible = false;
                if (devPanel != null)
                {
                    devPanel.SetActive(false);
                }
                return true;
            }

            return false;
        }

        // The end of a run: a card in the middle, its top line green or red, the buttons inside it.
        private Image resultStripe;

        private void CreateResultPanel(Transform parent)
        {
            resultPanel = CreatePanel("ResultPanel", parent, new Vector2(0f, 10f), new Vector2(330f, 146f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            input.RegisterBlockingUiRect(resultPanel.GetComponent<RectTransform>());
            var stripe = new GameObject("ResultStripe", typeof(RectTransform));
            PtPlace(stripe, resultPanel.transform, 0f, 0f, 330f, 4f);
            resultStripe = stripe.AddComponent<Image>();
            resultTitle = CreateText("ResultTitle", resultPanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 24);
            ConfigureCenteredRect(resultTitle.GetComponent<RectTransform>(), new Vector2(0f, -30f), new Vector2(300f, 32f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            resultTitle.fontStyle = FontStyle.Bold;
            resultBody = CreateText("ResultBody", resultPanel.transform, Vector2.zero, TextAnchor.UpperCenter, 11);
            ConfigureCenteredRect(resultBody.GetComponent<RectTransform>(), new Vector2(0f, -52f), new Vector2(300f, 70f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f));
            resultBody.color = PtDim;
            resultBody.supportRichText = true;
            resultRetryButton = CreateAnchoredButton("RetryButton", resultPanel.transform, "RETRY  [R]", new Vector2(-84f, 22f), new Vector2(96f, 26f), new Vector2(0.5f, 0f), 11);
            resultRetryButton.onClick.AddListener(() => session.ResetToPlanning());
            resultUpgradesButton = CreateAnchoredButton("OpenUpgradesButton", resultPanel.transform, "UPGRADES", new Vector2(84f, 22f), new Vector2(96f, 26f), new Vector2(0.5f, 0f), 11);
            resultUpgradesButton.onClick.AddListener(ShowUpgradePanel);
            TintButton(resultUpgradesButton, new Color32(120, 96, 34, 255));
            // CONTINUE only after a win (user, 2026-11-24).
            resultContinueButton = CreateAnchoredButton("ContinueButton", resultPanel.transform, "CONTINUE", new Vector2(104f, 22f), new Vector2(96f, 26f), new Vector2(0.5f, 0f), 11);
            resultContinueButton.onClick.AddListener(() => session.ContinueAfterWin());
            TintButton(resultContinueButton, HudGo);
            resultPanel.SetActive(false);
        }

        private void CreatePausePanel(Transform parent)
        {
            pausePanel = CreatePanel("PausePanel", parent, Vector2.zero, new Vector2(220f, 164f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            AddTopStripe(pausePanel, PtAccent);
            var title = CreateText("PauseTitle", pausePanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 20);
            ConfigureCenteredRect(title.GetComponent<RectTransform>(), new Vector2(0f, -24f), new Vector2(200f, 28f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            title.text = "PAUSED";
            title.fontStyle = FontStyle.Bold;
            var resumeButton = CreateButton("ResumeButton", pausePanel.transform, "RESUME", new Vector2(0f, -56f), new Vector2(160f, 24f), 11);
            resumeButton.onClick.AddListener(() => SetPausePanelVisible(false));
            TintButton(resumeButton, HudGo);
            // Effects (user, 2026-11-09): one setting, Full / Reduced / Minimal, for crowded fights.
            var effectsButton = CreateButton("EffectsButton", pausePanel.transform, EffectsButtonLabel(), new Vector2(0f, -86f), new Vector2(160f, 24f), 11);
            var effectsLabel = effectsButton.GetComponentInChildren<Text>();
            effectsButton.onClick.AddListener(() =>
            {
                EffectsQuality.Set(EffectsQuality.Next(EffectsQuality.Current));
                if (effectsLabel != null)
                {
                    effectsLabel.text = EffectsButtonLabel();
                }
            });
            var surrenderButton = CreateButton("SurrenderButton", pausePanel.transform, "SURRENDER", new Vector2(0f, -116f), new Vector2(160f, 24f), 11);
            surrenderButton.onClick.AddListener(SurrenderFromPause);
            TintButton(surrenderButton, new Color32(110, 42, 38, 255));
            var hint = CreateText("PauseHint", pausePanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 9);
            ConfigureCenteredRect(hint.GetComponent<RectTransform>(), new Vector2(0f, -146f), new Vector2(200f, 16f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            hint.text = "Escape resumes the battle.";
            hint.color = PtDim;
            input.RegisterBlockingUiRect(pausePanel.GetComponent<RectTransform>());
            pausePanel.SetActive(false);
        }

        private static string EffectsButtonLabel()
        {
            return $"EFFECTS: {EffectsQuality.Label(EffectsQuality.Current)}";
        }

        private static float StableTreeAngle(string first, string second)
        {
            unchecked
            {
                var hash = 17;
                var text = (first ?? string.Empty) + ":" + (second ?? string.Empty);
                for (var i = 0; i < text.Length; i++)
                {
                    hash = hash * 31 + text[i];
                }
                return Mathf.Abs(hash % 6283) * 0.001f;
            }
        }

        private void CreateVectorNodeIcon(Button button, SkillNodeDefinition node)
        {
            var iconObject = new GameObject("Icon");
            iconObject.transform.SetParent(button.transform, false);
            var iconRect = iconObject.AddComponent<RectTransform>();
            ConfigureCenteredRect(
                iconRect,
                new Vector2(0f, node.isMajorUnlock ? 5f : 4f),
                node.isMajorUnlock ? new Vector2(46f, 46f) : new Vector2(36f, 36f),
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f));
            var icon = iconObject.AddComponent<SkillTreeIconGraphic>();
            icon.Kind = ResolveSkillTreeIcon(node);
            icon.color = PlaceholderPalette.Grey(.917f, 1f);
            icon.raycastTarget = false;
        }

        // The tile's colour by what the node is: a new tower or weapon (and the start), a special,
        // or a stat bought with Kill Essence.
        private static Color NodeKindColor(SkillNodeDefinition node)
        {
            if (node == null)
            {
                return TileStat;
            }

            var currency = node.costs != null && node.costs.Length > 0 ? node.costs[0].currency : CurrencyType.KillEssence;
            if (node.startsUnlocked || currency == CurrencyType.VictorySigil)
            {
                return TileUnlock;
            }

            return currency == CurrencyType.ChallengeToken ? TileSpecial : TileStat;
        }

        private static float NodeTileSize(SkillNodeDefinition node)
        {
            return node != null && node.radialPosition.sqrMagnitude < 0.01f ? RootTileSize : TileSize;
        }

        // A two-texel strip that fades from one colour to the other (drawn with uvRect 0.25-0.75).
        private static Texture2D LinkGradient(Color from, Color to)
        {
            var key = ((long)((Color32)from).GetHashCode() << 32) ^ (uint)((Color32)to).GetHashCode();
            if (LinkGradients.TryGetValue(key, out var texture) && texture != null)
            {
                return texture;
            }

            texture = new Texture2D(2, 1, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave
            };
            texture.SetPixels(new[] { from, to });
            texture.Apply(false, true);
            LinkGradients[key] = texture;
            return texture;
        }

        private void AddNodeEvents(Button button, SkillNodeDefinition node)
        {
            var events = button.gameObject.AddComponent<EventTrigger>();
            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener(_ => HoverUpgradeNode(node));
            events.triggers.Add(enter);
            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => StopHoveringUpgradeNode(node));
            events.triggers.Add(exit);
            var click = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
            click.callback.AddListener(data =>
            {
                if (data is PointerEventData pointer && pointer.button == PointerEventData.InputButton.Right)
                {
                    RefundUpgradeNode(node);
                }
            });
            events.triggers.Add(click);

            // Buttons normally consume pointer input before it reaches the viewport.
            // Forward drag and wheel input from every node so inspecting a node never
            // locks tree navigation.
            var nodeTreeInput = button.gameObject.AddComponent<SkillTreeViewportInput>();
            nodeTreeInput.Initialize(OnUpgradeTreeDragged, OnUpgradeTreeScrolled);
        }

        private void SetPausePanelVisible(bool visible)
        {
            if (pausePanel == null)
            {
                return;
            }

            if (visible && !pausePanelVisible)
            {
                timeScaleBeforePause = Mathf.Approximately(Time.timeScale, 0f) ? 1f : Time.timeScale;
                Time.timeScale = 0f;
            }
            else if (!visible && pausePanelVisible)
            {
                Time.timeScale = timeScaleBeforePause <= 0f ? 1f : timeScaleBeforePause;
                Time.maximumDeltaTime = Mathf.Max(0.3333333f, 0.1f * Time.timeScale);
            }

            pausePanelVisible = visible;
            pausePanel.SetActive(visible);
            if (input != null)
            {
                input.GameplayInputBlocked = visible || IsUpgradePanelOpen();
            }
        }

        private void SurrenderFromPause()
        {
            var restoreScale = timeScaleBeforePause <= 0f ? 1f : timeScaleBeforePause;
            pausePanelVisible = false;
            if (pausePanel != null)
            {
                pausePanel.SetActive(false);
            }

            Time.timeScale = restoreScale;
            Time.maximumDeltaTime = Mathf.Max(0.3333333f, 0.1f * restoreScale);
            if (input != null)
            {
                input.GameplayInputBlocked = IsUpgradePanelOpen();
            }

            session.SurrenderRun();
        }

        private void SetMainHudVisible(bool visible)
        {
            SetChromeVisible(visible);
            if (statusText != null)
            {
                statusText.gameObject.SetActive(visible);
            }

            if (activeWeaponSlot != null)
            {
                activeWeaponSlot.SetActive(visible);
            }

            if (selectedTowerPanel != null)
            {
                selectedTowerPanel.SetActive(visible && towers.SelectedTower != null);
            }

            if (resultPanel != null)
            {
                resultPanel.SetActive(visible && session.Finished);
            }

            if (startBattleButton != null)
            {
                startBattleButton.gameObject.SetActive(visible && session.IsPlanning);
            }

            if (statsToggleButton != null)
            {
                statsToggleButton.gameObject.SetActive(visible);
            }

            if (debugSpawnToggleButton != null)
            {
                debugSpawnToggleButton.gameObject.SetActive(visible);
            }

            if (codexToggleButton != null)
            {
                codexToggleButton.gameObject.SetActive(visible);
            }

            if (upgradeToggleButton != null)
            {
                upgradeToggleButton.gameObject.SetActive(visible && !session.IsRunning);
            }

            if (devToggleButton != null)
            {
                devToggleButton.gameObject.SetActive(visible);
            }
        }

        private void CreateSelectedTowerPanel(Transform parent)
        {
            selectedTowerPanel = CreatePanel("SelectedTowerPanel", parent, new Vector2(186f, 8f), new Vector2(286f, 158f), new Vector2(0f, 0f), new Vector2(0f, 0f));
            AddTopStripe(selectedTowerPanel, PtAccent);

            selectedTowerTitle = CreateText("SelectedTowerTitle", selectedTowerPanel.transform, Vector2.zero, TextAnchor.MiddleLeft, 13);
            selectedTowerTitle.fontStyle = FontStyle.Bold;
            ConfigureCenteredRect(selectedTowerTitle.GetComponent<RectTransform>(), new Vector2(12f, -12f), new Vector2(260f, 22f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            selectedTowerBody = CreateText("SelectedTowerBody", selectedTowerPanel.transform, Vector2.zero, TextAnchor.UpperLeft, 11);
            ConfigureCenteredRect(selectedTowerBody.GetComponent<RectTransform>(), new Vector2(12f, -38f), new Vector2(260f, 78f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            CreateTargetingButton(0, TowerTargetingMode.First, "FIRST", new Vector2(41f, -130f));
            CreateTargetingButton(1, TowerTargetingMode.Last, "LAST", new Vector2(93f, -130f));
            CreateTargetingButton(2, TowerTargetingMode.Closest, "CLOSE", new Vector2(145f, -130f));
            CreateTargetingButton(3, TowerTargetingMode.HighestHealth, "STRONG", new Vector2(197f, -130f));
            CreateTargetingButton(4, TowerTargetingMode.Heaviest, "HEAVY", new Vector2(249f, -130f));
            selectedTowerPanel.SetActive(false);
        }

        private void CreateTargetingButton(int index, TowerTargetingMode mode, string label, Vector2 position)
        {
            var button = CreateAnchoredButton($"Targeting_{mode}", selectedTowerPanel.transform, label, position, new Vector2(48f, 22f), new Vector2(0f, 1f), 9);
            button.onClick.AddListener(() => session.SetSelectedTowerTargeting(mode));
            selectedTowerTargetButtons[index] = button;
        }

        private void UpdateSelectedTowerPanel()
        {
            if (selectedTowerPanel == null || selectedTowerTitle == null || selectedTowerBody == null || IsUpgradePanelOpen())
            {
                return;
            }

            var tower = towers.SelectedTower;
            if (tower != null && !tower.IsAlive)
            {
                towers.ClearSelectedTower();
                tower = null;
            }

            selectedTowerPanel.SetActive(tower != null);
            if (tower == null || tower.Definition == null)
            {
                return;
            }

            var definition = tower.Definition;
            selectedTowerTitle.text = definition.displayName;
            selectedTowerBody.text =
                $"{FormatShortTowerStats(definition)}\n" +
                $"Targeting: {FormatTargetingMode(tower.TargetingMode)}\n" +
                $"This tower damage: {tower.DamageDealt:0}\n" +
                $"{definition.displayName} type damage: {towers.GetDamageDealt(definition):0}";
            UpdateSelectedTowerTargetButtons(tower);
        }

        private void UpdateSelectedTowerTargetButtons(TowerActor tower)
        {
            for (var i = 0; i < selectedTowerTargetButtons.Length; i++)
            {
                var button = selectedTowerTargetButtons[i];
                if (button == null)
                {
                    continue;
                }

                button.gameObject.SetActive(tower != null && tower.CanChangeTargeting);
                HighlightSpeedButton(button, tower != null && tower.TargetingMode == (TowerTargetingMode)i);
            }
        }

        private static string FormatTargetingMode(TowerTargetingMode mode)
        {
            switch (mode)
            {
                case TowerTargetingMode.First:
                    return "First";
                case TowerTargetingMode.Last:
                    return "Last";
                case TowerTargetingMode.HighestHealth:
                    return "Strong";
                case TowerTargetingMode.Heaviest:
                    return "Heaviest";
                default:
                    return "Closest";
            }
        }

        private static string FormatShortTowerStats(TowerDefinition tower)
        {
            switch (tower.behavior)
            {
                case TowerBehavior.SlowAura:
                    return $"Range: {tower.range:0.0}   Slow: {tower.slowPercent * 100f:0}%\nCapacity: {tower.slowCapacity:0.0} mass";
                case TowerBehavior.Barrier:
                    return $"Health: {tower.health:0}   Thorns: {tower.thornsDamage:0.0}\nPhysical blocker";
                case TowerBehavior.Barracks:
                    return $"Unit: {tower.barracksUnitType}   Capacity: {tower.barracksCapacity}\nUnit dmg: {tower.alliedUnitDamage:0.0}   Block: {tower.alliedUnitBlockCapacity:0.0}";
                case TowerBehavior.Charge:
                    return $"Trample: {tower.damage:0.0}   Range: {tower.range:0.0}\nCharge every {tower.fireInterval:0.0}s, {tower.chargeDistance:0} m";
                default:
                    return $"Damage: {tower.damage:0.0}   Range: {tower.range:0.0}\nFire rate: {1f / Mathf.Max(0.01f, tower.fireInterval):0.0}/sec";
            }
        }

        private void CreateStartBattleButton(Transform parent)
        {
            startBattleButton = CreateAnchoredButton("StartBattleButton", parent, "START BATTLE", new Vector2(-134f, 26f), new Vector2(252f, 34f), new Vector2(1f, 0f), 14);
            TintButton(startBattleButton, HudGo);
            startBattleButton.GetComponentInChildren<Text>().fontStyle = FontStyle.Bold;
            RegisterBlockingButton(startBattleButton);
            startBattleButton.onClick.AddListener(() => session.StartLevel());
            startBattleButton.gameObject.SetActive(false);
        }

        private void UpdateStartBattleButton()
        {
            if (startBattleButton == null || IsUpgradePanelOpen())
            {
                return;
            }

            startBattleButton.gameObject.SetActive(session.IsPlanning && !session.DevBestBotRunning);
        }

        private void CreateTopRightToggles(Transform parent)
        {
            statsToggleButton = CreateAnchoredButton("StatsToggle", parent, "STATS [TAB]", new Vector2(-70f, -18f), new Vector2(102f, 28f), new Vector2(1f, 1f), 11);
            RegisterBlockingButton(statsToggleButton);
            statsToggleButton.onClick.AddListener(ToggleStatsPanel);

            debugSpawnToggleButton = CreateAnchoredButton("DebugSpawnToggle", parent, "SPAWN", new Vector2(-70f, -50f), new Vector2(102f, 24f), new Vector2(1f, 1f), 10);
            RegisterBlockingButton(debugSpawnToggleButton);
            debugSpawnToggleButton.onClick.AddListener(ToggleDebugSpawnPanel);

            performanceToggleButton = CreateAnchoredButton("PerformanceToggle", parent, "PERF [F3]", new Vector2(-70f, -80f), new Vector2(102f, 24f), new Vector2(1f, 1f), 10);
            RegisterBlockingButton(performanceToggleButton);
            performanceToggleButton.onClick.AddListener(TogglePerformancePanel);

            codexToggleButton = CreateAnchoredButton("CodexToggle", parent, "GRIMOIRE [G]", new Vector2(-186f, -18f), new Vector2(122f, 28f), new Vector2(1f, 1f), 10);
            RegisterBlockingButton(codexToggleButton);
            codexToggleButton.onClick.AddListener(ToggleCodexPanel);

            upgradeToggleButton = CreateAnchoredButton("UpgradeToggle", parent, "UPGRADES [U]", new Vector2(-312f, -18f), new Vector2(126f, 28f), new Vector2(1f, 1f), 10);
            RegisterBlockingButton(upgradeToggleButton);
            upgradeToggleButton.onClick.AddListener(ShowUpgradePanel);

            devToggleButton = CreateAnchoredButton("DevToggle", parent, "DEV", new Vector2(-428f, -18f), new Vector2(82f, 28f), new Vector2(1f, 1f), 11);
            RegisterBlockingButton(devToggleButton);
            devToggleButton.onClick.AddListener(ToggleDevPanel);

            playtestToggleButton = CreateAnchoredButton("PlaytestToggle", parent, "PLAYTEST [P]", new Vector2(-534f, -18f), new Vector2(118f, 28f), new Vector2(1f, 1f), 10);
            RegisterBlockingButton(playtestToggleButton);
            playtestToggleButton.onClick.AddListener(TogglePlaytestPanel);

            // One row, right to left. PERF has no button (F3).
            TintButton(upgradeToggleButton, new Color32(120, 96, 34, 255));
            debugSpawnToggleButton.GetComponentInChildren<Text>().text = "SPAWN [N]";
            LayoutMenuRow((devToggleButton, 48f), (debugSpawnToggleButton, 72f), (playtestToggleButton, 78f), (statsToggleButton, 70f), (codexToggleButton, 82f), (upgradeToggleButton, 92f));
            performanceToggleButton.gameObject.SetActive(false);
        }

        private void TogglePerformancePanel()
        {
            performancePanelVisible = !performancePanelVisible;
            if (performancePanel != null)
            {
                performancePanel.SetActive(performancePanelVisible);
            }

            if (performanceToggleButton != null)
            {
                HighlightSpeedButton(performanceToggleButton, performancePanelVisible);
            }
        }

        private void RegisterBlockingButton(Button button)
        {
            if (button != null)
            {
                input.RegisterBlockingUiRect(button.GetComponent<RectTransform>());
            }
        }

        private void ToggleStatsPanel()
        {
            statsPanelVisible = !statsPanelVisible;
            if (statsPanelVisible)
            {
                CloseDevPanel();
                codexPanelVisible = false;
                debugSpawnPanelVisible = false;
            }

            if (statsPanel != null)
            {
                statsPanel.SetActive(statsPanelVisible && !IsUpgradePanelOpen());
            }

            if (codexPanel != null)
            {
                codexPanel.SetActive(false);
            }

            if (debugSpawnPanel != null)
            {
                debugSpawnPanel.SetActive(false);
            }
        }

        private void CreateModalBackdrop(Transform parent)
        {
            modalBackdrop = new GameObject("ModalBackdrop");
            modalBackdrop.transform.SetParent(parent, false);
            var rect = modalBackdrop.AddComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            var image = modalBackdrop.AddComponent<Image>();
            image.color = new Color(0.03f, 0.04f, 0.06f, 0.78f);
            image.raycastTarget = true;
            var button = modalBackdrop.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() =>
            {
                if (botControlPanelVisible)
                {
                    botControlPanelVisible = false;
                    if (botControlPanel != null)
                    {
                        botControlPanel.SetActive(false);
                    }
                }
                if (playtestPanelVisible)
                {
                    SetPlaytestPanelVisible(false);
                }
                if (codexPanelVisible)
                {
                    codexPanelVisible = false;
                    if (codexPanel != null)
                    {
                        codexPanel.SetActive(false);
                    }
                    UpdateModalBackdrop();
                }
            });
            input.RegisterBlockingUiRect(rect);
            modalBackdrop.SetActive(false);
        }

        private void UpdateModalBackdrop()
        {
            if (modalBackdrop == null)
            {
                return;
            }

            var upgradeOpen = IsUpgradePanelOpen();
            var showPlaytest = playtestPanelVisible && playtestPanel != null && playtestPanel.activeSelf && !upgradeOpen;
            var showCodex = codexPanelVisible && codexPanel != null && codexPanel.activeSelf && !upgradeOpen;
            var show = showPlaytest || showCodex;
            modalBackdrop.SetActive(show);
            if (!show)
            {
                return;
            }

            modalBackdrop.transform.SetAsLastSibling();
            if (showPlaytest)
            {
                playtestPanel.transform.SetAsLastSibling();
            }
            else if (showCodex)
            {
                codexPanel.transform.SetAsLastSibling();
            }
        }

        private void ToggleDebugSpawnPanel()
        {
            debugSpawnPanelVisible = !debugSpawnPanelVisible;
            if (debugSpawnPanelVisible)
            {
                CloseDevPanel();
                statsPanelVisible = false;
                codexPanelVisible = false;
                RebuildDebugSpawnPanel();
            }

            if (debugSpawnPanel != null)
            {
                debugSpawnPanel.SetActive(debugSpawnPanelVisible && !IsUpgradePanelOpen());
            }

            if (statsPanel != null)
            {
                statsPanel.SetActive(false);
            }

            if (codexPanel != null)
            {
                codexPanel.SetActive(false);
            }
        }

        private void CreateStatsPanel(Transform parent)
        {
            statsPanel = CreatePanel("StatsPanel", parent, new Vector2(-8f, -36f), new Vector2(380f, 264f), new Vector2(1f, 1f), new Vector2(1f, 1f));
            input.RegisterBlockingUiRect(statsPanel.GetComponent<RectTransform>());
            var title = CreateText("StatsTitle", statsPanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 13);
            ConfigureCenteredRect(title.GetComponent<RectTransform>(), new Vector2(0f, -14f), new Vector2(350f, 20f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            title.text = "DAMAGE STATS";
            title.fontStyle = FontStyle.Bold;
            AddTopStripe(statsPanel, PtAccent);

            statsRows.Clear();
            var towersForStats = session.AllTowerDefinitions ?? towers.AvailableTowers;
            for (var i = 0; i < towersForStats.Count; i++)
            {
                var tower = towersForStats[i];
                var row = CreateButton($"Stats_{tower.id}", statsPanel.transform, tower.displayName, new Vector2(-96f, -60f - i * 28f), new Vector2(176f, 24f), 10);
                statsRows[tower] = row.GetComponentInChildren<Text>();
                statsRowButtons[tower] = row;
            }

            var towerHeader = CreateText("StatsTowerHeader", statsPanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 11);
            ConfigureCenteredRect(towerHeader.GetComponent<RectTransform>(), new Vector2(-96f, -40f), new Vector2(176f, 18f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            towerHeader.text = "TOWERS";

            var activeHeader = CreateText("StatsActiveHeader", statsPanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 11);
            ConfigureCenteredRect(activeHeader.GetComponent<RectTransform>(), new Vector2(98f, -40f), new Vector2(150f, 18f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            activeHeader.text = "ACTIVE";
            activeWeaponStatsButton = CreateButton("Stats_ActiveWeapon", statsPanel.transform, activeWeapon.DisplayName, new Vector2(98f, -60f), new Vector2(150f, 24f), 10);

            statsEmptyTowerText = CreateText("StatsNoTowers", statsPanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 11);
            ConfigureCenteredRect(statsEmptyTowerText.GetComponent<RectTransform>(), new Vector2(-96f, -62f), new Vector2(176f, 42f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            statsEmptyTowerText.text = "No towers unlocked";
            statsEmptyTowerText.color = PlaceholderPalette.Grey(.765f, 1f);

            // As tall as its rows, not a fixed box with empty space under them.
            var statsRowsCount = Mathf.Max(1, towersForStats.Count);
            statsPanel.GetComponent<RectTransform>().sizeDelta = new Vector2(380f, 84f + statsRowsCount * 28f);
            statsPanelVisible = false;
            statsPanel.SetActive(false);
        }

        private void UpdateResultPanel()
        {
            if (resultPanel == null)
            {
                return;
            }

            if (IsUpgradePanelOpen())
            {
                resultPanel.SetActive(false);
                return;
            }

            resultPanel.SetActive(session.Finished && !session.DevBestBotRunning);
            if (!session.Finished || session.DevBestBotRunning)
            {
                return;
            }

            PlaceResultButtons(session.Won);
            resultTitle.text = session.Won ? "VICTORY" : "DEFEAT";
            resultTitle.color = session.Won ? PtWin : HudHard;
            resultStripe.color = session.Won ? PtWin : HudHard;
            var earnedText = FormatRunCurrencyDeltas();
            var testingText = session.RewardTestingEnabled ? $"\nTesting rewards: x{session.RewardTestMultiplier}" : string.Empty;
            var stage = session.Playtest.FindStage(session.PlaytestCurrentStageKey);
            var tryText = stage != null && stage.attempts > 0 ? $"\nTry {stage.attempts} in this playthrough" : string.Empty;
            var total = session.Level.wave != null ? session.Level.wave.totalEnemyCount : 0;
            var kills = total > 0 ? $"{session.EnemiesKilled} / {total}" : session.EnemiesKilled.ToString();
            resultBody.text = (session.Won ? "The wave is broken." : "The horde broke through.") +
                              $"\n<color=#ECEEF2>Killed <b>{kills}</b>     Earned <b>{earnedText}</b></color>{testingText}{tryText}";
        }

        // Three buttons after a win (RETRY, UPGRADES, CONTINUE), two after a loss.
        private void PlaceResultButtons(bool won)
        {
            if (resultRetryButton == null || resultUpgradesButton == null || resultContinueButton == null)
            {
                return;
            }

            resultContinueButton.gameObject.SetActive(won);
            resultRetryButton.GetComponent<RectTransform>().anchoredPosition = new Vector2(won ? -104f : -54f, 22f);
            resultUpgradesButton.GetComponent<RectTransform>().anchoredPosition = new Vector2(won ? 0f : 54f, 22f);
        }

        private string FormatRunCurrencyDeltas()
        {
            if (session.LastRunCurrencyDeltas == null || session.LastRunCurrencyDeltas.Count == 0)
            {
                return "None";
            }

            var text = new StringBuilder();
            foreach (var delta in session.LastRunCurrencyDeltas)
            {
                if (delta.Value <= 0)
                {
                    continue;
                }

                if (text.Length > 0)
                {
                    text.Append("   ");
                }

                text.Append('+');
                text.Append(delta.Value);
                text.Append(' ');
                text.Append(FormatCurrencySymbol(delta.Key));
            }

            return text.Length == 0 ? "None" : text.ToString();
        }

        private void SetTestSpeed(float speed)
        {
            selectedTestSpeed = Mathf.Clamp(speed, 0.1f, 20f);
            if (pausePanelVisible)
            {
                timeScaleBeforePause = selectedTestSpeed;
            }
            else
            {
                Time.timeScale = selectedTestSpeed;
                Time.maximumDeltaTime = Mathf.Max(0.3333333f, 0.1f * selectedTestSpeed);
            }

            UpdateDevSpeedButtons();
        }

        // An "on" button is warm and its label gold; an "off" one keeps the plain fill.
        private static void HighlightSpeedButton(Button button, bool active)
        {
            if (button == null)
            {
                return;
            }

            var fill = active ? HudSelected : PtButtonFill;
            if (button.colors.normalColor != fill)
            {
                TintButton(button, fill);
            }

            var label = button.GetComponentInChildren<Text>();
            if (label != null)
            {
                label.color = active ? PtAccent : PtText;
            }
        }

        private static void HighlightToggleButton(Button button, bool active)
        {
            HighlightSpeedButton(button, active);
        }

        private void UpdateStatsPanel()
        {
            if (statsPanel == null || !statsPanel.activeSelf)
            {
                return;
            }

            var unlockedTowers = towers.AvailableTowers;
            var totalDamage = 0f;
            foreach (var entry in statsRows)
            {
                if (ContainsTower(unlockedTowers, entry.Key))
                {
                    totalDamage += towers.GetDamageDealt(entry.Key);
                }
            }
            totalDamage += activeWeapon.TotalDamageDealt;

            foreach (var entry in statsRows)
            {
                var tower = entry.Key;
                var text = entry.Value;
                var unlocked = ContainsTower(unlockedTowers, tower);
                if (statsRowButtons.TryGetValue(tower, out var button))
                {
                    button.gameObject.SetActive(unlocked);
                }

                if (!unlocked)
                {
                    continue;
                }

                var damage = towers.GetDamageDealt(tower);
                var percent = totalDamage <= 0f ? 0f : damage / totalDamage * 100f;
                text.text = $"{tower.displayName}  {damage:0}  {percent:0}%";
                text.color = Color.white;
            }

            var visibleTowerIndex = 0;
            var towersForOrdering = session.AllTowerDefinitions ?? unlockedTowers;
            foreach (var tower in towersForOrdering)
            {
                if (!ContainsTower(unlockedTowers, tower) || !statsRowButtons.TryGetValue(tower, out var button))
                {
                    continue;
                }

                button.GetComponent<RectTransform>().anchoredPosition = new Vector2(-96f, -60f - visibleTowerIndex * 28f);
                visibleTowerIndex++;
            }

            if (statsEmptyTowerText != null)
            {
                statsEmptyTowerText.gameObject.SetActive(unlockedTowers.Count == 0);
            }

            if (activeWeaponStatsButton != null)
            {
                var label = activeWeaponStatsButton.GetComponentInChildren<Text>();
                var activePercent = totalDamage <= 0f ? 0f : activeWeapon.TotalDamageDealt / totalDamage * 100f;
                label.text = $"{activeWeapon.DisplayName}  {activeWeapon.TotalDamageDealt:0}  {activePercent:0}%";
                label.color = Color.white;
            }
        }

        private static string FormatWaveComposition(WaveDefinition wave)
        {
            if (wave?.entries == null || wave.entries.Length == 0)
            {
                return "Enemy mix: none";
            }

            var counts = new Dictionary<string, int>();
            var names = new Dictionary<string, string>();
            var remaining = wave.totalEnemyCount;
            for (var i = 0; i < wave.entries.Length && remaining > 0; i++)
            {
                var entry = wave.entries[i];
                if (entry.enemy == null || entry.count <= 0)
                {
                    continue;
                }

                var count = Mathf.Min(entry.count, remaining);
                if (counts.ContainsKey(entry.enemy.id))
                {
                    counts[entry.enemy.id] += count;
                }
                else
                {
                    counts.Add(entry.enemy.id, count);
                    names.Add(entry.enemy.id, entry.enemy.displayName);
                }

                remaining -= count;
            }

            var text = new StringBuilder("Enemy mix:");
            foreach (var entry in counts)
            {
                text.AppendLine();
                text.Append($"- {names[entry.Key]}: {entry.Value}");
            }

            return text.ToString();
        }

        private static float GetLevelPathLength(LevelDefinition level)
        {
            if (level?.pathWaypoints == null || level.pathWaypoints.Length < 2)
            {
                return 0f;
            }

            var length = GetPolylineLength(level.pathWaypoints);
            if (level.secondaryPathWaypoints != null && level.secondaryPathWaypoints.Length > 1)
            {
                length = Mathf.Max(length, GetPolylineLength(level.secondaryPathWaypoints));
            }

            return length;
        }

        private static float GetPolylineLength(Vector3[] points)
        {
            var length = 0f;
            for (var i = 1; i < points.Length; i++)
            {
                length += Vector3.Distance(points[i - 1], points[i]);
            }

            return length;
        }

        private static string FormatWaveDuration(WaveDefinition wave)
        {
            if (wave == null || wave.totalEnemyCount <= 0)
            {
                return "unknown";
            }

            var averageBurst = wave.randomSpawnBurstMin > 0 && wave.randomSpawnBurstMax >= wave.randomSpawnBurstMin
                ? (wave.randomSpawnBurstMin + wave.randomSpawnBurstMax) * 0.5f
                : 1f;
            var seconds = Mathf.Max(0.01f, wave.spawnInterval) * Mathf.Ceil(wave.totalEnemyCount / Mathf.Max(1f, averageBurst));
            return $"{seconds:0}s spawn window";
        }

        private static string FormatCurrencyAmount(CurrencyAmount amount)
        {
            return $"{amount.amount} {FormatCurrencySymbol(amount.currency)}";
        }

        private static string FormatRewardStatus(bool claimed, string reward, string lockedLabel = null)
        {
            if (claimed)
            {
                return $"{reward} - claimed";
            }

            return string.IsNullOrWhiteSpace(lockedLabel) ? $"{reward} - unclaimed" : $"{reward} - {lockedLabel}";
        }

        private static bool ContainsTower(IReadOnlyList<TowerDefinition> towerList, TowerDefinition tower)
        {
            if (towerList == null || tower == null)
            {
                return false;
            }

            for (var i = 0; i < towerList.Count; i++)
            {
                if (towerList[i] == tower)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasAnyPurchasedPrerequisite(SkillNodeDefinition node)
        {
            if (node?.prerequisiteNodeIds == null || node.prerequisiteNodeIds.Length == 0)
            {
                return false;
            }

            for (var i = 0; i < node.prerequisiteNodeIds.Length; i++)
            {
                if (session.IsUpgradePurchased(node.prerequisiteNodeIds[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static string FormatProgressionValues(float current, float next, float maximum, string unit, string suffix = "")
        {
            return Mathf.Approximately(current, next)
                ? $"({current:0.#}{suffix})"
                : $"({current:0.#}{suffix} → {next:0.#}{suffix})";
        }

        private static string FormatPercentScaledProgression(float currentValue, float currentBonus, float nextBonus, float maxBonus, string unit)
        {
            var denominator = Mathf.Max(1f, 100f + currentBonus);
            var nextValue = currentValue * (100f + nextBonus) / denominator;
            var maxValue = currentValue * (100f + maxBonus) / denominator;
            return FormatProgressionValues(currentValue, nextValue, maxValue, unit);
        }

        private static string FormatUnlockProgression(bool unlocked, bool hasNextRank, string lockedText = "Locked", string unlockedText = "Unlocked")
        {
            var current = unlocked ? unlockedText : lockedText;
            var next = unlocked || !hasNextRank ? current : unlockedText;
            return current == next ? $"({current})" : $"({current} → {next})";
        }

        private static string FormatNextRankIncrease(SkillNodeDefinition node)
        {
            if (node?.effects == null || node.effects.Length == 0)
            {
                return "Milestone";
            }

            var text = new StringBuilder();
            for (var i = 0; i < node.effects.Length; i++)
            {
                var increase = FormatEffectRankIncrease(node.effects[i]);
                if (string.IsNullOrWhiteSpace(increase))
                {
                    continue;
                }

                if (text.Length > 0)
                {
                    text.Append(" / ");
                }
                text.Append(increase);
            }

            return text.Length > 0 ? text.ToString() : "Upgrade";
        }

        private static string FormatTowerUnlockText(string targetId)
        {
            var target = FormatTargetName(targetId);
            if (IsBarracksTarget(targetId) || targetId == "barrier")
            {
                return $"Unlocks the \"{target}\"";
            }

            const string towerSuffix = " Tower";
            if (target.EndsWith(towerSuffix, StringComparison.Ordinal))
            {
                target = target.Substring(0, target.Length - towerSuffix.Length);
            }

            return $"Unlocks the \"{target}\" tower";
        }

        private string FormatPrerequisiteNames(SkillNodeDefinition node)
        {
            if (node?.prerequisiteNodeIds == null || node.prerequisiteNodeIds.Length == 0)
            {
                return "None";
            }

            var result = new StringBuilder();
            for (var i = 0; i < node.prerequisiteNodeIds.Length; i++)
            {
                if (i > 0)
                {
                    result.Append(", ");
                }
                var prerequisite = FindNode(session.UpgradeNodes, node.prerequisiteNodeIds[i]);
                result.Append(prerequisite != null ? prerequisite.displayName : node.prerequisiteNodeIds[i]);
                if (node.needsPrerequisitesMaxed)
                {
                    result.Append(" (all ranks)");
                }
            }
            return result.ToString();
        }

        private bool MissingPrerequisites(SkillNodeDefinition node)
        {
            return !session.UpgradePrerequisitesMet(node);
        }

        private static SkillNodeDefinition FindNode(IReadOnlyList<SkillNodeDefinition> nodes, string id)
        {
            for (var i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].id == id)
                {
                    return nodes[i];
                }
            }

            return null;
        }

        private static string FormatCosts(CurrencyAmount[] costs)
        {
            if (costs == null || costs.Length == 0)
            {
                return "Free";
            }

            var text = new StringBuilder();
            for (var i = 0; i < costs.Length; i++)
            {
                if (i > 0)
                {
                    text.Append(", ");
                }

                text.Append(costs[i].amount);
                text.Append(' ');
                text.Append(FormatCurrencySymbol(costs[i].currency));
            }

            return text.ToString();
        }

        private static string FormatCurrencySymbol(CurrencyType currency)
        {
            switch (currency)
            {
                case CurrencyType.KillEssence:
                    return "●";
                case CurrencyType.VictorySigil:
                    return "◆";
                case CurrencyType.ChallengeToken:
                    return "▲";
                case CurrencyType.BossCore:
                    return "■";
                default:
                    return "?";
            }
        }

        private static string FormatCurrencyBalance(PlayerProfile profile, CurrencyType currency)
        {
            return $"{profile.GetCurrency(currency)} {FormatCurrencySymbol(currency)}";
        }

        private static bool IsBarracksTarget(string targetId)
        {
            return targetId == "knight_barracks" || targetId == "archer_barracks" || targetId == "paladin_barracks";
        }

        private static string FormatTargetName(string targetId)
        {
            switch (targetId)
            {
                case "archer":
                    return "Archer Tower";
                case "ballista":
                    return "Ballista";
                case "bell":
                    return "Bell Tower";
                case "catapult":
                    return "Catapult";
                case "barrier":
                    return "Timber Barrier";
                case "knight_barracks":
                    return "Knight Barracks";
                case "archer_barracks":
                    return "Archer Post";
                case "paladin_barracks":
                    return "Paladin Chapter";
                default:
                    return string.IsNullOrWhiteSpace(targetId) ? "target" : targetId.Replace('_', ' ');
            }
        }

        private void CreateActiveWeaponSlot(Transform parent)
        {
            var root = new GameObject("ActiveWeaponSlot");
            activeWeaponSlot = root;
            root.transform.SetParent(parent, false);
            var rect = root.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, 12f);
            rect.sizeDelta = new Vector2(72f, 86f);

            var slotCard = CreateImage("SlotCard", root.transform, new Vector2(0f, 43f), new Vector2(68f, 86f), HudPanel);
            slotCard.raycastTarget = false;
            activeWeaponIcon = CreateImage("Icon", root.transform, new Vector2(0f, 30f), new Vector2(50f, 50f), PlaceholderPalette.Grey(.486f, 1f));
            activeWeaponCooldownFill = CreateImage("CooldownFill", root.transform, new Vector2(0f, 30f), new Vector2(50f, 50f), PlaceholderPalette.Grey(.0f, 0.65f));
            activeWeaponCooldownFill.type = Image.Type.Filled;
            activeWeaponCooldownFill.fillMethod = Image.FillMethod.Vertical;
            activeWeaponCooldownFill.fillOrigin = (int)Image.OriginVertical.Bottom;

            rockAimHint = CreateText("RockAimHint", parent, Vector2.zero, TextAnchor.LowerLeft, 12);
            var hintRect = rockAimHint.GetComponent<RectTransform>();
            hintRect.anchorMin = Vector2.zero;
            hintRect.anchorMax = Vector2.zero;
            hintRect.pivot = Vector2.zero;
            hintRect.sizeDelta = new Vector2(260f, 20f);
            rockAimHint.text = "Move to aim, click to throw";
            rockAimHint.color = new Color(1f, 1f, 1f, 0.7f);
            var hintShadow = rockAimHint.gameObject.AddComponent<Shadow>();
            hintShadow.effectColor = new Color(0f, 0f, 0f, 0.9f);
            hintShadow.effectDistance = new Vector2(1.5f, -1.5f);
            rockAimHint.gameObject.SetActive(false);

            activeWeaponLabel = CreateText("Label", root.transform, new Vector2(0f, 11f), TextAnchor.MiddleCenter, 10);
            activeWeaponLabel.GetComponent<RectTransform>().anchorMin = new Vector2(0.5f, 0f);
            activeWeaponLabel.GetComponent<RectTransform>().anchorMax = new Vector2(0.5f, 0f);
            activeWeaponLabel.GetComponent<RectTransform>().pivot = new Vector2(0.5f, 0.5f);
            activeWeaponLabel.GetComponent<RectTransform>().sizeDelta = new Vector2(110f, 18f);
            activeWeaponLabel.text = "Active";
            activeWeaponLabel.fontSize = 8;
            activeWeaponLabel.fontStyle = FontStyle.Bold;
            activeWeaponLabel.color = PtDim;

            activeWeaponCooldownText = CreateText("CooldownText", root.transform, new Vector2(0f, 51f), TextAnchor.MiddleCenter, 13);
            activeWeaponCooldownText.GetComponent<RectTransform>().anchorMin = new Vector2(0.5f, 0f);
            activeWeaponCooldownText.GetComponent<RectTransform>().anchorMax = new Vector2(0.5f, 0f);
            activeWeaponCooldownText.GetComponent<RectTransform>().pivot = new Vector2(0.5f, 0.5f);
            activeWeaponCooldownText.GetComponent<RectTransform>().sizeDelta = new Vector2(70f, 22f);
        }

        private void UpdateActiveWeaponSlot()
        {
            if (activeWeapon == null || activeWeaponCooldownFill == null || activeWeaponCooldownText == null)
            {
                return;
            }

            activeWeaponIcon.color = activeWeapon.IsReady ? (Color)new Color32(120, 96, 34, 255) : PtTrack;
            if (activeWeaponLabel != null)
            {
                activeWeaponLabel.text = activeWeapon.Rock
                    ? "CLICK + AIM"
                    : activeWeapon.KnockbackDistance > 0f ? "LMB: EXPLODE" : activeWeapon.DisplayName.ToUpperInvariant();
            }

            if (rockAimHint != null)
            {
                var showHint = activeWeapon.Rock && activeWeapon.IsAimingRock && !activeWeapon.HasThrownRock;
                if (rockAimHint.gameObject.activeSelf != showHint)
                {
                    rockAimHint.gameObject.SetActive(showHint);
                }

                if (showHint)
                {
                    var canvas = rockAimHint.canvas;
                    var scale = canvas != null && canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
                    rockAimHint.rectTransform.anchoredPosition = (Vector2)UnityEngine.Input.mousePosition / scale + new Vector2(18f, 14f);
                }
            }
            activeWeaponCooldownFill.fillAmount = activeWeapon.CanFire ? 1f - activeWeapon.CooldownProgress : 1f;
            activeWeaponCooldownFill.enabled = !activeWeapon.IsReady;
            activeWeaponCooldownText.text = activeWeapon.AutoFireEnabled
                ? "AUTO"
                : activeWeapon.IsReady
                    ? "OK"
                    : activeWeapon.CanFire ? activeWeapon.CooldownRemaining.ToString("0.0") : "--";
            activeWeaponCooldownText.color = activeWeapon.IsReady || activeWeapon.AutoFireEnabled ? PtAccent : PtText;
            activeWeaponCooldownText.fontStyle = FontStyle.Bold;
        }

        private static Image CreateImage(string name, Transform parent, Vector2 anchoredPosition, Vector2 size, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = size;

            var image = go.AddComponent<Image>();
            image.color = color;
            return image;
        }

        private static GameObject CreatePanel(string name, Transform parent, Vector2 anchoredPosition, Vector2 size, Vector2 anchor, Vector2 pivot)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = size;
            var image = go.AddComponent<Image>();
            image.color = HudPanel;
            return go;
        }

        private static Button CreateButton(string name, Transform parent, string label, Vector2 anchoredPosition, Vector2 size, int fontSize = 15)
        {
            return CreateAnchoredButton(name, parent, label, anchoredPosition, size, new Vector2(0.5f, 1f), fontSize);
        }

        private static Button CreateAnchoredButton(string name, Transform parent, string label, Vector2 anchoredPosition, Vector2 size, Vector2 anchor, int fontSize = 15)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rect = go.AddComponent<RectTransform>();
            ConfigureCenteredRect(rect, anchoredPosition, size, anchor, new Vector2(0.5f, 0.5f));
            var image = go.AddComponent<Image>();
            image.color = Color.white;
            var button = go.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            button.colors = CreateButtonColors();

            var text = CreateText("Label", go.transform, Vector2.zero, TextAnchor.MiddleCenter, fontSize);
            ConfigureCenteredRect(text.GetComponent<RectTransform>(), Vector2.zero, size, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            text.text = label;
            text.color = PtText;
            text.fontStyle = FontStyle.Bold;
            return button;
        }

        private static Slider CreateSlider(string name, Transform parent, Vector2 anchoredPosition, Vector2 size, float minValue, float maxValue, float value)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rect = go.AddComponent<RectTransform>();
            ConfigureCenteredRect(rect, anchoredPosition, size, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));

            var background = CreateImage("Background", go.transform, Vector2.zero, size, PlaceholderPalette.Grey(.142f, 1f));
            var backgroundRect = background.GetComponent<RectTransform>();
            ConfigureCenteredRect(backgroundRect, Vector2.zero, size, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));

            var fillArea = new GameObject("Fill Area");
            fillArea.transform.SetParent(go.transform, false);
            var fillAreaRect = fillArea.AddComponent<RectTransform>();
            fillAreaRect.anchorMin = Vector2.zero;
            fillAreaRect.anchorMax = Vector2.one;
            fillAreaRect.offsetMin = new Vector2(4f, 0f);
            fillAreaRect.offsetMax = new Vector2(-4f, 0f);

            var fill = CreateImage("Fill", fillArea.transform, Vector2.zero, size, PlaceholderPalette.Grey(.6f, 1f));
            var fillRect = fill.GetComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;

            var handleArea = new GameObject("Handle Slide Area");
            handleArea.transform.SetParent(go.transform, false);
            var handleAreaRect = handleArea.AddComponent<RectTransform>();
            handleAreaRect.anchorMin = Vector2.zero;
            handleAreaRect.anchorMax = Vector2.one;
            handleAreaRect.offsetMin = new Vector2(5f, -1f);
            handleAreaRect.offsetMax = new Vector2(-5f, 1f);

            var handle = CreateImage("Handle", handleArea.transform, Vector2.zero, new Vector2(8f, 14f), PlaceholderPalette.Grey(.947f, 1f));
            var handleRect = handle.GetComponent<RectTransform>();
            ConfigureCenteredRect(handleRect, Vector2.zero, new Vector2(8f, 14f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));

            var slider = go.AddComponent<Slider>();
            slider.minValue = minValue;
            slider.maxValue = maxValue;
            slider.wholeNumbers = false;
            slider.fillRect = fillRect;
            slider.handleRect = handleRect;
            slider.targetGraphic = handle;
            slider.direction = Slider.Direction.LeftToRight;
            slider.value = Mathf.Clamp(value, minValue, maxValue);
            return slider;
        }

        private static ColorBlock CreateButtonColors()
        {
            return new ColorBlock
            {
                normalColor = PtButtonFill,
                highlightedColor = new Color32(78, 86, 104, 255),
                pressedColor = new Color32(40, 44, 54, 255),
                selectedColor = PtButtonFill,
                disabledColor = new Color32(36, 39, 46, 200),
                colorMultiplier = 1f,
                fadeDuration = 0.08f
            };
        }

        // A field for a whole number (a minus sign allowed), with the usual box and text.
        private static InputField CreateIntegerField(string name, Transform parent, Vector2 anchoredPosition, Vector2 size, string value)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rect = go.AddComponent<RectTransform>();
            ConfigureCenteredRect(rect, anchoredPosition, size, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            var image = go.AddComponent<Image>();
            image.color = PtCard;
            var text = CreateText("Text", go.transform, Vector2.zero, TextAnchor.MiddleCenter, 12);
            ConfigureCenteredRect(text.GetComponent<RectTransform>(), Vector2.zero, size - new Vector2(10f, 0f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            var field = go.AddComponent<InputField>();
            field.targetGraphic = image;
            field.textComponent = text;
            field.contentType = InputField.ContentType.IntegerNumber;
            field.characterLimit = 9;
            field.text = value;
            return field;
        }

        private static Text CreateText(string name, Transform parent, Vector2 anchoredPosition, TextAnchor anchor, int fontSize)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = new Vector2(760f, 200f);

            var text = go.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = fontSize;
            text.color = PtText;
            text.alignment = anchor;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }

        private static void ConfigureCenteredRect(RectTransform rect, Vector2 anchoredPosition, Vector2 size, Vector2 anchor, Vector2 pivot)
        {
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = size;
        }

        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null)
            {
                return;
            }

            var eventSystem = new GameObject("EventSystem");
            eventSystem.AddComponent<EventSystem>();
            eventSystem.AddComponent<StandaloneInputModule>();
        }

    }
}
