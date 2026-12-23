using System.Collections.Generic;
using System.Linq;
using System.Text;
using TowerDefense.Data;
using UnityEngine;

namespace TowerDefense.UI
{
    // COPY BUILD in the DEV panel (user, 2026-12-01): the build as text on the clipboard, to paste
    // into a chat instead of sending pictures of the skill tree.
    public sealed partial class RuntimeHud
    {
        private string BuildAsText()
        {
            var profile = session.Profile;
            var text = new StringBuilder();
            text.AppendLine("BUILD");

            foreach (var record in profile.levelProgress)
            {
                var won = record.firstVictoryAttempt > 0 ? $"first win on try {record.firstVictoryAttempt}" : "not won yet";
                var equiv = record.testSessionEquivalentAttempts > record.testSessionAttempts
                    ? $" (equiv {record.testSessionEquivalentAttempts} tries" +
                      (record.testSessionFirstVictoryEquivalentAttempt > 0
                          ? $", first win ~try {record.testSessionFirstVictoryEquivalentAttempt})"
                          : ")")
                    : string.Empty;
                text.AppendLine($"{record.levelId}: {record.attempts} tries, {record.victories} wins, {won}{equiv}");
            }

            if (session.RewardTestMultiplier > 1)
            {
                text.AppendLine($"Reward multiplier: x{session.RewardTestMultiplier}");
            }

            if (profile.completedChallengeIds.Count > 0)
            {
                text.AppendLine($"Challenges done: {string.Join(", ", profile.completedChallengeIds)}");
            }

            text.AppendLine($"Left: {profile.GetCurrency(CurrencyType.KillEssence)} Kill Essence, " +
                            $"{profile.GetCurrency(CurrencyType.VictorySigil)} Victory Sigil, " +
                            $"{profile.GetCurrency(CurrencyType.ChallengeToken)} Challenge Sigil");

            foreach (var layout in profile.towerLayouts)
            {
                var counts = layout.placements.GroupBy(p => p.towerId).Select(g => $"{g.Key} x{g.Count()}");
                text.AppendLine($"Towers on {layout.levelId}: {string.Join(", ", counts)}");
            }

            // Bought nodes: the Victory Sigil towers, the Challenge Sigil specials, then the Kill Essence ranks.
            var victory = new List<string>();
            var sigil = new List<string>();
            var essence = new List<string>();
            foreach (var node in session.UpgradeNodes)
            {
                var rank = session.GetUpgradeRank(node.id);
                if (rank <= 0 || node.startsUnlocked)
                {
                    continue;
                }

                var currency = node.costs != null && node.costs.Length > 0 ? node.costs[0].currency : CurrencyType.KillEssence;
                var line = $"{node.displayName} [{node.id}] {rank}/{Mathf.Max(1, node.maxRanks)}";
                (currency == CurrencyType.KillEssence ? essence : currency == CurrencyType.VictorySigil ? victory : sigil).Add(line);
            }

            text.AppendLine($"Victory Sigil nodes: {(victory.Count > 0 ? string.Join("; ", victory) : "none")}");
            text.AppendLine($"Challenge Sigil nodes: {(sigil.Count > 0 ? string.Join("; ", sigil) : "none")}");
            text.AppendLine($"Kill Essence nodes: {(essence.Count > 0 ? string.Join("; ", essence) : "none")}");
            if (profile.purchaseLog != null && profile.purchaseLog.Count > 0)
            {
                text.AppendLine("Purchase order:");
                foreach (var entry in profile.purchaseLog)
                {
                    text.AppendLine($"  {entry}");
                }
            }
            return text.ToString();
        }

        private void CopyBuildText()
        {
            GUIUtility.systemCopyBuffer = BuildAsText();
        }
    }
}
