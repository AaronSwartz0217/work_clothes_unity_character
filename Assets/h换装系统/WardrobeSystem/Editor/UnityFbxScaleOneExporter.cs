#if UNITY_EDITOR && WARDROBE_ENABLE_FBX_EXPORTER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Formats.Fbx.Exporter;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    /// <summary>
    /// Uses Unity FBX Exporter to bake the currently evaluated model size into a new FBX.
    /// The source importer is never modified; generated FBXs are reimported with Scale Factor 1.
    /// </summary>
    public static class UnityFbxScaleOneExporter
    {
        const string SourceFolder = "Assets/h换装系统/gp用来测试了/02_导出/人工四接口v08完整角色";
        const string OutputFolder = "Assets/h换装系统/UnityScale1导出";
        const string HumanSource = SourceFolder + "/人_Neck24_Waist72三段.fbx";
        const string VeteranSource = SourceFolder + "/久经沙场_Neck24_Waist72三段.fbx";
        const string RunOnceMarker = OutputFolder + "/运行UnityScale1导出.once";

        [InitializeOnLoadMethod]
        static void SchedulePendingRun()
        {
            EditorApplication.delayCall += TryRunPending;
        }

        static void TryRunPending()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += TryRunPending;
                return;
            }
            string markerAbsolutePath = ToAbsolute(RunOnceMarker);
            if (!File.Exists(markerAbsolutePath)) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.isPlaying = false;
                EditorApplication.delayCall += TryRunPending;
                return;
            }
            File.Delete(markerAbsolutePath);
            AssetDatabase.Refresh();
            try { RunAll(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }

        sealed class ExportJob
        {
            public string sourcePath;
            public string outputName;
        }

        sealed class Snapshot
        {
            public Vector3 size;
            public int rendererCount;
            public int vertexCount;
            public int materialSlots;
            public int uniqueBones;
            public string boneSignature;
            public Dictionary<int, HashSet<int>> seamIds;
            public Dictionary<int, int> seamVertexCounts;
        }

        [MenuItem("Tools/服装系统/资源处理/Unity FBX Exporter：生成 Scale=1 源模型")]
        public static void RunAll()
        {
            var jobs = new[]
            {
                new ExportJob { sourcePath = HumanSource, outputName = "人_Neck24_Waist72三段_UnityScale1.fbx" },
                new ExportJob { sourcePath = VeteranSource, outputName = "久经沙场_Neck24_Waist72三段_UnityScale1.fbx" }
            };

            EnsureFolder(OutputFolder);
            var report = new List<string>
            {
                "# Unity FBX Exporter Scale=1 验证报告",
                "",
                "- 处理方式：使用 Unity FBX Exporter 烘焙当前实际尺寸",
                "- Blender 插件：未使用",
                "- 源 FBX：不修改",
                "- 输出 FBX：Scale Factor = 1",
                ""
            };

            foreach (var job in jobs)
                ExportAndValidate(job, report);

            string reportAssetPath = OutputFolder + "/Scale1导出验证报告.md";
            File.WriteAllLines(ToAbsolute(reportAssetPath), report);
            AssetDatabase.ImportAsset(reportAssetPath, ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.SaveAssets();

            string message = "Unity Scale=1 FBX 导出与验证通过。\n" + reportAssetPath;
            Debug.Log(message);
            if (!Application.isBatchMode)
                EditorUtility.DisplayDialog("服装资源处理", message, "确定");
        }

        /// <summary>Command line entry point for repeatable validation.</summary>
        public static void RunAllFromCommandLine()
        {
            try
            {
                RunAll();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            }
        }

        static void ExportAndValidate(ExportJob job, List<string> report)
        {
            var sourceImporter = AssetImporter.GetAtPath(job.sourcePath) as ModelImporter;
            if (sourceImporter == null)
                throw new InvalidOperationException("找不到源 FBX：" + job.sourcePath);

            var sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(job.sourcePath);
            if (sourcePrefab == null)
                throw new InvalidOperationException("无法加载源 FBX：" + job.sourcePath);

            Snapshot sourceSnapshot = Capture(sourcePrefab);
            string outputAssetPath = OutputFolder + "/" + job.outputName;
            string outputAbsolutePath = ToAbsolute(outputAssetPath);
            if (File.Exists(outputAbsolutePath))
                File.Delete(outputAbsolutePath);
            if (File.Exists(outputAbsolutePath + ".meta"))
                File.Delete(outputAbsolutePath + ".meta");

            GameObject instance = null;
            try
            {
                instance = UnityEngine.Object.Instantiate(sourcePrefab);
                instance.name = Path.GetFileNameWithoutExtension(job.outputName);
                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                instance.transform.localScale = Vector3.one;
                instance.SetActive(true);

                string exportedPath = ModelExporter.ExportObject(outputAbsolutePath, instance);
                if (string.IsNullOrEmpty(exportedPath) || !File.Exists(outputAbsolutePath))
                    throw new InvalidOperationException("Unity FBX Exporter 未生成文件：" + outputAssetPath);
            }
            finally
            {
                if (instance != null)
                    UnityEngine.Object.DestroyImmediate(instance);
            }

            AssetDatabase.ImportAsset(outputAssetPath, ImportAssetOptions.ForceSynchronousImport);
            ConfigureOutputImporter(outputAssetPath);

            var outputPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(outputAssetPath);
            if (outputPrefab == null)
                throw new InvalidOperationException("无法重新读取导出的 FBX：" + outputAssetPath);

            Snapshot outputSnapshot = Capture(outputPrefab);
            Validate(job, sourceImporter, sourceSnapshot, outputSnapshot, outputAssetPath, outputPrefab);

            report.Add("## " + Path.GetFileNameWithoutExtension(job.outputName));
            report.Add("");
            report.Add("- 源 Scale Factor：" + sourceImporter.globalScale.ToString("0.###"));
            report.Add("- 输出 Scale Factor：1");
            report.Add($"- 尺寸（源 → 输出）：{Format(sourceSnapshot.size)} → {Format(outputSnapshot.size)}");
            report.Add($"- SkinnedMeshRenderer：{outputSnapshot.rendererCount}");
            report.Add($"- 顶点总数（源 → 输出）：{sourceSnapshot.vertexCount} → {outputSnapshot.vertexCount}");
            report.Add($"- 唯一骨骼：{outputSnapshot.uniqueBones}");
            report.Add($"- 材质槽：{outputSnapshot.materialSlots}");
            report.Add($"- 接缝物理顶点副本 Role1/2/3/4（源 → 输出）：{FormatSeamCounts(sourceSnapshot.seamVertexCounts, outputSnapshot.seamVertexCounts)}");
            report.Add("- BoneWeight / BindPose / UV2 Neck24 + Waist72：PASS");
            report.Add("- Humanoid Avatar：PASS");
            report.Add("");
        }

        static void ConfigureOutputImporter(string assetPath)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as ModelImporter;
            if (importer == null)
                throw new InvalidOperationException("输出不是有效 ModelImporter：" + assetPath);

            importer.globalScale = 1f;
            importer.isReadable = true;
            importer.importBlendShapes = true;
            importer.generateSecondaryUV = false;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.SaveAndReimport();
        }

        static void Validate(ExportJob job, ModelImporter sourceImporter, Snapshot source, Snapshot output,
            string outputAssetPath, GameObject outputPrefab)
        {
            var outputImporter = AssetImporter.GetAtPath(outputAssetPath) as ModelImporter;
            if (outputImporter == null || Mathf.Abs(outputImporter.globalScale - 1f) > 0.000001f)
                throw new InvalidOperationException(job.outputName + " 的 Scale Factor 不是 1。");

            Avatar avatar = outputPrefab.GetComponentInChildren<Animator>(true)?.avatar;
            if (avatar == null)
                avatar = AssetDatabase.LoadAllAssetsAtPath(outputAssetPath).OfType<Avatar>().FirstOrDefault();
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
                throw new InvalidOperationException(job.outputName + " 的 Humanoid Avatar 无效。");

            if (output.rendererCount != source.rendererCount)
                throw new InvalidOperationException($"{job.outputName} 的蒙皮网格数量变化：{source.rendererCount} → {output.rendererCount}。");
            int vertexDelta = Math.Abs(output.vertexCount - source.vertexCount);
            int allowedVertexDelta = Math.Max(1, Mathf.CeilToInt(source.vertexCount * 0.001f));
            if (vertexDelta > allowedVertexDelta)
                throw new InvalidOperationException($"{job.outputName} 的非接缝拓扑变化过大：{source.vertexCount} → {output.vertexCount}。");
            if (output.materialSlots != source.materialSlots)
                throw new InvalidOperationException($"{job.outputName} 的材质槽数量变化：{source.materialSlots} → {output.materialSlots}。");
            if (output.uniqueBones != source.uniqueBones || output.boneSignature != source.boneSignature)
                throw new InvalidOperationException($"{job.outputName} 的骨骼签名变化：{source.uniqueBones} → {output.uniqueBones}。");

            ValidateSize(job.outputName, source.size, output.size);
            ValidateSeamVertexCounts(job.outputName, source.seamVertexCounts, output.seamVertexCounts);
            RequireIds(output.seamIds, 1, 24, job.outputName);
            RequireIds(output.seamIds, 2, 24, job.outputName);
            RequireIds(output.seamIds, 3, 72, job.outputName);
            RequireIds(output.seamIds, 4, 72, job.outputName);
        }

        static Snapshot Capture(GameObject prefab)
        {
            GameObject instance = null;
            try
            {
                instance = UnityEngine.Object.Instantiate(prefab);
                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                instance.transform.localScale = Vector3.one;
                instance.SetActive(true);

                var renderers = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(renderer => renderer.sharedMesh != null).ToArray();
                if (renderers.Length == 0)
                    throw new InvalidOperationException(prefab.name + " 没有 SkinnedMeshRenderer。");

                bool hasBounds = false;
                Bounds combined = default;
                int vertices = 0;
                int materialSlots = 0;
                var uniqueBones = new HashSet<string>(StringComparer.Ordinal);
                var seamIds = new Dictionary<int, HashSet<int>>();
                var seamVertexCounts = new Dictionary<int, int>();

                foreach (var renderer in renderers)
                {
                    Mesh mesh = renderer.sharedMesh;
                    if (!mesh.isReadable)
                        throw new InvalidOperationException(mesh.name + " 不可读。");
                    if (mesh.boneWeights.Length != mesh.vertexCount)
                        throw new InvalidOperationException(mesh.name + " 的 BoneWeight 不完整。");
                    if (mesh.bindposes == null || mesh.bindposes.Length == 0)
                        throw new InvalidOperationException(mesh.name + " 缺少 BindPose。");

                    vertices += mesh.vertexCount;
                    materialSlots += renderer.sharedMaterials.Length;
                    foreach (Transform bone in renderer.bones)
                    {
                        if (bone == null)
                            throw new InvalidOperationException(renderer.name + " 存在空骨骼引用。");
                        uniqueBones.Add(NormalizeBoneName(bone.name));
                    }

                    var uv2 = new List<Vector2>();
                    mesh.GetUVs(1, uv2);
                    if (uv2.Count != mesh.vertexCount)
                        throw new InvalidOperationException($"{mesh.name} 的 UV2 不完整：{uv2.Count}/{mesh.vertexCount}。");
                    foreach (Vector2 value in uv2)
                    {
                        int role = Mathf.RoundToInt(value.x);
                        int id = Mathf.RoundToInt(value.y);
                        if (role < 1 || role > 4 || id <= 0) continue;
                        if (!seamIds.TryGetValue(role, out var ids))
                            seamIds.Add(role, ids = new HashSet<int>());
                        ids.Add(id);
                        seamVertexCounts[role] = seamVertexCounts.TryGetValue(role, out int roleCount) ? roleCount + 1 : 1;
                    }

                    Bounds bounds = renderer.bounds;
                    if (!hasBounds) { combined = bounds; hasBounds = true; }
                    else combined.Encapsulate(bounds);
                }

                string signature = string.Join("|", uniqueBones.OrderBy(name => name, StringComparer.Ordinal));
                return new Snapshot
                {
                    size = combined.size,
                    rendererCount = renderers.Length,
                    vertexCount = vertices,
                    materialSlots = materialSlots,
                    uniqueBones = uniqueBones.Count,
                    boneSignature = signature,
                    seamIds = seamIds,
                    seamVertexCounts = seamVertexCounts
                };
            }
            finally
            {
                if (instance != null)
                    UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        static void ValidateSize(string label, Vector3 source, Vector3 output)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                float a = source[axis];
                float b = output[axis];
                if (a <= 0.000001f || b <= 0.000001f)
                    throw new InvalidOperationException(label + " 的包围盒尺寸无效。");
                float ratio = b / a;
                if (ratio < 0.995f || ratio > 1.005f)
                    throw new InvalidOperationException($"{label} 的尺寸未正确烘焙，轴 {axis} 比例={ratio:0.######}。");
            }
        }

        static void RequireIds(Dictionary<int, HashSet<int>> values, int role, int count, string label)
        {
            if (!values.TryGetValue(role, out var ids))
                throw new InvalidOperationException($"{label} 缺少 UV2 Role {role}。");
            for (int id = 1; id <= count; id++)
                if (!ids.Contains(id))
                    throw new InvalidOperationException($"{label} 的 UV2 Role {role} 缺少 ID {id}。");
        }

        static void ValidateSeamVertexCounts(string label, Dictionary<int, int> source, Dictionary<int, int> output)
        {
            for (int role = 1; role <= 4; role++)
            {
                int sourceCount = source.TryGetValue(role, out int a) ? a : 0;
                int outputCount = output.TryGetValue(role, out int b) ? b : 0;
                int allowedReindexDelta = Math.Max(2, Mathf.CeilToInt(sourceCount * 0.02f));
                if (Math.Abs(outputCount - sourceCount) > allowedReindexDelta)
                    throw new InvalidOperationException($"{label} 的接缝 Role {role} 物理顶点副本变化过大：{sourceCount} → {outputCount}。");
            }
        }

        static string FormatSeamCounts(Dictionary<int, int> source, Dictionary<int, int> output)
        {
            var values = new List<string>();
            for (int role = 1; role <= 4; role++)
            {
                int a = source.TryGetValue(role, out int sourceCount) ? sourceCount : 0;
                int b = output.TryGetValue(role, out int outputCount) ? outputCount : 0;
                values.Add($"R{role} {a}→{b}");
            }
            return string.Join("，", values);
        }

        static string NormalizeBoneName(string value)
        {
            string name = value ?? string.Empty;
            int colon = name.LastIndexOf(':');
            if (colon >= 0) name = name.Substring(colon + 1);
            return name.Trim();
        }

        static string Format(Vector3 value) => $"({value.x:0.######}, {value.y:0.######}, {value.z:0.######})";

        static void EnsureFolder(string assetPath)
        {
            string[] parts = assetPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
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
