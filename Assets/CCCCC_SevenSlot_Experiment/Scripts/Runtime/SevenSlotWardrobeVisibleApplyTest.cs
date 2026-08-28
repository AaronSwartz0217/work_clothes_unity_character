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

        static readonly string[] Combinations = { "11111", "22222", "12121", "21212" };
        readonly Dictionary<string, string> fingerprints = new Dictionary<string, string>();
        string currentCombination = "等待开始";
        string status = "真实换装循环尚未运行";
        bool running;

        static string ReportPath => Path.Combine(Application.dataPath,
            "CCCCC_SevenSlot_Experiment", "Validation", "真实运行时换装循环报告.txt");

        public void Configure(FiveSlotWardrobeProcessor value, bool startAutomatically = true,
            float secondsPerOutfit = 1.5f)
        {
            processor = value;
            runOnStart = startAutomatically;
            displaySeconds = Mathf.Max(0.25f, secondsPerOutfit);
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
            status = "开始调用真实 ApplyOverFrames";
            WriteProgress("START\n" + status);

            if (processor == null)
            {
                status = "缺少 FiveSlotWardrobeProcessor";
                WriteProgress("FAIL\n" + status);
                Debug.LogError("WARDROBE_VISIBLE_APPLY_FAIL " + status);
                running = false;
                yield break;
            }

            foreach (string combination in Combinations)
            {
                currentCombination = combination;
                status = "正在应用 " + combination;
                WriteProgress("APPLYING " + combination + "\n" + status + "\n" +
                              string.Join("\n", fingerprints.Select(value => value.Key + "=" + value.Value)));
                GameObject applied = null;
                FiveSlotBuildReport report = null;
                Exception failure = null;
                bool finished = false;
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
                    string buildProgress = FiveSlotRuntimeAssembler.LastRuntimeProgress;
                    if (!string.Equals(lastBuildProgress, buildProgress, StringComparison.Ordinal))
                    {
                        lastBuildProgress = buildProgress;
                        WriteProgress("WAITING " + combination + "\n" + buildProgress + "\n" +
                                      string.Join("\n", fingerprints.Select(value => value.Key + "=" + value.Value)));
                    }
                    yield return null;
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

                string fingerprint = Fingerprint(renderer);
                fingerprints[combination] = fingerprint;
                string materials = string.Join(",", renderer.sharedMaterials.Select(value =>
                    value == null ? "<null>" : value.name));
                string captureResult = "无图形设备，跳过截图";
                if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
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
                WriteProgress("PASS " + combination + "\n" + status + "\n" +
                              string.Join("\n", fingerprints.Select(value => value.Key + "=" + value.Value)));
                Debug.Log($"WARDROBE_VISIBLE_APPLY_PASS code={combination} " +
                          $"vertices={renderer.sharedMesh.vertexCount} subMeshes={renderer.sharedMesh.subMeshCount} " +
                          $"fingerprint={fingerprint} materials={materials} report=[{report}]");
                yield return new WaitForSecondsRealtime(displaySeconds);
            }

            int distinct = fingerprints.Values.Distinct().Count();
            if (distinct != Combinations.Length)
            {
                status = $"外观指纹重复：只有 {distinct}/{Combinations.Length} 个不同结果";
                WriteProgress("FAIL DISTINCTNESS\n" + status + "\n" +
                              string.Join("\n", fingerprints.Select(value => value.Key + "=" + value.Value)));
                Debug.LogError("WARDROBE_VISIBLE_APPLY_FAIL " + status + " " +
                               string.Join("; ", fingerprints.Select(value => value.Key + "=" + value.Value)));
            }
            else
            {
                status = "四种组合全部真实应用，且网格/材质指纹互不相同";
                WriteProgress("ALL_PASS\n" + status + "\n" +
                              string.Join("\n", fingerprints.Select(value => value.Key + "=" + value.Value)));
                Debug.Log("WARDROBE_VISIBLE_APPLY_ALL_PASS distinct=4 " +
                          string.Join("; ", fingerprints.Select(value => value.Key + "=" + value.Value)));
            }
            running = false;
        }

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
            GUILayout.Label("顺序：11111 → 22222 → 12121 → 21212");
            GUILayout.EndArea();
        }
    }
}
