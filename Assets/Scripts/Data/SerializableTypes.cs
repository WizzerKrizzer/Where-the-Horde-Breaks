using System;
using UnityEngine;

namespace TowerDefense.Data
{
    [Serializable]
    public struct CurrencyAmount
    {
        public CurrencyType currency;
        public int amount;

        public CurrencyAmount(CurrencyType currency, int amount)
        {
            this.currency = currency;
            this.amount = amount;
        }
    }

    [Serializable]
    public struct UpgradeEffect
    {
        public UpgradeEffectType type;
        public string targetId;
        public float value;
        // Optional value for the 1st rank when it differs from later ranks (value).
        public float firstRankValue;
    }

    [Serializable]
    public struct WaveEntry
    {
        public EnemyDefinition enemy;
        public int count;
    }

    [Serializable]
    public struct ChallengeRule
    {
        public string id;
        // Shown on its button (user, 2026-11-19): "Easy", "Medium" or "Hard", a name and the rule.
        public string difficulty;
        public string displayName;
        public string description;
        public int maxTowers;
        // Won only if the wall is built and no goblin takes any of its health.
        public bool requireWallUntouched;
        // No wall this run: with one life the first goblin through loses it.
        public bool disableWall;
        // A wave of its own for this challenge (empty: the level's).
        public WaveDefinition wave;
        // What the player gets to spend on a fresh tree for this challenge (user, 2026-11-19): Kill
        // Essence and maybe Challenge Sigils. The player's own tree does not count, nothing is
        // earned in it, and nothing bought in it carries over.
        public CurrencyAmount[] budget;
        public bool disallowActiveWeapon;
        [Range(0, 1)] public float minActiveDamageShare;
        public CurrencyAmount reward;
    }
}
