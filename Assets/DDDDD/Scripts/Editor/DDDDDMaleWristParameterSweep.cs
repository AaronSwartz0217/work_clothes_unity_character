using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DDDDD.Wardrobe;
using UnityEditor;
using UnityEngine;

namespace DDDDD.Wardrobe.Editor
{
    /// <summary>
    /// Temporary, repeatable validation harness for comparing male wrist transition parameters.
    /// It mutates the in-memory adjustment table only while Play Mode is running and restores
    /// every value before exiting, so the production asset is not changed by the sweep.
    /// </summary>
    public static class DDDDDMaleWristParameterSweep
    {
        const string Root = "Assets/DDDDD";
        const string Marker = Root + "/MaleWristSweep.once";
        const string TablePath = Root + "/Compatibility/DDDDD_WardrobeAdjustmentTable.asset";
        const string OutputFolder = Root + "/Validation/MaleWristParameterSweep";
        const string Combination = "21222";

        static readonly SweepCase[] Cases =
        {
            new SweepCase("R20_S2_P4", 20f, 2, 4f),
            new SweepCase("R30_S2_P4", 30f, 2, 4f),
            new SweepCase("R40_S2_P5", 40f, 2, 5f),
            new SweepCase("R45_S2_P6", 45f, 2, 6f),
            new SweepCase("R60_S3_P8", 60f, 3, 8f),
        };

        static Queue<SweepCase> pending;
        static SweepCase? active;
        static int captureAfterFrame;
        static List<string> results;
        static List<RuleBackup> backups;
        static double nextDiagnosticTime;
        static bool previousRunInBackground;

        readonly struct SweepCase
        {
            public readonly string name;
            public readonly float radiusMillimeters;
            public readonly int smoothingRings;
            public readonly float planarizeMillimeters;

            public SweepCase(string name, float radiusMillimeters, int smoothingRings,
                float planarizeMillimeters)
            {
                this.name = name;
                this.radiusMillimeters = radiusMillimeters;
                this.smoothingRings = smoothingRings;
                this.planarizeMillimeters = planarizeMillimeters;
            }
        }

        readonly struct RuleBackup
        {
            public readonly DDDDDSeamConnectionRule rule;
            public readonly float radiusMillimeters;
            public readonly bool enableSmoothing;
            public readonly int smoothingRings;
            public readonly bool enablePlanarize;
            public readonly float planarizeMillimeters;

            public RuleBackup(DDDDDSeamConnectionRule rule)
            {
                this.rule = rule;
                radiusMillimeters = rule.transitionRadiusMillimeters;
                enableSmoothing = rule.enableSmoothing;
                smoothingRings = rule.smoothingRings;
                enablePlanarize = rule.enablePlanarize;
                planarizeMillimeters = rule.planarizeLimitMillimeters;
            }

            public void Restore()
            {
                rule.transitionRadiusMillimeters = radiusMillimeters;
                rule.enableSmoothing = enableSmoothing;
                rule.smoothingRings = smoothingRings;
                rule.enablePlanarize = enablePlanarize;
                rule.planarizeLimitMillimeters = planarizeMillimeters;
            }
        }

        [InitializeOnLoadMethod]
        static void InstallWatcher()
        {
            EditorApplication.update -= Watch;
            EditorApplication.update += Watch;
        }

        [MenuItem("Tools/DDDDD/Validation/Run Male Wrist Parameter Sweep")]
        public static void RunFromMenu() => RunForBatch();

        public static void RunInteractiveSweep()
        {
            DDDDDSevenPartSceneBuilder.Build();
            previousRunInBackground = Application.runInBackground;
            Application.runInBackground = true;
            Directory.CreateDirectory(Path.GetDirectoryName(Absolute(Marker)));
            File.WriteAllText(Absolute(Marker), "run");
            AssetDatabase.Refresh();
            EditorApplication.isPlaying = true;
        }

        public static void RunForBatch()
        {
            DDDDDSevenPartSceneBuilder.Build();
            int exitCode = RunSynchronousSweep();
            AssetDatabase.Refresh();
            if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        }

        static int RunSynchronousSweep()
        {
            string folder = Absolute(OutputFolder);
            Directory.CreateDirectory(folder);
            DDDDDSevenPartWardrobeProcessor processor =
                UnityEngine.Object.FindObjectOfType<DDDDDSevenPartWardrobeProcessor>();
            DDDDDWardrobeAdjustmentTable table =
                AssetDatabase.LoadAssetAtPath<DDDDDWardrobeAdjustmentTable>(TablePath);
            if (processor == null || table == null)
            {
                File.WriteAllText(Path.Combine(folder, "MaleWristParameterSweep.tsv"),
                    "FAIL\tMissing processor or male adjustment table");
                return 2;
            }
            if (!processor.TrySelectGender(DDDDDCharacterGender.Male, out string reason))
            {
                File.WriteAllText(Path.Combine(folder, "MaleWristParameterSweep.tsv"),
                    "FAIL\tMale profile unavailable: " + reason);
                return 2;
            }

            DDDDDSeamConnectionRule[] targetRules = table.SeamRules.Where(IsTargetRule).ToArray();
            if (targetRules.Length != 2)
            {
                File.WriteAllText(Path.Combine(folder, "MaleWristParameterSweep.tsv"),
                    "FAIL\tExpected two T1/G2 wrist rules, found " + targetRules.Length);
                return 2;
            }

            backups = targetRules.Select(value => new RuleBackup(value)).ToList();
            results = new List<string>
            {
                "DDDDD male wrist parameter sweep",
                "Combination: " + Combination,
                "Variant\tRadiusMm\tSmoothingRings\tPlanarizeMm\tResult\tVertexHash\tBuildReport\tSeamDiagnostics",
            };
            GameObject original = processor.CurrentCharacter;
            bool originalActive = original != null && original.activeSelf;
            if (original != null) original.SetActive(false);
            int failed = 0;
            try
            {
                foreach (SweepCase value in Cases)
                {
                    GameObject generated = null;
                    try
                    {
                        ApplyParameters(value);
                        DDDDDSevenPartParts parts = processor.Resolve(Combination);
                        parts.adjustmentRules = processor.ResolveAdjustmentRules(Combination, false);
                        parts.seamRules = processor.ResolveSeamRules(Combination, false);
                        GameObject skeleton = ReadPrivateField<GameObject>(processor,
                            "subjectSkeletonPrefab");
                        RuntimeAnimatorController controller =
                            ReadPrivateField<RuntimeAnimatorController>(processor, "animatorController");
                        generated = DDDDDSevenPartAssembler.Build(skeleton, parts, controller,
                            Combination, out DDDDDSevenPartBuildReport report);
                        generated.name = "__DDDDDMaleWristSweep_" + value.name;
                        generated.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                        generated.transform.localScale = Vector3.one;
                        InvokePrivateInstance(processor, "ApplySelectedMaterials", generated, Combination);
                        CaptureGeneratedCase(generated, report, value);
                        Debug.Log("DDDDD_MALE_WRIST_SWEEP_SYNC_PASS " + value.name + " " + report);
                    }
                    catch (Exception exception)
                    {
                        failed++;
                        results.Add($"{value.name}\t{value.radiusMillimeters:F1}\t" +
                                    $"{value.smoothingRings}\t{value.planarizeMillimeters:F1}\t" +
                                    "FAIL\tn.a.\t" + exception.GetBaseException().Message + "\tn.a.");
                        Debug.LogException(exception);
                    }
                    finally
                    {
                        if (generated != null)
                            DDDDDSevenPartAssembler.DestroyGeneratedCharacter(generated);
                    }
                }
            }
            finally
            {
                RestoreRules();
                if (original != null) original.SetActive(originalActive);
                File.WriteAllLines(Path.Combine(folder, "MaleWristParameterSweep.tsv"), results,
                    new System.Text.UTF8Encoding(true));
            }
            Debug.Log($"DDDDD_MALE_WRIST_SWEEP_SYNC_END pass={Cases.Length - failed}/" +
                      $"{Cases.Length} folder={folder}");
            return failed == 0 ? 0 : 2;
        }

        static void CaptureGeneratedCase(GameObject generated, DDDDDSevenPartBuildReport report,
            SweepCase value)
        {
            string folder = Absolute(OutputFolder);
            Camera fullCamera = CreateFullBodyCamera(generated);
            string fullPath = Path.Combine(folder, Combination + "_" + value.name + "_Full.png");
            try
            {
                InvokeCapture(fullCamera, fullPath, 1024, 1024);
            }
            finally
            {
                if (fullCamera != null) UnityEngine.Object.DestroyImmediate(fullCamera.gameObject);
            }
            CaptureWrist(generated, true,
                Path.Combine(folder, Combination + "_" + value.name + "_LeftWrist.png"));
            CaptureWrist(generated, false,
                Path.Combine(folder, Combination + "_" + value.name + "_RightWrist.png"));
            string seam = InvokePrivate<string>("AnalyzeRuntimeSeamShading", generated)
                .Replace('\r', ' ').Replace('\n', '|');
            string vertexHash = VertexHash(generated);
            results.Add($"{value.name}\t{value.radiusMillimeters:F1}\t{value.smoothingRings}\t" +
                        $"{value.planarizeMillimeters:F1}\tPASS\t{vertexHash}\t{report}\t{seam}");
            File.WriteAllText(Path.Combine(folder, Combination + "_" + value.name + ".seams.txt"),
                seam.Replace('|', '\n'));
        }

        static Camera CreateFullBodyCamera(GameObject character)
        {
            SkinnedMeshRenderer[] renderers = character
                .GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(value => value.enabled && value.sharedMesh != null).ToArray();
            if (renderers.Length == 0) throw new InvalidOperationException("No renderer to capture.");
            Bounds bounds = renderers[0].bounds;
            for (int index = 1; index < renderers.Length; index++) bounds.Encapsulate(renderers[index].bounds);
            var cameraObject = new GameObject("__DDDDDSweepFullCamera");
            cameraObject.hideFlags = HideFlags.HideAndDontSave;
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.11f, 0.12f, 0.15f);
            camera.cullingMask = ~0;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 100f;
            camera.orthographic = true;
            camera.orthographicSize = Mathf.Max(bounds.extents.y * 1.15f, bounds.extents.x * 1.15f);
            camera.transform.position = bounds.center + Vector3.forward *
                Mathf.Max(2f, bounds.extents.z + 1.5f);
            camera.transform.LookAt(bounds.center);
            return camera;
        }

        static string VertexHash(GameObject character)
        {
            Mesh mesh = character.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(value => value.enabled && value.sharedMesh != null)
                .Select(value => value.sharedMesh).FirstOrDefault();
            if (mesh == null) return "missing";
            const ulong offset = 1469598103934665603UL;
            const ulong prime = 1099511628211UL;
            ulong hash = offset;
            foreach (Vector3 vertex in mesh.vertices)
            {
                hash = (hash ^ FloatBits(vertex.x)) * prime;
                hash = (hash ^ FloatBits(vertex.y)) * prime;
                hash = (hash ^ FloatBits(vertex.z)) * prime;
            }
            return hash.ToString("X16");
        }

        static uint FloatBits(float value) => BitConverter.ToUInt32(BitConverter.GetBytes(value), 0);

        static T ReadPrivateField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null) throw new MissingFieldException(target.GetType().Name, fieldName);
            return (T)field.GetValue(target);
        }

        static void InvokePrivateInstance(object target, string methodName, params object[] arguments)
        {
            MethodInfo method = target.GetType().GetMethod(methodName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (method == null) throw new MissingMethodException(target.GetType().Name, methodName);
            method.Invoke(target, arguments);
        }

        static void Watch()
        {
            if (!EditorApplication.isPlaying) return;
            bool markerExists = File.Exists(Absolute(Marker));
            // This watcher is installed globally, but it must be completely inert during
            // ordinary interactive Play Mode. Otherwise Step() advances animation from the
            // editor update loop and interferes with IMGUI mouse events.
            if (pending == null && !markerExists) return;
            // A batch-mode editor has no continuously repainting Game View, so only the
            // explicitly requested validation run needs a manually pumped player-loop tick.
            if (Application.isBatchMode)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                EditorApplication.Step();
            }
            if (markerExists && pending == null)
            {
                AssetDatabase.DeleteAsset(Marker);
                DDDDDWardrobeAdjustmentTable table =
                    AssetDatabase.LoadAssetAtPath<DDDDDWardrobeAdjustmentTable>(TablePath);
                if (table == null)
                {
                    FinishWithFailure("Male adjustment table was not found: " + TablePath);
                    return;
                }
                DDDDDSeamConnectionRule[] targetRules = table.SeamRules.Where(IsTargetRule).ToArray();
                if (targetRules.Length != 2)
                {
                    FinishWithFailure("Expected two T1/G2 male wrist rules, found " +
                                      targetRules.Length + ".");
                    return;
                }
                backups = targetRules.Select(value => new RuleBackup(value)).ToList();
                pending = new Queue<SweepCase>(Cases);
                results = new List<string>
                {
                    "DDDDD male wrist parameter sweep",
                    "Combination: " + Combination,
                    "Variant\tRadiusMm\tSmoothingRings\tPlanarizeMm\tResult\tBuildReport\tSeamDiagnostics",
                };
                Debug.Log("DDDDD_MALE_WRIST_SWEEP_BEGIN count=" + pending.Count);
            }
            if (pending == null) return;

            DDDDDSevenPartWardrobeProcessor processor =
                UnityEngine.Object.FindObjectOfType<DDDDDSevenPartWardrobeProcessor>();
            if (EditorApplication.timeSinceStartup >= nextDiagnosticTime)
            {
                nextDiagnosticTime = EditorApplication.timeSinceStartup + 1d;
                Debug.Log("DDDDD_MALE_WRIST_SWEEP_WAIT processor=" + (processor != null) +
                          " processing=" + (processor != null && processor.IsProcessing) +
                          " status=" + (processor == null ? "missing" : processor.Status) +
                          " frame=" + Time.frameCount);
            }
            if (processor == null || processor.IsProcessing) return;

            if (active.HasValue)
            {
                if (processor.CurrentCombination != Combination || Time.frameCount < captureAfterFrame)
                    return;
                Animator animator = processor.CurrentCharacter == null ? null :
                    processor.CurrentCharacter.GetComponentInChildren<Animator>(true);
                if (animator != null)
                {
                    animator.speed = 0f;
                    animator.Update(0f);
                }
                CaptureCase(processor, active.Value);
                active = null;
            }

            if (!active.HasValue && pending.Count > 0)
            {
                SweepCase next = pending.Dequeue();
                ApplyParameters(next);
                processor.ClearCache();
                active = next;
                captureAfterFrame = Time.frameCount + 3;
                processor.Apply(Combination);
                Debug.Log($"DDDDD_MALE_WRIST_SWEEP_APPLY {next.name} " +
                          $"radius={next.radiusMillimeters:F1} smooth={next.smoothingRings} " +
                          $"planar={next.planarizeMillimeters:F1}");
                return;
            }

            if (!active.HasValue && pending.Count == 0) Finish(0);
        }

        static bool IsTargetRule(DDDDDSeamConnectionRule rule) =>
            rule != null && rule.enabled && rule.firstOutfit == 1 && rule.secondOutfit == 2 &&
            (rule.seam == DDDDDSeamKind.LeftWrist || rule.seam == DDDDDSeamKind.RightWrist);

        static void ApplyParameters(SweepCase value)
        {
            foreach (RuleBackup backup in backups)
            {
                backup.rule.transitionMode = DDDDDSeamTransitionMode.SpatialRadius;
                backup.rule.transitionRadiusMillimeters = value.radiusMillimeters;
                backup.rule.enableSmoothing = true;
                backup.rule.smoothingRings = value.smoothingRings;
                backup.rule.enablePlanarize = true;
                backup.rule.planarizeLimitMillimeters = value.planarizeMillimeters;
            }
        }

        static void CaptureCase(DDDDDSevenPartWardrobeProcessor processor, SweepCase value)
        {
            string folder = Absolute(OutputFolder);
            Directory.CreateDirectory(folder);
            Camera fullCamera = InvokePrivate<Camera>("PrepareValidationCamera");
            string fullPath = Path.Combine(folder, Combination + "_" + value.name + "_Full.png");
            InvokeCapture(fullCamera, fullPath, 1024, 1024);

            string leftPath = Path.Combine(folder, Combination + "_" + value.name + "_LeftWrist.png");
            string rightPath = Path.Combine(folder, Combination + "_" + value.name + "_RightWrist.png");
            CaptureWrist(processor.CurrentCharacter, true, leftPath);
            CaptureWrist(processor.CurrentCharacter, false, rightPath);

            string seam = InvokePrivate<string>("AnalyzeRuntimeSeamShading",
                processor.CurrentCharacter).Replace('\r', ' ').Replace('\n', '|');
            bool passed = processor.LastReport != null;
            results.Add($"{value.name}\t{value.radiusMillimeters:F1}\t{value.smoothingRings}\t" +
                        $"{value.planarizeMillimeters:F1}\t{(passed ? "PASS" : "FAIL")}\t" +
                        $"{(processor.LastReport == null ? processor.Status : processor.LastReport.ToString())}\t{seam}");
            File.WriteAllText(Path.Combine(folder, Combination + "_" + value.name + ".seams.txt"),
                seam.Replace('|', '\n'));
            Debug.Log("DDDDD_MALE_WRIST_SWEEP_CAPTURE " + value.name + " full=" + fullPath);
        }

        static void CaptureWrist(GameObject character, bool left, string path)
        {
            if (character == null) throw new InvalidOperationException("No current character.");
            string handKey = left ? "lefthand" : "righthand";
            Transform hand = character.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(value =>
                    DDDDDSevenPartAssembler.NormalizeBoneName(value.name).EndsWith(handKey,
                        StringComparison.Ordinal));
            if (hand == null) throw new InvalidOperationException("Missing " + handKey + " bone.");

            Camera source = Camera.main;
            var cameraObject = new GameObject("__DDDDDWristSweepCamera");
            cameraObject.hideFlags = HideFlags.HideAndDontSave;
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = source == null ? new Color(0.11f, 0.12f, 0.15f) : source.backgroundColor;
            camera.cullingMask = source == null ? ~0 : source.cullingMask;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 100f;
            camera.orthographic = true;
            camera.orthographicSize = 0.18f;
            Vector3 center = hand.position;
            camera.transform.position = center + Vector3.forward * 2f;
            camera.transform.LookAt(center);
            try
            {
                InvokeCapture(camera, path, 960, 600);
            }
            finally
            {
                if (cameraObject != null) UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        static T InvokePrivate<T>(string methodName, params object[] arguments)
        {
            MethodInfo method = typeof(DDDDDSevenPartSceneBuilder).GetMethod(methodName,
                BindingFlags.Static | BindingFlags.NonPublic);
            if (method == null) throw new MissingMethodException(methodName);
            return (T)method.Invoke(null, arguments);
        }

        static void InvokeCapture(Camera camera, string path, int width, int height)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                target.Create();
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                texture.Apply(false, false);
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                target.Release();
                UnityEngine.Object.DestroyImmediate(texture);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        static void RestoreRules()
        {
            if (backups == null) return;
            foreach (RuleBackup backup in backups) backup.Restore();
            backups = null;
        }

        static void FinishWithFailure(string message)
        {
            Debug.LogError("DDDDD_MALE_WRIST_SWEEP_FAIL " + message);
            results = new List<string> { "FAIL", message };
            Finish(2);
        }

        static void Finish(int exitCode)
        {
            RestoreRules();
            Application.runInBackground = previousRunInBackground;
            string folder = Absolute(OutputFolder);
            Directory.CreateDirectory(folder);
            if (results != null)
                File.WriteAllLines(Path.Combine(folder, "MaleWristParameterSweep.tsv"), results,
                    new System.Text.UTF8Encoding(true));
            pending = null;
            active = null;
            results = null;
            AssetDatabase.Refresh();
            Debug.Log("DDDDD_MALE_WRIST_SWEEP_END exit=" + exitCode + " folder=" + folder);
            EditorApplication.isPlaying = false;
            if (Application.isBatchMode)
                EditorApplication.delayCall += () => EditorApplication.Exit(exitCode);
        }

        static string Absolute(string assetPath) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetPath));
    }
}
