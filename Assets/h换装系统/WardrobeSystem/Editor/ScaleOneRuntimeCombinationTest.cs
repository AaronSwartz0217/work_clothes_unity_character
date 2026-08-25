#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    /// <summary>Runs the real runtime assembler against Scale=1 parts and samples animation deformation.</summary>
    public static class ScaleOneRuntimeCombinationTest
    {
        const string FullHuman = "Assets/h换装系统/UnityScale1导出/人_Neck24_Waist72三段_UnityScale1.fbx";
        const string PartsRoot = "Assets/h换装系统/Scale1生成资源";
        const string OutputFolder = "Assets/h换装系统/Scale1组合测试";
        const string Marker = OutputFolder + "/运行Scale1组合测试.once";
        const string AnimationFbx = "Assets/h换装系统/Generated/Run Forward.fbx";

        [InitializeOnLoadMethod]
        static void Schedule()
        {
            EditorApplication.delayCall += TryRun;
        }

        static void TryRun()
        {
            string absoluteMarker = Absolute(Marker);
            if (!File.Exists(absoluteMarker)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += TryRun;
                return;
            }
            File.Delete(absoluteMarker);
            AssetDatabase.Refresh();
            try { Run(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }

        [MenuItem("Tools/服装系统/测试/Scale=1 运行时组合 211、112、121")]
        public static void Run()
        {
            EnsureFolder(OutputFolder);
            var human = Load<GameObject>(FullHuman);
            var clip = AssetDatabase.LoadAllAssetsAtPath(AnimationFbx)
                .OfType<AnimationClip>().FirstOrDefault(value => !value.name.StartsWith("__preview__", StringComparison.Ordinal));
            if (clip == null) throw new InvalidOperationException("缺少跑步测试动画：" + AnimationFbx);

            var sets = new Dictionary<int, GameObject[]>
            {
                { 1, new[] { LoadPart("人", "上"), LoadPart("人", "中"), LoadPart("人", "下") } },
                { 2, new[] { LoadPart("久经沙场", "上"), LoadPart("久经沙场", "中"), LoadPart("久经沙场", "下") } }
            };

            var lines = new List<string>
            {
                "# Scale=1 运行时换装组合测试",
                "",
                "- 使用：RuntimeWardrobeAssembler（与游戏应用按钮相同核心）",
                "- 主体骨架：Unity FBX Exporter 输出的 Scale=1 人物",
                "- 动画：Run Forward，21 帧采样",
                ""
            };

            foreach (string code in new[] { "211", "112", "121" })
                TestCombination(code, human, sets, clip, lines);

            string reportPath = OutputFolder + "/Scale1运行时组合测试报告.md";
            File.WriteAllLines(Absolute(reportPath), lines);
            AssetDatabase.ImportAsset(reportPath, ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("Scale=1 运行时组合测试：PASS（211、112、121）\n" + reportPath);
        }

        static void TestCombination(string code, GameObject skeleton, Dictionary<int, GameObject[]> sets,
            AnimationClip clip, List<string> lines)
        {
            int topSet = code[0] - '0';
            int middleSet = code[1] - '0';
            int bottomSet = code[2] - '0';
            GameObject result = null;
            GameObject reference = null;
            try
            {
                result = RuntimeWardrobeAssembler.Build(skeleton, sets[topSet][0], sets[middleSet][1], sets[bottomSet][2], null, out string buildReport);
                result.SetActive(true);
                reference = UnityEngine.Object.Instantiate(skeleton);
                reference.SetActive(true);
                float heightFactor = RuntimeWardrobeAssembler.MatchVisualHeight(result, reference);

                var renderers = result.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(renderer => renderer.enabled && renderer.sharedMesh != null).ToArray();
                if (renderers.Length != 1)
                    throw new InvalidOperationException(code + " 合并后启用的 SkinnedMeshRenderer 不是 1。");
                var renderer = renderers[0];
                var hierarchy = new HashSet<Transform>(result.GetComponentsInChildren<Transform>(true));
                int nullBones = renderer.bones.Count(bone => bone == null);
                int externalBones = renderer.bones.Count(bone => bone != null && !hierarchy.Contains(bone));
                if (nullBones != 0 || externalBones != 0)
                    throw new InvalidOperationException($"{code} 骨骼引用异常：null={nullBones}, external={externalBones}。");
                if (renderer.bones.Length != 65 || renderer.sharedMesh.bindposes.Length != 65)
                    throw new InvalidOperationException($"{code} 骨骼/BindPose 不是 65：{renderer.bones.Length}/{renderer.sharedMesh.bindposes.Length}。");

                Bounds rest = BakeBounds(renderer);
                float restDiagonal = rest.size.magnitude;
                if (!Finite(restDiagonal) || restDiagonal < 0.1f)
                    throw new InvalidOperationException(code + " 静止包围盒无效。");

                float minRatio = float.MaxValue;
                float maxRatio = 0f;
                int invalidFrames = 0;
                for (int frame = 0; frame <= 20; frame++)
                {
                    clip.SampleAnimation(result, clip.length * frame / 20f);
                    Bounds animated = BakeBounds(renderer);
                    float ratio = animated.size.magnitude / restDiagonal;
                    minRatio = Mathf.Min(minRatio, ratio);
                    maxRatio = Mathf.Max(maxRatio, ratio);
                    if (!Finite(ratio) || ratio < 0.65f || ratio > 1.35f || renderer.bones.Any(bone => bone == null || !Finite(bone.position)))
                        invalidFrames++;
                }
                if (invalidFrames != 0)
                    throw new InvalidOperationException($"{code} 动画采样出现 {invalidFrames} 个异常帧，尺寸比={minRatio:0.####}~{maxRatio:0.####}。");

                var animator = result.GetComponentInChildren<Animator>(true);
                if (animator == null || animator.avatar == null || !animator.avatar.isHuman || !animator.avatar.isValid)
                    throw new InvalidOperationException(code + " 的 Humanoid Avatar 无效。");

                lines.Add("## " + code + "：PASS");
                lines.Add("");
                lines.Add($"- Scale1 高度补偿因子：{heightFactor:0.######}");
                lines.Add($"- Renderer / 骨骼 / BindPose：1 / {renderer.bones.Length} / {renderer.sharedMesh.bindposes.Length}");
                lines.Add($"- 顶点 / SubMesh / 材质槽：{renderer.sharedMesh.vertexCount} / {renderer.sharedMesh.subMeshCount} / {renderer.sharedMaterials.Length}");
                lines.Add($"- 动画 21 帧尺寸比：{minRatio:0.######} ~ {maxRatio:0.######}");
                lines.Add("- 空骨骼 / 外部骨骼 / 异常帧：0 / 0 / 0");
                lines.Add("- 构建：" + buildReport.Replace("\n", "；"));
                lines.Add("");
            }
            finally
            {
                if (reference != null) UnityEngine.Object.DestroyImmediate(reference);
                if (result != null) UnityEngine.Object.DestroyImmediate(result);
            }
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
            Vector3 axisX = matrix.MultiplyVector(new Vector3(extents.x, 0, 0));
            Vector3 axisY = matrix.MultiplyVector(new Vector3(0, extents.y, 0));
            Vector3 axisZ = matrix.MultiplyVector(new Vector3(0, 0, extents.z));
            extents = new Vector3(
                Mathf.Abs(axisX.x) + Mathf.Abs(axisY.x) + Mathf.Abs(axisZ.x),
                Mathf.Abs(axisX.y) + Mathf.Abs(axisY.y) + Mathf.Abs(axisZ.y),
                Mathf.Abs(axisX.z) + Mathf.Abs(axisY.z) + Mathf.Abs(axisZ.z));
            return new Bounds(center, extents * 2f);
        }

        static GameObject LoadPart(string setName, string slot)
        {
            return Load<GameObject>($"{PartsRoot}/{setName}/Prefabs/{setName}{slot}.prefab");
        }

        static T Load<T>(string path) where T : UnityEngine.Object
        {
            return AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("缺少资源：" + path);
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);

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

        static string Absolute(string assetPath)
        {
            return Path.Combine(Directory.GetCurrentDirectory(), assetPath.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
#endif
