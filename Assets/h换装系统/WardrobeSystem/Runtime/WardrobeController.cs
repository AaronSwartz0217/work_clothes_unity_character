using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Wasteland.Wardrobe
{
    /// <summary>
    /// 正式版核心：场景中只保留一套 Mixamo 骨架和一个 Animator。
    /// 服装 Prefab 的临时骨架只用于读取蒙皮信息，装备完成后立即销毁。
    /// </summary>
    public sealed class WardrobeController : MonoBehaviour
    {
        [Header("唯一 Mixamo 主骨架")]
        [SerializeField] Transform skeletonRoot;
        [SerializeField] Transform equipmentRoot;
        [SerializeField] BodyRegionRenderer[] bodyRegions;
        [SerializeField] bool validateRestPose = true;
        [SerializeField, Min(0.0001f)] float restPositionTolerance = 0.002f;

        readonly Dictionary<WardrobeSlot, Equipped> equipped = new();
        Dictionary<string, Transform> mainBones;
        Transform mainHips;
        Animator targetAnimator;

        sealed class Equipped
        {
            public WardrobeItem item;
            public GameObject root;
            public int variant;
        }

        public event Action<WardrobeSlot, WardrobeItem> Changed;

        public void Configure(Transform mixamoSkeletonRoot, Transform targetEquipmentRoot = null, BodyRegionRenderer[] regions = null)
        {
            skeletonRoot = mixamoSkeletonRoot;
            equipmentRoot = targetEquipmentRoot;
            if (regions != null) bodyRegions = regions;
            EnsureInitialized();
        }

        void Awake()
        {
            EnsureInitialized();
        }

        public void EnsureInitialized()
        {
            if (equipmentRoot == null)
            {
                var go = new GameObject("Equipment");
                go.transform.SetParent(transform, false);
                equipmentRoot = go.transform;
            }
            RebuildBoneMap();
        }

        public void RebuildBoneMap()
        {
            if (skeletonRoot == null)
                throw new InvalidOperationException("Wardrobe：未设置 Mixamo 主骨架根节点。");

            mainBones = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            foreach (var bone in skeletonRoot.GetComponentsInChildren<Transform>(true))
            {
                string key = NormalizeBoneName(bone.name);
                if (!mainBones.TryAdd(key, bone))
                    throw new InvalidOperationException($"Wardrobe：规范化后出现重复骨骼名 {key}。");
            }

            mainBones.TryGetValue("hips", out mainHips);
            if (mainHips == null)
                throw new InvalidOperationException("Wardrobe：主骨架中找不到 Mixamo Hips。");
            targetAnimator=GetComponentInChildren<Animator>(true);
        }

        public bool Equip(WardrobeItem item, int materialVariant = -1)
        {
            if (item == null || item.prefab == null || string.IsNullOrWhiteSpace(item.itemId))
            {
                Debug.LogError("Wardrobe：服装资产、Prefab 或 itemId 无效。", this);
                return false;
            }

            // 先完整构建新服装；失败时保留旧服装，避免角色突然裸露。
            GameObject imported = Instantiate(item.prefab);
            imported.SetActive(false);
            var sourceRenderers = FilterRenderers(imported, item.rendererPath);
            if (sourceRenderers.Length == 0)
            {
                SafeDestroy(imported);
                Debug.LogError($"Wardrobe：{item.itemId} 没有 SkinnedMeshRenderer。", item);
                return false;
            }

            var newRoot = new GameObject($"{item.slot}_{item.itemId}");
            newRoot.transform.SetParent(equipmentRoot, false);
            if(newRoot.scene!=gameObject.scene&&gameObject.scene.IsValid())
                SceneManager.MoveGameObjectToScene(newRoot,gameObject.scene);
            bool success = true;
            Animator sourceAnimator=imported.GetComponentInChildren<Animator>(true);
            var avatarMap=AvatarBoneMapper.Build(sourceAnimator,targetAnimator,skeletonRoot,out int avatarMapped,out int nameMapped);
            Debug.Log($"Wardrobe：{item.itemId} 骨骼映射 Avatar={avatarMapped}，名称回退={nameMapped}。",this);
            foreach (var source in sourceRenderers)
                success &= TryCreateBoundRenderer(source, newRoot.transform, item, materialVariant,avatarMap);

            SafeDestroy(imported); // 临时 Mixamo骨架在这里被完整清除。
            if (!success)
            {
                SafeDestroy(newRoot);
                return false;
            }

            UnequipInternal(item.slot, false);
            newRoot.SetActive(true);
            equipped[item.slot] = new Equipped { item = item, root = newRoot, variant = materialVariant };
            RefreshBodyVisibility();
            Changed?.Invoke(item.slot, item);
            return true;
        }

        static SkinnedMeshRenderer[] FilterRenderers(GameObject root, string rendererPath)
        {
            var all=root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if(string.IsNullOrWhiteSpace(rendererPath))return all;
            var result=new List<SkinnedMeshRenderer>();
            foreach(var renderer in all)
                if(RelativePath(root.transform,renderer.transform)==rendererPath)result.Add(renderer);
            return result.ToArray();
        }

        static string RelativePath(Transform root,Transform value)
        {
            var parts=new List<string>();
            for(var t=value;t!=null&&t!=root;t=t.parent)parts.Add(t.name);
            parts.Reverse();return string.Join("/",parts);
        }

        public void Unequip(WardrobeSlot slot) => UnequipInternal(slot, true);

        void UnequipInternal(WardrobeSlot slot, bool notify)
        {
            if (!equipped.TryGetValue(slot, out var old)) return;
            if (old.root != null) SafeDestroy(old.root);
            equipped.Remove(slot);
            RefreshBodyVisibility();
            if (notify) Changed?.Invoke(slot, null);
        }

        bool TryCreateBoundRenderer(SkinnedMeshRenderer source, Transform parent, WardrobeItem item, int variant,Dictionary<Transform,Transform> avatarMap)
        {
            if (source.sharedMesh == null || source.sharedMesh.bindposes.Length == 0 ||
                source.sharedMesh.bindposes.Length != source.bones.Length)
            {
                Debug.LogError($"Wardrobe：{item.itemId}/{source.name} 的 Bind Pose 与骨骼数量不一致。", item);
                return false;
            }
            var mapped = new Transform[source.bones.Length];
            for (int i = 0; i < source.bones.Length; i++)
            {
                Transform sourceBone = source.bones[i];
                string key = sourceBone == null ? string.Empty : NormalizeBoneName(sourceBone.name);
                bool found=sourceBone!=null&&avatarMap.TryGetValue(sourceBone,out mapped[i]);
                if(!found&&sourceBone!=null)found=mainBones.TryGetValue(key,out mapped[i]);
                if (sourceBone == null || !found)
                {
                    Debug.LogError($"Wardrobe：{item.itemId}/{source.name} 缺少骨骼 {sourceBone?.name ?? "<null>"}。", item);
                    return false;
                }
                if (validateRestPose && Vector3.Distance(sourceBone.localPosition, mapped[i].localPosition) > restPositionTolerance)
                    Debug.LogWarning($"Wardrobe：骨骼 {key} 的 Rest Pose 位置可能不一致。", item);
            }

            var go = new GameObject(source.name);
            go.transform.SetParent(parent, false);
            // Preserve the imported renderer transform. FBX model prefabs commonly use 0.01 scale
            // and axis conversion rotations; rejecting or discarding them makes clothing invisible.
            go.transform.position = source.transform.position;
            go.transform.rotation = source.transform.rotation;
            go.transform.localScale = source.transform.lossyScale;
            var target = go.AddComponent<SkinnedMeshRenderer>();
            target.sharedMesh = source.sharedMesh;
            target.bones = mapped;
            target.rootBone = mainHips;
            target.localBounds = source.localBounds;
            target.quality = source.quality;
            target.updateWhenOffscreen = source.updateWhenOffscreen;
            target.skinnedMotionVectors = source.skinnedMotionVectors;
            target.shadowCastingMode = source.shadowCastingMode;
            target.receiveShadows = source.receiveShadows;
            target.lightProbeUsage = source.lightProbeUsage;
            target.reflectionProbeUsage = source.reflectionProbeUsage;
            target.sharedMaterials = source.sharedMaterials;

            if (item.materialVariants != null && variant >= 0 && variant < item.materialVariants.Length)
                target.sharedMaterial = item.materialVariants[variant];

            if (target.sharedMesh != null)
                for (int i = 0; i < target.sharedMesh.blendShapeCount; i++)
                    target.SetBlendShapeWeight(i, source.GetBlendShapeWeight(i));
            return true;
        }

        void RefreshBodyVisibility()
        {
            BodyRegion hidden = BodyRegion.None;
            foreach (var value in equipped.Values) hidden |= value.item.coveredBodyRegions;
            if (bodyRegions == null) return;
            foreach (var part in bodyRegions)
                if (part != null) part.SetVisible((hidden & part.region) == 0);
        }

        public string CaptureJson()
        {
            var save = new WardrobeSaveData();
            foreach (var pair in equipped)
                save.items.Add(new WardrobeSaveEntry { slot = pair.Key, itemId = pair.Value.item.itemId, materialVariant = pair.Value.variant });
            return JsonUtility.ToJson(save, true);
        }

        public void RestoreJson(string json, WardrobeCatalog catalog)
        {
            if (string.IsNullOrWhiteSpace(json) || catalog == null) return;
            var save = JsonUtility.FromJson<WardrobeSaveData>(json);
            if (save?.items == null) return;
            foreach (var entry in save.items)
                if (catalog.TryGet(entry.itemId, out var item) && item.slot == entry.slot)
                    Equip(item, entry.materialVariant);
        }

        public static string NormalizeBoneName(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if (value.StartsWith("mixamorig:", StringComparison.OrdinalIgnoreCase)) value = value.Substring(10);
            if (value.StartsWith("mixamorig_", StringComparison.OrdinalIgnoreCase)) value = value.Substring(10);
            int colon = value.LastIndexOf(':');
            if (colon >= 0) value = value.Substring(colon + 1);
            return value.Trim().Replace(" ", "").ToLowerInvariant();
        }

        static void SafeDestroy(UnityEngine.Object target)
        {
            if (target == null) return;
            if (Application.isPlaying) Destroy(target);
            else DestroyImmediate(target);
        }
    }

    [Serializable] public sealed class WardrobeSaveData { public List<WardrobeSaveEntry> items = new(); }
    [Serializable] public sealed class WardrobeSaveEntry
    {
        public WardrobeSlot slot;
        public string itemId;
        public int materialVariant = -1;
    }
}
