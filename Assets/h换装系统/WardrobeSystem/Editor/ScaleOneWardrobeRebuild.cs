#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    /// <summary>Rebuilds six wardrobe part prefabs exclusively from Unity-exported Scale=1 FBXs.</summary>
    public static class ScaleOneWardrobeRebuild
    {
        const string InputFolder = "Assets/h换装系统/UnityScale1导出";
        const string OutputFolder = "Assets/h换装系统/Scale1生成资源";
        const string RunOnceMarker = OutputFolder + "/运行Scale1六部件重建.once";

        [InitializeOnLoadMethod]
        static void SchedulePendingRun()
        {
            EditorApplication.delayCall += TryRunPending;
        }

        static void TryRunPending()
        {
            string markerAbsolutePath = ToAbsolute(RunOnceMarker);
            if (!File.Exists(markerAbsolutePath)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += TryRunPending;
                return;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.isPlaying = false;
                EditorApplication.delayCall += TryRunPending;
                return;
            }
            File.Delete(markerAbsolutePath);
            AssetDatabase.Refresh();
            try { Run(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }

        [MenuItem("Tools/服装系统/资源处理/从 Scale=1 FBX 重建六个部件")]
        public static void Run()
        {
            EnsureFolder(OutputFolder);
            string result = GenericWardrobeBatchProcessor.Run(InputFolder, OutputFolder, true, true, 1f);
            ValidateOutputs();
            File.WriteAllText(ToAbsolute(OutputFolder + "/Scale1六部件重建完成.txt"),
                "PASS\n输入：" + InputFolder + "\n输出：" + OutputFolder + "\n\n" + result);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("Scale=1 六部件重建：PASS\n" + OutputFolder);
        }

        static void ValidateOutputs()
        {
            string[] prefabs = AssetDatabase.FindAssets("t:Prefab", new[] { OutputFolder })
                .Select(AssetDatabase.GUIDToAssetPath).ToArray();
            if (prefabs.Length != 6)
                throw new InvalidOperationException("Scale=1 输出必须正好包含六个部件 Prefab，实际=" + prefabs.Length);

            foreach (string prefabPath in prefabs)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null) throw new InvalidOperationException("无法读取部件：" + prefabPath);
                var renderers = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(renderer => renderer.enabled && renderer.sharedMesh != null).ToArray();
                if (renderers.Length != 1)
                    throw new InvalidOperationException(prefab.name + " 必须只有一个启用的蒙皮网格。");
                var renderer = renderers[0];
                if (renderer.bones.Length != 65 || renderer.bones.Any(bone => bone == null))
                    throw new InvalidOperationException(prefab.name + " 的 65 骨骼引用不完整。");
                if (renderer.sharedMesh.bindposes.Length != renderer.bones.Length)
                    throw new InvalidOperationException(prefab.name + " 的 BindPose 与骨骼数量不一致。");
            }

            string[] fbxPaths = AssetDatabase.FindAssets("t:Model", new[] { InputFolder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (fbxPaths.Length != 2)
                throw new InvalidOperationException("Scale=1 输入必须正好包含两份完整 FBX，实际=" + fbxPaths.Length);
            foreach (string fbxPath in fbxPaths)
            {
                var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                if (importer == null || Mathf.Abs(importer.globalScale - 1f) > 0.000001f)
                    throw new InvalidOperationException(fbxPath + " 的 Scale Factor 不是 1。");
            }
        }

        static void EnsureFolder(string assetPath)
        {
            string[] parts = assetPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        static string ToAbsolute(string assetPath)
        {
            return Path.Combine(Directory.GetCurrentDirectory(), assetPath.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
#endif
