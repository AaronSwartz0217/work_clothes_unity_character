#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    public static class WardrobeItemValidator
    {
        [MenuItem("Tools/Wasteland Wardrobe/Validate Selected Mixamo Clothing")]
        static void ValidateSelected()
        {
            var root = Selection.activeGameObject;
            if (root == null) { Debug.LogError("请先选择服装 FBX 或 Prefab 根节点。"); return; }
            var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (renderers.Length == 0) { Debug.LogError("没有找到 SkinnedMeshRenderer。", root); return; }

            var normalized = new Dictionary<string, string>();
            int nullBones = 0, duplicateNames = 0, meshesWithoutBindPoses = 0;
            foreach (var renderer in renderers)
            {
                if (renderer.sharedMesh == null || renderer.sharedMesh.bindposes.Length == 0) meshesWithoutBindPoses++;
                foreach (var bone in renderer.bones)
                {
                    if (bone == null) { nullBones++; continue; }
                    string key = WardrobeController.NormalizeBoneName(bone.name);
                    if (normalized.TryGetValue(key, out string old) && old != bone.name) duplicateNames++;
                    else normalized[key] = bone.name;
                }
            }
            bool hasHips = normalized.ContainsKey("hips");
            string status = nullBones == 0 && duplicateNames == 0 && meshesWithoutBindPoses == 0 && hasHips ? "通过" : "失败";
            Debug.Log($"Mixamo 服装检查{status}：Renderer={renderers.Length}，骨骼={normalized.Count}，" +
                      $"空骨骼={nullBones}，重名={duplicateNames}，无BindPose网格={meshesWithoutBindPoses}，Hips={hasHips}。", root);
        }
    }
}
#endif
