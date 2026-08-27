#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Wasteland.Wardrobe.FiveSlot;

namespace Wasteland.Wardrobe.FiveSlot.Editor
{
    public static class FiveSlotCombinationTest
    {
        const string Root = "Assets/CCCCC_FiveSlot";
        const string CatalogPath = Root + "/Data/五槽位标准搭配.asset";
        const string ValidationRoot = Root + "/Validation";
        const string TestMarker = Root + "/RunAll32.once";
        static readonly HashSet<string> AnimationCases = new HashSet<string>
        {
            "11111", "22222", "21111", "12111", "11211", "11121", "11112",
            "12222", "21222", "22122", "22212", "22221",
        };

        sealed class Row
        {
            public string code;
            public int vertices;
            public int materials;
            public int bones;
            public int bindPoses;
            public int nullBones;
            public int externalBones;
            public float seamError;
            public float restPoseCorrection;
            public float skeletonScaleDelta;
            public long totalMs;
            public long maxStepMs;
            public float animationMin = 1f;
            public float animationMax = 1f;
            public float animatedSeamError;
            public string animation = "静态";
        }

        [InitializeOnLoadMethod]
        static void ScheduleMarkerTest()
        {
            EditorApplication.delayCall += TryRunMarkerTest;
        }

        static void TryRunMarkerTest()
        {
            string marker = Path.Combine(Directory.GetCurrentDirectory(), TestMarker.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(marker)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += TryRunMarkerTest;
                return;
            }
            if (EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false;
                EditorApplication.delayCall += TryRunMarkerTest;
                return;
            }
            File.Delete(marker);
            AssetDatabase.Refresh();
            string problem = Path.Combine(Directory.GetCurrentDirectory(),
                (ValidationRoot + "/五槽位32组动态接缝问题_自动生成.txt").Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(problem)) File.Delete(problem);
            try { RunAll32(); }
            catch (Exception exception)
            {
                File.WriteAllText(problem, exception.ToString());
                AssetDatabase.Refresh();
                UnityEngine.Debug.LogException(exception);
            }
        }

        [MenuItem("Tools/服装系统/五槽位/2 自动测试全部32种组合")]
        public static void RunAll32()
        {
            EnsureFolder(ValidationRoot);
            var catalog = Load<FiveSlotCatalog>(CatalogPath);
            var clips = new[] { "Idle.fbx", "Run Forward.fbx", "Jumping.fbx" }
                .Select(LoadClip).ToArray();
            var rows = new List<Row>();
            for (int mask = 0; mask < 32; mask++)
            {
                string code = Code(mask);
                rows.Add(Test(code, catalog, clips));
            }
            WriteReports(rows);
            AssetDatabase.Refresh();
            UnityEngine.Debug.Log($"FIVE_SLOT_32_COMBINATIONS_PASS count={rows.Count} maxSeam={rows.Max(row => row.seamError):F8} " +
                                  $"maxTotalMs={rows.Max(row => row.totalMs)} maxStepMs={rows.Max(row => row.maxStepMs)}");
        }

        [MenuItem("Tools/服装系统/五槽位/诊断/打印十个部件尺度与接缝")]
        public static void DiagnoseImports()
        {
            var catalog = Load<FiveSlotCatalog>(CatalogPath);
            DiagnoseSourcePair("人 waist", catalog.outfit1.parts.top, 3, catalog.outfit1.parts.pants, 4, 72);
            DiagnoseSourcePair("久经沙场 waist", catalog.outfit2.parts.top, 3, catalog.outfit2.parts.pants, 4, 72);
            DiagnoseSourcePair("人 neck", catalog.outfit1.parts.head, 1, catalog.outfit1.parts.top, 2, 24);
            DiagnoseSourcePair("久经沙场 neck", catalog.outfit2.parts.head, 1, catalog.outfit2.parts.top, 2, 24);
            DiagnoseSourcePair("人 left wrist", catalog.outfit1.parts.top, 5, catalog.outfit1.parts.gloves, 6, 40);
            DiagnoseSourcePair("人 right wrist", catalog.outfit1.parts.top, 7, catalog.outfit1.parts.gloves, 8, 40);
            DiagnoseSourcePair("人 left ankle", catalog.outfit1.parts.pants, 9, catalog.outfit1.parts.shoes, 10, 64);
            DiagnoseSourcePair("人 right ankle", catalog.outfit1.parts.pants, 11, catalog.outfit1.parts.shoes, 12, 64);
            DiagnoseSourcePair("久经沙场 left wrist", catalog.outfit2.parts.top, 5, catalog.outfit2.parts.gloves, 6, 40);
            DiagnoseSourcePair("久经沙场 right wrist", catalog.outfit2.parts.top, 7, catalog.outfit2.parts.gloves, 8, 40);
            DiagnoseSourcePair("久经沙场 left ankle", catalog.outfit2.parts.pants, 9, catalog.outfit2.parts.shoes, 10, 64);
            DiagnoseSourcePair("久经沙场 right ankle", catalog.outfit2.parts.pants, 11, catalog.outfit2.parts.shoes, 12, 64);
            foreach (var set in new[] { catalog.outfit1, catalog.outfit2 })
            {
                foreach (GameObject prefab in set.parts.ToArray())
                {
                    GameObject instance = UnityEngine.Object.Instantiate(prefab);
                    try
                    {
                        var renderer = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
                        var uv2 = new List<Vector2>();
                        renderer.sharedMesh.GetUVs(1, uv2);
                        var roles = new Dictionary<int, List<Vector3>>();
                        Vector3[] vertices = renderer.sharedMesh.vertices;
                        for (int index = 0; index < uv2.Count; index++)
                        {
                            int role = Mathf.RoundToInt(uv2[index].x);
                            int id = Mathf.RoundToInt(uv2[index].y);
                            if (role < 1 || role > 12 || id < 1) continue;
                            if (!roles.TryGetValue(role, out var points)) roles[role] = points = new List<Vector3>();
                            points.Add(renderer.transform.TransformPoint(vertices[index]));
                        }
                        string roleText = string.Join("; ", roles.OrderBy(pair => pair.Key).Select(pair =>
                        {
                            Vector3 center = pair.Value.Aggregate(Vector3.zero, (sum, value) => sum + value) / pair.Value.Count;
                            return $"R{pair.Key}:n={pair.Value.Count},c={center}";
                        }));
                        Transform hips = renderer.bones.FirstOrDefault(value => value != null &&
                            FiveSlotRuntimeAssembler.NormalizeBoneName(value.name) == "hips");
                        Transform head = renderer.bones.FirstOrDefault(value => value != null &&
                            FiveSlotRuntimeAssembler.NormalizeBoneName(value.name) == "head");
                        UnityEngine.Debug.Log($"FIVE_SLOT_IMPORT {prefab.name} rootScale={prefab.transform.localScale} " +
                                              $"rendererScale={renderer.transform.lossyScale} meshBounds={renderer.sharedMesh.bounds} " +
                                              $"hips={hips?.position} head={head?.position} {roleText}");
                    }
                    finally { UnityEngine.Object.DestroyImmediate(instance); }
                }
            }
        }

        static void DiagnoseSourcePair(string label, GameObject aPrefab, int aRole, GameObject bPrefab, int bRole, int count)
        {
            GameObject aRoot = UnityEngine.Object.Instantiate(aPrefab);
            GameObject bRoot = UnityEngine.Object.Instantiate(bPrefab);
            try
            {
                var a = RolePoints(aRoot.GetComponentInChildren<SkinnedMeshRenderer>(true), aRole);
                var b = RolePoints(bRoot.GetComponentInChildren<SkinnedMeshRenderer>(true), bRole);
                float maximum = 0f;
                for (int id = 1; id <= count; id++)
                {
                    if (!a.TryGetValue(id, out var aa) || !b.TryGetValue(id, out var bb))
                        throw new InvalidOperationException($"DIAG {label} missing id {id}");
                    Vector3 ca = aa.Aggregate(Vector3.zero, (sum, value) => sum + value) / aa.Count;
                    Vector3 cb = bb.Aggregate(Vector3.zero, (sum, value) => sum + value) / bb.Count;
                    maximum = Mathf.Max(maximum, Vector3.Distance(ca, cb));
                }
                UnityEngine.Debug.Log($"FIVE_SLOT_SOURCE_PAIR {label} max={maximum:F8}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(aRoot);
                UnityEngine.Object.DestroyImmediate(bRoot);
            }
        }

        static Dictionary<int, List<Vector3>> RolePoints(SkinnedMeshRenderer renderer, int requestedRole)
        {
            var result = new Dictionary<int, List<Vector3>>();
            var uv2 = new List<Vector2>();
            renderer.sharedMesh.GetUVs(1, uv2);
            Vector3[] vertices = renderer.sharedMesh.vertices;
            for (int index = 0; index < uv2.Count; index++)
            {
                int role = Mathf.RoundToInt(uv2[index].x);
                int id = Mathf.RoundToInt(uv2[index].y);
                if (role != requestedRole || id < 1) continue;
                if (!result.TryGetValue(id, out var points)) result[id] = points = new List<Vector3>();
                points.Add(renderer.transform.TransformPoint(vertices[index]));
            }
            return result;
        }

        static Row Test(string code, FiveSlotCatalog catalog, AnimationClip[] clips)
        {
            GameObject result = null;
            FiveSlotBuildReport report = null;
            long maximumStep = 0;
            var total = Stopwatch.StartNew();
            IEnumerator routine = FiveSlotRuntimeAssembler.BuildOverFrames(catalog.subjectSkeletonPrefab,
                Resolve(catalog, code), null, code, (value, valueReport) => { result = value; report = valueReport; });
            while (true)
            {
                var step = Stopwatch.StartNew();
                bool more = routine.MoveNext();
                step.Stop();
                maximumStep = Math.Max(maximumStep, step.ElapsedMilliseconds);
                if (!more) break;
            }
            total.Stop();
            if (result == null || report == null) throw new InvalidOperationException(code + " 没有构建结果。");
            try
            {
                result.SetActive(true);
                var renderers = result.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(value => value.enabled && value.sharedMesh != null).ToArray();
                if (renderers.Length != 1) throw new InvalidOperationException(code + " 合并后启用网格不是 1。");
                var renderer = renderers[0];
                var hierarchy = new HashSet<Transform>(result.GetComponentsInChildren<Transform>(true));
                int nullBones = renderer.bones.Count(value => value == null);
                int externalBones = renderer.bones.Count(value => value != null && !hierarchy.Contains(value));
                if (nullBones != 0 || externalBones != 0)
                    throw new InvalidOperationException($"{code} 骨骼引用异常：null={nullBones}, external={externalBones}。");
                if (renderer.bones.Length != 65 || renderer.sharedMesh.bindposes.Length != 65)
                    throw new InvalidOperationException($"{code} 骨骼/BindPose 不是 65/65：{renderer.bones.Length}/{renderer.sharedMesh.bindposes.Length}。");
                if (renderer.sharedMaterials.Any(value => value == null))
                    throw new InvalidOperationException(code + " 存在丢失材质。");

                float seam = MeasureSeams(renderer);
                if (seam > 1e-5f) throw new InvalidOperationException($"{code} 焊接后接缝误差 {seam:F8}m。");
                var row = new Row
                {
                    code = code,
                    vertices = renderer.sharedMesh.vertexCount,
                    materials = renderer.sharedMaterials.Length,
                    bones = renderer.bones.Length,
                    bindPoses = renderer.sharedMesh.bindposes.Length,
                    nullBones = nullBones,
                    externalBones = externalBones,
                    seamError = seam,
                    restPoseCorrection = report.maximumRestPoseCorrection,
                    skeletonScaleDelta = report.maximumSkeletonScaleDelta,
                    totalMs = total.ElapsedMilliseconds,
                    maxStepMs = maximumStep,
                };
                if (AnimationCases.Contains(code)) TestAnimations(result, renderer, clips, row);
                return row;
            }
            finally { UnityEngine.Object.DestroyImmediate(result); }
        }

        static void TestAnimations(GameObject result, SkinnedMeshRenderer renderer, AnimationClip[] clips, Row row)
        {
            Bounds rest = BakeBounds(renderer);
            float restDiagonal = rest.size.magnitude;
            if (!Finite(restDiagonal) || restDiagonal < 0.1f) throw new InvalidOperationException(row.code + " 静态包围盒无效。");
            float minimum = float.MaxValue;
            float maximum = 0f;
            foreach (AnimationClip clip in clips)
            {
                for (int frame = 0; frame <= 20; frame++)
                {
                    clip.SampleAnimation(result, clip.length * frame / 20f);
                    float ratio = BakeBounds(renderer).size.magnitude / restDiagonal;
                    if (!Finite(ratio) || ratio < 0.60f || ratio > 1.45f)
                        throw new InvalidOperationException($"{row.code} 动画 {clip.name} 第{frame}帧包围盒比例异常：{ratio:F6}。");
                    if (renderer.bones.Any(bone => bone == null || !Finite(bone.position)))
                        throw new InvalidOperationException(row.code + " 动画采样出现无效骨骼。");
                    float animatedSeam = MeasureBakedSeams(renderer);
                    row.animatedSeamError = Mathf.Max(row.animatedSeamError, animatedSeam);
                    if (animatedSeam > 1e-4f)
                        throw new InvalidOperationException($"{row.code} 动画 {clip.name} 第{frame}帧接缝误差：{animatedSeam:F8}m。");
                    minimum = Mathf.Min(minimum, ratio);
                    maximum = Mathf.Max(maximum, ratio);
                }
            }
            row.animationMin = minimum;
            row.animationMax = maximum;
            row.animation = "Idle/Run/Jump 63帧";
        }

        static float MeasureSeams(SkinnedMeshRenderer renderer)
        {
            return MeasureSeams(renderer, renderer.sharedMesh.vertices);
        }

        static float MeasureBakedSeams(SkinnedMeshRenderer renderer)
        {
            var mesh = new Mesh();
            try
            {
                renderer.BakeMesh(mesh, true);
                return MeasureSeams(renderer, mesh.vertices);
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }

        static float MeasureSeams(SkinnedMeshRenderer renderer, Vector3[] vertices)
        {
            var uv2 = new List<Vector2>();
            renderer.sharedMesh.GetUVs(1, uv2);
            var values = new Dictionary<(int role, int id), List<Vector3>>();
            for (int index = 0; index < uv2.Count; index++)
            {
                int role = Mathf.RoundToInt(uv2[index].x);
                int id = Mathf.RoundToInt(uv2[index].y);
                if (role < 1 || role > 12 || id < 1) continue;
                if (!values.TryGetValue((role, id), out var points)) values[(role, id)] = points = new List<Vector3>();
                points.Add(renderer.transform.TransformPoint(vertices[index]));
            }
            var pairs = new[] { (1, 2, 24), (3, 4, 72), (5, 6, 40), (7, 8, 40), (9, 10, 64), (11, 12, 64) };
            float maximum = 0f;
            foreach (var pair in pairs)
                for (int id = 1; id <= pair.Item3; id++)
                {
                    if (!values.TryGetValue((pair.Item1, id), out var anchors) ||
                        !values.TryGetValue((pair.Item2, id), out var movers))
                        throw new InvalidOperationException($"合并网格缺少 Role {pair.Item1}/{pair.Item2} ID {id}。");
                    Vector3 target = anchors.Aggregate(Vector3.zero, (sum, value) => sum + value) / anchors.Count;
                    foreach (Vector3 mover in movers) maximum = Mathf.Max(maximum, Vector3.Distance(target, mover));
                }
            return maximum;
        }

        static FiveSlotParts Resolve(FiveSlotCatalog catalog, string code) => new FiveSlotParts
        {
            head = code[0] == '1' ? catalog.outfit1.parts.head : catalog.outfit2.parts.head,
            top = code[1] == '1' ? catalog.outfit1.parts.top : catalog.outfit2.parts.top,
            gloves = code[2] == '1' ? catalog.outfit1.parts.gloves : catalog.outfit2.parts.gloves,
            pants = code[3] == '1' ? catalog.outfit1.parts.pants : catalog.outfit2.parts.pants,
            shoes = code[4] == '1' ? catalog.outfit1.parts.shoes : catalog.outfit2.parts.shoes,
        };

        static AnimationClip LoadClip(string file)
        {
            string path = "Assets/CCCCC/animate/" + file;
            return AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .FirstOrDefault(value => !value.name.StartsWith("__preview__", StringComparison.Ordinal))
                ?? throw new InvalidOperationException("缺少动画：" + path);
        }

        static Bounds BakeBounds(SkinnedMeshRenderer renderer)
        {
            var mesh = new Mesh();
            try
            {
                renderer.BakeMesh(mesh, true);
                return TransformBounds(renderer.transform.localToWorldMatrix, mesh.bounds);
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }

        static Bounds TransformBounds(Matrix4x4 matrix, Bounds bounds)
        {
            Vector3 center = matrix.MultiplyPoint3x4(bounds.center);
            Vector3 extents = bounds.extents;
            Vector3 x = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
            Vector3 y = matrix.MultiplyVector(new Vector3(0f, extents.y, 0f));
            Vector3 z = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));
            extents = new Vector3(
                Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y),
                Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
            return new Bounds(center, extents * 2f);
        }

        static void WriteReports(List<Row> rows)
        {
            string csv = "组合,顶点,材质槽,骨骼,BindPose,空骨骼,外部骨骼,静态接缝最大误差m,动画接缝最大误差m,静止位最大适配m,骨架比例最大偏差,总耗时ms,最大步骤ms,动画,动画尺寸最小比,动画尺寸最大比\n" +
                string.Join("\n", rows.Select(row => string.Join(",", new object[]
                {
                    row.code, row.vertices, row.materials, row.bones, row.bindPoses, row.nullBones, row.externalBones,
                    row.seamError.ToString("F8"), row.animatedSeamError.ToString("F8"),
                    row.restPoseCorrection.ToString("F8"), row.skeletonScaleDelta.ToString("F8"),
                    row.totalMs, row.maxStepMs, row.animation,
                    row.animationMin.ToString("F6"), row.animationMax.ToString("F6"),
                })));
            File.WriteAllText(Absolute(ValidationRoot + "/32种组合测试.csv"), csv);

            var lines = new List<string>
            {
                "# 五槽位 32 种组合自动测试报告", "",
                $"- 结果：PASS（{rows.Count}/32）",
                $"- 静态接缝最大误差：{rows.Max(row => row.seamError):F8} m",
                $"- 动画接缝最大误差：{rows.Max(row => row.animatedSeamError):F8} m",
                $"- 静止位最大适配量：{rows.Max(row => row.restPoseCorrection):F8} m",
                $"- 最大总处理时间：{rows.Max(row => row.totalMs)} ms",
                $"- 最大单步骤时间：{rows.Max(row => row.maxStepMs)} ms",
                "- 全部组合：1 个启用 SkinnedMeshRenderer、65 骨骼、65 BindPose、0 空骨骼、0 外部骨骼、无丢失材质。",
                "- 重点组合：11111、22222、十个单槽位正反替换均完成 Idle / Run Forward / Jumping 各 21 帧采样。", "",
                "| 组合 | 顶点 | 材质槽 | 静态接缝(m) | 动画接缝(m) | 总耗时(ms) | 最大步骤(ms) | 动画 |", "|---|---:|---:|---:|---:|---:|---:|---|",
            };
            lines.AddRange(rows.Select(row => $"| {row.code} | {row.vertices} | {row.materials} | {row.seamError:F8} | {row.animatedSeamError:F8} | {row.totalMs} | {row.maxStepMs} | {row.animation} |"));
            File.WriteAllLines(Absolute(ValidationRoot + "/五槽位32种组合测试报告.md"), lines);
        }

        static string Code(int mask)
        {
            char[] value = new char[5];
            for (int index = 0; index < value.Length; index++) value[index] = (mask & (1 << (4 - index))) == 0 ? '1' : '2';
            return new string(value);
        }

        static T Load<T>(string path) where T : UnityEngine.Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("缺少资源：" + path);

        static void EnsureFolder(string path)
        {
            string[] parts = path.Split('/');
            string current = parts[0];
            for (int index = 1; index < parts.Length; index++)
            {
                string next = current + "/" + parts[index];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[index]);
                current = next;
            }
        }

        static string Absolute(string assetPath) =>
            Path.Combine(Directory.GetCurrentDirectory(), assetPath.Replace('/', Path.DirectorySeparatorChar));

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
    }
}
#endif
