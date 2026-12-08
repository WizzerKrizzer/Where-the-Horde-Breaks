using UnityEngine;

namespace TowerDefense.Data
{
    [CreateAssetMenu(menuName = "Tower Defense/Skill Tree")]
    public sealed class SkillTreeDefinition : ScriptableObject
    {
        public string id = "core_tree";
        public SkillNodeDefinition[] nodes;
    }

    [System.Serializable]
    public sealed class SkillNodeDefinition
    {
        public string id;
        public string displayName;
        [TextArea] public string description;
        [Tooltip("Optional visual key such as damage, speed, range, health, fire, barracks or wall. Inferred from effects when empty.")]
        public string iconKey;
        public Vector2 radialPosition;
        [Min(1)] public int maxRanks = 1;
        [Min(1f)] public float costGrowthMultiplier = 1.2f;
        public string[] prerequisiteNodeIds;
        [Tooltip("The prerequisites must have all their ranks, not just one (a second window of the same upgrade).")]
        public bool needsPrerequisitesMaxed;
        [Tooltip("Minimum 1-based level index required to see and purchase this node (0 or 1 = available from Level 1).")]
        public int minLevelIndex;
        public CurrencyAmount[] costs;
        [Tooltip("Optional set price of the first cost for each rank (0 keeps the growth formula's price).")]
        public int[] rankCosts;
        [Tooltip("Optional set price of the second cost for each rank (0 keeps the growth formula's price).")]
        public int[] rankExtraCosts;
        [Tooltip("Optional cost of the ranks after the first (a special: Sigils unlock it, Kill Essence upgrades it).")]
        public CurrencyAmount laterRankCost;
        [Min(1f)] public float laterRankGrowth = 1.25f;
        public UpgradeEffect[] effects;
        public bool isMajorUnlock;
        public bool startsUnlocked;
    }
}
