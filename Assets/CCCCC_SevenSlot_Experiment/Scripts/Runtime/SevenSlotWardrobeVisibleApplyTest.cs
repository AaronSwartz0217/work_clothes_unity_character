using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Wasteland.Wardrobe.FiveSlot;

namespace Wasteland.Wardrobe.SevenSlotExperiment
{
    /// <summary>
    /// Dedicated visible smoke test for the real runtime ApplyOverFrames path.
    /// It is used only by the generated validation scene and is not required by production scenes.
    /// </summary>
    [AddComponentMenu("Wasteland Wardrobe/Seven Slot Visible Apply Test")]
    public sealed class SevenSlotWardrobeVisibleApplyTest : MonoBehaviour
    {
        [SerializeField] FiveSlotWardrobeProcessor processor;
        [SerializeField] bool runOnStart = true;
        [SerializeField] float displaySeconds = 1.5f;

        static readonly string[] SmokeCombinations = { "11111", "22222", "12121", "21212" };
        readonly Dictionary<string, string> fingerprints = new Dictionary<string, string>();
        [SerializeField] bool fullCombinationSweep;
        [SerializeField, Min(1)] int repeatPasses = 1;
        [SerializeField] bool captureScreenshots = true;
        string currentCombination = "等待开始";
        string status = "真实换装循环尚未运行";
        bool running;
        long maximumFrameGapMilliseconds;
        string maximumFrameGapStage;

        static string ReportPath => Path.Combine(Application.dataPath,
            "CCCCC_SevenSlot_Experiment", "Validation", "真实运行时换装循环报告.txt");

        public void Configure(FiveSlotWardrobeProcessor value, bool startAutomatically = true,
            float secondsPerOutfit = 1.5f)
        {
            processor = value;
            runOnStart = startAutomatically;
            displaySeconds = Mathf.Max(0.25f, secondsPerOutfit);
        }

        public void ConfigureValidationMode(bool fullSweep, int passes, bool screenshots,
            float secondsPerOutfit = 0.05f)
        {
            fullCombinationSweep = fullSweep;
            repeatPasses = Mathf.Max(1, passes);
            captureScreenshots = screenshots;
            displaySeconds = Mathf.Max(0.01f, secondsPerOutfit);
        }

        IEnumerator Start()
        {
            // Keep the validation deterministic when the Unity editor is behind Codex or minimized.
            // Otherwise the PlayerLoop stops and the build stopwatch incorrectly reports the
            // whole time that the editor window was unfocused as wardrobe processing time.
            Application.runInBackground = true;
            if (runOnStart) yield return RunVisibleTest();
        }

        public IEnumerator RunVisibleTest()
        {
            if (running) yield break;
            running = true;
            fingerprints.Clear();
            maximumFrameGapMilliseconds = 0;
            maximumFrameGapStage = "NONE";
            string[] combinations = fullCombinationSweep ? BuildAllCombinations() : SmokeCombinations;
            status = "开始调用真实 ApplyOverFrames";
            WriteProgress($"START combinations={combinations.Length} passes={repeatPasses}\n" + status);

            if (processor == null)
            {
                status = "缺少 FiveSlotWardrobeProcessor";
                WriteProgress("FAIL\n" + status);
                Debug.LogError("WARDROBE_VISIBLE_APPLY_FAIL " + status);
                running = false;
                yield break;
            }

            for (int pass = 1; pass <= repeatPasses; pass++)
            foreach (string combination in pass % 2 == 0 ? combinations.Reverse() : combinations)
            {
                currentCombination = combination;
                status = $"第 {pass}/{repeatPasses} 轮，正在应用 {combination}";
                WriteProgress($"APPLYING pass={pass} code={combination}\n" + status + "\n" +
                              string.Join("\n", fingerprints.Select(value => value.Key + "=" + value.Value)));
                GameObject applied = null;
                FiveSlotBuildReport report = null;
                Exception failure = null;
                bool finished = false;
                var frameClock = System.Diagnostics.Stopwatch.StartNew();
                long previousFrameMilliseconds = frameClock.ElapsedMilliseconds;
                long combinationMaximumFrameGap = 0;
                string combinationMaximumFrameGapStage = "START";
                processor.ApplyOverFrames(combination,
                    (character, value) =>
                    {
                        applied = character;
                        report = value;
                        finished = true;
                    },
                    exception =>
                    {
                        failure = exception;
                        finished = true;
                    });

                string lastBuildProgress = null;
                while (!finished)
                {
                    long currentFrameMilliseconds = frameClock.ElapsedMilliseconds;
                    long frameGap = currentFrameMilliseconds - previousFrameMilliseconds;
                    if (frameGap > combinationMaximumFrameGap)
                    {
                        combinationMaximumFrameGap = frameGap;
                        combinationMaximumFrameGapStage = FiveSlotRuntimeAssembler.LastRuntimeProgress;
                    }
                    previousFrameMilliseconds = currentFrameMilliseconds;
                    string buildProgress = FiveSlotRuntimeAssembler.LastRuntimeProgress;
                    if (!string.Equals(lastBuildProgress, buildProgress, StringComparison.Ordinal))
                    {
                        lastBuildProgress = buildProgress;
                        WriteProgress("WAITING " + combination + "\n" + buildProgress + "\n" +
                                      string.Join("\n", fingerprints.Select(value => value.Key + "=" + value.Value)));
                    }
                    yield return null;
                }
                long finalFrameGap = frameClock.ElapsedMilliseconds - previousFrameMilliseconds;
                if (finalFrameGap > combinationMaximumFrameGap)
                {
                    combinationMaximumFrameGap = finalFrameGap;
                    combinationMaximumFrameGapStage = FiveSlotRuntimeAssembler.LastRuntimeProgress;
                }
                if (combinationMaximumFrameGap > maximumFrameGapMilliseconds)
                {
                    maximumFrameGapMilliseconds = combinationMaximumFrameGap;
                    maximumFrameGapStage = $"pass={pass} code={combination} stage={combinationMaximumFrameGapStage}";
                }
                if (failure != null)
                {
                    status = combination + " 应用失败：" + failure.Message;
                    WriteProgress("FAIL " + combination + "\n" + status + "\n" + failure);
                    Debug.LogError("WARDROBE_VISIBLE_APPLY_FAIL " + combination + " " + failure);
                    running = false;
                    yield break;
                }
                if (applied == null || !applied.activeInHierarchy)
                {
                    status = combination + " 未生成活动角色";
                    WriteProgress("FAIL " + combination + "\n" + status);
                    Debug.LogError("WARDROBE_VISIBLE_APPLY_FAIL " + status);
                    running = false;
                    yield break;
                }

                SkinnedMeshRenderer renderer = applied.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .SingleOrDefault(value => value.enabled && value.sharedMesh != null);
                if (renderer == null)
                {
                    status = combination + " 缺少最终蒙皮网格";
                    WriteProgress("FAIL " + combination + "\n" + status);
                    Debug.LogError("WARDROBE_VISIBLE_APPLY_FAIL " + status);
                    running = false;
                    yield break;
                }

                string validationFailure = ValidateRuntimeCharacter(applied, renderer);
                if (!string.IsNullOrEmpty(validationFailure))
                {
                    status = combination + " 运行时结构检查失败：" + validationFailure;
                    WriteProgress("FAIL VALIDATION " + combination + "\n" + status);
                    Debug.LogError("WARDROBE_VISIBLE_APPLY_FAIL " + status);
                    running = false;
                    yield break;
                }

                string fingerprint = Fingerprint(renderer);
                if (fingerprints.TryGetValue(combination, out string previousFingerprint) &&
                    !string.Equals(previousFingerprint, fingerprint, StringComparison.Ordinal))
                {
                    status = combination + " 重复构建不稳定：" + previousFingerprint + " -> " + fingerprint;
                    WriteProgress("FAIL NONDETERMINISTIC " + combination + "\n" + status);
                    Debug.LogError("WARDROBE_VISIBLE_APPLY_FAIL " + status);
                    running = false;
                    yield break;
                }
                fingerprints[combination] = fingerprint;
                string materials = string.Join(",", renderer.sharedMaterials.Select(value =>
                    value == null ? "<null>" : value.name));
                string captureResult = captureScreenshots ? "无图形设备，跳过截图" : "压力模式不截图";
                if (captureScreenshots && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                {
                    yield return new WaitForEndOfFrame();
                    string capturePath = Path.Combine(Application.dataPath, "CCCCC_SevenSlot_Experiment",
                        "Validation", combination + "_RuntimeApply.png");
                    if (File.Exists(capturePath)) File.Delete(capturePath);
                    ScreenCapture.CaptureScreenshot(capturePath);
                    float captureDeadline = Time.realtimeSinceStartup + 5f;
                    while ((!File.Exists(capturePath) || new FileInfo(capturePath).Length < 1024) &&
                           Time.realtimeSinceStartup < captureDeadline)
                        yield return null;
                    if (!File.Exists(capturePath) || new FileInfo(capturePath).Length < 1024)
                    {
                        status = combination + " 已换装，但运行时截图写入失败";
                        WriteProgress("FAIL CAPTURE " + combination + "\n" + status);
                        Debug.LogError("WARDROBE_VISIBLE_APPLY_FAIL " + status);
                        running = false;
                        yield break;
                    }
                    captureResult = Path.GetFileName(capturePath) + " / " +
                                    new FileInfo(capturePath).Length + " bytes";
                }

                status = $"{combination} 已真实应用，顶点 {renderer.sharedMesh.vertexCount}，材质 {materials}，截图 {captureResult}";
                WriteProgress($"PASS pass={pass} code={combination} frameGapMs={combinationMaximumFrameGap} " +
                              $"stage={combinationMaximumFrameGapStage} cache={processor.CacheCount}/{processor.CacheCapacity}\n" +
                              status + "\n" +
                              string.Join("\n", fingerprints.Select(value => value.Key + "=" + value.Value)));
                Debug.Log($"WARDROBE_VISIBLE_APPLY_PASS code={combination} " +
                          $"vertices={renderer.sharedMesh.vertexCount} subMeshes={renderer.sharedMesh.subMeshCount} " +
                          $"fingerprint={fingerprint} frameGapMs={combinationMaximumFrameGap} " +
                          $"stage={combinationMaximumFrameGapStage} cache={processor.CacheCount}/{processor.CacheCapacity} " +
                          $"materials={materials} report=[{report}]");
                yield return new WaitForSecondsRealtime(displaySeconds);
            }

            int distinct = fingerprints.Values.Distinct().Count();
            if (distinct != combinations.Length)
            {
                status = $"外观指纹重复：只有 {distinct}/{combinations.Length} 个不同结果";
                WriteProgress("FAIL DISTINCTNESS\n" + status + "\n" +
                              string.Join("\n", fingerprints.Select(value => value.Key + "=" + value.Value)));
                Debug.LogError("WARDROBE_VISIBLE_APPLY_FAIL " + status + " " +
                               string.Join("; ", fingerprints.Select(value => value.Key + "=" + value.Value)));
            }
            else
            {
                status = $"{combinations.Length} 种组合 × {repeatPasses} 轮全部真实应用，结果稳定且外观互不相同";
                WriteProgress($"ALL_PASS combinations={combinations.Length} passes={repeatPasses} " +
                              $"maxFrameGapMs={maximumFrameGapMilliseconds} maxStage={maximumFrameGapStage} " +
                              $"cache={processor.CacheCount}/{processor.CacheCapacity}\n" + status + "\n" +
                              string.Join("\n", fingerprints.Select(value => value.Key + "=" + value.Value)));
                Debug.Log($"WARDROBE_VISIBLE_APPLY_ALL_PASS distinct={distinct} passes={repeatPasses} " +
                          $"maxFrameGapMs={maximumFrameGapMilliseconds} maxStage={maximumFrameGapStage} " +
                          $"cache={processor.CacheCount}/{processor.CacheCapacity} " +
                          string.Join("; ", fingerprints.Select(value => value.Key + "=" + value.Value)));
            }
            running = false;
        }

        static string[] BuildAllCombinations()
        {
            var result = new string[32];
            for (int mask = 0; mask < result.Length; mask++)
            {
                var code = new char[5];
                for (int slot = 0; slot < code.Length; slot++)
                    code[slot] = (mask & (1 << slot)) == 0 ? '1' : '2';
                result[mask] = new string(code);
            }
            return result;
        }

        static string ValidateRuntimeCharacter(GameObject root, SkinnedMeshRenderer renderer)
        {
            Mesh mesh = renderer.sharedMesh;
            if (mesh.vertexCount <= 0) return "合并网格没有顶点";
            if (mesh.subMeshCount != 7) return "SubMesh 数量不是 7，而是 " + mesh.subMeshCount;
            if (renderer.sharedMaterials.Length != mesh.subMeshCount)
                return $"材质/SubMesh 数量不一致：{renderer.sharedMaterials.Length}/{mesh.subMeshCount}";
            if (renderer.sharedMaterials.Any(value => value == null)) return "存在空材质";
            if (renderer.bones.Length != mesh.bindposes.Length)
                return $"骨骼/BindPose 不一致：{renderer.bones.Length}/{mesh.bindposes.Length}";
            if (renderer.bones.Length != 65) return "骨骼数量不是标准 65，而是 " + renderer.bones.Length;
            if (renderer.bones.Any(value => value == null)) return "存在空骨骼引用";
            var hierarchy = new HashSet<Transform>(root.GetComponentsInChildren<Transform>(true));
            if (renderer.bones.Any(value => !hierarchy.Contains(value))) return "存在外部骨骼引用";
            var animator = root.GetComponentInChildren<Animator>(true);
            if (animator == null || animator.avatar == null || !animator.avatar.isValid || !animator.avatar.isHuman)
                return "Humanoid Avatar 无效";
            if (animator.runtimeAnimatorController == null) return "缺少 Runtime Animator Controller";
            Bounds bounds = mesh.bounds;
            if (!Finite(bounds.center) || !Finite(bounds.extents) || bounds.size.y < 0.5f || bounds.size.y > 5f)
                return "网格 Bounds 异常：" + bounds;
            foreach (Vector3 vertex in mesh.vertices)
                if (!Finite(vertex)) return "网格包含 NaN/Infinity 顶点";
            return null;
        }

        static bool Finite(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);

        static void WriteProgress(string value)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
                File.WriteAllText(ReportPath, DateTime.Now.ToString("O") + "\n" + value);
            }
            catch (Exception exception)
            {
                Debug.LogError("WARDROBE_VISIBLE_REPORT_WRITE_FAIL " + exception);
            }
        }

        static string Fingerprint(SkinnedMeshRenderer renderer)
        {
            unchecked
            {
                const ulong offset = 1469598103934665603UL;
                const ulong prime = 1099511628211UL;
                ulong hash = offset;
                Mesh mesh = renderer.sharedMesh;
                Vector3[] vertices = mesh.vertices;
                for (int index = 0; index < vertices.Length; index++)
                {
                    Vector3 value = vertices[index];
                    hash = (hash ^ (uint)Mathf.RoundToInt(value.x * 100000f)) * prime;
                    hash = (hash ^ (uint)Mathf.RoundToInt(value.y * 100000f)) * prime;
                    hash = (hash ^ (uint)Mathf.RoundToInt(value.z * 100000f)) * prime;
                }
                for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
                {
                    int[] indices = mesh.GetIndices(subMesh);
                    for (int index = 0; index < indices.Length; index++)
                        hash = (hash ^ (uint)indices[index]) * prime;
                }
                foreach (Material material in renderer.sharedMaterials)
                {
                    string name = material == null ? "<null>" : material.name;
                    for (int index = 0; index < name.Length; index++)
                        hash = (hash ^ name[index]) * prime;
                }
                return hash.ToString("X16");
            }
        }

        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(Screen.width - 485f, 15f, 470f, 145f),
                "真实换装自动测试", GUI.skin.window);
            GUILayout.Label("当前组合：" + currentCombination);
            GUILayout.Label(status);
            GUILayout.Label(fullCombinationSweep
                ? $"全组合压力模式：32 种 × {repeatPasses} 轮"
                : "顺序：11111 → 22222 → 12121 → 21212");
            GUILayout.EndArea();
        }
    }
}
