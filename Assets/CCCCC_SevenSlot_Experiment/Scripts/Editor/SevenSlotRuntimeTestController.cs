#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Wasteland.Wardrobe.SevenSlotExperiment;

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
        const string FullMarkerPath =
            "Assets/CCCCC_SevenSlot_Experiment/RunFullVisibleApply.once";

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

            // The validation scene contains an unrelated legacy missing-prefab warning.
            // With Error Pause enabled Unity can stop immediately after entering Play Mode,
            // before the wardrobe sweep has a chance to run. Only auto-resume this dedicated
            // validation scene; normal project scenes keep their regular pause behaviour.
            if (EditorApplication.isPlaying && EditorApplication.isPaused &&
                EditorSceneManager.GetActiveScene().path == ScenePath)
            {
                EditorApplication.isPaused = false;
            }

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string marker = Path.Combine(projectRoot,
                MarkerPath.Replace('/', Path.DirectorySeparatorChar));
            string fullMarker = Path.Combine(projectRoot,
                FullMarkerPath.Replace('/', Path.DirectorySeparatorChar));
            bool fullSweep = File.Exists(fullMarker);
            if (!restartAfterStop && !fullSweep && !File.Exists(marker)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                restartAfterStop = true;
                EditorApplication.isPlaying = false;
                return;
            }

            restartAfterStop = false;
            string selectedMarkerPath = fullSweep ? FullMarkerPath : MarkerPath;
            string selectedMarker = fullSweep ? fullMarker : marker;
            int passes = 2;
            if (fullSweep && File.Exists(selectedMarker))
            {
                string value = File.ReadAllText(selectedMarker).Trim();
                if (int.TryParse(value, out int parsed)) passes = Mathf.Max(1, parsed);
            }
            if (!AssetDatabase.DeleteAsset(selectedMarkerPath))
            {
                if (File.Exists(selectedMarker)) File.Delete(selectedMarker);
                if (File.Exists(selectedMarker + ".meta")) File.Delete(selectedMarker + ".meta");
            }
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var test = UnityEngine.Object.FindObjectOfType<SevenSlotWardrobeVisibleApplyTest>();
            if (test != null && fullSweep)
                test.ConfigureValidationMode(true, passes, false, 0.01f);
            EditorApplication.isPlaying = true;
        }
    }
}
#endif
