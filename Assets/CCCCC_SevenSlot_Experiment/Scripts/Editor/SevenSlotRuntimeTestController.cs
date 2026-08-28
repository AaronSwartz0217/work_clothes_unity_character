#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Wasteland.Wardrobe.SevenSlotExperiment.Editor
{
    /// <summary>
    /// Deterministic launcher for the real runtime wardrobe validation scene.
    /// Creating RunVisibleApply.once restarts the target scene in Play Mode without
    /// depending on editor focus or simulated toolbar clicks.
    /// </summary>
    [InitializeOnLoad]
    public static class SevenSlotRuntimeTestController
    {
        const string ScenePath =
            "Assets/CCCCC_SevenSlot_Experiment/Scenes/七组件真实换装循环测试.unity";
        const string MarkerPath =
            "Assets/CCCCC_SevenSlot_Experiment/RunVisibleApply.once";

        static readonly string StatePath = Path.Combine(
            Directory.GetParent(Application.dataPath).FullName,
            "Library", "SevenSlotRuntimeTestState.txt");
        static bool restartAfterStop;
        static double nextStateWrite;

        static SevenSlotRuntimeTestController()
        {
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        static void Tick()
        {
            if (EditorApplication.timeSinceStartup >= nextStateWrite)
            {
                nextStateWrite = EditorApplication.timeSinceStartup + 0.5d;
                File.WriteAllText(StatePath,
                    DateTime.Now.ToString("O") + Environment.NewLine +
                    "isPlaying=" + EditorApplication.isPlaying + Environment.NewLine +
                    "isPaused=" + EditorApplication.isPaused + Environment.NewLine +
                    "isCompiling=" + EditorApplication.isCompiling + Environment.NewLine +
                    "isUpdating=" + EditorApplication.isUpdating + Environment.NewLine +
                    "activeScene=" + EditorSceneManager.GetActiveScene().path);
            }

            string marker = Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                MarkerPath.Replace('/', Path.DirectorySeparatorChar));
            if (!restartAfterStop && !File.Exists(marker)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                restartAfterStop = true;
                EditorApplication.isPlaying = false;
                return;
            }

            restartAfterStop = false;
            if (!AssetDatabase.DeleteAsset(MarkerPath))
            {
                if (File.Exists(marker)) File.Delete(marker);
                if (File.Exists(marker + ".meta")) File.Delete(marker + ".meta");
            }
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            EditorApplication.isPlaying = true;
        }
    }
}
#endif
