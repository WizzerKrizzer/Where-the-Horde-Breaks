using System.Collections;
using System.Reflection;
using NUnit.Framework;
using TowerDefense.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TowerDefense.Tests
{
    /// <summary>
    /// F11 clears the screen (user, 2026-11-26): no HUD shows, but a panel opened with its key does,
    /// and F11 again brings the HUD back.
    /// </summary>
    public sealed class HudCleanScreenTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        [UnityTest, Timeout(120000)]
        public IEnumerator CleanScreen_HidesTheHudButKeysStillOpenPanels()
        {
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            var hud = Object.FindFirstObjectByType<RuntimeHud>();
            var statusCard = (GameObject)typeof(RuntimeHud).GetField("statusCard", Private).GetValue(hud);
            var statsPanel = (GameObject)typeof(RuntimeHud).GetField("statsPanel", Private).GetValue(hud);
            var startBattle = (UnityEngine.UI.Button)typeof(RuntimeHud).GetField("startBattleButton", Private).GetValue(hud);
            Assert.That(statusCard.activeSelf, Is.True);

            Invoke(hud, "ToggleCleanScreen");
            yield return null;
            Assert.That(statusCard.activeSelf, Is.False, "The level card should be hidden.");
            Assert.That(startBattle.gameObject.activeSelf, Is.False, "START BATTLE should be hidden.");
            foreach (var text in hud.GetComponentsInChildren<UnityEngine.UI.Text>(false))
            {
                Assert.That(string.IsNullOrWhiteSpace(text.text), Is.True, $"\"{text.text}\" ({text.name}) still shows.");
            }

            Invoke(hud, "ToggleStatsPanel");
            yield return null;
            Assert.That(statsPanel.activeSelf, Is.True, "Tab should still open the stats.");
            Invoke(hud, "ToggleStatsPanel");

            Invoke(hud, "ToggleCleanScreen");
            yield return null;
            Assert.That(statusCard.activeSelf, Is.True, "F11 again should bring the HUD back.");
            Assert.That(startBattle.gameObject.activeSelf, Is.True);
        }

        private static void Invoke(RuntimeHud hud, string method)
        {
            typeof(RuntimeHud).GetMethod(method, Private).Invoke(hud, null);
        }
    }
}
