using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DDDDD.Wardrobe
{
    [Serializable]
    public sealed class DDDDDSevenPartOutfitSet
    {
        public string displayName = "服装";
        public DDDDDSevenPartParts parts = new DDDDDSevenPartParts();
        public Material material;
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

        public GameObject SubjectSkeletonPrefab => subjectSkeletonPrefab;
        public GameObject CurrentCharacter => currentCharacter;
        public string CurrentCombination { get; private set; } = "未应用";
        public string Status { get; private set; } = "等待应用";
        public DDDDDSevenPartBuildReport LastReport { get; private set; }
        public bool IsProcessing { get; private set; }
        public int CacheCount => cache.Count;
        public int CacheCapacity => Mathf.Max(1, maximumCachedCombinations);
        public DDDDDWardrobeAdjustmentTable AdjustmentTable => adjustmentTable;
        public string LastResolvedAdjustmentSummary { get; private set; } = "未配置搭配修正规则";
        public event Action<GameObject> CharacterReplaced;

        public string DescribeAdjustment(string combination, bool forPreview)
        {
            ValidateCombination(combination);
            if (adjustmentTable == null) return combination + "：未配置尺寸表";
            DDDDDWardrobeAdjustmentRule[] active = adjustmentTable.Resolve(combination, forPreview)
                .Where(rule => rule != null && rule.action != DDDDDWardrobeAdjustmentAction.None)
                .ToArray();
            if (active.Length == 0) return combination + "：默认尺寸（不调整）";
            return combination + "：" + string.Join("；", active.Select(rule =>
                rule.action == DDDDDWardrobeAdjustmentAction.RadialInset
                    ? $"{rule.ruleId} 径向内收 {rule.radialInsetMillimeters:F1} mm/{rule.transitionRings}圈"
                    : $"{rule.ruleId} {rule.action}"));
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
            Resolve(combination, Array.Empty<DDDDDWardrobeAdjustmentRule>());

        DDDDDSevenPartParts Resolve(string combination,
            DDDDDWardrobeAdjustmentRule[] adjustmentRules)
        {
            ValidateCombination(combination);
            return new DDDDDSevenPartParts
            {
                head = Select(combination[0], outfit1.parts.head, outfit2.parts.head),
                top = Select(combination[1], outfit1.parts.top, outfit2.parts.top),
                gloveLeft = Select(combination[2], outfit1.parts.gloveLeft, outfit2.parts.gloveLeft),
                gloveRight = Select(combination[2], outfit1.parts.gloveRight, outfit2.parts.gloveRight),
                pants = Select(combination[3], outfit1.parts.pants, outfit2.parts.pants),
                shoeLeft = Select(combination[4], outfit1.parts.shoeLeft, outfit2.parts.shoeLeft),
                shoeRight = Select(combination[4], outfit1.parts.shoeRight, outfit2.parts.shoeRight),
                trackLimbPosition = true,
                adjustmentRules = adjustmentRules ?? Array.Empty<DDDDDWardrobeAdjustmentRule>(),
            };
        }

        public DDDDDWardrobeAdjustmentRule[] ResolveAdjustmentRules(string combination, bool forPreview)
        {
            if (adjustmentTable == null)
            {
                LastResolvedAdjustmentSummary = "未配置搭配修正规则";
                return Array.Empty<DDDDDWardrobeAdjustmentRule>();
            }
            DDDDDWardrobeAdjustmentRule[] rules = adjustmentTable.Resolve(combination, forPreview);
            LastResolvedAdjustmentSummary = rules.Length == 0
                ? $"{combination} 无启用的搭配修正"
                : $"{combination} 匹配规则：{string.Join(", ", rules.Select(rule => rule.ruleId))}";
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
            StartCoroutine(BuildInstanceRoutine(combination, rules, completed, failed));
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
            StartCoroutine(ApplyRoutine(combination, rules, completed, failed));
        }

        IEnumerator ApplyRoutine(string combination, DDDDDWardrobeAdjustmentRule[] rules,
            Action<GameObject, DDDDDSevenPartBuildReport> completed, Action<Exception> failed)
        {
            GameObject next = null;
            DDDDDSevenPartBuildReport report = null;
            Exception error = null;
            IEnumerator build = BuildInstanceRoutine(combination, rules,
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
            next.name = "当前DDDDD换装角色_" + combination;
            next.transform.SetParent(parent, false);
            next.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            next.transform.localScale = Vector3.one;
            GameObject previous = currentCharacter;
            if (previous != null) previous.SetActive(false);
            currentCharacter = next;
            currentCharacter.SetActive(true);
            if (previous != null) DestroyInstance(previous);

            DDDDDPlayerController movement = parent.GetComponentInParent<DDDDDPlayerController>();
            movement?.RefreshAnimator(currentCharacter);

            CurrentCombination = combination;
            LastReport = report;
            Status = report == null ? "已应用 " + combination : report.ToString();
            CharacterReplaced?.Invoke(currentCharacter);
            completed?.Invoke(currentCharacter, report);
            Debug.Log("DDDDD_CCCCC_MODE_APPLY_PASS " + Status);
        }

        IEnumerator BuildInstanceRoutine(string combination, DDDDDWardrobeAdjustmentRule[] rules,
            Action<GameObject, DDDDDSevenPartBuildReport> completed, Action<Exception> failed)
        {
            IsProcessing = true;
            Status = "正在构建 " + combination;
            Exception error = null;
            try
            {
                ValidateCombination(combination);
                ValidateOutfit(outfit1);
                ValidateOutfit(outfit2);
            }
            catch (Exception exception) { error = exception; }
            if (error != null)
            {
                IsProcessing = false;
                Status = "构建失败：" + error.Message;
                failed?.Invoke(error);
                yield break;
            }

            string cacheKey = BuildCacheKey(combination, rules);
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
                assembler = DDDDDSevenPartAssembler.BuildOverFrames(subjectSkeletonPrefab,
                    Resolve(combination, rules), animatorController, combination,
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
                ApplySelectedMaterials(built, combination);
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

        void ApplySelectedMaterials(GameObject root, string combination)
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
                    materials.Add(selected[slot].material != null
                        ? selected[slot].material : fallback);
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

        static string BuildCacheKey(string combination,
            IEnumerable<DDDDDWardrobeAdjustmentRule> rules)
        {
            string adjustmentKey = string.Join(";", (rules ??
                    Array.Empty<DDDDDWardrobeAdjustmentRule>())
                .Where(rule => rule != null && rule.enabled)
                .OrderBy(rule => rule.ruleId, StringComparer.Ordinal)
                .Select(rule => $"{rule.ruleId}:{(int)rule.action}:" +
                                $"{rule.radialInsetMillimeters:F4}:" +
                                $"{rule.axialOffsetMillimeters:F4}:" +
                                $"{rule.transitionRings}"));
            return combination + "|" + adjustmentKey;
        }

        DDDDDSevenPartOutfitSet SelectSet(char style) => style == '1' ? outfit1 : outfit2;
        static GameObject Select(char style, GameObject first, GameObject second) => style == '1' ? first : second;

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
