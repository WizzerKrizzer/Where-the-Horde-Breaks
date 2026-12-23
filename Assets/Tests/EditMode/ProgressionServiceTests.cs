using NUnit.Framework;
using TowerDefense.Data;
using TowerDefense.Progression;
using TowerDefense.Save;
using UnityEngine;

namespace TowerDefense.Tests
{
    public sealed class ProgressionServiceTests
    {
        [Test]
        public void TryPurchase_RequiresPrerequisite()
        {
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    id = "core",
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 10) }
                },
                new SkillNodeDefinition
                {
                    id = "tower_limit",
                    prerequisiteNodeIds = new[] { "core" },
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 10) }
                }
            };

            var profile = new PlayerProfile();
            profile.AddCurrency(CurrencyType.KillEssence, 25);
            var progression = new ProgressionService(tree, profile);

            Assert.False(progression.CanPurchase("tower_limit"));
            Assert.True(progression.TryPurchase("core"));
            Assert.True(progression.CanPurchase("tower_limit"));
        }

        // A second window (user, 2026-12-01): it opens only when the first has all its ranks, and while
        // it is bought the first keeps every rank.
        [Test]
        public void SecondWindow_NeedsTheFirstMaxed()
        {
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    id = "first",
                    maxRanks = 3,
                    costGrowthMultiplier = 1f,
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 1) }
                },
                new SkillNodeDefinition
                {
                    id = "second",
                    maxRanks = 2,
                    prerequisiteNodeIds = new[] { "first" },
                    needsPrerequisitesMaxed = true,
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 1) }
                }
            };

            var profile = new PlayerProfile();
            profile.AddCurrency(CurrencyType.KillEssence, 100);
            var progression = new ProgressionService(tree, profile);

            Assert.True(progression.TryPurchase("first"));
            Assert.True(progression.TryPurchase("first"));
            Assert.False(progression.CanPurchase("second"), "Opened before the first was full.");
            Assert.True(progression.TryPurchase("first"));
            Assert.True(progression.TryPurchase("second"));
            Assert.True(progression.CanRefundLatestRank("first"), "Refunding first cascades to second.");
            Assert.True(progression.TryRefundLatestRank("first"));
            Assert.AreEqual(2, progression.GetPurchasedRank("first"));
            Assert.AreEqual(0, progression.GetPurchasedRank("second"));
        }

        // Heavier Stones went from 10 ranks to 8 (user, 2026-11-23): a save with more is sold back.
        [Test]
        public void RanksAboveANodesMaximum_AreRefunded()
        {
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    id = "stones",
                    maxRanks = 8,
                    costGrowthMultiplier = 1f,
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 3) }
                }
            };

            var profile = new PlayerProfile();
            for (var rank = 0; rank < 10; rank++)
            {
                profile.purchasedUpgradeIds.Add("stones");
            }

            var progression = new ProgressionService(tree, profile);

            Assert.That(progression.GetPurchasedRank("stones"), Is.EqualTo(8));
            Assert.That(profile.GetCurrency(CurrencyType.KillEssence), Is.EqualTo(6));
        }

        [Test]
        public void StartsUnlockedNode_CountsAsPurchasedPrerequisite()
        {
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    id = "volley_core",
                    maxRanks = 1,
                    startsUnlocked = true
                },
                new SkillNodeDefinition
                {
                    id = "volley_damage",
                    prerequisiteNodeIds = new[] { "volley_core" },
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 10) }
                }
            };

            var profile = new PlayerProfile();
            profile.AddCurrency(CurrencyType.KillEssence, 10);
            var progression = new ProgressionService(tree, profile);

            Assert.True(progression.IsPurchased("volley_core"));
            Assert.That(progression.GetPurchasedRank("volley_core"), Is.EqualTo(1));
            Assert.False(progression.CanPurchase("volley_core"));
            Assert.True(progression.CanPurchase("volley_damage"));
        }

        [Test]
        public void TryPurchase_SpendsCurrencyAndAddsEffect()
        {
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    id = "lives",
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 20) },
                    effects = new[] { new UpgradeEffect { type = UpgradeEffectType.BaseLivesFlat, value = 3f } }
                }
            };

            var profile = new PlayerProfile();
            profile.AddCurrency(CurrencyType.KillEssence, 25);
            var progression = new ProgressionService(tree, profile);

            Assert.True(progression.TryPurchase("lives"));
            Assert.That(profile.GetCurrency(CurrencyType.KillEssence), Is.EqualTo(5));
            Assert.That(progression.GetEffectTotal(UpgradeEffectType.BaseLivesFlat), Is.EqualTo(3f));
        }

        [Test]
        public void TryPurchase_AllowsMultipleRanksUntilMaxRank()
        {
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    id = "damage",
                    maxRanks = 3,
                    costGrowthMultiplier = 1.5f,
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 10) },
                    effects = new[] { new UpgradeEffect { type = UpgradeEffectType.ActiveWeaponDamagePercent, value = 2f } }
                }
            };

            var profile = new PlayerProfile();
            profile.AddCurrency(CurrencyType.KillEssence, 60);
            var progression = new ProgressionService(tree, profile);

            Assert.That(progression.GetCurrentCosts("damage")[0].amount, Is.EqualTo(10));
            Assert.True(progression.TryPurchase("damage"));
            Assert.That(progression.GetCurrentCosts("damage")[0].amount, Is.EqualTo(15));
            Assert.True(progression.TryPurchase("damage"));
            Assert.That(progression.GetCurrentCosts("damage")[0].amount, Is.EqualTo(23));
            Assert.True(progression.TryPurchase("damage"));
            Assert.False(progression.CanPurchase("damage"));
            Assert.That(progression.GetPurchasedRank("damage"), Is.EqualTo(3));
            Assert.That(profile.GetCurrency(CurrencyType.KillEssence), Is.EqualTo(12));
            Assert.That(progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponDamagePercent), Is.EqualTo(6f));
        }

        [Test]
        public void RefundAndResetPurchasedUpgrades_ReturnsCostsAndClearsPurchases()
        {
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    id = "lives",
                    costs = new[]
                    {
                        new CurrencyAmount(CurrencyType.KillEssence, 20),
                        new CurrencyAmount(CurrencyType.VictorySigil, 1)
                    }
                }
            };

            var profile = new PlayerProfile();
            profile.AddCurrency(CurrencyType.KillEssence, 25);
            profile.AddCurrency(CurrencyType.VictorySigil, 2);
            var progression = new ProgressionService(tree, profile);

            Assert.True(progression.TryPurchase("lives"));
            progression.RefundAndResetPurchasedUpgrades();

            Assert.That(profile.GetCurrency(CurrencyType.KillEssence), Is.EqualTo(25));
            Assert.That(profile.GetCurrency(CurrencyType.VictorySigil), Is.EqualTo(2));
            Assert.False(progression.IsPurchased("lives"));
        }

        [Test]
        public void RefundAndResetPurchasedUpgrades_ReturnsScaledRankCosts()
        {
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    id = "damage",
                    maxRanks = 3,
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 10) },
                    effects = new[] { new UpgradeEffect { type = UpgradeEffectType.ActiveWeaponDamagePercent, value = 2f } }
                }
            };

            var profile = new PlayerProfile();
            profile.AddCurrency(CurrencyType.KillEssence, 60);
            var progression = new ProgressionService(tree, profile);

            progression.TryPurchase("damage");
            progression.TryPurchase("damage");
            progression.TryPurchase("damage");
            progression.RefundAndResetPurchasedUpgrades();

            Assert.That(profile.GetCurrency(CurrencyType.KillEssence), Is.EqualTo(60));
            Assert.That(progression.GetPurchasedRank("damage"), Is.EqualTo(0));
        }

        // Set prices for some ranks (user, 2026-11-19: the 5th and 6th towers 24 and 46).
        [Test]
        public void RankCosts_OverrideTheGrowthPriceAndRefundIt()
        {
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    id = "towers",
                    maxRanks = 3,
                    costGrowthMultiplier = 2f,
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 10) },
                    rankCosts = new[] { 0, 7 },
                    effects = new[] { new UpgradeEffect { type = UpgradeEffectType.ActiveWeaponDamagePercent, value = 2f } }
                }
            };

            var profile = new PlayerProfile();
            profile.AddCurrency(CurrencyType.KillEssence, 100);
            var progression = new ProgressionService(tree, profile);

            Assert.That(progression.GetCurrentCosts("towers")[0].amount, Is.EqualTo(10));
            progression.TryPurchase("towers");
            Assert.That(progression.GetCurrentCosts("towers")[0].amount, Is.EqualTo(7));
            progression.TryPurchase("towers");
            Assert.That(progression.GetCurrentCosts("towers")[0].amount, Is.EqualTo(40));
            Assert.That(profile.GetCurrency(CurrencyType.KillEssence), Is.EqualTo(83));
            Assert.That(progression.TryRefundLatestRank("towers"), Is.True);
            Assert.That(profile.GetCurrency(CurrencyType.KillEssence), Is.EqualTo(90));
        }

        [Test]
        public void TryRefundLatestRank_ReturnsOnlyMostRecentRankCost()
        {
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    id = "damage",
                    maxRanks = 3,
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 10) },
                    effects = new[] { new UpgradeEffect { type = UpgradeEffectType.ActiveWeaponDamagePercent, value = 2f } }
                }
            };

            var profile = new PlayerProfile();
            profile.AddCurrency(CurrencyType.KillEssence, 60);
            var progression = new ProgressionService(tree, profile);

            progression.TryPurchase("damage");
            progression.TryPurchase("damage");

            Assert.True(progression.TryRefundLatestRank("damage"));
            Assert.That(profile.GetCurrency(CurrencyType.KillEssence), Is.EqualTo(50));
            Assert.That(progression.GetPurchasedRank("damage"), Is.EqualTo(1));
            Assert.That(progression.GetEffectTotal(UpgradeEffectType.ActiveWeaponDamagePercent), Is.EqualTo(2f));
        }

        [Test]
        public void TryRefundLatestRank_CascadesToPurchasedDependents()
        {
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    id = "core",
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 10) }
                },
                new SkillNodeDefinition
                {
                    id = "tower_limit",
                    prerequisiteNodeIds = new[] { "core" },
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 10) }
                }
            };

            var profile = new PlayerProfile();
            profile.AddCurrency(CurrencyType.KillEssence, 30);
            var progression = new ProgressionService(tree, profile);

            progression.TryPurchase("core");
            progression.TryPurchase("tower_limit");

            Assert.True(progression.CanRefundLatestRank("core"));
            Assert.True(progression.TryRefundLatestRank("core"));
            Assert.AreEqual(0, progression.GetPurchasedRank("core"));
            Assert.AreEqual(0, progression.GetPurchasedRank("tower_limit"));
            Assert.AreEqual(30, profile.GetCurrency(CurrencyType.KillEssence));
        }

        [Test]
        public void TryRefundBranch_RefundsAllRanksAndDescendants()
        {
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    id = "root",
                    maxRanks = 3,
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 10) }
                },
                new SkillNodeDefinition
                {
                    id = "child",
                    maxRanks = 2,
                    prerequisiteNodeIds = new[] { "root" },
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 20) }
                },
                new SkillNodeDefinition
                {
                    id = "grandchild",
                    maxRanks = 1,
                    prerequisiteNodeIds = new[] { "child" },
                    costs = new[] { new CurrencyAmount(CurrencyType.ChallengeToken, 2) }
                }
            };

            var profile = new PlayerProfile();
            profile.AddCurrency(CurrencyType.KillEssence, 200);
            profile.AddCurrency(CurrencyType.ChallengeToken, 5);
            var progression = new ProgressionService(tree, profile);

            Assert.True(progression.TryPurchase("root"));
            Assert.True(progression.TryPurchase("root"));
            Assert.True(progression.TryPurchase("child"));
            Assert.True(progression.TryPurchase("child"));
            Assert.True(progression.TryPurchase("grandchild"));

            Assert.True(progression.CanRefundBranch("root"));
            Assert.True(progression.TryRefundBranch("root"));
            Assert.AreEqual(0, progression.GetPurchasedRank("root"));
            Assert.AreEqual(0, progression.GetPurchasedRank("child"));
            Assert.AreEqual(0, progression.GetPurchasedRank("grandchild"));
            Assert.AreEqual(200, profile.GetCurrency(CurrencyType.KillEssence));
            Assert.AreEqual(5, profile.GetCurrency(CurrencyType.ChallengeToken));
        }

        [Test]
        public void GetEffectTotal_FiltersPerTypeTowerLimitByTarget()
        {
            var tree = ScriptableObject.CreateInstance<SkillTreeDefinition>();
            tree.nodes = new[]
            {
                new SkillNodeDefinition
                {
                    id = "archer_limit",
                    maxRanks = 2,
                    costs = new[] { new CurrencyAmount(CurrencyType.KillEssence, 1) },
                    effects = new[] { new UpgradeEffect { type = UpgradeEffectType.PerTypeTowerLimitFlat, targetId = "archer", value = 1f } }
                }
            };

            var profile = new PlayerProfile();
            profile.AddCurrency(CurrencyType.KillEssence, 5);
            var progression = new ProgressionService(tree, profile);

            progression.TryPurchase("archer_limit");
            progression.TryPurchase("archer_limit");

            Assert.That(progression.GetEffectTotal(UpgradeEffectType.PerTypeTowerLimitFlat, "archer"), Is.EqualTo(2f));
            Assert.That(progression.GetEffectTotal(UpgradeEffectType.PerTypeTowerLimitFlat, "ballista"), Is.EqualTo(0f));
        }
    }
}
