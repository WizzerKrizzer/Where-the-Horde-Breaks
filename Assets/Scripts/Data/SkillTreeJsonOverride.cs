using System;
using System.Collections.Generic;
using UnityEngine;

namespace TowerDefense.Data
{
    /// <summary>
    /// Applies shared node pricing and rank definitions from Resources/SkillTreeNodes.json
    /// so C# runtime and Tools/Balance/tree.py stay synchronized from a single source of truth.
    /// </summary>
    public static class SkillTreeJsonOverride
    {
        [Serializable]
        private sealed class NodeTable
        {
            public NodeEntry[] nodes;
        }

        [Serializable]
        private sealed class NodeEntry
        {
            public string id;
            public int ranks;
            public int cost;
            public float growth;
            public string currency;
            public int[] costs;
            public string extra_currency;
            public int extra_cost;
            public int[] extra_costs;
            public string needs;
            public bool needs_max;
        }

        public static void ApplyTo(SkillTreeDefinition tree)
        {
            if (tree == null || tree.nodes == null)
            {
                return;
            }

            var asset = Resources.Load<TextAsset>("SkillTreeNodes");
            if (asset == null || string.IsNullOrWhiteSpace(asset.text))
            {
                return;
            }

            var table = JsonUtility.FromJson<NodeTable>(asset.text);
            if (table?.nodes == null || table.nodes.Length == 0)
            {
                return;
            }

            var byId = new Dictionary<string, NodeEntry>(table.nodes.Length, StringComparer.Ordinal);
            for (var i = 0; i < table.nodes.Length; i++)
            {
                var entry = table.nodes[i];
                if (entry != null && !string.IsNullOrEmpty(entry.id))
                {
                    byId[entry.id] = entry;
                }
            }

            for (var i = 0; i < tree.nodes.Length; i++)
            {
                var node = tree.nodes[i];
                if (node == null || string.IsNullOrEmpty(node.id) || !byId.TryGetValue(node.id, out var entry))
                {
                    continue;
                }

                if (entry.ranks > 0)
                {
                    node.maxRanks = entry.ranks;
                }

                if (entry.growth >= 1f)
                {
                    node.costGrowthMultiplier = entry.growth;
                }

                node.needsPrerequisitesMaxed = entry.needs_max;

                var currency = ParseCurrency(entry.currency);
                if (entry.costs != null && entry.costs.Length > 0)
                {
                    node.costs = new[] { new CurrencyAmount(currency, entry.costs[0]) };
                    node.rankCosts = entry.costs;
                }
                else if (entry.cost > 0)
                {
                    node.costs = new[] { new CurrencyAmount(currency, entry.cost) };
                    node.rankCosts = null;
                }

                if (entry.extra_costs != null && entry.extra_costs.Length > 0 && node.costs != null && node.costs.Length > 0)
                {
                    var extraCurrency = ParseCurrency(entry.extra_currency);
                    node.costs = new[] { node.costs[0], new CurrencyAmount(extraCurrency, entry.extra_costs[0]) };
                    node.rankExtraCosts = entry.extra_costs;
                }
                else if (entry.extra_cost > 0 && node.costs != null && node.costs.Length > 0)
                {
                    var extraCurrency = ParseCurrency(entry.extra_currency);
                    node.costs = new[] { node.costs[0], new CurrencyAmount(extraCurrency, entry.extra_cost) };
                    node.rankExtraCosts = null;
                }
                else
                {
                    node.rankExtraCosts = null;
                }
            }
        }

        private static CurrencyType ParseCurrency(string code)
        {
            return code switch
            {
                "VS" => CurrencyType.VictorySigil,
                "CS" => CurrencyType.ChallengeToken,
                "BC" => CurrencyType.BossCore,
                _ => CurrencyType.KillEssence
            };
        }
    }
}
