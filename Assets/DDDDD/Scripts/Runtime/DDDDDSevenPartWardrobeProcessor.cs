using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DDDDD.Wardrobe
{
    public enum DDDDDCharacterGender
    {
        Male = 0,
        Female = 1,
    }

    [Serializable]
    public sealed class DDDDDSevenPartOutfitSet
    {
        public string displayName = "服装";
        public DDDDDSevenPartParts parts = new DDDDDSevenPartParts();
        public Material material;
        [Tooltip("仅在表格命中接缝颜色规则时用于颈部或手部 SubMesh；其余部件继续使用原材质。")]
        public Material seamColorMaterial;
    }

    [Serializable]
    public sealed class DDDDDGenderWardrobeProfile
    {
        public string displayName = "女性主角";
        public GameObject subjectSkeletonPrefab;
        public DDDDDSevenPartOutfitSet outfit1 = new DDDDDSevenPartOutfitSet { displayName = "女性初始" };
        public DDDDDSevenPartOutfitSet outfit2 = new DDDDDSevenPartOutfitSet { displayName = "女性服装2" };
        public RuntimeAnimatorController animatorController;
        public DDDDDWardrobeAdjustmentTable adjustmentTable;

        public bool IsReady => subjectSkeletonPrefab != null && IsComplete(outfit1) &&
                               adjustmentTable != null &&
                               adjustmentTable.Gender == DDDDDCharacterGender.Female;
        public bool HasAlternativeOutfit => IsComplete(outfit2);

        static bool IsComplete(DDDDDSevenPartOutfitSet outfit)
        {
            DDDDDSevenPartParts parts = outfit?.parts;
            return parts != null && parts.head != null && parts.top != null &&
                   parts.gloveLeft != null && parts.gloveRight != null && parts.pants != null &&
                   parts.shoeLeft != null && parts.shoeRight != null;
        }
    }

    /// <summary>
    /// CCCCC Play Mode 架构的 DDDDD 处理器版本。
    /// UI 和预览只负责发出组合请求，所有真实构建仍由 DDDDDSevenPartAssembler 完成。
    /// </summary>
    [AddComponentMenu("DDDDD Wardrobe/Seven Part Wardrobe Processor")]
    public sealed class DDDDDSevenPartWardrobeProcessor : MonoBehaviour
    {
        [SerializeField] GameObject subjectSkeletonPrefab;
        [SerializeField] Transform outputParent;
        [SerializeField] GameObject currentCharacter;
        [SerializeField] RuntimeAnimatorController animatorController;
        [SerializeField] DDDDDSevenPartOutfitSet outfit1 = new DDDDDSevenPartOutfitSet { displayName = "初始" };
        [SerializeField] DDDDDSevenPartOutfitSet outfit2 = new DDDDDSevenPartOutfitSet { displayName = "久经沙场" };
        [SerializeField] DDDDDWardrobeAdjustmentTable adjustmentTable;
        [Header("FULL 男女主模板预留")]
        [SerializeField] DDDDDCharacterGender selectedGender = DDDDDCharacterGender.Male;
        [SerializeField] DDDDDGenderWardrobeProfile femaleProfile = new DDDDDGenderWardrobeProfile();
        [SerializeField] bool applyInitialOnStart = true;
        [SerializeField, Min(1)] int maximumCachedCombinations = 8;

        sealed class CacheEntry
        {
            public GameObject template;
            public DDDDDSevenPartBuildReport report;
            public LinkedListNode<string> lruNode;
        }

        readonly Dictionary<string, CacheEntry> cache = new Dictionary<string, CacheEntry>();
        readonly LinkedList<string> cacheLru = new LinkedList<string>();
        Transform cacheRoot;

        public GameObject SubjectSkeletonPrefab => SelectedSkeleton;
        public GameObject MaleSubjectSkeletonPrefab => subjectSkeletonPrefab;
        public RuntimeAnimatorController MaleAnimatorController => animatorController;
        public GameObject CurrentCharacter => currentCharacter;
        public string CurrentCombination { get; private set; } = "未应用";
        public string Status { get; private set; } = "等待应用";
        public DDDDDSevenPartBuildReport LastReport { get; private set; }
        public bool IsProcessing { get; private set; }
        public int CacheCount => cache.Count;
        public int CacheCapacity => Mathf.Max(1, maximumCachedCombinations);
        public DDDDDCharacterGender SelectedGender => selectedGender;
        public DDDDDCharacterGender AppliedGender { get; private set; } = DDDDDCharacterGender.Male;
        public string SelectedGenderName => GenderName(selectedGender);
        public string AppliedGenderName => GenderName(AppliedGender);
        public bool FemaleProfileReady => femaleProfile != null && femaleProfile.IsReady;
        public DDDDDGenderWardrobeProfile FemaleProfile => femaleProfile;
        public string Outfit1Name => SelectedOutfit1?.displayName ?? "服装1";
        public string Outfit2Name => selectedGender == DDDDDCharacterGender.Female &&
                                     (femaleProfile == null || !femaleProfile.HasAlternativeOutfit)
            ? "服装2（初始占位）"
            : SelectedOutfit2?.displayName ?? "服装2";
        public DDDDDWardrobeAdjustmentTable AdjustmentTable => SelectedAdjustmentTable;
        public string AdjustmentTableName => SelectedAdjustmentTable == null
            ? "未配置"
            : GenderName(SelectedAdjustmentTable.Gender) + " / v" + SelectedAdjustmentTable.Version;
        public string LastResolvedAdjustmentSummary { get; private set; } = "未配置搭配修正规则";
        public event Action<GameObject> CharacterReplaced;

        DDDDDSevenPartOutfitSet SelectedOutfit1 => selectedGender == DDDDDCharacterGender.Female
            ? femaleProfile?.outfit1 : outfit1;
        DDDDDSevenPartOutfitSet SelectedOutfit2 => selectedGender == DDDDDCharacterGender.Female
            ? (femaleProfile != null && femaleProfile.HasAlternativeOutfit
                ? femaleProfile.outfit2 : femaleProfile?.outfit1)
            : outfit2;
        GameObject SelectedSkeleton => selectedGender == DDDDDCharacterGender.Female
            ? femaleProfile?.subjectSkeletonPrefab : subjectSkeletonPrefab;
        RuntimeAnimatorController SelectedAnimatorController => selectedGender == DDDDDCharacterGender.Female
            ? femaleProfile?.animatorController : animatorController;
        DDDDDWardrobeAdjustmentTable SelectedAdjustmentTable => selectedGender == DDDDDCharacterGender.Female
            ? femaleProfile?.adjustmentTable : adjustmentTable;

        public string DescribeAdjustment(string combination, bool forPreview)
        {
            ValidateCombination(combination);
            DDDDDWardrobeAdjustmentTable table = SelectedAdjustmentTable;
            if (table == null) return combination + "：未配置尺寸表";
            if (table.Gender != selectedGender)
                return combination + "：尺寸表性别不匹配（已阻止使用）";
            DDDDDWardrobeAdjustmentRule[] active = table.Resolve(combination, forPreview)
                .Where(rule => rule != null && rule.action != DDDDDWardrobeAdjustmentAction.None)
                .ToArray();
            DDDDDSeamConnectionRule[] seams = table.ResolveSeams(combination, forPreview);
            DDDDDSeamColorRule[] colors = table.ResolveSeamColors(combination, forPreview);
            string size = active.Length == 0 ? "默认尺寸" : string.Join("；", active.Select(rule =>
                rule.action == DDDDDWardrobeAdjustmentAction.RadialInset
                    ? $"{rule.ruleId} 径向内收 {rule.radialInsetMillimeters:F1} mm/{rule.transitionRings}圈"
                    : $"{rule.ruleId} {rule.action}"));
            string seam = seams.Length == 0 ? "接缝回退算法" :
                "接缝表 " + string.Join("/", seams.Select(rule => rule.ruleId));
            string color = colors.Length == 0 ? "无颜色过渡" :
                "颜色过渡 " + string.Join("/", colors.Select(rule => rule.ruleId));
            return combination + "：" + size + "；" + seam + "；" + color;
        }

        public string DescribeGenderAvailability(DDDDDCharacterGender gender)
        {
            if (gender == DDDDDCharacterGender.Male)
                return IsGenderReady(gender, out string reason) ? "男性模板：已就绪" : "男性模板：" + reason;
            if (!FemaleProfileReady) return "女性模板：资源待导入";
            return femaleProfile.HasAlternativeOutfit
                ? "女性模板：初始服装与服装2均已就绪"
                : "女性模板：初始服装已就绪；服装2暂时回退到初始服装";
        }

        public bool TrySelectGender(DDDDDCharacterGender gender, out string reason)
        {
            if (IsProcessing)
            {
                reason = "换装处理器正在工作，暂时不能切换主角模板。";
                return false;
            }
            if (!IsGenderReady(gender, out reason)) return false;
            if (selectedGender == gender) return true;
            selectedGender = gender;
            ClearCache();
            LastResolvedAdjustmentSummary = GenderName(gender) + "模板已选择";
            return true;
        }

        public void ConfigureFemaleProfile(DDDDDGenderWardrobeProfile profile)
        {
            femaleProfile = profile ?? new DDDDDGenderWardrobeProfile();
            if (selectedGender == DDDDDCharacterGender.Female) ClearCache();
        }

        public void Configure(GameObject skeleton, Transform parent, GameObject initial,
            DDDDDSevenPartOutfitSet first, DDDDDSevenPartOutfitSet second,
            RuntimeAnimatorController controller, bool autoApplyInitial = true)
        {
            subjectSkeletonPrefab = skeleton;
            outputParent = parent;
            currentCharacter = initial;
            outfit1 = first;
            outfit2 = second;
            animatorController = controller;
            applyInitialOnStart = autoApplyInitial;
        }

        public void ConfigureAdjustmentTable(DDDDDWardrobeAdjustmentTable table)
        {
            if (adjustmentTable == table) return;
            adjustmentTable = table;
            ClearCache();
        }

        void Start()
        {
            if (!applyInitialOnStart || currentCharacter != null) return;
            ApplyOverFrames("11111", null,
                exception => Debug.LogError("DDDDD_CCCCC_MODE_INITIAL_FAIL " + exception));
        }

        public DDDDDSevenPartParts Resolve(string combination) =>
            Resolve(combination, Array.Empty<DDDDDWardrobeAdjustmentRule>(),
                Array.Empty<DDDDDSeamConnectionRule>(), Array.Empty<DDDDDSeamColorRule>());

        DDDDDSevenPartParts Resolve(string combination,
            DDDDDWardrobeAdjustmentRule[] adjustmentRules,
            DDDDDSeamConnectionRule[] seamRules,
            DDDDDSeamColorRule[] seamColorRules)
        {
            ValidateCombination(combination);
            return new DDDDDSevenPartParts
            {
                head = Select(combination[0], SelectedOutfit1.parts.head, SelectedOutfit2.parts.head),
                top = Select(combination[1], SelectedOutfit1.parts.top, SelectedOutfit2.parts.top),
                gloveLeft = Select(combination[2], SelectedOutfit1.parts.gloveLeft, SelectedOutfit2.parts.gloveLeft),
                gloveRight = Select(combination[2], SelectedOutfit1.parts.gloveRight, SelectedOutfit2.parts.gloveRight),
                pants = Select(combination[3], SelectedOutfit1.parts.pants, SelectedOutfit2.parts.pants),
                shoeLeft = Select(combination[4], SelectedOutfit1.parts.shoeLeft, SelectedOutfit2.parts.shoeLeft),
                shoeRight = Select(combination[4], SelectedOutfit1.parts.shoeRight, SelectedOutfit2.parts.shoeRight),
                trackLimbPosition = true,
                adjustmentRules = adjustmentRules ?? Array.Empty<DDDDDWardrobeAdjustmentRule>(),
                seamRules = seamRules ?? Array.Empty<DDDDDSeamConnectionRule>(),
                seamColorRules = seamColorRules ?? Array.Empty<DDDDDSeamColorRule>(),
            };
        }

        public DDDDDWardrobeAdjustmentRule[] ResolveAdjustmentRules(string combination, bool forPreview)
        {
            DDDDDWardrobeAdjustmentTable table = SelectedAdjustmentTable;
            if (table == null)
            {
                LastResolvedAdjustmentSummary = "未配置搭配修正规则";
                return Array.Empty<DDDDDWardrobeAdjustmentRule>();
            }
            if (table.Gender != selectedGender)
                throw new InvalidOperationException($"{SelectedGenderName}主角不能使用" +
                    $"{GenderName(table.Gender)}尺寸表（{table.name}）。");
            DDDDDWardrobeAdjustmentRule[] rules = table.Resolve(combination, forPreview);
            LastResolvedAdjustmentSummary = rules.Length == 0
                ? $"{combination} 无启用的搭配修正"
                : $"{combination} 匹配规则：{string.Join(", ", rules.Select(rule => rule.ruleId))}";
            return rules;
        }

        public DDDDDSeamConnectionRule[] ResolveSeamRules(string combination, bool forPreview)
        {
            DDDDDWardrobeAdjustmentTable table = SelectedAdjustmentTable;
            if (table == null) return Array.Empty<DDDDDSeamConnectionRule>();
            if (table.Gender != selectedGender)
                throw new InvalidOperationException($"{SelectedGenderName} cannot use the seam table for " +
                    $"{GenderName(table.Gender)} ({table.name}).");
            DDDDDSeamConnectionRule[] rules = table.ResolveSeams(combination, forPreview);
            LastResolvedAdjustmentSummary += rules.Length == 0
                ? "；未命中接缝表，使用兼容回退"
                : "；接缝规则：" + string.Join(", ", rules.Select(rule => rule.ruleId));
            return rules;
        }

        public DDDDDSeamColorRule[] ResolveSeamColorRules(string combination, bool forPreview)
        {
            DDDDDWardrobeAdjustmentTable table = SelectedAdjustmentTable;
            if (table == null) return Array.Empty<DDDDDSeamColorRule>();
            if (table.Gender != selectedGender)
                throw new InvalidOperationException($"{SelectedGenderName} cannot use the color table for " +
                    $"{GenderName(table.Gender)} ({table.name}).");
            DDDDDSeamColorRule[] rules = table.ResolveSeamColors(combination, forPreview);
            LastResolvedAdjustmentSummary += rules.Length == 0
                ? "；无接缝颜色规则"
                : "；接缝颜色：" + string.Join(", ", rules.Select(rule => rule.ruleId));
            return rules;
        }

        public void BuildPreviewOverFrames(string combination,
            Action<GameObject, DDDDDSevenPartBuildReport> completed, Action<Exception> failed)
        {
            if (IsProcessing)
            {
                failed?.Invoke(new InvalidOperationException("DDDDD 七组件处理器正在工作。"));
                return;
            }
            DDDDDWardrobeAdjustmentRule[] rules = ResolveAdjustmentRules(combination, true);
            DDDDDSeamConnectionRule[] seamRules = ResolveSeamRules(combination, true);
            DDDDDSeamColorRule[] colorRules = ResolveSeamColorRules(combination, true);
            StartCoroutine(BuildInstanceRoutine(combination, rules, seamRules, colorRules,
                completed, failed));
        }

        public void Apply(string combination)
        {
            ApplyOverFrames(combination, null,
                exception => Debug.LogError("DDDDD_CCCCC_MODE_APPLY_FAIL " + exception));
        }

        public void ApplyOverFrames(string combination,
            Action<GameObject, DDDDDSevenPartBuildReport> completed, Action<Exception> failed)
        {
            if (IsProcessing)
            {
                failed?.Invoke(new InvalidOperationException("DDDDD 七组件处理器正在工作。"));
                return;
            }
            DDDDDWardrobeAdjustmentRule[] rules = ResolveAdjustmentRules(combination, false);
            DDDDDSeamConnectionRule[] seamRules = ResolveSeamRules(combination, false);
            DDDDDSeamColorRule[] colorRules = ResolveSeamColorRules(combination, false);
            StartCoroutine(ApplyRoutine(combination, rules, seamRules, colorRules,
                completed, failed));
        }

        IEnumerator ApplyRoutine(string combination, DDDDDWardrobeAdjustmentRule[] rules,
            DDDDDSeamConnectionRule[] seamRules,
            DDDDDSeamColorRule[] colorRules,
            Action<GameObject, DDDDDSevenPartBuildReport> completed, Action<Exception> failed)
        {
            GameObject next = null;
            DDDDDSevenPartBuildReport report = null;
            Exception error = null;
            IEnumerator build = BuildInstanceRoutine(combination, rules, seamRules, colorRules,
                (value, valueReport) => { next = value; report = valueReport; },
                exception => error = exception);
            while (build.MoveNext()) yield return build.Current;
            if (error != null)
            {
                Status = "应用失败：" + error.Message;
                failed?.Invoke(error);
                yield break;
            }
            if (next == null)
            {
                error = new InvalidOperationException("DDDDD 应用没有生成角色。");
                Status = "应用失败：" + error.Message;
                failed?.Invoke(error);
                yield break;
            }

            Transform parent = outputParent == null ? transform : outputParent;
            next.name = "当前DDDDD换装角色_" + SelectedGenderName + "_" + combination;
            next.transform.SetParent(parent, false);
            next.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            next.transform.localScale = Vector3.one;
            GameObject previous = currentCharacter;
            if (previous != null) previous.SetActive(false);
            currentCharacter = next;
            currentCharacter.SetActive(true);
            DDDDDSevenPartAssembler.ActivateAnimator(currentCharacter);
            if (previous != null) DestroyInstance(previous);

            DDDDDPlayerController movement = parent.GetComponentInParent<DDDDDPlayerController>();
            movement?.RefreshAnimator(currentCharacter);

            CurrentCombination = combination;
            AppliedGender = selectedGender;
            LastReport = report;
            Status = report == null ? "已应用 " + combination : report.ToString();
            CharacterReplaced?.Invoke(currentCharacter);
            completed?.Invoke(currentCharacter, report);
            Debug.Log("DDDDD_CCCCC_MODE_APPLY_PASS " + Status);
        }

        IEnumerator BuildInstanceRoutine(string combination, DDDDDWardrobeAdjustmentRule[] rules,
            DDDDDSeamConnectionRule[] seamRules,
            DDDDDSeamColorRule[] colorRules,
            Action<GameObject, DDDDDSevenPartBuildReport> completed, Action<Exception> failed)
        {
            IsProcessing = true;
            Status = "正在构建 " + combination;
            Exception error = null;
            try
            {
                ValidateCombination(combination);
                if (!IsGenderReady(selectedGender, out string reason))
                    throw new InvalidOperationException(reason);
                ValidateOutfit(SelectedOutfit1);
                ValidateOutfit(SelectedOutfit2);
            }
            catch (Exception exception) { error = exception; }
            if (error != null)
            {
                IsProcessing = false;
                Status = "构建失败：" + error.Message;
                failed?.Invoke(error);
                yield break;
            }

            string cacheKey = BuildCacheKey(selectedGender, combination, rules, seamRules, colorRules);
            if (cache.TryGetValue(cacheKey, out CacheEntry cached) && cached.template != null)
            {
                Touch(cached);
                yield return null;
                GameObject clone = Instantiate(cached.template);
                clone.hideFlags = HideFlags.None;
                clone.SetActive(false);
                IsProcessing = false;
                Status = "缓存命中 " + combination;
                completed?.Invoke(clone, cached.report);
                yield break;
            }

            GameObject built = null;
            DDDDDSevenPartBuildReport report = null;
            IEnumerator assembler = null;
            try
            {
                assembler = DDDDDSevenPartAssembler.BuildOverFrames(SelectedSkeleton,
                    Resolve(combination, rules, seamRules, colorRules), SelectedAnimatorController, combination,
                    (value, valueReport) => { built = value; report = valueReport; });
            }
            catch (Exception exception) { error = exception; }

            while (error == null && assembler != null)
            {
                bool more;
                try
                {
                    more = assembler.MoveNext();
                    Status = DDDDDSevenPartAssembler.LastRuntimeProgress;
                }
                catch (Exception exception)
                {
                    error = exception;
                    break;
                }
                if (!more) break;
                yield return assembler.Current;
            }

            if (error == null && built == null)
                error = new InvalidOperationException("DDDDD 构建未返回角色。");
            if (error != null)
            {
                if (built != null) DDDDDSevenPartAssembler.DestroyGeneratedCharacter(built);
                IsProcessing = false;
                Status = "构建失败：" + error.Message;
                failed?.Invoke(error);
                yield break;
            }

            GameObject result = null;
            try
            {
                ApplySelectedMaterials(built, combination, colorRules);
                EnsureCacheRoot();
                built.name = "DDDDD缓存_" + combination;
                built.transform.SetParent(cacheRoot, false);
                built.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                built.transform.localScale = Vector3.one;
                built.hideFlags = HideFlags.HideInHierarchy;
                built.SetActive(false);
                var entry = new CacheEntry { template = built, report = report };
                entry.lruNode = cacheLru.AddLast(cacheKey);
                cache[cacheKey] = entry;
                result = Instantiate(built);
                result.hideFlags = HideFlags.None;
                result.SetActive(false);
                TrimCache();
            }
            catch (Exception exception)
            {
                error = exception;
                if (result != null) DestroyInstance(result);
                if (built != null && !cache.ContainsKey(combination))
                    DDDDDSevenPartAssembler.DestroyGeneratedCharacter(built);
            }

            IsProcessing = false;
            if (error != null)
            {
                Status = "构建失败：" + error.Message;
                failed?.Invoke(error);
            }
            else
            {
                Status = "构建完成 " + combination;
                completed?.Invoke(result, report);
            }
        }

        void ApplySelectedMaterials(GameObject root, string combination,
            IReadOnlyCollection<DDDDDSeamColorRule> colorRules)
        {
            SkinnedMeshRenderer renderer = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(value => value.enabled && value.sharedMesh != null);
            if (renderer == null) return;

            DDDDDSevenPartOutfitSet[] selected =
            {
                SelectSet(combination[0]), SelectSet(combination[1]),
                SelectSet(combination[2]), SelectSet(combination[2]),
                SelectSet(combination[3]), SelectSet(combination[4]), SelectSet(combination[4]),
            };
            GameObject[] prefabs =
            {
                selected[0].parts.head, selected[1].parts.top,
                selected[2].parts.gloveLeft, selected[3].parts.gloveRight,
                selected[4].parts.pants, selected[5].parts.shoeLeft, selected[6].parts.shoeRight,
            };

            var materials = new List<Material>();
            for (int slot = 0; slot < prefabs.Length; slot++)
            {
                SkinnedMeshRenderer source = prefabs[slot]
                    .GetComponentInChildren<SkinnedMeshRenderer>(true);
                int count = source == null || source.sharedMesh == null
                    ? 1 : source.sharedMesh.subMeshCount;
                for (int subMesh = 0; subMesh < count; subMesh++)
                {
                    Material fallback = source != null && subMesh < source.sharedMaterials.Length
                        ? source.sharedMaterials[subMesh] : null;
                    DDDDDSeamKind? colorSeam = slot == 1 ? DDDDDSeamKind.Neck :
                        slot == 2 ? DDDDDSeamKind.LeftWrist :
                        slot == 3 ? DDDDDSeamKind.RightWrist : (DDDDDSeamKind?)null;
                    bool useColorTransition = colorSeam.HasValue && colorRules != null &&
                        colorRules.Any(rule => rule != null && rule.enabled &&
                                               rule.seam == colorSeam.Value);
                    Material configured = useColorTransition && selected[slot].seamColorMaterial != null
                        ? selected[slot].seamColorMaterial : selected[slot].material;
                    materials.Add(configured != null ? configured : fallback);
                }
            }
            if (materials.Count == renderer.sharedMesh.subMeshCount)
                renderer.sharedMaterials = materials.ToArray();
            else
                Debug.LogWarning($"DDDDD CCCCC模式材质槽数量不一致：{materials.Count}/{renderer.sharedMesh.subMeshCount}");
        }

        public void ClearCache()
        {
            foreach (CacheEntry entry in cache.Values)
                if (entry.template != null)
                    DDDDDSevenPartAssembler.DestroyGeneratedCharacter(entry.template);
            cache.Clear();
            cacheLru.Clear();
            if (cacheRoot != null) DestroyInstance(cacheRoot.gameObject);
            cacheRoot = null;
        }

        void Touch(CacheEntry entry)
        {
            if (entry.lruNode == null) return;
            cacheLru.Remove(entry.lruNode);
            cacheLru.AddLast(entry.lruNode);
        }

        void TrimCache()
        {
            while (cache.Count > CacheCapacity && cacheLru.First != null)
            {
                string key = cacheLru.First.Value;
                cacheLru.RemoveFirst();
                if (!cache.TryGetValue(key, out CacheEntry entry)) continue;
                cache.Remove(key);
                if (entry.template != null)
                    DDDDDSevenPartAssembler.DestroyGeneratedCharacter(entry.template);
            }
        }

        void EnsureCacheRoot()
        {
            if (cacheRoot != null) return;
            var node = new GameObject("DDDDDSevenPartCombinationCache");
            node.transform.SetParent(transform, false);
            node.hideFlags = HideFlags.HideInHierarchy;
            node.SetActive(false);
            cacheRoot = node.transform;
        }

        static string BuildCacheKey(DDDDDCharacterGender gender, string combination,
            IEnumerable<DDDDDWardrobeAdjustmentRule> rules,
            IEnumerable<DDDDDSeamConnectionRule> seamRules,
            IEnumerable<DDDDDSeamColorRule> colorRules)
        {
            string adjustmentKey = string.Join(";", (rules ??
                    Array.Empty<DDDDDWardrobeAdjustmentRule>())
                .Where(rule => rule != null && rule.enabled)
                .OrderBy(rule => rule.ruleId, StringComparer.Ordinal)
                .Select(rule => $"{rule.ruleId}:{(int)rule.action}:" +
                                $"{rule.radialInsetMillimeters:F4}:" +
                                $"{rule.axialOffsetMillimeters:F4}:" +
                                $"{rule.transitionRings}"));
            string seamKey = string.Join(";", (seamRules ?? Array.Empty<DDDDDSeamConnectionRule>())
                .Where(rule => rule != null && rule.enabled)
                .OrderBy(rule => rule.seam)
                .ThenBy(rule => rule.ruleId, StringComparer.Ordinal)
                .Select(rule => $"{rule.ruleId}:{(int)rule.seam}:{(int)rule.correspondenceMode}:" +
                                $"{rule.forcedShift}:{rule.forcedReverse}:" +
                                $"{rule.minimumImprovementRatio:F4}:{rule.enableLimbTracking}:" +
                                $"{rule.maximumTrackingCorrectionMillimeters:F3}:" +
                                $"{rule.maximumTrackingRotationDegrees:F3}:" +
                                $"{(int)rule.transitionMode}:{(int)rule.meetingMode}:{rule.transitionRings}:" +
                                $"{rule.transitionRadiusMillimeters:F3}:" +
                                $"{rule.enableSmoothing}:{rule.smoothingRings}:" +
                                $"{rule.enablePlanarize}:{rule.planarizeLimitMillimeters:F3}:" +
                                $"{rule.maximumSnapDistanceMillimeters:F3}:{rule.syncBoundaryWeights}"));
            string colorKey = string.Join(";", (colorRules ?? Array.Empty<DDDDDSeamColorRule>())
                .Where(rule => rule != null && rule.enabled)
                .OrderBy(rule => rule.seam)
                .ThenBy(rule => rule.ruleId, StringComparer.Ordinal)
                .Select(rule =>
                {
                    Color source = rule.sourceSampleLinear;
                    Color target = rule.targetSampleLinear;
                    return $"{rule.ruleId}:{(int)rule.seam}:{(int)rule.mode}:" +
                           $"{source.r:F5},{source.g:F5},{source.b:F5}:" +
                           $"{target.r:F5},{target.g:F5},{target.b:F5}:" +
                           $"{rule.transitionRings}:{rule.strength:F4}";
                }));
            return gender + "|" + combination + "|" + adjustmentKey + "|" + seamKey + "|" + colorKey;
        }

        DDDDDSevenPartOutfitSet SelectSet(char style) =>
            style == '1' ? SelectedOutfit1 : SelectedOutfit2;
        static GameObject Select(char style, GameObject first, GameObject second) => style == '1' ? first : second;

        bool IsGenderReady(DDDDDCharacterGender gender, out string reason)
        {
            if (gender == DDDDDCharacterGender.Female)
            {
                if (femaleProfile == null || !femaleProfile.IsReady)
                {
                    reason = "女性模板、七部件或女性尺寸表尚未完整配置。";
                    return false;
                }
                reason = null;
                return true;
            }
            try
            {
                if (subjectSkeletonPrefab == null)
                    throw new InvalidOperationException("男性初始骨架未配置。");
                ValidateOutfit(outfit1);
                ValidateOutfit(outfit2);
                if (adjustmentTable == null)
                    throw new InvalidOperationException("男性尺寸表未配置。");
                if (adjustmentTable.Gender != DDDDDCharacterGender.Male)
                    throw new InvalidOperationException("男性模板错误引用了女性尺寸表。");
                reason = null;
                return true;
            }
            catch (Exception exception)
            {
                reason = exception.Message;
                return false;
            }
        }

        static string GenderName(DDDDDCharacterGender gender) =>
            gender == DDDDDCharacterGender.Female ? "女性" : "男性";

        static void ValidateOutfit(DDDDDSevenPartOutfitSet outfit)
        {
            DDDDDSevenPartParts parts = outfit?.parts;
            if (parts == null || parts.head == null || parts.top == null ||
                parts.gloveLeft == null || parts.gloveRight == null || parts.pants == null ||
                parts.shoeLeft == null || parts.shoeRight == null)
                throw new InvalidOperationException("DDDDD 七组件套装数据不完整。");
        }

        static void ValidateCombination(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 5 ||
                value.Any(character => character != '1' && character != '2'))
                throw new ArgumentException("组合编码必须是五位且每位只能为1或2，例如12121。", nameof(value));
        }

        static void DestroyInstance(UnityEngine.Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value); else DestroyImmediate(value);
        }

        void OnDestroy()
        {
            if (currentCharacter != null) DestroyInstance(currentCharacter);
            ClearCache();
        }
    }
}
