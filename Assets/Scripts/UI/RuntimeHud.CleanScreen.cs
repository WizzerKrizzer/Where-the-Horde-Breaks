using UnityEngine;

namespace TowerDefense.UI
{
    // F11, a clean screen (user, 2026-11-26): only the map and the mouse. The shortcuts still work,
    // and a panel opened with one (U, G, Tab, P, F3, Esc, `) shows as usual.
    public sealed partial class RuntimeHud
    {
        private bool cleanScreen;

        public bool CleanScreen => cleanScreen;

        private void ToggleCleanScreen()
        {
            cleanScreen = !cleanScreen;
            if (!cleanScreen && !IsUpgradePanelOpen())
            {
                SetChromeVisible(true);
                activeWeaponSlot?.SetActive(true);
            }
        }

        // Run last in Update, after the parts that switch themselves on each frame.
        private void ApplyCleanScreen()
        {
            if (!cleanScreen)
            {
                return;
            }

            statusCard?.SetActive(false);
            towerCard?.SetActive(false);
            challengeCard?.SetActive(false);
            challengeDetailCard?.SetActive(false);
            activeWeaponSlot?.SetActive(false);
            startBattleButton?.gameObject.SetActive(false);
            if (fpsText != null)
            {
                fpsText.gameObject.SetActive(false);
            }

            foreach (var button in menuButtons)
            {
                button?.gameObject.SetActive(false);
            }
        }
    }
}
