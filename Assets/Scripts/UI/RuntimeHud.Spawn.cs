using UnityEngine;
using UnityEngine.UI;

namespace TowerDefense.UI
{
    // SPAWN, its own panel (user, 2026-11-26): goblins and brutes can be sent down the road before
    // the battle too, to try the towers on them. Before the battle they pay nothing and cost no lives.
    public sealed partial class RuntimeHud
    {
        private const float SpawnPanelWidth = 240f;

        private void CreateDebugSpawnPanel(Transform parent)
        {
            debugSpawnPanel = CreatePanel("DebugSpawnPanel", parent, new Vector2(-8f, -36f), new Vector2(SpawnPanelWidth, 120f), new Vector2(1f, 1f), new Vector2(1f, 1f));
            input.RegisterBlockingUiRect(debugSpawnPanel.GetComponent<RectTransform>());
            AddTopStripe(debugSpawnPanel, HudHard);
            debugSpawnPanelVisible = false;
            debugSpawnPanel.SetActive(false);
        }

        private void RebuildDebugSpawnPanel()
        {
            if (debugSpawnPanel == null)
            {
                return;
            }

            for (var i = debugSpawnPanel.transform.childCount - 1; i >= 0; i--)
            {
                var child = debugSpawnPanel.transform.GetChild(i);
                if (child.name != "TopStripe")
                {
                    Destroy(child.gameObject);
                }
            }

            var root = debugSpawnPanel.transform;
            PtLabel(root, 12f, 10f, SpawnPanelWidth - 24f, 18f, "SPAWN", 13, PtText, TextAnchor.MiddleLeft, true);
            PtLabel(root, 12f, 28f, SpawnPanelWidth - 24f, 24f,
                "Works before the battle too: no rewards and no lives lost then.", 8, PtDim, TextAnchor.UpperLeft);

            var y = 56f;
            var spawnable = session.GetDebugSpawnableEnemies();
            if (spawnable.Count == 0)
            {
                PtLabel(root, 12f, y, SpawnPanelWidth - 24f, 20f, "No enemies on this level.", 10, PtDim, TextAnchor.MiddleLeft);
                y += 24f;
            }

            foreach (var enemy in spawnable)
            {
                var captured = enemy;
                PtBox(root, 8f, y, SpawnPanelWidth - 16f, 24f, PtCard);
                PtLabel(root, 16f, y, SpawnPanelWidth - 120f, 24f, enemy.displayName, 10, PtText, TextAnchor.MiddleLeft, true);
                PtButton(root, $"Spawn1_{enemy.id}", SpawnPanelWidth - 104f, y + 2f, 40f, 20f, "+1", 9, PtButtonFill)
                    .onClick.AddListener(() => session.SpawnDebugEnemy(captured));
                PtButton(root, $"Spawn10_{enemy.id}", SpawnPanelWidth - 58f, y + 2f, 46f, 20f, "+10", 9, PtButtonFill)
                    .onClick.AddListener(() =>
                    {
                        for (var n = 0; n < 10; n++)
                        {
                            session.SpawnDebugEnemy(captured);
                        }
                    });
                y += 28f;
            }

            // Before the battle, clear the road again.
            PtButton(root, "SpawnClear", 8f, y + 4f, SpawnPanelWidth - 16f, 22f, "CLEAR THE ROAD", 9, new Color32(110, 42, 38, 255))
                .onClick.AddListener(() =>
                {
                    if (session.IsPlanning)
                    {
                        session.ResetToPlanning();
                    }
                });
            y += 32f;
            debugSpawnPanel.GetComponent<RectTransform>().sizeDelta = new Vector2(SpawnPanelWidth, y + 4f);
        }
    }
}
