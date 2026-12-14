using TowerDefense.Runtime;
using UnityEngine;
using UnityEngine.UI;

namespace TowerDefense.UI
{
    public sealed partial class RuntimeHud : MonoBehaviour
    {
        private GameObject botControlPanel;

        private bool botControlPanelVisible;

        private Text botIntelLabel;

        private readonly Button[] botIntelButtons = new Button[5];

        private Button botBuildFocusButton;

        private Button botSpendModeButton;

        private Button botRunModeButton;

        private Slider botSpeedSlider;

        private Text botSpeedValueText;

        private Button botSpeed1Button;

        private Button botSpeed5Button;

        private Button botSpeed10Button;

        private Button botSpeed20Button;

        private Button botPauseOnBuyButton;

        private Button botStartStopButton;

        private GameObject botLiveFeedPanel;

        private Text botLiveFeedText;

        private Button botLiveNextButton;

        private Button botLiveStopButton;

        private Button botLiveSpeed1Button;

        private Button botLiveSpeed5Button;

        private Button botLiveSpeed20Button;

        private void CreateBotControlPanel(Transform parent)
        {
            botControlPanel = CreatePanel(
                "BotControlPanel",
                parent,
                new Vector2(-12f, -54f),
                new Vector2(246f, 344f),
                new Vector2(1f, 1f),
                new Vector2(1f, 1f));
            input.RegisterBlockingUiRect(botControlPanel.GetComponent<RectTransform>());

            var title = CreateText("BotControlTitle", botControlPanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 13);
            title.fontStyle = FontStyle.Bold;
            ConfigureCenteredRect(title.GetComponent<RectTransform>(), new Vector2(0f, -18f), new Vector2(220f, 20f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            title.text = "BOT CONTROL (B)";

            botIntelLabel = CreateText("BotIntelLabel", botControlPanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 11);
            ConfigureCenteredRect(botIntelLabel.GetComponent<RectTransform>(), new Vector2(0f, -42f), new Vector2(224f, 18f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));

            for (var i = 0; i < 5; i++)
            {
                var level = i + 1;
                var x = -84f + i * 42f;
                botIntelButtons[i] = CreateButton($"BotIntel{level}", botControlPanel.transform, level.ToString(), new Vector2(x, -68f), new Vector2(36f, 24f), 11);
                botIntelButtons[i].onClick.AddListener(() =>
                {
                    session.SetDevBestBotIntelligenceLevel(level);
                    UpdateBotControlPanel();
                });
            }

            botBuildFocusButton = CreateButton("BotBuildFocus", botControlPanel.transform, "BUILD: AUTO", new Vector2(0f, -100f), new Vector2(214f, 24f), 11);
            botBuildFocusButton.onClick.AddListener(() =>
            {
                session.CycleDevBestBotBuildFocus();
                UpdateBotControlPanel();
            });

            botSpendModeButton = CreateButton("BotSpendMode", botControlPanel.transform, "SPEND: AUTO", new Vector2(0f, -128f), new Vector2(214f, 24f), 11);
            botSpendModeButton.onClick.AddListener(() =>
            {
                session.CycleDevBestBotSpendMode();
                UpdateBotControlPanel();
            });

            botRunModeButton = CreateButton("BotRunMode", botControlPanel.transform, "MODE: THIS LEVEL", new Vector2(0f, -156f), new Vector2(214f, 24f), 11);
            botRunModeButton.onClick.AddListener(() =>
            {
                session.ToggleDevBestBotRunMode();
                UpdateBotControlPanel();
            });

            var speedHeader = CreateText("BotSpeedHeader", botControlPanel.transform, Vector2.zero, TextAnchor.MiddleLeft, 11);
            ConfigureCenteredRect(speedHeader.GetComponent<RectTransform>(), new Vector2(-46f, -184f), new Vector2(120f, 18f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            speedHeader.text = "BOT SPEED (1x-20x)";

            botSpeedValueText = CreateText("BotSpeedValue", botControlPanel.transform, Vector2.zero, TextAnchor.MiddleRight, 11);
            ConfigureCenteredRect(botSpeedValueText.GetComponent<RectTransform>(), new Vector2(72f, -184f), new Vector2(68f, 18f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));

            botSpeedSlider = CreateSlider("BotSpeedSlider", botControlPanel.transform, new Vector2(0f, -206f), new Vector2(210f, 18f), 1f, 20f, 5f);
            botSpeedSlider.onValueChanged.AddListener(value =>
            {
                session.SetDevBestBotTimeScale(Mathf.Round(value * 2f) * 0.5f);
                UpdateBotControlPanel();
            });

            botSpeed1Button = CreateButton("BotSpeed1", botControlPanel.transform, "1x", new Vector2(-81f, -234f), new Vector2(48f, 22f), 11);
            botSpeed1Button.onClick.AddListener(() => { session.SetDevBestBotTimeScale(1f); UpdateBotControlPanel(); });
            botSpeed5Button = CreateButton("BotSpeed5", botControlPanel.transform, "5x", new Vector2(-27f, -234f), new Vector2(48f, 22f), 11);
            botSpeed5Button.onClick.AddListener(() => { session.SetDevBestBotTimeScale(5f); UpdateBotControlPanel(); });
            botSpeed10Button = CreateButton("BotSpeed10", botControlPanel.transform, "10x", new Vector2(27f, -234f), new Vector2(48f, 22f), 11);
            botSpeed10Button.onClick.AddListener(() => { session.SetDevBestBotTimeScale(10f); UpdateBotControlPanel(); });
            botSpeed20Button = CreateButton("BotSpeed20", botControlPanel.transform, "20x", new Vector2(81f, -234f), new Vector2(48f, 22f), 11);
            botSpeed20Button.onClick.AddListener(() => { session.SetDevBestBotTimeScale(20f); UpdateBotControlPanel(); });

            botPauseOnBuyButton = CreateButton("BotPauseOnBuy", botControlPanel.transform, "PAUSE ON BUY: OFF", new Vector2(0f, -268f), new Vector2(214f, 24f), 11);
            botPauseOnBuyButton.onClick.AddListener(() =>
            {
                session.ToggleDevBestBotPauseAfterBuy();
                UpdateBotControlPanel();
            });

            botStartStopButton = CreateButton("BotStartStop", botControlPanel.transform, "START BOT", new Vector2(0f, -308f), new Vector2(214f, 30f), 12);
            botStartStopButton.onClick.AddListener(() =>
            {
                if (!session.DevBestBotRunning && session.DevBestBotSelectedTimeScale > 20f)
                {
                    session.SetDevBestBotTimeScale(5f);
                }

                session.ToggleDevBestBot();
                UpdateBotControlPanel();
            });

            botControlPanelVisible = false;
            botControlPanel.SetActive(false);

            // Compact real-time decision & purchase feed shown while the bot is running.
            botLiveFeedPanel = CreatePanel(
                "BotLiveFeedPanel",
                parent,
                new Vector2(12f, 12f),
                new Vector2(410f, 232f),
                new Vector2(0f, 0f),
                new Vector2(0f, 0f));
            input.RegisterBlockingUiRect(botLiveFeedPanel.GetComponent<RectTransform>());

            var feedTitle = CreateText("BotLiveFeedTitle", botLiveFeedPanel.transform, Vector2.zero, TextAnchor.MiddleLeft, 12);
            feedTitle.fontStyle = FontStyle.Bold;
            ConfigureCenteredRect(feedTitle.GetComponent<RectTransform>(), new Vector2(12f, -16f), new Vector2(380f, 18f), new Vector2(0f, 1f), new Vector2(0f, 0.5f));
            feedTitle.text = "BOT LIVE DECISIONS";

            botLiveFeedText = CreateText("BotLiveFeedBody", botLiveFeedPanel.transform, Vector2.zero, TextAnchor.UpperLeft, 10);
            botLiveFeedText.horizontalOverflow = HorizontalWrapMode.Wrap;
            botLiveFeedText.verticalOverflow = VerticalWrapMode.Truncate;
            ConfigureCenteredRect(botLiveFeedText.GetComponent<RectTransform>(), new Vector2(12f, -30f), new Vector2(386f, 162f), new Vector2(0f, 1f), new Vector2(0f, 1f));

            botLiveNextButton = CreateButton("BotLiveNext", botLiveFeedPanel.transform, "NEXT RUN", new Vector2(-146f, -210f), new Vector2(96f, 24f), 11);
            botLiveNextButton.onClick.AddListener(() => session.ContinueDevBestBot());

            botLiveSpeed1Button = CreateButton("BotLiveSpeed1", botLiveFeedPanel.transform, "1x", new Vector2(-64f, -210f), new Vector2(40f, 24f), 10);
            botLiveSpeed1Button.onClick.AddListener(() => session.SetDevBestBotTimeScale(1f));
            botLiveSpeed5Button = CreateButton("BotLiveSpeed5", botLiveFeedPanel.transform, "5x", new Vector2(-18f, -210f), new Vector2(40f, 24f), 10);
            botLiveSpeed5Button.onClick.AddListener(() => session.SetDevBestBotTimeScale(5f));
            botLiveSpeed20Button = CreateButton("BotLiveSpeed20", botLiveFeedPanel.transform, "20x", new Vector2(28f, -210f), new Vector2(44f, 24f), 10);
            botLiveSpeed20Button.onClick.AddListener(() => session.SetDevBestBotTimeScale(20f));

            botLiveStopButton = CreateButton("BotLiveStop", botLiveFeedPanel.transform, "STOP BOT", new Vector2(132f, -210f), new Vector2(118f, 24f), 11);
            botLiveStopButton.onClick.AddListener(() => session.StopDevBestBot());

            botLiveFeedPanel.SetActive(false);
        }

        private void ToggleBotControlPanel()
        {
            botControlPanelVisible = !botControlPanelVisible;
            if (botControlPanelVisible)
            {
                if (devPanelVisible)
                {
                    devPanelVisible = false;
                    devPanel?.SetActive(false);
                }

                // Default to Smart (level 5) and a watchable speed (5x) when opened fresh.
                if (!session.DevBestBotRunning && session.DevBestBotSelectedProfileName == "Best")
                {
                    session.SetDevBestBotIntelligenceLevel(5);
                }

                if (!session.DevBestBotRunning && session.DevBestBotSelectedTimeScale > 20f)
                {
                    session.SetDevBestBotTimeScale(5f);
                }
            }

            if (botControlPanel != null)
            {
                botControlPanel.SetActive(botControlPanelVisible && !IsUpgradePanelOpen());
            }

            UpdateBotControlPanel();
        }

        private void UpdateBotControlPanel()
        {
            if (session == null)
            {
                return;
            }

            if (botControlPanel != null)
            {
                botControlPanel.SetActive(botControlPanelVisible && !IsUpgradePanelOpen());
            }

            var running = session.DevBestBotRunning;
            var speed = Mathf.Clamp(session.DevBestBotSelectedTimeScale, 1f, 20f);

            if (botControlPanel != null && botControlPanel.activeSelf)
            {
                if (botIntelLabel != null)
                {
                    botIntelLabel.text = $"INTELLIGENCE: {session.DevBestBotIntelligenceLabel}";
                }

                var currentLevel = session.DevBestBotIntelligenceLevel;
                for (var i = 0; i < botIntelButtons.Length; i++)
                {
                    if (botIntelButtons[i] != null)
                    {
                        botIntelButtons[i].interactable = !running;
                        HighlightSpeedButton(botIntelButtons[i], currentLevel == i + 1);
                    }
                }

                if (botBuildFocusButton != null)
                {
                    botBuildFocusButton.GetComponentInChildren<Text>().text = $"BUILD: {session.DevBestBotBuildFocusLabel}";
                }

                if (botSpendModeButton != null)
                {
                    botSpendModeButton.GetComponentInChildren<Text>().text = $"SPEND: {session.DevBestBotSpendModeLabel}";
                }

                if (botRunModeButton != null)
                {
                    var modeLabel = session.DevBestBotRunModeName == "Campaign"
                        ? $"CAMPAIGN → {session.DevBestBotTargetLevelName.ToUpperInvariant()}"
                        : $"THIS LEVEL ({session.DevBestBotTargetLevelName.ToUpperInvariant()})";
                    botRunModeButton.GetComponentInChildren<Text>().text = modeLabel;
                    botRunModeButton.interactable = !running;
                }

                if (botSpeedSlider != null && !Mathf.Approximately(botSpeedSlider.value, speed))
                {
                    botSpeedSlider.SetValueWithoutNotify(speed);
                }

                if (botSpeedValueText != null)
                {
                    botSpeedValueText.text = $"{session.DevBestBotSelectedTimeScale:0.#}x";
                }

                HighlightSpeedButton(botSpeed1Button, Mathf.Approximately(session.DevBestBotSelectedTimeScale, 1f));
                HighlightSpeedButton(botSpeed5Button, Mathf.Approximately(session.DevBestBotSelectedTimeScale, 5f));
                HighlightSpeedButton(botSpeed10Button, Mathf.Approximately(session.DevBestBotSelectedTimeScale, 10f));
                HighlightSpeedButton(botSpeed20Button, Mathf.Approximately(session.DevBestBotSelectedTimeScale, 20f));

                if (botPauseOnBuyButton != null)
                {
                    botPauseOnBuyButton.GetComponentInChildren<Text>().text = session.DevBestBotPauseAfterBuy
                        ? "PAUSE ON BUY: ON"
                        : "PAUSE ON BUY: OFF";
                    HighlightSpeedButton(botPauseOnBuyButton, session.DevBestBotPauseAfterBuy);
                }

                if (botStartStopButton != null)
                {
                    botStartStopButton.GetComponentInChildren<Text>().text = running
                        ? $"STOP BOT (ATTEMPT {session.DevBestBotAttemptCount})"
                        : "START BOT";
                    HighlightSpeedButton(botStartStopButton, running);
                }
            }

            if (botLiveFeedPanel != null)
            {
                botLiveFeedPanel.SetActive(running && !IsUpgradePanelOpen());
                if (botLiveFeedPanel.activeSelf)
                {
                    if (botLiveFeedText != null)
                    {
                        var header = session.DevBestBotWaitingForContinue
                            ? "[PAUSED AFTER UPGRADES — CLICK NEXT RUN]\n"
                            : string.Empty;
                        botLiveFeedText.text = header + session.DevBestBotLiveFeed;
                    }

                    if (botLiveNextButton != null)
                    {
                        botLiveNextButton.interactable = session.DevBestBotWaitingForContinue;
                        HighlightSpeedButton(botLiveNextButton, session.DevBestBotWaitingForContinue);
                    }

                    HighlightSpeedButton(botLiveSpeed1Button, Mathf.Approximately(session.DevBestBotSelectedTimeScale, 1f));
                    HighlightSpeedButton(botLiveSpeed5Button, Mathf.Approximately(session.DevBestBotSelectedTimeScale, 5f));
                    HighlightSpeedButton(botLiveSpeed20Button, Mathf.Approximately(session.DevBestBotSelectedTimeScale, 20f));
                }
            }
        }
    }
}
