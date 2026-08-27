#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    /// <summary>使用已验证插件内核预烘焙八种组合；运行时禁止现场重绑。</summary>
    public static class WardrobeCombinationBaker
    {
        const string SourceRoot = "Assets/h换装系统/gp用来测试了/02_导出/人工四接口v08完整角色/";
        const string HumanFbx = SourceRoot + "人_Neck24_Waist72三段.fbx";
        const string VeteranFbx = SourceRoot + "久经沙场_Neck24_Waist72三段.fbx";
        public const string Output = "Assets/h换装系统/脚本流程/八套完整人物";

        public sealed class BakedSet
        {
            public bool headVeteran, middleVeteran, lowerVeteran;
            public GameObject prefab;
        }

        [MenuItem("Tools/Wasteland Wardrobe/脚本流程/5 用插件烘焙八套完整人物")]
        public static void BakeMenu() => BakeAll();

        public static BakedSet[] BakeAll()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            if (AssetDatabase.IsValidFolder(Output)) AssetDatabase.DeleteAsset(Output);
            EnsureFolder(Output);
            var human = Load(HumanFbx);
            var veteran = Load(VeteranFbx);
            var humanParts = ChimeraBuildEngine.CollectParts(human);
            var veteranParts = ChimeraBuildEngine.CollectParts(veteran);
            var completeHuman = Load("Assets/BONE/Human.prefab");
            var templateAnimator = completeHuman.GetComponentInChildren<Animator>(true);
            var sets = new List<BakedSet>();

            for (int mask = 0; mask < 8; mask++)
            {
                bool h = (mask & 1) != 0, m = (mask & 2) != 0, l = (mask & 4) != 0;
                if (mask == 0)
                {
                    sets.Add(new BakedSet { headVeteran = false, middleVeteran = false, lowerVeteran = false, prefab = completeHuman });
                    continue;
                }
                var selections = new[]
                {
                    Pick(h ? veteranParts : humanParts, CharacterPart.Head),
                    Pick(m ? veteranParts : humanParts, CharacterPart.UpperBody),
                    Pick(l ? veteranParts : humanParts, CharacterPart.LowerBody)
                };
                GameObject result = null;
                try
                {
                    var settings = new SeamWeldSettings
                    {
                        enabled = true, weldNeck = true, weldWaist = true,
                        maximumSnapDistance = .0925f,
                        requireComplete24PointNeck = true,
                        requireComplete72PointWaist = true
                    };
                    result = ChimeraBuildEngine.BuildComposite(human, selections,
                        ChimeraRetargetMode.DirectBoneRedirect, out string report, settings, true);
                    var animator = result.GetComponentInChildren<Animator>(true) ?? result.AddComponent<Animator>();
                    animator.avatar = ChimeraBuildEngine.FindHumanAvatar(human);
                    if (templateAnimator != null) animator.runtimeAnimatorController = templateAnimator.runtimeAnimatorController;
                    string code = (h ? "久" : "人") + (m ? "久" : "人") + (l ? "久" : "人");
                    string path = ChimeraBuildEngine.SaveAssets(result, Output, code + "_插件预烘焙完整人物");
                    ChimeraBuildEngine.ValidateAndRepairSavedPrefab(path);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    var renderer = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
                    if (renderer.sharedMesh.bindposes.Length != renderer.bones.Length || renderer.bones.Any(x => x == null))
                        throw new InvalidOperationException(code + " validation failed.\n" + report);
                    sets.Add(new BakedSet { headVeteran = h, middleVeteran = m, lowerVeteran = l, prefab = prefab });
                }
                catch (Exception exception)
                {
                    Debug.LogWarning($"组合 {(h ? "久" : "人")}{(m ? "久" : "人")}{(l ? "久" : "人")} 未通过插件验证，运行时将禁用：{exception.Message}");
                }
                finally { if (result != null) UnityEngine.Object.DestroyImmediate(result); }
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"插件预烘焙完成：可用组合 {sets.Count}/8。未通过的组合运行时将拒绝，不再重绑骨骼。");
            return sets.ToArray();
        }

        static ChimeraPartSelection Pick(IEnumerable<ChimeraPartSelection> list, CharacterPart part) =>
            list.FirstOrDefault(x => x.part == part) ?? throw new InvalidOperationException("Missing " + part);
        static GameObject Load(string path) => AssetDatabase.LoadAssetAtPath<GameObject>(path) ?? throw new InvalidOperationException("Missing asset: " + path);
        static void EnsureFolder(string folder)
        {
            string[] parts = folder.Split('/'); string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            { string next = current + "/" + parts[i]; if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]); current = next; }
        }
    }
}
#endif
