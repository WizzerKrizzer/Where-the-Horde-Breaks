using System.Collections.Generic;
using System.Linq;
using TowerDefense.Data;
using TowerDefense.Save;

namespace TowerDefense.Progression
{
    public sealed class ProgressionService
    {
        private readonly SkillTreeDefinition tree;
        private readonly PlayerProfile profile;

        public ProgressionService(SkillTreeDefinition skillTree, PlayerProfile playerProfile)
        {
            tree = skillTree;
            profile = playerProfile;
            RefundRanksAboveMax();
        }

        // A node made shorter after it was bought (user, 2026-11-23: Heavier Stones 10 ranks to 8):
        // the ranks past its new maximum are sold back at what they cost.
        private void RefundRanksAboveMax()
        {
            if (tree?.nodes == null || profile?.purchasedUpgradeIds == null)
            {
                return;
            }

            foreach (var node in tree.nodes)
            {
                if (node == null || node.startsUnlocked)
                {
                    continue;
                }

                var maxRank = GetMaxRank(node);
                var owned = profile.purchasedUpgradeIds.Count(id => id == node.id);
                while (owned > maxRank && maxRank > 0)
                {
                    owned--;
                    if (node.costs != null)
                    {
                        foreach (var cost in ScaleCosts(node, owned))
                        {
                            profile.AddCurrency(cost.currency, cost.amount);
                        }
                    }

                    profile.purchasedUpgradeIds.RemoveAt(profile.purchasedUpgradeIds.LastIndexOf(node.id));
                }
            }
        }

        public bool IsPurchased(string nodeId)
        {
            return GetPurchasedRank(nodeId) > 0;
        }

        public int GetPurchasedRank(string nodeId)
        {
            var node = FindNode(nodeId);
            if (node != null && node.startsUnlocked)
            {
                return GetMaxRank(node);
            }

            return profile.purchasedUpgradeIds.Count(id => id == nodeId);
        }

        public int GetMaxRank(string nodeId)
        {
            var node = FindNode(nodeId);
            return GetMaxRank(node);
        }

        // A challenge's fixed setup (user, 2026-11-19): nothing can be bought or refunded.
        public bool ReadOnly { get; set; }

        // A challenge's rule may forbid some upgrades (user, 2026-11-19: no 4th tower in Small Outpost).
        public System.Func<SkillNodeDefinition, bool> IsNodeBlocked { get; set; }
        public System.Func<SkillNodeDefinition, bool> IsNodeAvailable { get; set; }
        public System.Func<SkillNodeDefinition, bool> IsNodeRefundBlocked { get; set; }

        public bool CanPurchase(string nodeId)
        {
            if (ReadOnly)
            {
                return false;
            }

            var node = FindNode(nodeId);
            if (node == null || node.startsUnlocked || GetPurchasedRank(nodeId) >= GetMaxRank(node))
            {
                return false;
            }

            if (IsNodeBlocked != null && IsNodeBlocked(node))
            {
                return false;
            }

            if (IsNodeAvailable != null && !IsNodeAvailable(node))
            {
                return false;
            }

            if (!PrerequisitesMet(node))
            {
                return false;
            }

            var currentCosts = GetCurrentCosts(nodeId);
            return currentCosts == null || currentCosts.All(cost => profile.GetCurrency(cost.currency) >= cost.amount);
        }

        public bool TryPurchase(string nodeId)
        {
            if (!CanPurchase(nodeId))
            {
                return false;
            }

            var node = FindNode(nodeId);
            var currentCosts = GetCurrentCosts(nodeId);
            if (currentCosts != null)
            {
                foreach (var cost in currentCosts)
                {
                    profile.TrySpend(cost);
                }
            }

            profile.purchasedUpgradeIds.Add(nodeId);
            return true;
        }

        // A prerequisite is met when it is bought, or, for a node that needs them maxed, when it has
        // all its ranks (user, 2026-12-01: the second chance window opens after the first is full).
        public bool PrerequisitesMet(SkillNodeDefinition node)
        {
            if (node?.prerequisiteNodeIds == null)
            {
                return true;
            }

            foreach (var id in node.prerequisiteNodeIds)
            {
                var prerequisite = FindNode(id);
                if (!IsPurchased(id) ||
                    (node.needsPrerequisitesMaxed && prerequisite != null && GetPurchasedRank(id) < GetMaxRank(prerequisite)))
                {
                    return false;
                }
            }

            return true;
        }

        public bool CanRefundLatestRank(string nodeId)
        {
            if (ReadOnly)
            {
                return false;
            }

            var node = FindNode(nodeId);
            var currentRank = GetPurchasedRank(nodeId);
            if (node == null || node.startsUnlocked || currentRank <= 0 ||
                (IsNodeRefundBlocked != null && IsNodeRefundBlocked(node)))
            {
                return false;
            }

            var dependents = CollectDependentPurchasedNodes(nodeId, onlyWhenDroppedByOneRank: true, currentRank);
            for (var i = 0; i < dependents.Count; i++)
            {
                var depNode = FindNode(dependents[i]);
                if (depNode != null && IsNodeRefundBlocked != null && IsNodeRefundBlocked(depNode))
                {
                    return false;
                }
            }

            return true;
        }

        public bool TryRefundLatestRank(string nodeId, List<string> refundedNodeIds = null)
        {
            if (!CanRefundLatestRank(nodeId))
            {
                return false;
            }

            var currentRank = GetPurchasedRank(nodeId);
            var dependents = CollectDependentPurchasedNodes(nodeId, onlyWhenDroppedByOneRank: true, currentRank);
            for (var i = dependents.Count - 1; i >= 0; i--)
            {
                RefundAllRanksInternal(dependents[i], refundedNodeIds);
            }

            return RefundSingleRankInternal(nodeId, refundedNodeIds);
        }

        public bool CanRefundBranch(string nodeId)
        {
            if (ReadOnly)
            {
                return false;
            }

            var node = FindNode(nodeId);
            if (node == null)
            {
                return false;
            }

            var refundSelf = !node.startsUnlocked && GetPurchasedRank(nodeId) > 0;
            if (refundSelf && IsNodeRefundBlocked != null && IsNodeRefundBlocked(node))
            {
                return false;
            }

            var dependents = CollectDependentPurchasedNodes(nodeId, onlyWhenDroppedByOneRank: false, GetPurchasedRank(nodeId));
            if (!refundSelf && dependents.Count == 0)
            {
                return false;
            }

            for (var i = 0; i < dependents.Count; i++)
            {
                var depNode = FindNode(dependents[i]);
                if (depNode != null && IsNodeRefundBlocked != null && IsNodeRefundBlocked(depNode))
                {
                    return false;
                }
            }

            return true;
        }

        public bool TryRefundBranch(string nodeId, List<string> refundedNodeIds = null)
        {
            if (!CanRefundBranch(nodeId))
            {
                return false;
            }

            var node = FindNode(nodeId);
            var dependents = CollectDependentPurchasedNodes(nodeId, onlyWhenDroppedByOneRank: false, GetPurchasedRank(nodeId));
            var refundedAny = false;
            for (var i = dependents.Count - 1; i >= 0; i--)
            {
                refundedAny |= RefundAllRanksInternal(dependents[i], refundedNodeIds);
            }

            if (node != null && !node.startsUnlocked)
            {
                refundedAny |= RefundAllRanksInternal(nodeId, refundedNodeIds);
            }

            return refundedAny;
        }

        private List<string> CollectDependentPurchasedNodes(string rootId, bool onlyWhenDroppedByOneRank, int rootCurrentRank)
        {
            var result = new List<string>();
            if (tree?.nodes == null || string.IsNullOrEmpty(rootId))
            {
                return result;
            }

            var visited = new HashSet<string> { rootId };
            var queue = new Queue<string>();

            for (var i = 0; i < tree.nodes.Length; i++)
            {
                var other = tree.nodes[i];
                if (other == null || other.startsUnlocked || other.prerequisiteNodeIds == null ||
                    !other.prerequisiteNodeIds.Contains(rootId) || !IsPurchased(other.id))
                {
                    continue;
                }

                if (onlyWhenDroppedByOneRank && rootCurrentRank > 1 && !other.needsPrerequisitesMaxed)
                {
                    continue;
                }

                if (visited.Add(other.id))
                {
                    result.Add(other.id);
                    queue.Enqueue(other.id);
                }
            }

            while (queue.Count > 0)
            {
                var parentId = queue.Dequeue();
                for (var i = 0; i < tree.nodes.Length; i++)
                {
                    var other = tree.nodes[i];
                    if (other == null || other.startsUnlocked || other.prerequisiteNodeIds == null ||
                        !other.prerequisiteNodeIds.Contains(parentId) || !IsPurchased(other.id))
                    {
                        continue;
                    }

                    if (visited.Add(other.id))
                    {
                        result.Add(other.id);
                        queue.Enqueue(other.id);
                    }
                }
            }

            return result;
        }

        private bool RefundAllRanksInternal(string nodeId, List<string> refundedNodeIds)
        {
            var refundedAny = false;
            while (GetPurchasedRank(nodeId) > 0 && RefundSingleRankInternal(nodeId, refundedNodeIds))
            {
                refundedAny = true;
            }

            return refundedAny;
        }

        private bool RefundSingleRankInternal(string nodeId, List<string> refundedNodeIds)
        {
            var node = FindNode(nodeId);
            var currentRank = GetPurchasedRank(nodeId);
            if (node == null || node.startsUnlocked || currentRank <= 0)
            {
                return false;
            }

            var refundedRank = currentRank - 1;
            var costs = ScaleCosts(node, refundedRank);
            var purchaseIndex = profile.purchasedUpgradeIds.LastIndexOf(nodeId);
            if (purchaseIndex < 0)
            {
                return false;
            }

            foreach (var cost in costs)
            {
                profile.AddCurrency(cost.currency, cost.amount);
            }

            profile.purchasedUpgradeIds.RemoveAt(purchaseIndex);
            refundedNodeIds?.Add(nodeId);
            return true;
        }

        public SkillNodeDefinition[] GetNodes()
        {
            return tree.nodes ?? System.Array.Empty<SkillNodeDefinition>();
        }

        public CurrencyAmount[] GetCurrentCosts(string nodeId)
        {
            var node = FindNode(nodeId);
            if (node?.costs == null)
            {
                return System.Array.Empty<CurrencyAmount>();
            }

            return ScaleCosts(node, GetPurchasedRank(nodeId));
        }

        public void RefundAndResetPurchasedUpgrades()
        {
            if (ReadOnly)
            {
                return;
            }

            var purchaseCounts = profile.purchasedUpgradeIds.GroupBy(id => id);
            foreach (var purchaseCount in purchaseCounts)
            {
                var node = FindNode(purchaseCount.Key);
                if (node?.costs == null)
                {
                    continue;
                }

                for (var rank = 0; rank < purchaseCount.Count(); rank++)
                {
                    var costs = ScaleCosts(node, rank);
                    foreach (var cost in costs)
                    {
                        profile.AddCurrency(cost.currency, cost.amount);
                    }
                }
            }

            profile.purchasedUpgradeIds.Clear();
        }

        public float GetEffectTotal(UpgradeEffectType type, string targetId = null)
        {
            var total = 0f;
            var firstRankSeen = new HashSet<string>();
            foreach (var nodeId in profile.purchasedUpgradeIds)
            {
                var node = FindNode(nodeId);
                if (node == null || node.startsUnlocked)
                {
                    continue;
                }

                total += SumEffect(node, type, targetId, 1, firstRankSeen.Add(nodeId));
            }

            // A node that starts unlocked is owned at every rank without being bought (the Slingers
            // and the rock at the start of the game).
            if (tree.nodes != null)
            {
                foreach (var node in tree.nodes)
                {
                    if (node != null && node.startsUnlocked)
                    {
                        total += SumEffect(node, type, targetId, GetMaxRank(node), true);
                    }
                }
            }

            return total;
        }

        private static float SumEffect(SkillNodeDefinition node, UpgradeEffectType type, string targetId, int ranks, bool includeFirstRank)
        {
            var total = 0f;
            if (node.effects == null || ranks <= 0)
            {
                return total;
            }

            foreach (var effect in node.effects)
            {
                if (effect.type == type && (string.IsNullOrEmpty(effect.targetId) || effect.targetId == targetId))
                {
                    if (includeFirstRank && effect.firstRankValue != 0f)
                    {
                        total += effect.firstRankValue + effect.value * (ranks - 1);
                    }
                    else
                    {
                        total += effect.value * ranks;
                    }
                }
            }

            return total;
        }

        private static int GetMaxRank(SkillNodeDefinition node)
        {
            return node == null ? 0 : System.Math.Max(1, node.maxRanks);
        }

        // A node may set the first cost's price for some ranks (user, 2026-11-19: the 5th and 6th
        // towers and the last two Gatherers are cheaper than the growth formula would make them).
        private static CurrencyAmount[] ScaleCosts(SkillNodeDefinition node, int purchasedRank)
        {
            var scaled = ScaleCosts(node.costs, node.costGrowthMultiplier, purchasedRank);
            // A special (user, 2026-11-19): Challenge Sigils only unlock it; its next ranks cost Kill Essence.
            if (purchasedRank >= 1 && node.laterRankCost.amount > 0)
            {
                var growth = System.Math.Pow(System.Math.Max(1f, node.laterRankGrowth), purchasedRank - 1);
                scaled = new[] { new CurrencyAmount(node.laterRankCost.currency, System.Math.Max(1, (int)System.Math.Ceiling(node.laterRankCost.amount * growth))) };
            }

            if (scaled.Length > 0 && node.rankCosts != null && purchasedRank >= 0 &&
                purchasedRank < node.rankCosts.Length && node.rankCosts[purchasedRank] > 0)
            {
                scaled[0] = new CurrencyAmount(scaled[0].currency, node.rankCosts[purchasedRank]);
            }

            if (scaled.Length > 1 && node.rankExtraCosts != null && purchasedRank >= 0 &&
                purchasedRank < node.rankExtraCosts.Length && node.rankExtraCosts[purchasedRank] > 0)
            {
                scaled[1] = new CurrencyAmount(scaled[1].currency, node.rankExtraCosts[purchasedRank]);
            }

            return scaled;
        }

        private static CurrencyAmount[] ScaleCosts(CurrencyAmount[] baseCosts, float growthMultiplier, int purchasedRank)
        {
            if (baseCosts == null || baseCosts.Length == 0)
            {
                return System.Array.Empty<CurrencyAmount>();
            }

            var multiplier = (float)System.Math.Pow(System.Math.Max(1f, growthMultiplier), System.Math.Max(0, purchasedRank));
            var scaled = new CurrencyAmount[baseCosts.Length];
            for (var i = 0; i < baseCosts.Length; i++)
            {
                scaled[i] = new CurrencyAmount(baseCosts[i].currency, System.Math.Max(1, (int)System.Math.Ceiling(baseCosts[i].amount * multiplier)));
            }

            return scaled;
        }

        private SkillNodeDefinition FindNode(string nodeId)
        {
            return tree.nodes?.FirstOrDefault(node => node.id == nodeId);
        }
    }
}
