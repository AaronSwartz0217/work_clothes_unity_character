#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Build.Reporting;
using UnityEditor.Build;
using UnityEngine;
using Wasteland.Wardrobe.FiveSlot;

namespace Wasteland.Wardrobe.FiveSlot.Editor
{
    public static class FiveSlotPlayModeLauncher
    {
        const string ScenePath = "Assets/CCCCC_FiveSlot/Scenes/五槽位换装测试.unity";
        [MenuItem("Tools/服装系统/五槽位/3 运行场景烟雾测试")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var processor = UnityEngine.Object.FindObjectOfType<FiveSlotWardrobeProcessor>();
            var preview = UnityEngine.Object.FindObjectOfType<FiveSlotTPosePreview>();
            if (processor == null || preview == null)
                throw new InvalidOperationException("五槽位测试场景缺少处理器或预览器。");
            var driver = processor.gameObject.GetComponent<FiveSlotRuntimeSmokeDriver>() ??
                         processor.gameObject.AddComponent<FiveSlotRuntimeSmokeDriver>();
            driver.Configure(processor, preview);
            EditorApplication.isPlaying = true;
        }

        [MenuItem("Tools/服装系统/五槽位/4 构建独立运行时烟雾测试")]
        public static void BuildSmokePlayer()
        {
            string output = Environment.GetEnvironmentVariable("FIVE_SLOT_SMOKE_EXE");
            if (string.IsNullOrEmpty(output))
                output = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FiveSlotSmoke/FiveSlotSmoke.exe");
            string directory = System.IO.Path.GetDirectoryName(output);
            if (!string.IsNullOrEmpty(directory)) System.IO.Directory.CreateDirectory(directory);
            NamedBuildTarget namedTarget = NamedBuildTarget.Standalone;
            ScriptingImplementation previousBackend = PlayerSettings.GetScriptingBackend(namedTarget);
            PlayerSettings.SetScriptingBackend(namedTarget, ScriptingImplementation.Mono2x);
            BuildReport report;
            try
            {
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = output,
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.Development,
                });
            }
            finally { PlayerSettings.SetScriptingBackend(namedTarget, previousBackend); }
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException($"五槽位烟测 Player 构建失败：{report.summary.result}，errors={report.summary.totalErrors}");
            Debug.Log("FIVE_SLOT_SMOKE_PLAYER_BUILD_PASS " + output);
        }
    }
}
#endif
