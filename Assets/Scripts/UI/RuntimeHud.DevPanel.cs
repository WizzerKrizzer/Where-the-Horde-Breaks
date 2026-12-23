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
        private Slider devSpeedSlider;

        private Text devSpeedValueText;

        private Button devRewardTestingButton;

        private Button devAutoActiveButton;

        private Button devBestBotButton;

        private Button devBestBotRunAllButton;

        private Button devBestBotModeButton;

        private Text devBestBotProfileText;

        private Button devBestBotSpeed20Button;

        private Button devBestBotSpeed30Button;

        private Button devBestBotSpeed40Button;

        private Button devBestBotSpeed50Button;

        private readonly Text[] devSaveSlotStatusTexts = new Text[4];

        private Button devToggleButton;

        private GameObject devAutoPurchasePanel;

        private Text devAutoPurchaseTitle;

        private Text devAutoPurchaseBody;

        private GameObject devBestBotReportPanel;

        private Text devBestBotReportBody;

        private Button devBestBotPurchasesButton;

        private GameObject devBestBotPurchasesDropdown;

        private RectTransform devBestBotPurchasesContent;

        private Text devBestBotPurchasesText;

        private bool devBestBotPurchasesExpanded;

        private GameObject devPanel;

        private bool devPanelVisible;

        private Button devLevelMapsButton;
        private Button devEnemyHpBarsButton;
        private Button devEnemyDmgTakenButton;
        private Button devEnemyDmgDealtButton;
        private Button devShamanHealsButton;
        private Button devAudioMuteButton;
        private Text devAudioVolumeText;
        private Button[] devAudioGroupButtons;

        private GameObject devLevelMapsDropdown;

        private bool devLevelMapsDropdownVisible;

        private void CreateDevAutoPurchasePanel(Transform parent)
        {
            devAutoPurchasePanel = CreatePanel("DevAutoPurchasePanel", parent, new Vector2(0f, 82f), new Vector2(470f, 170f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f));
            devAutoPurchaseTitle = CreateText("DevAutoPurchaseTitle", devAutoPurchasePanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 16);
            ConfigureCenteredRect(devAutoPurchaseTitle.GetComponent<RectTransform>(), new Vector2(0f, 140f), new Vector2(410f, 24f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f));
            devAutoPurchaseTitle.text = "AUTO LOOP PURCHASES";
            devAutoPurchaseTitle.color = PlaceholderPalette.Grey(.893f, 1f);
            devAutoPurchaseBody = CreateText("DevAutoPurchaseBody", devAutoPurchasePanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 11);
            ConfigureCenteredRect(devAutoPurchaseBody.GetComponent<RectTransform>(), new Vector2(0f, 70f), new Vector2(420f, 110f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f));
            devAutoPurchasePanel.SetActive(false);
        }

        private void CreateDevBestBotReportPanel(Transform parent)
        {
            devBestBotReportPanel = CreatePanel("DevBestBotReportPanel", parent, Vector2.zero, new Vector2(640f, 400f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            input.RegisterBlockingUiRect(devBestBotReportPanel.GetComponent<RectTransform>());
            var title = CreateText("DevBestBotReportTitle", devBestBotReportPanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 20);
            ConfigureCenteredRect(title.GetComponent<RectTransform>(), new Vector2(0f, 368f), new Vector2(590f, 30f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f));
            title.text = "BOT REPORT";
            title.color = PlaceholderPalette.Grey(.878f, 1f);
            devBestBotReportBody = CreateText("DevBestBotReportBody", devBestBotReportPanel.transform, Vector2.zero, TextAnchor.UpperLeft, 12);
            ConfigureCenteredRect(devBestBotReportBody.GetComponent<RectTransform>(), new Vector2(0f, 198f), new Vector2(590f, 310f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f));
            devBestBotReportBody.horizontalOverflow = HorizontalWrapMode.Wrap;
            devBestBotReportBody.verticalOverflow = VerticalWrapMode.Truncate;
            devBestBotPurchasesButton = CreateAnchoredButton("ToggleDevBestBotPurchases", devBestBotReportPanel.transform, "PURCHASES ▼", new Vector2(-92f, 22f), new Vector2(158f, 28f), new Vector2(0.5f, 0f), 12);
            devBestBotPurchasesButton.onClick.AddListener(ToggleDevBestBotPurchaseHistory);
            CreateAnchoredButton("CloseDevBestBotReport", devBestBotReportPanel.transform, "CLOSE", new Vector2(92f, 22f), new Vector2(158f, 28f), new Vector2(0.5f, 0f), 12)
                .onClick.AddListener(() =>
                {
                    devBestBotPurchasesExpanded = false;
                    session.DismissDevBestBotReport();
                });

            devBestBotPurchasesDropdown = CreatePanel("DevBestBotPurchasesDropdown", devBestBotReportPanel.transform, new Vector2(0f, 48f), new Vector2(600f, 300f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f));
            var purchaseTitle = CreateText("DevBestBotPurchasesTitle", devBestBotPurchasesDropdown.transform, Vector2.zero, TextAnchor.MiddleCenter, 14);
            ConfigureCenteredRect(purchaseTitle.GetComponent<RectTransform>(), new Vector2(0f, 276f), new Vector2(560f, 24f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f));
            purchaseTitle.text = "PURCHASE HISTORY BY ATTEMPT";
            purchaseTitle.color = PlaceholderPalette.Grey(.777f, 1f);

            var viewport = new GameObject("DevBestBotPurchasesViewport");
            viewport.transform.SetParent(devBestBotPurchasesDropdown.transform, false);
            var viewportRect = viewport.AddComponent<RectTransform>();
            ConfigureCenteredRect(viewportRect, new Vector2(0f, 139f), new Vector2(560f, 242f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f));
            viewport.AddComponent<RectMask2D>();
            var viewportImage = viewport.AddComponent<Image>();
            viewportImage.color = PlaceholderPalette.Grey(.021f, 0.88f);

            var contentObject = new GameObject("DevBestBotPurchasesContent");
            contentObject.transform.SetParent(viewport.transform, false);
            devBestBotPurchasesContent = contentObject.AddComponent<RectTransform>();
            devBestBotPurchasesContent.anchorMin = new Vector2(0f, 1f);
            devBestBotPurchasesContent.anchorMax = new Vector2(1f, 1f);
            devBestBotPurchasesContent.pivot = new Vector2(0.5f, 1f);
            devBestBotPurchasesContent.anchoredPosition = Vector2.zero;
            devBestBotPurchasesContent.sizeDelta = new Vector2(0f, 242f);

            devBestBotPurchasesText = CreateText("DevBestBotPurchasesText", devBestBotPurchasesContent, Vector2.zero, TextAnchor.UpperLeft, 11);
            var purchaseTextRect = devBestBotPurchasesText.GetComponent<RectTransform>();
            purchaseTextRect.anchorMin = new Vector2(0f, 1f);
            purchaseTextRect.anchorMax = new Vector2(1f, 1f);
            purchaseTextRect.pivot = new Vector2(0.5f, 1f);
            purchaseTextRect.anchoredPosition = new Vector2(0f, -8f);
            purchaseTextRect.sizeDelta = new Vector2(-20f, 226f);
            devBestBotPurchasesText.horizontalOverflow = HorizontalWrapMode.Wrap;
            devBestBotPurchasesText.verticalOverflow = VerticalWrapMode.Overflow;

            var purchaseScroll = devBestBotPurchasesDropdown.AddComponent<ScrollRect>();
            purchaseScroll.viewport = viewportRect;
            purchaseScroll.content = devBestBotPurchasesContent;
            purchaseScroll.horizontal = false;
            purchaseScroll.vertical = true;
            purchaseScroll.movementType = ScrollRect.MovementType.Clamped;
            purchaseScroll.scrollSensitivity = 28f;
            devBestBotPurchasesDropdown.SetActive(false);
            devBestBotReportPanel.SetActive(false);
        }

        private void CreateDevPanel(Transform parent)
        {
            devPanel = CreatePanel("DevWalletPanel", parent, new Vector2(-8f, -36f), new Vector2(230f, 344f), new Vector2(1f, 1f), new Vector2(1f, 1f));
            input.RegisterBlockingUiRect(devPanel.GetComponent<RectTransform>());
            var title = CreateText("DevTitle", devPanel.transform, Vector2.zero, TextAnchor.MiddleCenter, 13);
            ConfigureCenteredRect(title.GetComponent<RectTransform>(), new Vector2(0f, -14f), new Vector2(210f, 20f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            title.text = "DEV TOOLS";
            title.fontStyle = FontStyle.Bold;
            AddTopStripe(devPanel, PtOpen);

            var viewport = new GameObject("DevScrollViewport");
            viewport.transform.SetParent(devPanel.transform, false);
            var viewportRect = viewport.AddComponent<RectTransform>();
            ConfigureCenteredRect(viewportRect, new Vector2(0f, -188f), new Vector2(214f, 304f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            viewport.AddComponent<RectMask2D>();

            var content = new GameObject("DevScrollContent");
            content.transform.SetParent(viewport.transform, false);
            var contentRect = content.AddComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0.5f, 1f);
            contentRect.anchorMax = new Vector2(0.5f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.anchoredPosition = Vector2.zero;
            contentRect.sizeDelta = new Vector2(214f, 900f);

            var scrollRect = devPanel.AddComponent<ScrollRect>();
            scrollRect.viewport = viewportRect;
            scrollRect.content = contentRect;
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 28f;

            // Currencies by the amount typed in (user, 2026-12-01: as much as I choose, not 10000).
            // A negative amount takes away.
            var amountLabel = CreateText("DevAmountTitle", content.transform, Vector2.zero, TextAnchor.MiddleLeft, 11);
            ConfigureCenteredRect(amountLabel.GetComponent<RectTransform>(), new Vector2(-58f, -10f), new Vector2(62f, 24f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            amountLabel.text = "AMOUNT";
            var amountField = CreateIntegerField("DevAmountField", content.transform, new Vector2(30f, -10f), new Vector2(118f, 24f), "10");
            int TypedAmount() => int.TryParse(amountField.text, out var typed) ? typed : 0;
            CreateButton("AddKillEssence", content.transform, $"+ {FormatCurrencySymbol(CurrencyType.KillEssence)}", new Vector2(-45f, -38f), new Vector2(86f, 24f), 12)
                .onClick.AddListener(() => session.AddCurrency(CurrencyType.KillEssence, TypedAmount()));
            CreateButton("AddVictorySigil", content.transform, $"+ {FormatCurrencySymbol(CurrencyType.VictorySigil)}", new Vector2(45f, -38f), new Vector2(86f, 24f), 12)
                .onClick.AddListener(() => session.AddCurrency(CurrencyType.VictorySigil, TypedAmount()));
            CreateButton("AddChallengeToken", content.transform, $"+ {FormatCurrencySymbol(CurrencyType.ChallengeToken)}", new Vector2(-45f, -66f), new Vector2(86f, 24f), 12)
                .onClick.AddListener(() => session.AddCurrency(CurrencyType.ChallengeToken, TypedAmount()));
            CreateButton("AddBossCore", content.transform, $"+ {FormatCurrencySymbol(CurrencyType.BossCore)}", new Vector2(45f, -66f), new Vector2(86f, 24f), 12)
                .onClick.AddListener(() => session.AddCurrency(CurrencyType.BossCore, TypedAmount()));
            // The build as text on the clipboard, to paste into a chat (user, 2026-12-01).
            var copyBuild = CreateButton("CopyBuild", content.transform, "COPY BUILD", new Vector2(0f, -96f), new Vector2(178f, 24f), 12);
            copyBuild.onClick.AddListener(() =>
            {
                CopyBuildText();
                copyBuild.GetComponentInChildren<Text>().text = "COPIED - PASTE IT";
            });

            // Trimmed (user, 2026-11-26): the bot, the saves, rewards testing, auto resolve and PERF
            // are gone from here (F3 still shows PERF); SPAWN has its own panel.
            var speedLabel = CreateText("DevSpeedTitle", content.transform, Vector2.zero, TextAnchor.MiddleCenter, 11);
            ConfigureCenteredRect(speedLabel.GetComponent<RectTransform>(), new Vector2(0f, -130f), new Vector2(178f, 18f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            speedLabel.text = "TEST SPEED";
            CreateButton("DevSpeedReset", content.transform, "1", new Vector2(-76f, -156f), new Vector2(24f, 22f), 11)
                .onClick.AddListener(() => SetTestSpeed(1f));
            devSpeedSlider = CreateSlider("DevSpeedSlider", content.transform, new Vector2(-4f, -156f), new Vector2(112f, 18f), 0.1f, 20f, selectedTestSpeed);
            devSpeedSlider.onValueChanged.AddListener(SetTestSpeed);
            devSpeedValueText = CreateText("DevSpeedValue", content.transform, Vector2.zero, TextAnchor.MiddleRight, 11);
            ConfigureCenteredRect(devSpeedValueText.GetComponent<RectTransform>(), new Vector2(70f, -156f), new Vector2(36f, 22f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            SetTestSpeed(selectedTestSpeed);

            var testingLabel = CreateText("DevTestingTitle", content.transform, Vector2.zero, TextAnchor.MiddleCenter, 11);
            ConfigureCenteredRect(testingLabel.GetComponent<RectTransform>(), new Vector2(0f, -188f), new Vector2(178f, 18f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            testingLabel.text = "TESTING";
            devAutoActiveButton = CreateButton("DevAutoActive", content.transform, "AUTO ACTIVE: OFF", new Vector2(0f, -214f), new Vector2(178f, 24f), 11);
            devAutoActiveButton.onClick.AddListener(() =>
            {
                session.ToggleDevAutoActive();
                UpdateDevSpeedButtons();
            });
            devRewardTestingButton = CreateButton("DevRewardTesting", content.transform, "REWARDS: OFF", new Vector2(0f, -242f), new Vector2(178f, 24f), 11);
            devRewardTestingButton.onClick.AddListener(() =>
            {
                session.ToggleRewardTesting();
                UpdateDevSpeedButtons();
            });
            CreateButton("DevBotControl", content.transform, "BOT CONTROL (B)", new Vector2(0f, -270f), new Vector2(178f, 24f), 11)
                .onClick.AddListener(ToggleBotControlPanel);
            CreateButton("DevStopRun", content.transform, "STOP RUN", new Vector2(0f, -298f), new Vector2(178f, 24f), 11)
                .onClick.AddListener(() =>
                {
                    if (session.DevBestBotRunning)
                    {
                        session.StopDevBestBot();
                    }
                    else
                    {
                        session.ResetToPlanning();
                    }
                });

            devLevelMapsButton = CreateButton("DevLevelMaps", content.transform, "LEVEL MAPS", new Vector2(0f, -326f), new Vector2(178f, 24f), 11);
            devLevelMapsButton.onClick.AddListener(() => SetDevLevelMapsDropdownVisible(!devLevelMapsDropdownVisible));

            CreateButton("RefundUpgrades", content.transform, "RESET UPGRADES", new Vector2(0f, -362f), new Vector2(178f, 24f), 12)
                .onClick.AddListener(() => session.RefundAndResetUpgrades());
            CreateButton("ClearCurrencies", content.transform, "CLEAR CURRENCIES", new Vector2(0f, -390f), new Vector2(178f, 24f), 12)
                .onClick.AddListener(() => session.ClearCurrencies());
            CreateButton("ResetRewardProgress", content.transform, "RESET CLEAR REWARDS", new Vector2(0f, -418f), new Vector2(178f, 24f), 11)
                .onClick.AddListener(() => session.ClearLevelRewardProgress());

            var overlayLabel = CreateText("DevOverlayTitle", content.transform, Vector2.zero, TextAnchor.MiddleCenter, 11);
            ConfigureCenteredRect(overlayLabel.GetComponent<RectTransform>(), new Vector2(0f, -450f), new Vector2(178f, 18f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            overlayLabel.text = "COMBAT NUMBERS";
            devEnemyHpBarsButton = CreateButton("DevEnemyHpBars", content.transform, "ENEMY HP BARS: OFF", new Vector2(0f, -476f), new Vector2(178f, 24f), 10);
            devEnemyHpBarsButton.onClick.AddListener(() =>
            {
                CombatDebugOverlay.ShowEnemyHealthBars = !CombatDebugOverlay.ShowEnemyHealthBars;
                UpdateDevSpeedButtons();
            });
            devEnemyDmgTakenButton = CreateButton("DevEnemyDmgTaken", content.transform, "ENEMY DMG TAKEN: OFF", new Vector2(0f, -504f), new Vector2(178f, 24f), 10);
            devEnemyDmgTakenButton.onClick.AddListener(() =>
            {
                CombatDebugOverlay.ShowEnemyDamageTaken = !CombatDebugOverlay.ShowEnemyDamageTaken;
                UpdateDevSpeedButtons();
            });
            devEnemyDmgDealtButton = CreateButton("DevEnemyDmgDealt", content.transform, "ENEMY DMG DEALT: OFF", new Vector2(0f, -532f), new Vector2(178f, 24f), 10);
            devEnemyDmgDealtButton.onClick.AddListener(() =>
            {
                CombatDebugOverlay.ShowEnemyDamageDealt = !CombatDebugOverlay.ShowEnemyDamageDealt;
                UpdateDevSpeedButtons();
            });
            devShamanHealsButton = CreateButton("DevShamanHeals", content.transform, "SHAMAN HEALS: OFF", new Vector2(0f, -560f), new Vector2(178f, 24f), 10);
            devShamanHealsButton.onClick.AddListener(() =>
            {
                CombatDebugOverlay.ShowShamanHealing = !CombatDebugOverlay.ShowShamanHealing;
                UpdateDevSpeedButtons();
            });

            var audioLabel = CreateText("DevAudioLabel", content.transform, Vector2.zero, TextAnchor.MiddleCenter, 10);
            ConfigureCenteredRect(audioLabel.GetComponent<RectTransform>(), new Vector2(0f, -592f), new Vector2(178f, 18f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            audioLabel.text = "AUDIO & SFX";

            var volDownButton = CreateButton("DevVolDown", content.transform, "-", new Vector2(-68f, -618f), new Vector2(42f, 24f), 12);
            volDownButton.onClick.AddListener(() =>
            {
                GameAudio.MasterVolume = Mathf.Round(Mathf.Clamp01(GameAudio.MasterVolume - 0.1f) * 10f) / 10f;
                UpdateDevSpeedButtons();
            });
            devAudioVolumeText = CreateText("DevVolText", content.transform, Vector2.zero, TextAnchor.MiddleCenter, 10);
            ConfigureCenteredRect(devAudioVolumeText.GetComponent<RectTransform>(), new Vector2(0f, -618f), new Vector2(88f, 24f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f));
            var volUpButton = CreateButton("DevVolUp", content.transform, "+", new Vector2(68f, -618f), new Vector2(42f, 24f), 12);
            volUpButton.onClick.AddListener(() =>
            {
                GameAudio.MasterVolume = Mathf.Round(Mathf.Clamp01(GameAudio.MasterVolume + 0.1f) * 10f) / 10f;
                if (GameAudio.Muted && GameAudio.MasterVolume > 0f)
                {
                    GameAudio.Muted = false;
                }
                UpdateDevSpeedButtons();
            });

            devAudioMuteButton = CreateButton("DevAudioMute", content.transform, "AUDIO: ON", new Vector2(0f, -646f), new Vector2(178f, 24f), 10);
            devAudioMuteButton.onClick.AddListener(() =>
            {
                GameAudio.Muted = !GameAudio.Muted;
                UpdateDevSpeedButtons();
            });

            var audioGroups = GameAudio.DevAudioGroups;
            devAudioGroupButtons = new Button[audioGroups.Length];
            var audioY = -676f;
            for (var i = 0; i < audioGroups.Length; i++)
            {
                var groupIndex = i;
                var group = audioGroups[groupIndex];
                var btn = CreateButton($"DevSfx_{groupIndex}", content.transform, $"{group.Label}: ON", new Vector2(0f, audioY), new Vector2(178f, 22f), 10);
                btn.onClick.AddListener(() =>
                {
                    GameAudio.ToggleGroupMuted(GameAudio.DevAudioGroups[groupIndex]);
                    UpdateDevSpeedButtons();
                });
                devAudioGroupButtons[groupIndex] = btn;
                audioY -= 26f;
            }

            contentRect.sizeDelta = new Vector2(214f, Mathf.Abs(audioY) + 12f);
            // Last, so the open list draws over the buttons under it.
            CreateDevLevelMapsDropdown(content.transform);

            devPanelVisible = false;
            devPanel.SetActive(false);
            UpdateDevSaveSlotIndicators();
        }

        private void UpdateDevSaveSlotIndicators()
        {
            if (session == null)
            {
                return;
            }

            for (var slot = 1; slot <= 3; slot++)
            {
                var hasSave = session.HasDevSnapshot(slot);
                if (devSaveSlotStatusTexts[slot] != null)
                {
                    devSaveSlotStatusTexts[slot].text = hasSave ? "SAVED" : "EMPTY";
                    devSaveSlotStatusTexts[slot].color = hasSave ? PlaceholderPalette.Grey(.82f, 1f) : PlaceholderPalette.Grey(.85f, 0.72f);
                }

                if (devLoadSlotButtons[slot] != null)
                {
                    devLoadSlotButtons[slot].interactable = hasSave;
                }
            }
        }

        private void ToggleDevPanel()
        {
            devPanelVisible = !devPanelVisible;
            if (devPanelVisible)
            {
                CloseRightPanelsExceptDev();
            }
            if (!devPanelVisible)
            {
                SetDevLevelMapsDropdownVisible(false);
            }

            if (devPanelVisible)
            {
                UpdateDevSaveSlotIndicators();
            }

            if (devPanel != null)
            {
                devPanel.SetActive(devPanelVisible && !IsUpgradePanelOpen());
            }
        }

        private void CreateDevLevelMapsDropdown(Transform parent)
        {
            var levels = session.ListedLevels;
            var count = levels != null ? levels.Count : 0;
            var height = Mathf.Max(36f, count * 28f + 8f);
            devLevelMapsDropdown = CreatePanel(
                "DevLevelMapsDropdown",
                parent,
                new Vector2(0f, -314f),
                new Vector2(194f, height),
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f));

            for (var i = 0; i < count; i++)
            {
                var level = levels[i];
                var levelId = level.id;
                var button = CreateButton(
                    $"DevLoadLevel{i + 1}",
                    devLevelMapsDropdown.transform,
                    GetDevLevelMapLabel(level, i),
                    new Vector2(0f, -18f - i * 28f),
                    new Vector2(178f, 24f),
                    10);
                button.onClick.AddListener(() =>
                {
                    session.SelectLevel(levelId);
                    SetDevLevelMapsDropdownVisible(false);
                });
            }

            devLevelMapsDropdown.SetActive(false);
        }

        private void SetDevLevelMapsDropdownVisible(bool visible)
        {
            devLevelMapsDropdownVisible = visible && devLevelMapsDropdown != null;
            if (devLevelMapsDropdown == null)
            {
                return;
            }

            devLevelMapsDropdown.SetActive(devLevelMapsDropdownVisible);
            if (devLevelMapsDropdownVisible)
            {
                devLevelMapsDropdown.transform.SetAsLastSibling();
            }
        }

        private static string GetDevLevelMapLabel(LevelDefinition level, int index)
        {
            if (level == null)
            {
                return $"LEVEL {index + 1}";
            }

            return level.id switch
            {
                "level_02" => "LEVEL 2 - STONE GORGE",
                "test_lanes" => "TEST - CHOKE QUEUE",
                "level_02_1" => "TEST - THREE EXITS",
                "level_03" => "LEVEL 3",
                "level_04" => "LEVEL 4 - 10K TEST",
                "level_05" => "LEVEL 5 - 100K TEST",
                "level_06" => "LEVEL 6 - 90 DEG TEST",
                "level_07" => "LEVEL 7 - EXPLOSION TEST",
                _ => $"LEVEL {index + 1}"
            };
        }

        private void UpdateDevAutoPurchasePanel()
        {
            if (devAutoPurchasePanel == null || devAutoPurchaseTitle == null || devAutoPurchaseBody == null)
            {
                return;
            }

            var showBestBotPlanning = session.DevBestBotWaitingToStart;
            devAutoPurchasePanel.SetActive((session.DevAutoPurchaseWindowVisible || showBestBotPlanning) && !IsUpgradePanelOpen());
            if (!devAutoPurchasePanel.activeSelf)
            {
                return;
            }

            if (showBestBotPlanning)
            {
                devAutoPurchaseTitle.text = "BEST BOT PLANNING";
                devAutoPurchaseBody.text = $"{session.DevBestBotStatus}\nIsolated profile at {session.DevBestBotSelectedTimeScale:0}x speed.";
            }
            else
            {
                devAutoPurchaseTitle.text = "AUTO LOOP PURCHASES";
                devAutoPurchaseBody.text = $"Bought this run:\n{session.DevLastAutoPurchaseDetails}\nNext run starts in a moment.";
            }
        }

        private void UpdateDevBestBotReportPanel()
        {
            if (devBestBotReportPanel == null || devBestBotReportBody == null)
            {
                return;
            }

            devBestBotReportPanel.SetActive(session.DevBestBotReportAvailable && !IsUpgradePanelOpen());
            if (!devBestBotReportPanel.activeSelf)
            {
                devBestBotPurchasesExpanded = false;
                devBestBotPurchasesDropdown?.SetActive(false);
                return;
            }

            devBestBotReportBody.text = session.DevBestBotReport;
            if (devBestBotPurchasesButton != null)
            {
                devBestBotPurchasesButton.GetComponentInChildren<Text>().text = devBestBotPurchasesExpanded ? "PURCHASES ▲" : "PURCHASES ▼";
            }

            if (devBestBotPurchasesDropdown != null)
            {
                devBestBotPurchasesDropdown.SetActive(devBestBotPurchasesExpanded);
            }
        }

        private void ToggleDevBestBotPurchaseHistory()
        {
            devBestBotPurchasesExpanded = !devBestBotPurchasesExpanded;
            if (!devBestBotPurchasesExpanded || devBestBotPurchasesDropdown == null || devBestBotPurchasesText == null || devBestBotPurchasesContent == null)
            {
                devBestBotPurchasesDropdown?.SetActive(false);
                return;
            }

            devBestBotPurchasesDropdown.SetActive(true);
            devBestBotPurchasesText.text = session.DevBestBotPurchaseHistory;
            var preferredHeight = Mathf.Max(242f, devBestBotPurchasesText.preferredHeight + 20f);
            devBestBotPurchasesContent.sizeDelta = new Vector2(0f, preferredHeight);
            var textRect = devBestBotPurchasesText.GetComponent<RectTransform>();
            textRect.sizeDelta = new Vector2(-20f, preferredHeight - 16f);
            devBestBotPurchasesContent.anchoredPosition = Vector2.zero;
        }

        private void UpdateDevSpeedButtons()
        {
            if (!pausePanelVisible && !Mathf.Approximately(Time.timeScale, 0f))
            {
                selectedTestSpeed = Mathf.Clamp(Time.timeScale, 0.1f, 20f);
            }

            if (devSpeedSlider != null && !Mathf.Approximately(devSpeedSlider.value, selectedTestSpeed))
            {
                devSpeedSlider.SetValueWithoutNotify(selectedTestSpeed);
            }

            if (devSpeedValueText != null)
            {
                devSpeedValueText.text = $"{selectedTestSpeed:0.0}x";
            }

            HighlightToggleButton(devToggleButton, devPanelVisible);
            HighlightToggleButton(statsToggleButton, statsPanelVisible);
            HighlightToggleButton(codexToggleButton, codexPanelVisible);
            HighlightToggleButton(debugSpawnToggleButton, debugSpawnPanelVisible);
            if (devRewardTestingButton != null)
            {
                devRewardTestingButton.GetComponentInChildren<Text>().text = session.RewardTestingEnabled ? $"REWARDS x{session.RewardTestMultiplier}: ON" : "REWARDS: OFF";
                HighlightSpeedButton(devRewardTestingButton, session.RewardTestingEnabled);
            }
            if (devAutoActiveButton != null)
            {
                devAutoActiveButton.GetComponentInChildren<Text>().text = session.DevAutoActiveEnabled ? "AUTO ACTIVE: ON" : "AUTO ACTIVE: OFF";
                HighlightSpeedButton(devAutoActiveButton, session.DevAutoActiveEnabled);
            }
            if (devEnemyHpBarsButton != null)
            {
                devEnemyHpBarsButton.GetComponentInChildren<Text>().text = CombatDebugOverlay.ShowEnemyHealthBars ? "ENEMY HP BARS: ON" : "ENEMY HP BARS: OFF";
                HighlightSpeedButton(devEnemyHpBarsButton, CombatDebugOverlay.ShowEnemyHealthBars);
            }
            if (devEnemyDmgTakenButton != null)
            {
                devEnemyDmgTakenButton.GetComponentInChildren<Text>().text = CombatDebugOverlay.ShowEnemyDamageTaken ? "ENEMY DMG TAKEN: ON" : "ENEMY DMG TAKEN: OFF";
                HighlightSpeedButton(devEnemyDmgTakenButton, CombatDebugOverlay.ShowEnemyDamageTaken);
            }
            if (devEnemyDmgDealtButton != null)
            {
                devEnemyDmgDealtButton.GetComponentInChildren<Text>().text = CombatDebugOverlay.ShowEnemyDamageDealt ? "ENEMY DMG DEALT: ON" : "ENEMY DMG DEALT: OFF";
                HighlightSpeedButton(devEnemyDmgDealtButton, CombatDebugOverlay.ShowEnemyDamageDealt);
            }
            if (devShamanHealsButton != null)
            {
                devShamanHealsButton.GetComponentInChildren<Text>().text = CombatDebugOverlay.ShowShamanHealing ? "SHAMAN HEALS: ON" : "SHAMAN HEALS: OFF";
                HighlightSpeedButton(devShamanHealsButton, CombatDebugOverlay.ShowShamanHealing);
            }
            if (devAudioVolumeText != null)
            {
                var pct = Mathf.RoundToInt(GameAudio.MasterVolume * 100f);
                devAudioVolumeText.text = GameAudio.Muted ? $"VOL: {pct}% (M)" : $"VOL: {pct}%";
            }
            if (devAudioMuteButton != null)
            {
                var active = !GameAudio.Muted && GameAudio.MasterVolume > 0.0001f;
                devAudioMuteButton.GetComponentInChildren<Text>().text = active ? "AUDIO: ON" : "AUDIO: MUTED";
                HighlightSpeedButton(devAudioMuteButton, active);
            }
            if (devAudioGroupButtons != null)
            {
                var audioGroups = GameAudio.DevAudioGroups;
                for (var i = 0; i < devAudioGroupButtons.Length && i < audioGroups.Length; i++)
                {
                    var btn = devAudioGroupButtons[i];
                    if (btn == null)
                    {
                        continue;
                    }

                    var on = !GameAudio.IsGroupMuted(audioGroups[i]);
                    btn.GetComponentInChildren<Text>().text = on ? $"{audioGroups[i].Label}: ON" : $"{audioGroups[i].Label}: OFF";
                    HighlightSpeedButton(btn, on);
                }
            }
            if (devBestBotButton != null)
            {
                devBestBotButton.GetComponentInChildren<Text>().text = session.DevBestBotRunning
                    ? $"STOP ({session.DevBestBotAttemptCount})"
                    : "START";
                HighlightSpeedButton(devBestBotButton, session.DevBestBotRunning);
            }
            if (devBestBotRunAllButton != null)
            {
                devBestBotRunAllButton.GetComponentInChildren<Text>().text = session.DevBestBotRunAll ? "RUNNING ALL" : "RUN ALL 6";
                HighlightSpeedButton(devBestBotRunAllButton, session.DevBestBotRunAll);
                devBestBotRunAllButton.interactable = !session.DevBestBotRunning;
            }
            if (devBestBotModeButton != null)
            {
                devBestBotModeButton.GetComponentInChildren<Text>().text = $"{session.DevBestBotRunModeName.ToUpperInvariant()} → {session.DevBestBotTargetLevelName.ToUpperInvariant()}";
                devBestBotModeButton.interactable = !session.DevBestBotRunning;
                HighlightSpeedButton(devBestBotModeButton, session.DevBestBotRunModeName == "Campaign");
            }
            if (devBestBotProfileText != null)
            {
                devBestBotProfileText.text = $"BOT: {session.DevBestBotSelectedProfileName.ToUpperInvariant()}";
                devBestBotProfileText.color = session.DevBestBotRunning ? PlaceholderPalette.Grey(.783f, 1f) : Color.white;
            }
            HighlightSpeedButton(devBestBotSpeed20Button, Mathf.Approximately(session.DevBestBotSelectedTimeScale, 20f));
            HighlightSpeedButton(devBestBotSpeed30Button, Mathf.Approximately(session.DevBestBotSelectedTimeScale, 30f));
            HighlightSpeedButton(devBestBotSpeed40Button, Mathf.Approximately(session.DevBestBotSelectedTimeScale, 40f));
            HighlightSpeedButton(devBestBotSpeed50Button, Mathf.Approximately(session.DevBestBotSelectedTimeScale, 50f));
        }

    }
}
