#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Wasteland.Wardrobe.Editor
{
    /// <summary>Folder-driven FBX to runtime wardrobe prefab processor. It does not depend on the old wardrobe windows.</summary>
    public static class GenericWardrobeBatchProcessor
    {
        public const float StandardImportScale = 1.85f;

        [Serializable]
        public sealed class Request
        {
            public string inputFolderPath;
            public string outputFolderPath;
            public bool configureImporters = true;
            public bool strictHumanoid = true;
            public float importScale = StandardImportScale;
        }

        enum Slot { Unknown, Top, Middle, Bottom }
        sealed class SourcePart { public string set; public string fbxPath; public string rendererPath; public Slot slot; }

        public static string Process(Request request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            return Run(request.inputFolderPath, request.outputFolderPath, request.configureImporters, request.strictHumanoid, request.importScale);
        }

        /// <summary>CI entry: set WARDROBE_INPUT and WARDROBE_OUTPUT, then use Unity -executeMethod.</summary>
        public static void RunFromEnvironment()
        {
            string input = Environment.GetEnvironmentVariable("WARDROBE_INPUT");
            string output = Environment.GetEnvironmentVariable("WARDROBE_OUTPUT");
            if (string.IsNullOrWhiteSpace(input) || string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("WARDROBE_INPUT and WARDROBE_OUTPUT are required.");
            Run(input, output, true, true, StandardImportScale);
        }

        public static string Run(string inputFolderPath, string outputFolderPath, bool configureImporters = true,
            bool strictHumanoid = true, float importScale = StandardImportScale)
        {
            if (importScale <= 0f || float.IsNaN(importScale) || float.IsInfinity(importScale))
                throw new ArgumentOutOfRangeException(nameof(importScale), "导入缩放必须是大于0的有限数值。");
            if (!AssetDatabase.IsValidFolder(inputFolderPath)) throw new ArgumentException("输入文件夹无效：" + inputFolderPath);
            if (!AssetDatabase.IsValidFolder(outputFolderPath)) throw new ArgumentException("输出文件夹无效：" + outputFolderPath);
            string[] fbxPaths = AssetDatabase.FindAssets("t:Model", new[] { inputFolderPath })
                .Select(AssetDatabase.GUIDToAssetPath).Where(x => x.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)).Distinct().OrderBy(x => x).ToArray();
            if (fbxPaths.Length == 0) throw new InvalidOperationException("输入文件夹内没有 FBX。");

            var report = new List<string> { "# 通用服装批处理报告", "", $"输入：`{inputFolderPath}`", $"输出：`{outputFolderPath}`", "" };
            var rejected = new List<string>();
            var accepted = new List<string>();
            var parts = new List<SourcePart>();

            foreach (string path in fbxPaths)
            {
                try
                {
                    ConfigureOrValidateImporter(path, configureImporters, strictHumanoid, importScale);
                    CollectParts(path, parts);
                }
                catch (Exception e) { rejected.Add($"- `{path}`：{e.Message}"); }
            }

            var groups = parts.GroupBy(x => x.set, StringComparer.OrdinalIgnoreCase).OrderBy(x => x.Key).ToArray();
            string canonicalSignature = null;
            foreach (var group in groups)
            {
                try
                {
                    var bySlot = group.GroupBy(x => x.slot).ToDictionary(x => x.Key, x => x.ToList());
                    foreach (Slot slot in new[] { Slot.Top, Slot.Middle, Slot.Bottom })
                    {
                        if (!bySlot.TryGetValue(slot, out var values) || values.Count != 1)
                            throw new InvalidOperationException($"{SlotLabel(slot)}部件数量必须为1，实际为{(values == null ? 0 : values.Count)}。");
                    }
                    string signature = BoneSignature(bySlot[Slot.Top][0]);
                    foreach (Slot slot in new[] { Slot.Middle, Slot.Bottom })
                        if (!string.Equals(signature, BoneSignature(bySlot[slot][0]), StringComparison.Ordinal))
                            throw new InvalidOperationException($"{SlotLabel(slot)}部件与上部件的骨架签名不一致。");
                    if (canonicalSignature == null) canonicalSignature = signature;
                    else if (!string.Equals(canonicalSignature, signature, StringComparison.Ordinal))
                        throw new InvalidOperationException("骨架签名与本批次第一套服装不一致。");

                    string setFolder = EnsureFolder(outputFolderPath, Sanitize(group.Key));
                    string meshFolder = EnsureFolder(setFolder, "Meshes");
                    string prefabFolder = EnsureFolder(setFolder, "Prefabs");
                    foreach (Slot slot in new[] { Slot.Top, Slot.Middle, Slot.Bottom })
                        GeneratePart(group.Key, bySlot[slot][0], slot, meshFolder, prefabFolder);
                    accepted.Add($"- `{group.Key}`：上/中/下生成成功");
                }
                catch (Exception e) { rejected.Add($"- `{group.Key}`：{e.Message}"); }
            }

            report.Add($"## 通过（{accepted.Count}）"); report.Add(""); report.AddRange(accepted.DefaultIfEmpty("- 无")); report.Add("");
            report.Add($"## 拒绝（{rejected.Count}）"); report.Add(""); report.AddRange(rejected.DefaultIfEmpty("- 无")); report.Add("");
            report.Add("## 生成标准"); report.Add("");
            report.Add($"- Scale Factor = {importScale:0.###}"); report.Add("- Humanoid Avatar 有效"); report.Add("- 上：UV2 Role 1，Neck24");
            report.Add("- 中：UV2 Role 2 Neck24 + Role 3 Waist72"); report.Add("- 下：UV2 Role 4，Waist72");
            report.Add("- Mesh、BoneWeight、BindPose 完整并可在运行时读取");
            string reportPath = outputFolderPath.TrimEnd('/') + "/通用服装批处理报告.md";
            File.WriteAllLines(ToAbsolute(reportPath), report);
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            string summary = $"批处理完成：FBX={fbxPaths.Length}，通过套装={accepted.Count}，拒绝={rejected.Count}\n报告：{reportPath}";
            Debug.Log(summary); return summary + "\n\n" + string.Join("\n", report);
        }

        static void ConfigureOrValidateImporter(string path, bool configure, bool strictHumanoid, float importScale)
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter ?? throw new InvalidOperationException("不是有效 ModelImporter。");
            if (configure)
            {
                bool dirty = false;
                if (Mathf.Abs(importer.globalScale - importScale) > 1e-6f) { importer.globalScale = importScale; dirty = true; }
                if (!importer.isReadable) { importer.isReadable = true; dirty = true; }
                if (strictHumanoid && importer.animationType != ModelImporterAnimationType.Human) { importer.animationType = ModelImporterAnimationType.Human; dirty = true; }
                if (dirty) importer.SaveAndReimport();
            }
            if (Mathf.Abs(importer.globalScale - importScale) > 1e-6f) throw new InvalidOperationException($"Scale Factor 必须为{importScale:0.###}，当前为{importer.globalScale}。");
            if (strictHumanoid)
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var avatar = model == null ? null : model.GetComponentInChildren<Animator>(true)?.avatar;
                if (avatar == null) avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
                if (avatar == null || !avatar.isHuman || !avatar.isValid) throw new InvalidOperationException("Humanoid Avatar 无效。");
            }
        }

        static void CollectParts(string fbxPath, List<SourcePart> result)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath) ?? throw new InvalidOperationException("FBX Prefab 无法读取。");
            var instance = UnityEngine.Object.Instantiate(prefab); instance.SetActive(false);
            try
            {
                var renderers = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(x => x.sharedMesh != null).ToArray();
                if (renderers.Length == 0) throw new InvalidOperationException("没有 SkinnedMeshRenderer。");
                string fileName = Path.GetFileNameWithoutExtension(fbxPath);
                foreach (var renderer in renderers)
                {
                    Slot slot = DetectSlot(renderer.name);
                    if (slot == Slot.Unknown && renderers.Length == 1) slot = DetectSlot(fileName);
                    if (slot == Slot.Unknown) continue;
                    string set = renderers.Length == 1 ? StripSlotSuffix(fileName) : StripTechnicalSuffix(fileName);
                    result.Add(new SourcePart { set = set, fbxPath = fbxPath, rendererPath = AnimationUtility.CalculateTransformPath(renderer.transform, instance.transform), slot = slot });
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        static void GeneratePart(string setName, SourcePart source, Slot slot, string meshFolder, string prefabFolder)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(source.fbxPath);
            var instance = UnityEngine.Object.Instantiate(prefab); instance.name = Sanitize(setName) + SlotLabel(slot); instance.SetActive(false);
            try
            {
                var selectedTransform = string.IsNullOrEmpty(source.rendererPath) ? instance.transform : instance.transform.Find(source.rendererPath);
                var selected = selectedTransform == null ? null : selectedTransform.GetComponent<SkinnedMeshRenderer>();
                if (selected == null || selected.sharedMesh == null) throw new InvalidOperationException("找不到目标 Renderer：" + source.rendererPath);
                ValidateMesh(selected.sharedMesh, slot);
                foreach (var r in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true)) r.enabled = r == selected;
                string baseName = Sanitize(setName) + SlotLabel(slot);
                var readable = CloneReadable(selected.sharedMesh, baseName + "_RuntimeMesh");
                string meshPath = $"{meshFolder}/{baseName}_RuntimeMesh.asset";
                var existingMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                if (existingMesh == null)
                {
                    AssetDatabase.CreateAsset(readable, meshPath);
                    existingMesh = readable;
                }
                else
                {
                    EditorUtility.CopySerialized(readable, existingMesh);
                    UnityEngine.Object.DestroyImmediate(readable);
                    EditorUtility.SetDirty(existingMesh);
                }
                selected.sharedMesh = existingMesh; selected.enabled = true;
                instance.SetActive(true);
                string prefabPath = $"{prefabFolder}/{baseName}.prefab";
                PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        static void ValidateMesh(Mesh mesh, Slot slot)
        {
            if (mesh.vertexCount == 0) throw new InvalidOperationException("Mesh 没有顶点。");
            if (mesh.boneWeights.Length != mesh.vertexCount) throw new InvalidOperationException("BoneWeight 不完整。");
            if (mesh.bindposes == null || mesh.bindposes.Length == 0) throw new InvalidOperationException("缺少 BindPose。");
            var uv2 = new List<Vector2>(); mesh.GetUVs(1, uv2);
            if (uv2.Count != mesh.vertexCount) throw new InvalidOperationException($"UV2 不完整：{uv2.Count}/{mesh.vertexCount}。");
            if (slot == Slot.Top) RequireIds(uv2, 1, 24);
            else if (slot == Slot.Middle) { RequireIds(uv2, 2, 24); RequireIds(uv2, 3, 72); }
            else if (slot == Slot.Bottom) RequireIds(uv2, 4, 72);
        }

        static void RequireIds(List<Vector2> uv2, int role, int count)
        {
            var ids = new HashSet<int>(uv2.Where(x => Mathf.RoundToInt(x.x) == role).Select(x => Mathf.RoundToInt(x.y)).Where(x => x > 0));
            for (int id = 1; id <= count; id++) if (!ids.Contains(id)) throw new InvalidOperationException($"UV2 Role {role} 缺少接缝 ID {id}。");
        }

        static string BoneSignature(SourcePart part)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(part.fbxPath); var instance = UnityEngine.Object.Instantiate(prefab); instance.SetActive(false);
            try
            {
                var t = string.IsNullOrEmpty(part.rendererPath) ? instance.transform : instance.transform.Find(part.rendererPath);
                var r = t == null ? null : t.GetComponent<SkinnedMeshRenderer>();
                if (r == null) throw new InvalidOperationException("无法读取骨架签名。");
                return string.Join("|", r.bones.Select(x => WardrobeController.NormalizeBoneName(x?.name)).OrderBy(x => x, StringComparer.Ordinal));
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        static Mesh CloneReadable(Mesh source, string name)
        {
            var m = new Mesh { name = name, indexFormat = source.indexFormat, vertices = source.vertices, normals = source.normals, tangents = source.tangents, colors = source.colors, boneWeights = source.boneWeights, bindposes = source.bindposes, subMeshCount = source.subMeshCount };
            for (int uv = 0; uv < 8; uv++) { var values = new List<Vector4>(); source.GetUVs(uv, values); if (values.Count > 0) m.SetUVs(uv, values); }
            for (int s = 0; s < source.subMeshCount; s++) m.SetIndices(source.GetIndices(s), source.GetTopology(s), s, false, checked((int)source.GetBaseVertex(s)));
            for (int shape = 0; shape < source.blendShapeCount; shape++) for (int frame = 0; frame < source.GetBlendShapeFrameCount(shape); frame++)
            { var dv = new Vector3[source.vertexCount]; var dn = new Vector3[source.vertexCount]; var dt = new Vector3[source.vertexCount]; source.GetBlendShapeFrameVertices(shape, frame, dv, dn, dt); m.AddBlendShapeFrame(source.GetBlendShapeName(shape), source.GetBlendShapeFrameWeight(shape, frame), dv, dn, dt); }
            m.bounds = source.bounds; m.UploadMeshData(false); return m;
        }

        static Slot DetectSlot(string value)
        {
            string n = Path.GetFileNameWithoutExtension(value ?? "").Trim();
            if (n.EndsWith("_上") || n.EndsWith("上")) return Slot.Top;
            if (n.EndsWith("_中") || n.EndsWith("中")) return Slot.Middle;
            if (n.EndsWith("_下") || n.EndsWith("下")) return Slot.Bottom;
            return Slot.Unknown;
        }
        static string StripSlotSuffix(string value) { string n = Path.GetFileNameWithoutExtension(value); foreach (string s in new[] { "_上", "_中", "_下", "上", "中", "下" }) if (n.EndsWith(s)) return n.Substring(0, n.Length - s.Length); return n; }
        static string StripTechnicalSuffix(string value) { int i = value.IndexOf("_Neck", StringComparison.OrdinalIgnoreCase); return i > 0 ? value.Substring(0, i) : value; }
        static string SlotLabel(Slot slot) => slot == Slot.Top ? "上" : slot == Slot.Middle ? "中" : slot == Slot.Bottom ? "下" : "未知";
        static string Sanitize(string value) { foreach (char c in Path.GetInvalidFileNameChars()) value = value.Replace(c, '_'); return value.Trim(); }
        static string EnsureFolder(string parent, string child) { string path = parent.TrimEnd('/') + "/" + child; if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(parent, child); return path; }
        static string ToAbsolute(string assetPath) => Path.Combine(Directory.GetCurrentDirectory(), assetPath.Replace('/', Path.DirectorySeparatorChar));
    }
}
#endif
