using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Wasteland.Wardrobe.FiveSlot
{
    [Serializable]
    public sealed class FiveSlotOutfitSet
    {
        public string displayName = "服装";
        public FiveSlotParts parts = new FiveSlotParts();
    }

    /// <summary>解耦的五槽位处理器：只在预览或“应用”时构建，选择按钮本身不处理网格。</summary>
    [AddComponentMenu("Wasteland Wardrobe/Five Slot Wardrobe Processor")]
    public sealed class FiveSlotWardrobeProcessor : MonoBehaviour
    {
        [SerializeField] GameObject subjectSkeletonPrefab;
        [SerializeField] Transform outputParent;
        [SerializeField] GameObject currentCharacter;
        [SerializeField] FiveSlotOutfitSet outfit1 = new FiveSlotOutfitSet { displayName = "第一套" };
        [SerializeField] FiveSlotOutfitSet outfit2 = new FiveSlotOutfitSet { displayName = "第二套" };

        sealed class CacheEntry
        {
            public GameObject template;
            public FiveSlotBuildReport report;
            public LinkedListNode<string> lruNode;
        }

        readonly Dictionary<string, CacheEntry> cache = new Dictionary<string, CacheEntry>();
        readonly LinkedList<string> cacheLru = new LinkedList<string>();
        [SerializeField, Min(1)] int maximumCachedCombinations = 8;
        Transform cacheRoot;

        public GameObject SubjectSkeletonPrefab => subjectSkeletonPrefab;
        public GameObject CurrentCharacter => currentCharacter;
        public bool IsProcessing { get; private set; }
        public int CacheCount => cache.Count;
        public int CacheCapacity => Mathf.Max(1, maximumCachedCombinations);
        public event Action<GameObject> CharacterReplaced;

        public void Configure(GameObject skeleton, Transform parent, GameObject initial,
            FiveSlotOutfitSet first, FiveSlotOutfitSet second)
        {
            subjectSkeletonPrefab = skeleton;
            outputParent = parent;
            currentCharacter = initial;
            outfit1 = first;
            outfit2 = second;
        }

        public FiveSlotParts Resolve(string combination)
        {
            ValidateCombination(combination);
            return new FiveSlotParts
            {
                alreadyCanonicalHumanRig = outfit1.parts.alreadyCanonicalHumanRig && outfit2.parts.alreadyCanonicalHumanRig,
                trackLimbPosition = outfit1.parts.trackLimbPosition || outfit2.parts.trackLimbPosition,
                head = Select(combination[0], outfit1.parts.head, outfit2.parts.head),
                top = Select(combination[1], outfit1.parts.top, outfit2.parts.top),
                gloves = Select(combination[2], outfit1.parts.gloves, outfit2.parts.gloves),
                gloveLeft = Select(combination[2], outfit1.parts.gloveLeft, outfit2.parts.gloveLeft),
                gloveRight = Select(combination[2], outfit1.parts.gloveRight, outfit2.parts.gloveRight),
                pants = Select(combination[3], outfit1.parts.pants, outfit2.parts.pants),
                shoes = Select(combination[4], outfit1.parts.shoes, outfit2.parts.shoes),
                shoeLeft = Select(combination[4], outfit1.parts.shoeLeft, outfit2.parts.shoeLeft),
                shoeRight = Select(combination[4], outfit1.parts.shoeRight, outfit2.parts.shoeRight),
            };
        }

        public void BuildPreviewOverFrames(string combination,
            Action<GameObject, FiveSlotBuildReport> completed, Action<Exception> failed)
        {
            if (IsProcessing) { failed?.Invoke(new InvalidOperationException("五槽位处理器正在工作。")); return; }
            StartCoroutine(BuildInstanceRoutine(combination, completed, failed));
        }

        public void ApplyOverFrames(string combination, Action<GameObject, FiveSlotBuildReport> completed,
            Action<Exception> failed)
        {
            if (IsProcessing) { failed?.Invoke(new InvalidOperationException("五槽位处理器正在工作。")); return; }
            StartCoroutine(ApplyRoutine(combination, completed, failed));
        }

        IEnumerator ApplyRoutine(string combination, Action<GameObject, FiveSlotBuildReport> completed,
            Action<Exception> failed)
        {
            GameObject next = null;
            FiveSlotBuildReport report = null;
            Exception error = null;
            IEnumerator build = BuildInstanceRoutine(combination,
                (value, valueReport) => { next = value; report = valueReport; },
                exception => error = exception);
            while (build.MoveNext()) yield return build.Current;
            if (error != null) { failed?.Invoke(error); yield break; }
            if (next == null) { failed?.Invoke(new InvalidOperationException("五槽位应用没有生成角色。")); yield break; }

            next.name = "当前五槽位换装角色_" + combination;
            next.transform.SetParent(outputParent, false);
            next.transform.localPosition = Vector3.zero;
            next.transform.localRotation = Quaternion.identity;
            next.transform.localScale = Vector3.one;
            GameObject previous = currentCharacter;
            if (previous != null) previous.SetActive(false);
            currentCharacter = next;
            currentCharacter.SetActive(true);
            if (previous != null) SafeDestroy(previous);

            // Movement lives on the stable PlayerRoot while this processor
            // replaces only the visual child. Rebind its cached Animator after
            // every successful outfit application so locomotion animation
            // continues to drive the newly generated character.
            var movement = outputParent == null
                ? null
                : outputParent.GetComponentInParent<SimpleWASDController>();
            if (movement != null) movement.RefreshCharacterVisual();

            CharacterReplaced?.Invoke(currentCharacter);
            completed?.Invoke(currentCharacter, report);
        }

        IEnumerator BuildInstanceRoutine(string combination,
            Action<GameObject, FiveSlotBuildReport> completed, Action<Exception> failed)
        {
            IsProcessing = true;
            Exception error = null;
            try { ValidateCombination(combination); }
            catch (Exception exception) { error = exception; }
            if (error != null)
            {
                IsProcessing = false;
                failed?.Invoke(error);
                yield break;
            }

            if (cache.TryGetValue(combination, out CacheEntry cached) && cached.template != null)
            {
                TouchCacheEntry(cached);
                yield return null;
                var clone = Instantiate(cached.template);
                clone.hideFlags = HideFlags.None;
                clone.SetActive(false);
                IsProcessing = false;
                completed?.Invoke(clone, cached.report);
                yield break;
            }

            var controller = currentCharacter == null ? null :
                currentCharacter.GetComponentInChildren<Animator>(true)?.runtimeAnimatorController;
            GameObject built = null;
            FiveSlotBuildReport report = null;
            IEnumerator assembler = null;
            try
            {
                assembler = FiveSlotRuntimeAssembler.BuildOverFrames(subjectSkeletonPrefab, Resolve(combination),
                    controller, combination, (value, valueReport) => { built = value; report = valueReport; });
            }
            catch (Exception exception) { error = exception; }
            while (error == null && assembler != null)
            {
                bool more;
                try { more = assembler.MoveNext(); }
                catch (Exception exception) { error = exception; break; }
                if (!more) break;
                yield return assembler.Current;
            }
            if (error == null && built == null) error = new InvalidOperationException("五槽位构建未返回角色。");
            if (error != null)
            {
                if (built != null) SafeDestroy(built);
                IsProcessing = false;
                failed?.Invoke(error);
                yield break;
            }

            GameObject result = null;
            try
            {
                EnsureCacheRoot();
                built.name = "缓存_" + combination;
                built.transform.SetParent(cacheRoot, false);
                built.transform.localPosition = Vector3.zero;
                built.transform.localRotation = Quaternion.identity;
                built.transform.localScale = Vector3.one;
                built.hideFlags = HideFlags.HideInHierarchy;
                built.SetActive(false);
                var entry = new CacheEntry { template = built, report = report };
                entry.lruNode = cacheLru.AddLast(combination);
                cache[combination] = entry;
                result = Instantiate(built);
                result.hideFlags = HideFlags.None;
                result.SetActive(false);
                TrimCache();
            }
            catch (Exception exception)
            {
                error = exception;
                if (result != null) SafeDestroy(result);
                if (built != null && !cache.ContainsKey(combination)) SafeDestroy(built);
            }
            IsProcessing = false;
            if (error != null) failed?.Invoke(error);
            else completed?.Invoke(result, report);
        }

        public void ClearCache()
        {
            foreach (CacheEntry entry in cache.Values)
                if (entry.template != null) SafeDestroy(entry.template);
            cache.Clear();
            cacheLru.Clear();
            if (cacheRoot != null) SafeDestroy(cacheRoot.gameObject);
            cacheRoot = null;
        }

        void TouchCacheEntry(CacheEntry entry)
        {
            if (entry.lruNode == null) return;
            cacheLru.Remove(entry.lruNode);
            cacheLru.AddLast(entry.lruNode);
        }

        void TrimCache()
        {
            int capacity = CacheCapacity;
            while (cache.Count > capacity && cacheLru.First != null)
            {
                string key = cacheLru.First.Value;
                cacheLru.RemoveFirst();
                if (!cache.TryGetValue(key, out CacheEntry entry)) continue;
                cache.Remove(key);
                if (entry.template != null) SafeDestroy(entry.template);
            }
        }

        void EnsureCacheRoot()
        {
            if (cacheRoot != null) return;
            var node = new GameObject("FiveSlotCombinationCache");
            node.transform.SetParent(transform, false);
            node.hideFlags = HideFlags.HideInHierarchy;
            node.SetActive(false);
            cacheRoot = node.transform;
        }

        static GameObject Select(char code, GameObject first, GameObject second) => code == '1' ? first : second;

        static void ValidateCombination(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 5 || value.Any(character => character != '1' && character != '2'))
                throw new ArgumentException("组合编码必须是五位且每位只能为 1 或 2，例如 11111。", nameof(value));
        }

        static void SafeDestroy(UnityEngine.Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value); else DestroyImmediate(value);
        }

        void OnDestroy() => ClearCache();
    }
}
