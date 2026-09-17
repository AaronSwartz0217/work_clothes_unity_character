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

    public enum DDDDDSeamKind
    {
        Neck,
        Waist,
        LeftWrist,
        RightWrist,
        LeftAnkle,
        RightAnkle,
    }

    public enum DDDDDSeamCorrespondenceMode
    {
        Adaptive,
        AuthoredIds,
        Forced,
    }

    public enum DDDDDSeamTransitionMode
    {
        None,
        TopologyRings,
        SpatialRadius,
    }

    public enum DDDDDSeamMeetingMode
    {
        FirstPartAnchor,
        SecondPartAnchor,
        SymmetricMidpoint,
    }

    public enum DDDDDSeamColorMode
    {
        None,
        SampledLinearMultiplier,
    }

    [Serializable]
    public sealed class DDDDDSeamColorRule
    {
        public string ruleId;
        public bool enabled;
        public DDDDDSeamKind seam;
        [Range(0, 9)] public int firstOutfit;
        [Range(0, 9)] public int secondOutfit;
        public DDDDDSeamColorMode mode = DDDDDSeamColorMode.SampledLinearMultiplier;
        public Color sourceSampleLinear = Color.white;
        public Color targetSampleLinear = Color.white;
        [Range(0, 8)] public int transitionRings = 3;
        [Range(0f, 1f)] public float strength = 1f;
        [Min(0)] public int sourceSampleCount;
        [Min(0)] public int targetSampleCount;
        public bool applyInPreview = true;
        public bool applyOnFinal = true;
        public int priority;
        public string sampleRecord;
        public string note;

        public bool Matches(string combination, bool forPreview)
        {
            if (!enabled || mode == DDDDDSeamColorMode.None ||
                combination == null || combination.Length != 5) return false;
            if (forPreview ? !applyInPreview : !applyOnFinal) return false;
            GetSlotIndices(seam, out int firstIndex, out int secondIndex);
            return MatchesOutfit(combination, firstIndex, firstOutfit) &&
                   MatchesOutfit(combination, secondIndex, secondOutfit);
        }

        public Color CorrectionMultiplier
        {
            get
            {
                const float epsilon = 0.0001f;
                return new Color(
                    Mathf.Clamp(targetSampleLinear.r / Mathf.Max(sourceSampleLinear.r, epsilon), 0.25f, 4f),
                    Mathf.Clamp(targetSampleLinear.g / Mathf.Max(sourceSampleLinear.g, epsilon), 0.25f, 4f),
                    Mathf.Clamp(targetSampleLinear.b / Mathf.Max(sourceSampleLinear.b, epsilon), 0.25f, 4f),
                    1f);
            }
        }

        static bool MatchesOutfit(string combination, int index, int outfit) =>
            outfit == 0 || combination[index] - '0' == outfit;

        static void GetSlotIndices(DDDDDSeamKind value, out int first, out int second)
        {
            switch (value)
            {
                case DDDDDSeamKind.Neck: first = 0; second = 1; return;
                case DDDDDSeamKind.Waist: first = 1; second = 3; return;
                case DDDDDSeamKind.LeftWrist:
                case DDDDDSeamKind.RightWrist: first = 1; second = 2; return;
                case DDDDDSeamKind.LeftAnkle:
                case DDDDDSeamKind.RightAnkle: first = 3; second = 4; return;
                default: throw new ArgumentOutOfRangeException(nameof(value), value, null);
            }
        }
    }

    [Serializable]
    public sealed class DDDDDSeamConnectionRule
    {
        public string ruleId;
        public bool enabled = true;
        public DDDDDSeamKind seam;
        [Range(0, 9)] public int firstOutfit;
        [Range(0, 9)] public int secondOutfit;
        public DDDDDSeamCorrespondenceMode correspondenceMode =
            DDDDDSeamCorrespondenceMode.Adaptive;
        [Min(0)] public int forcedShift;
        public bool forcedReverse;
        [Range(0f, 1f)] public float minimumImprovementRatio = 0.85f;
        public bool enableLimbTracking;
        [Min(0f)] public float maximumTrackingCorrectionMillimeters = 250f;
        [Range(0f, 180f)] public float maximumTrackingRotationDegrees = 25f;
        [Min(0f)] public float minimumPcaAnisotropy = 0.015f;
        public DDDDDSeamTransitionMode transitionMode = DDDDDSeamTransitionMode.None;
        public DDDDDSeamMeetingMode meetingMode = DDDDDSeamMeetingMode.FirstPartAnchor;
        [Range(0, 8)] public int transitionRings;
        [Min(0f)] public float transitionRadiusMillimeters;
        public bool enableSmoothing;
        [Range(0, 8)] public int smoothingRings;
        public bool enablePlanarize;
        [Min(0f)] public float planarizeLimitMillimeters;
        [Min(0f)] public float maximumSnapDistanceMillimeters = 120f;
        public bool syncBoundaryWeights = true;
        public bool applyInPreview = true;
        public bool applyOnFinal = true;
        public int priority;
        public string note;

        public bool Matches(string combination, bool forPreview)
        {
            if (!enabled || combination == null || combination.Length != 5) return false;
            if (forPreview ? !applyInPreview : !applyOnFinal) return false;
            GetSlotIndices(seam, out int firstIndex, out int secondIndex);
            return MatchesOutfit(combination, firstIndex, firstOutfit) &&
                   MatchesOutfit(combination, secondIndex, secondOutfit);
        }

        static bool MatchesOutfit(string combination, int index, int outfit) =>
            outfit == 0 || combination[index] - '0' == outfit;

        static void GetSlotIndices(DDDDDSeamKind value, out int first, out int second)
        {
            switch (value)
            {
                case DDDDDSeamKind.Neck: first = 0; second = 1; return;
                case DDDDDSeamKind.Waist: first = 1; second = 3; return;
                case DDDDDSeamKind.LeftWrist:
                case DDDDDSeamKind.RightWrist: first = 1; second = 2; return;
                case DDDDDSeamKind.LeftAnkle:
                case DDDDDSeamKind.RightAnkle: first = 3; second = 4; return;
                default: throw new ArgumentOutOfRangeException(nameof(value), value, null);
            }
        }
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
        [SerializeField] string version = "2.2";
        [SerializeField] DDDDDCharacterGender gender = DDDDDCharacterGender.Male;
        [SerializeField] List<DDDDDWardrobeAdjustmentRule> rules =
            new List<DDDDDWardrobeAdjustmentRule>();
        [SerializeField] List<DDDDDSeamConnectionRule> seamRules =
            new List<DDDDDSeamConnectionRule>();
        [SerializeField] List<DDDDDSeamColorRule> seamColorRules =
            new List<DDDDDSeamColorRule>();

        public string Version => version;
        public DDDDDCharacterGender Gender => gender;
        public IReadOnlyList<DDDDDWardrobeAdjustmentRule> Rules => rules;
        public IReadOnlyList<DDDDDSeamConnectionRule> SeamRules => seamRules;
        public IReadOnlyList<DDDDDSeamColorRule> SeamColorRules => seamColorRules;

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

        public DDDDDSeamConnectionRule[] ResolveSeams(string combination, bool forPreview)
        {
            ValidateCombination(combination);
            return seamRules.Where(rule => rule != null && rule.Matches(combination, forPreview))
                .OrderByDescending(rule => rule.priority)
                .ThenBy(rule => rule.ruleId, StringComparer.Ordinal)
                .GroupBy(rule => rule.seam)
                .Select(group => group.First())
                .OrderBy(rule => rule.seam)
                .ToArray();
        }

        public DDDDDSeamColorRule[] ResolveSeamColors(string combination, bool forPreview)
        {
            ValidateCombination(combination);
            return seamColorRules.Where(rule => rule != null && rule.Matches(combination, forPreview))
                .OrderByDescending(rule => rule.priority)
                .ThenBy(rule => rule.ruleId, StringComparer.Ordinal)
                .GroupBy(rule => rule.seam)
                .Select(group => group.First())
                .OrderBy(rule => rule.seam)
                .ToArray();
        }

        public void ReplaceImportedRules(string importedVersion, DDDDDCharacterGender importedGender,
            IEnumerable<DDDDDWardrobeAdjustmentRule> importedRules)
        {
            version = string.IsNullOrWhiteSpace(importedVersion) ? "1.0" : importedVersion.Trim();
            gender = importedGender;
            rules = importedRules?.Where(rule => rule != null).ToList() ??
                    new List<DDDDDWardrobeAdjustmentRule>();
        }

        public void ReplaceImportedSeamRules(string importedVersion,
            DDDDDCharacterGender importedGender,
            IEnumerable<DDDDDSeamConnectionRule> importedRules)
        {
            version = string.IsNullOrWhiteSpace(importedVersion) ? "2.2" : importedVersion.Trim();
            gender = importedGender;
            seamRules = importedRules?.Where(rule => rule != null).ToList() ??
                        new List<DDDDDSeamConnectionRule>();
        }

        public void ReplaceImportedSeamColorRules(string importedVersion,
            DDDDDCharacterGender importedGender,
            IEnumerable<DDDDDSeamColorRule> importedRules)
        {
            version = string.IsNullOrWhiteSpace(importedVersion) ? "2.5" : importedVersion.Trim();
            gender = importedGender;
            seamColorRules = importedRules?.Where(rule => rule != null).ToList() ??
                             new List<DDDDDSeamColorRule>();
        }

        static void ValidateCombination(string combination)
        {
            if (string.IsNullOrEmpty(combination) || combination.Length != 5 ||
                combination.Any(value => value < '1' || value > '9'))
                throw new ArgumentException("换装组合码必须是五位数字，例如 12121。", nameof(combination));
        }
    }
}
