using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DDDDD.Wardrobe
{
    public enum DDDDDWardrobeSlot
    {
        Head,
        Top,
        Gloves,
        Pants,
        Shoes,
    }

    public enum DDDDDWardrobeAdjustmentAction
    {
        None,
        RadialInset,
        AxialOffset,
        TopologyWeld,
        Overlap,
    }

    [Serializable]
    public sealed class DDDDDWardrobeAdjustmentRule
    {
        public string ruleId;
        public bool enabled;
        public DDDDDWardrobeSlot firstSlot;
        [Range(0, 9)] public int firstOutfit;
        public DDDDDWardrobeSlot secondSlot;
        [Range(0, 9)] public int secondOutfit;
        public DDDDDWardrobeAdjustmentAction action;
        [Min(0f)] public float radialInsetMillimeters;
        public float axialOffsetMillimeters;
        [Range(0, 8)] public int transitionRings = 2;
        public bool applyInPreview = true;
        public bool applyOnFinal = true;
        public int priority;
        public string note;

        public bool Matches(string combination, bool forPreview)
        {
            if (!enabled || combination == null || combination.Length != 5) return false;
            if (forPreview ? !applyInPreview : !applyOnFinal) return false;
            return MatchesSlot(combination, firstSlot, firstOutfit) &&
                   MatchesSlot(combination, secondSlot, secondOutfit);
        }

        static bool MatchesSlot(string combination, DDDDDWardrobeSlot slot, int outfit)
        {
            if (outfit == 0) return true;
            int index = (int)slot;
            return index >= 0 && index < combination.Length && combination[index] - '0' == outfit;
        }
    }

    [CreateAssetMenu(fileName = "DDDDD_WardrobeAdjustmentTable",
        menuName = "DDDDD Wardrobe/Adjustment Table")]
    public sealed class DDDDDWardrobeAdjustmentTable : ScriptableObject
    {
        [SerializeField] string version = "2.0";
        [SerializeField] DDDDDCharacterGender gender = DDDDDCharacterGender.Male;
        [SerializeField] List<DDDDDWardrobeAdjustmentRule> rules =
            new List<DDDDDWardrobeAdjustmentRule>();

        public string Version => version;
        public DDDDDCharacterGender Gender => gender;
        public IReadOnlyList<DDDDDWardrobeAdjustmentRule> Rules => rules;

        public DDDDDWardrobeAdjustmentRule[] Resolve(string combination, bool forPreview)
        {
            ValidateCombination(combination);
            return rules.Where(rule => rule != null && rule.Matches(combination, forPreview))
                .OrderByDescending(rule => rule.priority)
                .ThenBy(rule => rule.ruleId, StringComparer.Ordinal)
                .ToArray();
        }

        public bool TryResolveHighestPriority(string combination, bool forPreview,
            DDDDDWardrobeSlot firstSlot, DDDDDWardrobeSlot secondSlot,
            out DDDDDWardrobeAdjustmentRule rule)
        {
            rule = Resolve(combination, forPreview).FirstOrDefault(value =>
                (value.firstSlot == firstSlot && value.secondSlot == secondSlot) ||
                (value.firstSlot == secondSlot && value.secondSlot == firstSlot));
            return rule != null;
        }

        public void ReplaceImportedRules(string importedVersion, DDDDDCharacterGender importedGender,
            IEnumerable<DDDDDWardrobeAdjustmentRule> importedRules)
        {
            version = string.IsNullOrWhiteSpace(importedVersion) ? "1.0" : importedVersion.Trim();
            gender = importedGender;
            rules = importedRules?.Where(rule => rule != null).ToList() ??
                    new List<DDDDDWardrobeAdjustmentRule>();
        }

        static void ValidateCombination(string combination)
        {
            if (string.IsNullOrEmpty(combination) || combination.Length != 5 ||
                combination.Any(value => value < '1' || value > '9'))
                throw new ArgumentException("换装组合码必须是五位数字，例如 12121。", nameof(combination));
        }
    }
}
