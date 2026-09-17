using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DDDDD.Wardrobe;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DDDDD.Wardrobe.Editor
{
    public static class DDDDDSevenPartSceneBuilder
    {
        const string Root = "Assets/DDDDD";
        const string Sources = Root + "/SourceModels";
        const string FemaleSources = Root + "/Female/SourceModels";
        const string FemaleTextures = Root + "/Female/Textures";
        const string Scenes = Root + "/Scenes";
        const string Materials = Root + "/Materials";
        const string AdjustmentTablePath = Root + "/Compatibility/DDDDD_WardrobeAdjustmentTable.asset";
        const string FemaleAdjustmentTablePath =
            Root + "/Compatibility/DDDDD_Female_WardrobeAdjustmentTable.asset";
        const string ScenePath = Scenes + "/DDDDD_七组件五槽位换装测试.unity";
        const string BuildMarker = Root + "/BuildSeven.once";
        const string RunMarker = Root + "/RunSeven.once";
        const string ScanMarker = Root + "/ScanSeven.once";
        const string BatchMarker = Root + "/BatchSeven.once";
        const string GenderBatchMarker = Root + "/BatchGenderSeven.once";
        const string AnimatorBatchMarker = Root + "/BatchAnimatorSeven.once";
        const string ControllerPath =
            "Assets/CCCCC_SevenSlot_Experiment/CharacterController/SimpleLocomotion.controller";
        const float SeamSplitVertexTolerance = 0.0001f;

        static Queue<string> batchCodes;
        static List<string> batchResults;
        static string batchActiveCode;
        static Queue<GenderBatchCase> genderBatchCases;
        static List<string> genderBatchResults;
        static GenderBatchCase? genderBatchActive;
        static Queue<GenderBatchCase> animatorBatchCases;
        static List<string> animatorBatchResults;
        static GenderBatchCase? animatorBatchActive;
        static float animatorObserveStartTime = -1f;
        static float animatorObserveStartNormalizedTime;
        static int animatorObserveStartStateHash;

        readonly struct GenderBatchCase
        {
            public readonly DDDDDCharacterGender gender;
            public readonly string code;

            public GenderBatchCase(DDDDDCharacterGender gender, string code)
            {
                this.gender = gender;
                this.code = code;
            }
        }

        static readonly string[] MaleModels =
        {
            "初始_H_头部", "初始_T_上衣", "初始_GL_左手套", "初始_GR_右手套",
            "初始_P_裤子", "初始_SL_左鞋", "初始_SR_右鞋",
            "久经沙场_H_头部", "久经沙场_T_上衣", "久经沙场_GL_左手套", "久经沙场_GR_右手套",
            "久经沙场_P_裤子", "久经沙场_SL_左鞋", "久经沙场_SR_右鞋",
        };

        static readonly string[] FemaleModels =
        {
            "女初始_H_头部", "女初始_T_上衣", "女初始_GL_左手套", "女初始_GR_右手套",
            "女初始_P_裤子", "女初始_SL_左鞋", "女初始_SR_右鞋",
            "女运动_H_头部", "女运动_T_上衣", "女运动_GL_左手套", "女运动_GR_右手套",
            "女运动_P_裤子", "女运动_SL_左鞋", "女运动_SR_右鞋",
        };

        static readonly string[] NewModels = MaleModels.Concat(FemaleModels).ToArray();

        [InitializeOnLoadMethod]
        static void InstallWatcher()
        {
            EditorApplication.update -= Watch;
            EditorApplication.update += Watch;
        }

        static void Watch()
        {
            if (EditorApplication.isPlaying)
            {
                // A RunSeven request must leave any currently open legacy/in-memory
                // scene before the canonical scene can be opened safely.
                if (File.Exists(Absolute(RunMarker)))
                {
                    EditorApplication.isPlaying = false;
                    return;
                }
                if (File.Exists(Absolute(AnimatorBatchMarker)) && animatorBatchCases == null)
                {
                    AssetDatabase.DeleteAsset(AnimatorBatchMarker);
                    animatorBatchCases = new Queue<GenderBatchCase>(new[]
                    {
                        new GenderBatchCase(DDDDDCharacterGender.Male, "11111"),
                        new GenderBatchCase(DDDDDCharacterGender.Female, "11111"),
                    });
                    animatorBatchResults = new List<string>
                    {
                        "DDDDD Animator state-machine playback validation",
                        "Date: 2026-09-11",
                        "Gender\tCode\tResult\tController\tAvatar\tStateHash\tNormalizedDelta\tClipCount"
                    };
                    animatorBatchActive = null;
                    animatorObserveStartTime = -1f;
                    Debug.Log("DDDDD_ANIMATOR_BATCH_BEGIN count=2");
                }
                if (animatorBatchCases != null)
                {
                    DDDDDSevenPartWardrobeProcessor processor =
                        UnityEngine.Object.FindObjectOfType<DDDDDSevenPartWardrobeProcessor>();
                    if (processor != null && animatorBatchActive.HasValue && !processor.IsProcessing)
                    {
                        Animator animator = processor.CurrentCharacter == null ? null :
                            processor.CurrentCharacter.GetComponentInChildren<Animator>(true);
                        if (animatorObserveStartTime < 0f)
                        {
                            if (animator != null)
                            {
                                DDDDDPlayerController movement =
                                    UnityEngine.Object.FindObjectOfType<DDDDDPlayerController>();
                                if (movement != null) movement.enabled = false;
                                animator.SetFloat(Animator.StringToHash("Speed"), 1f);
                                AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
                                animatorObserveStartStateHash = state.fullPathHash;
                                animatorObserveStartNormalizedTime = state.normalizedTime;
                            }
                            animatorObserveStartTime = Time.realtimeSinceStartup;
                            return;
                        }
                        if (Time.realtimeSinceStartup - animatorObserveStartTime < 0.6f) return;

                        GenderBatchCase active = animatorBatchActive.Value;
                        AnimatorStateInfo currentState = animator == null ? default :
                            animator.GetCurrentAnimatorStateInfo(0);
                        float normalizedDelta = animator == null ? 0f :
                            Mathf.Abs(currentState.normalizedTime - animatorObserveStartNormalizedTime);
                        int clipCount = animator == null ? 0 : animator.GetCurrentAnimatorClipInfoCount(0);
                        bool controllerOk = animator != null && animator.runtimeAnimatorController != null;
                        bool avatarOk = animator != null && animator.avatar != null &&
                                        animator.avatar.isValid && animator.avatar.isHuman;
                        bool stateOk = animator != null && animator.isInitialized &&
                                       currentState.fullPathHash != 0 &&
                                       (currentState.fullPathHash != animatorObserveStartStateHash ||
                                        normalizedDelta > 0.05f) &&
                                       currentState.IsName("Base Layer.RunForward") && clipCount > 0;
                        bool passed = processor.CurrentCombination == active.code &&
                                      processor.AppliedGender == active.gender &&
                                      controllerOk && avatarOk && stateOk;
                        animatorBatchResults.Add($"{active.gender}\t{active.code}\t" +
                            (passed ? "PASS" : "FAIL") + $"\t{controllerOk}\t{avatarOk}\t" +
                            $"{currentState.fullPathHash}\t{normalizedDelta:F4}\t{clipCount}");
                        Camera camera = PrepareValidationCamera();
                        string capturePath = Absolute(Root + "/Validation/2026-09-11_Animator_" +
                            active.gender + "_" + active.code + ".png");
                        CaptureCameraPng(camera, capturePath, 1024, 1024);
                        Debug.Log($"DDDDD_ANIMATOR_BATCH_ITEM {active.gender} {active.code} " +
                                  (passed ? "PASS" : "FAIL") +
                                  $" state={currentState.fullPathHash} delta={normalizedDelta:F4} clips={clipCount}");
                        animatorBatchActive = null;
                        animatorObserveStartTime = -1f;
                    }
                    if (processor != null && !animatorBatchActive.HasValue &&
                        !processor.IsProcessing && animatorBatchCases.Count > 0)
                    {
                        GenderBatchCase next = animatorBatchCases.Dequeue();
                        if (!processor.TrySelectGender(next.gender, out string reason))
                        {
                            animatorBatchResults.Add($"{next.gender}\t{next.code}\tFAIL\tFalse\tFalse\t0\t0\t0\t" + reason);
                        }
                        else
                        {
                            animatorBatchActive = next;
                            animatorObserveStartTime = -1f;
                            processor.Apply(next.code);
                        }
                    }
                    if (!animatorBatchActive.HasValue && animatorBatchCases.Count == 0)
                    {
                        int failed = animatorBatchResults.Count(line => line.Contains("\tFAIL\t"));
                        int completed = animatorBatchResults.Count - 3;
                        string reportPath = Absolute(Root +
                            "/Validation/2026-09-11_DDDDD_Animator状态机播放测试.tsv");
                        File.WriteAllLines(reportPath, animatorBatchResults,
                            new System.Text.UTF8Encoding(true));
                        Debug.Log($"DDDDD_ANIMATOR_BATCH_SUMMARY pass={completed - failed}/{completed} " +
                                  $"fail={failed} path={reportPath}");
                        animatorBatchCases = null;
                        animatorBatchResults = null;
                        AssetDatabase.Refresh();
                        EditorApplication.isPlaying = false;
                        if (Application.isBatchMode)
                        {
                            EditorApplication.delayCall += () => EditorApplication.Exit(failed == 0 ? 0 : 2);
                        }
                    }
                    return;
                }
                if (File.Exists(Absolute(GenderBatchMarker)) && genderBatchCases == null)
                {
                    AssetDatabase.DeleteAsset(GenderBatchMarker);
                    string[] codes = (
                        from h in new[] { 1, 2 }
                        from t in new[] { 1, 2 }
                        from g in new[] { 1, 2 }
                        from p in new[] { 1, 2 }
                        from s in new[] { 1, 2 }
                        select $"{h}{t}{g}{p}{s}").ToArray();
                    genderBatchCases = new Queue<GenderBatchCase>(
                        from code in codes
                        from gender in new[]
                        {
                            DDDDDCharacterGender.Male,
                            DDDDDCharacterGender.Female,
                        }
                        select new GenderBatchCase(gender, code));
                    genderBatchResults = new List<string>
                    {
                        "DDDDD male/female retargeting and gender-switch validation",
                        "Date: 2026-09-11",
                        "Gender\tCode\tResult\tReport\tFingerAudit"
                    };
                    genderBatchActive = null;
                    Debug.Log("DDDDD_GENDER_BATCH_BEGIN count=64 alternatingGender=true");
                }
                if (genderBatchCases != null)
                {
                    DDDDDSevenPartWardrobeProcessor processor =
                        UnityEngine.Object.FindObjectOfType<DDDDDSevenPartWardrobeProcessor>();
                    if (processor != null && genderBatchActive.HasValue && !processor.IsProcessing)
                    {
                        GenderBatchCase active = genderBatchActive.Value;
                        string fingerFailure = ValidateFingerSkinning(processor.CurrentCharacter,
                            out string fingerSummary);
                        bool passed = processor.CurrentCombination == active.code &&
                                      processor.AppliedGender == active.gender &&
                                      processor.LastReport != null && fingerFailure == null;
                        genderBatchResults.Add($"{active.gender}\t{active.code}\t" +
                            (passed ? "PASS" : "FAIL") + "\t" +
                            (processor.LastReport == null ? processor.Status : processor.LastReport.ToString()) +
                            "\t" + (fingerFailure ?? fingerSummary));
                        if (passed && ShouldCaptureGenderCase(active))
                        {
                            Camera camera = PrepareValidationCamera();
                            string capturePath = Absolute(Root + "/Validation/2026-09-11_" +
                                active.gender + "_" + active.code + ".png");
                            CaptureCameraPng(camera, capturePath, 1024, 1024);
                            Debug.Log("DDDDD_GENDER_CAPTURE path=" + capturePath);
                        }
                        Debug.Log($"DDDDD_GENDER_BATCH_ITEM {active.gender} {active.code} " +
                                  (passed ? "PASS" : "FAIL"));
                        genderBatchActive = null;
                    }
                    if (processor != null && !genderBatchActive.HasValue &&
                        !processor.IsProcessing && genderBatchCases.Count > 0)
                    {
                        GenderBatchCase next = genderBatchCases.Dequeue();
                        if (!processor.TrySelectGender(next.gender, out string reason))
                        {
                            genderBatchResults.Add($"{next.gender}\t{next.code}\tFAIL\t" +
                                                   "gender selection failed: " + reason + "\tn.a.");
                        }
                        else
                        {
                            genderBatchActive = next;
                            processor.Apply(next.code);
                        }
                    }
                    if (!genderBatchActive.HasValue && genderBatchCases.Count == 0)
                    {
                        int failed = genderBatchResults.Count(line => line.Contains("\tFAIL\t"));
                        int completed = genderBatchResults.Count - 3;
                        string reportPath = Absolute(Root +
                            "/Validation/2026-09-11_DDDDD_男女切换64组合测试.tsv");
                        File.WriteAllLines(reportPath, genderBatchResults, new System.Text.UTF8Encoding(true));
                        Debug.Log($"DDDDD_GENDER_BATCH_SUMMARY pass={completed - failed}/{completed} " +
                                  $"fail={failed} path={reportPath}");
                        genderBatchCases = null;
                        genderBatchResults = null;
                        AssetDatabase.Refresh();
                        if (Application.isBatchMode)
                        {
                            EditorApplication.isPlaying = false;
                            EditorApplication.delayCall += () => EditorApplication.Exit(failed == 0 ? 0 : 2);
                        }
                    }
                    return;
                }
                if (File.Exists(Absolute(BatchMarker)) && batchCodes == null)
                {
                    AssetDatabase.DeleteAsset(BatchMarker);
                    batchCodes = new Queue<string>(
                        from h in new[] { 1, 2 }
                        from t in new[] { 1, 2 }
                        from g in new[] { 1, 2 }
                        from p in new[] { 1, 2 }
                        from s in new[] { 1, 2 }
                        select $"{h}{t}{g}{p}{s}");
                    batchResults = new List<string>
                    {
                        "DDDDD CCCCC Play Mode architecture 32-combination validation",
                        "Date: 2026-09-10",
                        "Code\tResult"
                    };
                    batchActiveCode = null;
                    Debug.Log("DDDDD_BATCH_BEGIN count=32");
                }
                if (batchCodes != null)
                {
                    DDDDDSevenPartWardrobeProcessor processor =
                        UnityEngine.Object.FindObjectOfType<DDDDDSevenPartWardrobeProcessor>();
                    if (processor != null && batchActiveCode != null && !processor.IsProcessing)
                    {
                        string fingerFailure = ValidateFingerSkinning(processor.CurrentCharacter,
                            out string fingerSummary);
                        bool passed = processor.CurrentCombination == batchActiveCode &&
                                      processor.LastReport != null && fingerFailure == null;
                        batchResults.Add(batchActiveCode + "\t" + (passed
                            ? "PASS\t" + processor.LastReport + "\t" + fingerSummary
                            : "FAIL\t" + processor.Status + "\t" + fingerFailure));
                        Debug.Log("DDDDD_BATCH_ITEM " + batchActiveCode + " " + (passed ? "PASS" : "FAIL"));
                        batchActiveCode = null;
                    }
                    if (processor != null && batchActiveCode == null && !processor.IsProcessing && batchCodes.Count > 0)
                    {
                        batchActiveCode = batchCodes.Dequeue();
                        processor.Apply(batchActiveCode);
                    }
                    if (batchActiveCode == null && batchCodes.Count == 0)
                    {
                        int completedCount = batchResults.Count - 3;
                        string reportPath = Absolute(Root +
                            "/Validation/2026-09-10_DDDDD_CCCCC模式_32组合测试.tsv");
                        File.WriteAllLines(reportPath, batchResults);
                        Debug.Log("DDDDD_BATCH_PASS count=" + completedCount + " path=" + reportPath);
                        batchCodes = null;
                        batchResults = null;
                        AssetDatabase.Refresh();
                        if (Application.isBatchMode)
                        {
                            EditorApplication.isPlaying = false;
                            EditorApplication.delayCall += () => EditorApplication.Exit(0);
                        }
                    }
                    return;
                }
                foreach (string code in new[] { "11111", "22222", "22212", "12121", "21222" })
                {
                    string marker = Root + "/Apply" + code + ".once";
                    if (!File.Exists(Absolute(marker))) continue;
                    AssetDatabase.DeleteAsset(marker);
                    DDDDDSevenPartWardrobeProcessor processor =
                        UnityEngine.Object.FindObjectOfType<DDDDDSevenPartWardrobeProcessor>();
                    if (processor == null)
                    {
                        Debug.LogError("DDDDD_AUTOMATION_APPLY_FAIL missing processor code=" + code);
                        return;
                    }
                    processor.Apply(code);
                    Debug.Log("DDDDD_AUTOMATION_APPLY_BEGIN code=" + code);
                    return;
                }
                string captureMarker = Root + "/CaptureSeven.once";
                if (File.Exists(Absolute(captureMarker)))
                {
                    AssetDatabase.DeleteAsset(captureMarker);
                    DDDDDSevenPartWardrobeProcessor processor =
                        UnityEngine.Object.FindObjectOfType<DDDDDSevenPartWardrobeProcessor>();
                    string code = processor == null ? "unknown" : processor.CurrentCombination;
                    Camera camera = PrepareValidationCamera();
                    string path = Absolute(Root + "/Validation/2026-09-10_" + code + ".png");
                    if (camera == null)
                    {
                        Debug.LogError("DDDDD_AUTOMATION_CAPTURE_FAIL missing camera or renderer");
                        return;
                    }
                    CaptureCameraPng(camera, path, 1024, 1024);
                    string seamReport = AnalyzeRuntimeSeamShading(
                        processor == null ? null : processor.CurrentCharacter);
                    File.WriteAllText(Path.ChangeExtension(path, ".seams.txt"), seamReport,
                        new System.Text.UTF8Encoding(false));
                    Debug.Log("DDDDD_AUTOMATION_CAPTURE path=" + path + " bytes=" + new FileInfo(path).Length);
                    return;
                }
            }
            if (File.Exists(Absolute(ScanMarker)) && !EditorApplication.isCompiling &&
                !EditorApplication.isUpdating)
            {
                AssetDatabase.DeleteAsset(ScanMarker);
                ScanImportedMeshes();
                return;
            }
            if (File.Exists(Absolute(RunMarker)) && !EditorApplication.isCompiling &&
                !EditorApplication.isUpdating && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                AssetDatabase.DeleteAsset(RunMarker);
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                EditorApplication.isPlaying = true;
                return;
            }
            if (!File.Exists(Absolute(BuildMarker)) || EditorApplication.isCompiling ||
                EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            AssetDatabase.DeleteAsset(BuildMarker);
            Build();
        }

        static bool ShouldCaptureGenderCase(GenderBatchCase value) =>
            value.code == "11111" || value.code == "12121" || value.code == "22222";

        static string AnalyzeRuntimeSeamShading(GameObject root)
        {
            if (root == null) return "ERROR\tmissing current character";
            SkinnedMeshRenderer renderer = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(value => value.sharedMesh != null &&
                    value.sharedMesh.name.EndsWith("_FiveSlotCombined", StringComparison.Ordinal));
            if (renderer == null) return "ERROR\tmissing combined renderer";

            Mesh sourceMesh = renderer.sharedMesh;
            var bakedMesh = new Mesh { name = "__DDDDDSeamDiagnostic" };
            renderer.BakeMesh(bakedMesh);
            Mesh mesh = bakedMesh;
            var uv2 = new List<Vector2>();
            sourceMesh.GetUVs(1, uv2);
            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            if (uv2.Count != mesh.vertexCount || normals.Length != mesh.vertexCount)
                return $"ERROR\tchannels uv2={uv2.Count} normals={normals.Length} vertices={mesh.vertexCount}";

            var lines = new List<string>
            {
                "pair\tcount\tshift\treverse\tposition_max_m\tnormal_mean_deg\tnormal_max_deg\t" +
                "tangent_mean_deg\ttangent_max_deg\ttangent_w_mismatch"
            };
            foreach (var pair in new[] { (label: "LeftWrist", anchor: 5, moving: 6),
                                         (label: "RightWrist", anchor: 7, moving: 8) })
            {
                int logicalCount = Enumerable.Range(0, uv2.Count)
                    .Where(index => Mathf.RoundToInt(uv2[index].x) == pair.anchor)
                    .Select(index => Mathf.RoundToInt(uv2[index].y))
                    .Where(id => id > 0).Distinct().Count();
                var anchorPositions = new Vector3[logicalCount];
                var movingPositions = new Vector3[logicalCount];
                var anchorNormals = new Vector3[logicalCount];
                var movingNormals = new Vector3[logicalCount];
                var anchorTangents = new Vector4[logicalCount];
                var movingTangents = new Vector4[logicalCount];
                for (int id = 1; id <= logicalCount; id++)
                {
                    int[] anchorIndices = Enumerable.Range(0, uv2.Count).Where(index =>
                        Mathf.RoundToInt(uv2[index].x) == pair.anchor &&
                        Mathf.RoundToInt(uv2[index].y) == id).ToArray();
                    int[] movingIndices = Enumerable.Range(0, uv2.Count).Where(index =>
                        Mathf.RoundToInt(uv2[index].x) == pair.moving &&
                        Mathf.RoundToInt(uv2[index].y) == id).ToArray();
                    if (anchorIndices.Length == 0 || movingIndices.Length == 0)
                        return $"ERROR\t{pair.label} missing id {id}";
                    anchorPositions[id - 1] = anchorIndices.Aggregate(Vector3.zero,
                        (sum, index) => sum + vertices[index]) / anchorIndices.Length;
                    movingPositions[id - 1] = movingIndices.Aggregate(Vector3.zero,
                        (sum, index) => sum + vertices[index]) / movingIndices.Length;
                    anchorNormals[id - 1] = anchorIndices.Aggregate(Vector3.zero,
                        (sum, index) => sum + normals[index]).normalized;
                    movingNormals[id - 1] = movingIndices.Aggregate(Vector3.zero,
                        (sum, index) => sum + normals[index]).normalized;
                    if (tangents.Length == mesh.vertexCount)
                    {
                        Vector3 anchorTangent = anchorIndices.Aggregate(Vector3.zero,
                            (sum, index) => sum + new Vector3(tangents[index].x,
                                tangents[index].y, tangents[index].z)).normalized;
                        Vector3 movingTangent = movingIndices.Aggregate(Vector3.zero,
                            (sum, index) => sum + new Vector3(tangents[index].x,
                                tangents[index].y, tangents[index].z)).normalized;
                        anchorTangents[id - 1] = new Vector4(anchorTangent.x, anchorTangent.y,
                            anchorTangent.z, Mathf.Sign(tangents[anchorIndices[0]].w));
                        movingTangents[id - 1] = new Vector4(movingTangent.x, movingTangent.y,
                            movingTangent.z, Mathf.Sign(tangents[movingIndices[0]].w));
                    }
                }

                float bestSquared = float.PositiveInfinity;
                int bestShift = 0;
                bool bestReverse = false;
                for (int reverseValue = 0; reverseValue <= 1; reverseValue++)
                    for (int shift = 0; shift < logicalCount; shift++)
                    {
                        float squared = 0f;
                        for (int index = 0; index < logicalCount; index++)
                        {
                            int movingIndex = reverseValue == 1
                                ? (shift - index + logicalCount * 2) % logicalCount
                                : (shift + index) % logicalCount;
                            squared += (anchorPositions[index] - movingPositions[movingIndex]).sqrMagnitude;
                        }
                        if (squared >= bestSquared) continue;
                        bestSquared = squared;
                        bestShift = shift;
                        bestReverse = reverseValue == 1;
                    }

                float positionMaximum = 0f;
                float angleTotal = 0f;
                float angleMaximum = 0f;
                float tangentAngleTotal = 0f;
                float tangentAngleMaximum = 0f;
                int tangentHandednessMismatch = 0;
                for (int index = 0; index < logicalCount; index++)
                {
                    int movingIndex = bestReverse
                        ? (bestShift - index + logicalCount * 2) % logicalCount
                        : (bestShift + index) % logicalCount;
                    float angle = Vector3.Angle(anchorNormals[index], movingNormals[movingIndex]);
                    positionMaximum = Mathf.Max(positionMaximum, Vector3.Distance(
                        anchorPositions[index], movingPositions[movingIndex]));
                    angleTotal += angle;
                    angleMaximum = Mathf.Max(angleMaximum, angle);
                    float tangentAngle = Vector3.Angle(
                        new Vector3(anchorTangents[index].x, anchorTangents[index].y,
                            anchorTangents[index].z),
                        new Vector3(movingTangents[movingIndex].x, movingTangents[movingIndex].y,
                            movingTangents[movingIndex].z));
                    tangentAngleTotal += tangentAngle;
                    tangentAngleMaximum = Mathf.Max(tangentAngleMaximum, tangentAngle);
                    if (anchorTangents[index].w != movingTangents[movingIndex].w)
                        tangentHandednessMismatch++;
                }
                lines.Add($"{pair.label}\t{logicalCount}\t{bestShift}\t{bestReverse}\t" +
                          $"{positionMaximum:F8}\t{angleTotal / logicalCount:F4}\t{angleMaximum:F4}\t" +
                          $"{tangentAngleTotal / logicalCount:F4}\t{tangentAngleMaximum:F4}\t" +
                          $"{tangentHandednessMismatch}");
            }
            if (Application.isPlaying) UnityEngine.Object.Destroy(bakedMesh);
            else UnityEngine.Object.DestroyImmediate(bakedMesh);
            return string.Join("\n", lines);
        }

        [MenuItem("Tools/DDDDD/运行男女切换 64 组合测试")]
        public static void RunGenderBatchFromMenu()
        {
            BuildAndRunGenderBatchForBatch();
        }

        public static void BuildAndRunGenderBatchForBatch()
        {
            Build();
            File.WriteAllText(Absolute(GenderBatchMarker), "run", new System.Text.UTF8Encoding(false));
            AssetDatabase.Refresh();
            EditorApplication.isPlaying = true;
        }

        [MenuItem("Tools/DDDDD/验证 Animator 状态机播放")]
        public static void RunAnimatorBatchFromMenu()
        {
            BuildAndRunAnimatorBatchForBatch();
        }

        public static void BuildAndRunAnimatorBatchForBatch()
        {
            Build();
            File.WriteAllText(Absolute(AnimatorBatchMarker), "run",
                new System.Text.UTF8Encoding(false));
            AssetDatabase.Refresh();
            EditorApplication.isPlaying = true;
        }

        static Camera PrepareValidationCamera()
        {
            Camera sourceCamera = Camera.main;
            if (sourceCamera == null) return null;
            var cameraObject = new GameObject("__DDDDDValidationCamera");
            cameraObject.hideFlags = HideFlags.HideAndDontSave;
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = sourceCamera.backgroundColor;
            camera.cullingMask = sourceCamera.cullingMask;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 100f;
            camera.rect = new Rect(0f, 0f, 1f, 1f);

            SkinnedMeshRenderer[] renderers = UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>()
                .Where(value => value.enabled && value.sharedMesh != null).ToArray();
            if (renderers.Length == 0) return null;
            Bounds meshBounds = CalculateRenderedBounds(renderers);
            Bounds boneBounds = CalculateBoneBounds(renderers);
            Vector3 frameSize = new Vector3(
                Mathf.Max(meshBounds.size.x, boneBounds.size.x),
                Mathf.Max(meshBounds.size.y, boneBounds.size.y),
                Mathf.Max(meshBounds.size.z, boneBounds.size.z));
            Bounds bounds = new Bounds(meshBounds.center, frameSize);

            // A fresh validation camera avoids inheriting a custom runtime projection
            // from the top-down gameplay camera.
            camera.orthographic = true;
            camera.orthographicSize = Mathf.Max(bounds.extents.y * 1.18f,
                bounds.extents.x * 1.18f);
            float distance = Mathf.Max(2.0f, bounds.extents.z + 1.5f);
            Vector3 captureCenter = bounds.center;
            // Mixamo exports used by DDDDD face world +Z in their rest pose.
            camera.transform.position = captureCenter + Vector3.forward * distance;
            camera.transform.LookAt(captureCenter);
            Debug.Log($"DDDDD_CAPTURE_FRAME meshCenter={meshBounds.center:F4} boneCenter={boneBounds.center:F4} " +
                $"boundsMin={bounds.min:F4} boundsMax={bounds.max:F4} captureCenter={captureCenter:F4} " +
                $"camera={camera.transform.position:F4} " +
                $"renderers={renderers.Length}");
            return camera;
        }

        static string ValidateFingerSkinning(GameObject character, out string summary)
        {
            summary = "fingerAudit=unavailable";
            if (character == null) return "没有当前角色，无法检查手指蒙皮";
            SkinnedMeshRenderer renderer = character.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(value => value.enabled && value.sharedMesh != null);
            if (renderer == null) return "没有最终 SkinnedMeshRenderer";

            bool[] left = renderer.bones.Select(value => IsFingerBone(value, true)).ToArray();
            bool[] right = renderer.bones.Select(value => IsFingerBone(value, false)).ToArray();
            var leftBoneIndices = new HashSet<int>();
            var rightBoneIndices = new HashSet<int>();
            int leftVertices = 0;
            int rightVertices = 0;
            foreach (BoneWeight weight in renderer.sharedMesh.boneWeights)
            {
                bool hasLeft = false;
                bool hasRight = false;
                AddFingerWeight(weight.boneIndex0, weight.weight0, left, right,
                    leftBoneIndices, rightBoneIndices, ref hasLeft, ref hasRight);
                AddFingerWeight(weight.boneIndex1, weight.weight1, left, right,
                    leftBoneIndices, rightBoneIndices, ref hasLeft, ref hasRight);
                AddFingerWeight(weight.boneIndex2, weight.weight2, left, right,
                    leftBoneIndices, rightBoneIndices, ref hasLeft, ref hasRight);
                AddFingerWeight(weight.boneIndex3, weight.weight3, left, right,
                    leftBoneIndices, rightBoneIndices, ref hasLeft, ref hasRight);
                if (hasLeft) leftVertices++;
                if (hasRight) rightVertices++;
            }
            summary = $"fingerBones=L{leftBoneIndices.Count}/R{rightBoneIndices.Count}," +
                      $"fingerVertices=L{leftVertices}/R{rightVertices}";
            if (leftBoneIndices.Count < 15 || rightBoneIndices.Count < 15)
                return "参与蒙皮的手指骨不足15/侧：" + summary;
            if (leftVertices == 0 || rightVertices == 0)
                return "手指骨存在但没有顶点权重：" + summary;
            return null;
        }

        static bool IsFingerBone(Transform bone, bool left)
        {
            if (bone == null) return false;
            string key = DDDDDSevenPartAssembler.NormalizeBoneName(bone.name);
            string side = left ? "lefthand" : "righthand";
            if (!key.Contains(side)) return false;
            return key.Contains("thumb") || key.Contains("index") || key.Contains("middle") ||
                   key.Contains("ring") || key.Contains("pinky");
        }

        static void AddFingerWeight(int index, float weight, bool[] left, bool[] right,
            HashSet<int> leftIndices, HashSet<int> rightIndices,
            ref bool hasLeft, ref bool hasRight)
        {
            if (weight <= 0f || (uint)index >= (uint)left.Length) return;
            if (left[index])
            {
                leftIndices.Add(index);
                hasLeft = true;
            }
            if (right[index])
            {
                rightIndices.Add(index);
                hasRight = true;
            }
        }

        static Bounds CalculateRenderedBounds(SkinnedMeshRenderer[] renderers)
        {
            bool initialized = false;
            Bounds result = default;
            foreach (SkinnedMeshRenderer renderer in renderers)
            {
                Mesh mesh = renderer.sharedMesh;
                Vector3[] vertices = mesh.vertices;
                BoneWeight[] weights = mesh.boneWeights;
                Matrix4x4[] bindPoses = mesh.bindposes;
                Transform[] bones = renderer.bones;
                for (int index = 0; index < vertices.Length; index++)
                {
                    Vector3 world;
                    if (weights.Length == vertices.Length)
                    {
                        BoneWeight weight = weights[index];
                        world = Vector3.zero;
                        AddSkinnedPoint(ref world, vertices[index], weight.boneIndex0, weight.weight0, bones, bindPoses);
                        AddSkinnedPoint(ref world, vertices[index], weight.boneIndex1, weight.weight1, bones, bindPoses);
                        AddSkinnedPoint(ref world, vertices[index], weight.boneIndex2, weight.weight2, bones, bindPoses);
                        AddSkinnedPoint(ref world, vertices[index], weight.boneIndex3, weight.weight3, bones, bindPoses);
                    }
                    else world = renderer.transform.TransformPoint(vertices[index]);
                    if (!initialized)
                    {
                        result = new Bounds(world, Vector3.zero);
                        initialized = true;
                    }
                    else result.Encapsulate(world);
                }
            }
            if (!initialized) throw new InvalidOperationException("DDDDD capture found no rendered vertices.");
            return result;
        }

        static void AddSkinnedPoint(ref Vector3 result, Vector3 vertex, int boneIndex, float weight,
            Transform[] bones, Matrix4x4[] bindPoses)
        {
            if (weight <= 0f || boneIndex < 0 || boneIndex >= bones.Length || boneIndex >= bindPoses.Length ||
                bones[boneIndex] == null) return;
            result += (bones[boneIndex].localToWorldMatrix * bindPoses[boneIndex]).MultiplyPoint3x4(vertex) * weight;
        }

        static Bounds CalculateBoneBounds(SkinnedMeshRenderer[] renderers)
        {
            Transform[] bones = renderers.SelectMany(value => value.bones)
                .Where(value => value != null).Distinct().ToArray();
            if (bones.Length == 0) throw new InvalidOperationException("DDDDD capture found no skin bones.");
            Bounds result = new Bounds(bones[0].position, Vector3.zero);
            for (int index = 1; index < bones.Length; index++) result.Encapsulate(bones[index].position);
            return result;
        }

        static void CaptureCameraPng(Camera camera, string path, int width, int height)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            GameObject ground = GameObject.Find("Ground_保留地面");
            Renderer groundRenderer = ground == null ? null : ground.GetComponent<Renderer>();
            bool groundWasEnabled = groundRenderer != null && groundRenderer.enabled;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                if (groundRenderer != null) groundRenderer.enabled = false;
                RenderTexture.active = target;
                RenderPipeline.SubmitRenderRequest(camera,
                    new RenderPipeline.StandardRequest { destination = target });
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                texture.Apply(false, false);
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                if (groundRenderer != null) groundRenderer.enabled = groundWasEnabled;
                target.Release();
                UnityEngine.Object.DestroyImmediate(texture);
                UnityEngine.Object.DestroyImmediate(target);
                if (camera != null && camera.gameObject.name == "__DDDDDValidationCamera")
                    UnityEngine.Object.DestroyImmediate(camera.gameObject);
            }
        }

        [MenuItem("Tools/DDDDD/重建七组件五槽位测试场景")]
        public static void Build()
        {
            Directory.CreateDirectory(Absolute(Scenes));
            Directory.CreateDirectory(Absolute(Materials));
            Directory.CreateDirectory(Absolute(FemaleSources));
            Directory.CreateDirectory(Absolute(FemaleTextures));
            AssetDatabase.Refresh();
            foreach (string model in NewModels)
                ConfigureImporter(SourcePath(model));

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject player = new GameObject("PlayerRoot_DDDDD_SevenPart");
            CharacterController characterController = player.AddComponent<CharacterController>();
            // Match the proven CCCCC physical experiment player capsule.
            characterController.height = 1.9f;
            characterController.radius = 0.25f;
            characterController.center = new Vector3(0f, 0.95f, 0f);
            characterController.stepOffset = 0.3f;

            GameObject visual = new GameObject("CharacterVisual");
            visual.transform.SetParent(player.transform, false);
            Material initialMaterial = EnsureMaterial("初始", Root + "/Textures/初始_basecolor.jpg");
            Material veteranMaterial = EnsureMaterial("久经沙场", Root + "/Textures/久经沙场_basecolor.jpg");
            DDDDDSevenPartOutfitSet initial = ProcessorOutfit("初始", initialMaterial,
                EnsureSeamColorMaterial("初始", initialMaterial));
            DDDDDSevenPartOutfitSet veteran = ProcessorOutfit("久经沙场", veteranMaterial,
                EnsureSeamColorMaterial("久经沙场", veteranMaterial));

            GameObject previewObject = new GameObject("SevenSlotPreviewRoot");
            previewObject.transform.position = new Vector3(2.3f, 0f, 0f);

            GameObject system = new GameObject("七物理部件换装实验系统_DDDDD");
            DDDDDSevenPartWardrobeProcessor processor =
                system.AddComponent<DDDDDSevenPartWardrobeProcessor>();
            DDDDDSevenPartTPosePreview preview = system.AddComponent<DDDDDSevenPartTPosePreview>();
            DDDDDSevenPartWardrobeUI ui = system.AddComponent<DDDDDSevenPartWardrobeUI>();
            DDDDDSevenPartFootGroundMonitor monitor =
                system.AddComponent<DDDDDSevenPartFootGroundMonitor>();

            RuntimeAnimatorController runtimeController =
                AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
            if (runtimeController == null)
                throw new InvalidOperationException("DDDDD 状态机资源不存在：" + ControllerPath);
            processor.Configure(initial.parts.top, visual.transform, null,
                initial, veteran, runtimeController, true);
            processor.ConfigureAdjustmentTable(
                AssetDatabase.LoadAssetAtPath<DDDDDWardrobeAdjustmentTable>(AdjustmentTablePath));
            Material femaleInitialMaterial = EnsureMaterial("女初始",
                FemaleTextures + "/女初始_basecolor.jpg");
            Material femaleSportMaterial = EnsureMaterial("女运动",
                FemaleTextures + "/女运动_basecolor.jpg");
            DDDDDSevenPartOutfitSet femaleInitial =
                ProcessorOutfit("女初始", femaleInitialMaterial,
                    EnsureSeamColorMaterial("女初始", femaleInitialMaterial));
            DDDDDSevenPartOutfitSet femaleSport =
                ProcessorOutfit("女运动", femaleSportMaterial,
                    EnsureSeamColorMaterial("女运动", femaleSportMaterial));
            processor.ConfigureFemaleProfile(new DDDDDGenderWardrobeProfile
            {
                displayName = "女性主角",
                subjectSkeletonPrefab = femaleInitial.parts.top,
                outfit1 = femaleInitial,
                outfit2 = femaleSport,
                animatorController = runtimeController,
                adjustmentTable = AssetDatabase.LoadAssetAtPath<DDDDDWardrobeAdjustmentTable>(
                    FemaleAdjustmentTablePath),
            });
            preview.Configure(processor, previewObject.transform);
            ui.Configure(processor, preview);
            monitor.Configure(processor, 0f);

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "WardrobeTestGround_禁止删除";
            ground.transform.position = Vector3.zero;
            ground.transform.localScale = new Vector3(4f, 1f, 4f);
            Material groundMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            groundMaterial.color = new Color(0.16f, 0.17f, 0.19f, 1f);
            ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;

            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            // CCCCC uses 60 degrees so the player and the preview at X=2.3
            // remain visible in the same Game view.
            camera.fieldOfView = 60f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.14f, 0.18f, 1f);
            DDDDDTopDownCameraFollow cameraFollow = cameraObject.AddComponent<DDDDDTopDownCameraFollow>();
            cameraFollow.Configure(player.transform);

            DDDDDPlayerController movement = player.AddComponent<DDDDDPlayerController>();
            movement.Configure(camera.transform);

            GameObject key = new GameObject("Directional Light_Key");
            Light keyLight = key.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.intensity = 1.35f;
            key.transform.rotation = Quaternion.Euler(42f, -28f, 0f);
            GameObject fill = new GameObject("Directional Light_Fill");
            Light fillLight = fill.AddComponent<Light>();
            fillLight.type = LightType.Directional;
            fillLight.intensity = 0.45f;
            fill.transform.rotation = Quaternion.Euler(25f, 150f, 0f);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Selection.activeGameObject = player;
            Debug.Log("DDDDD_CCCCC_MODE_BUILD_PASS scene=" + ScenePath +
                      " models=" + NewModels.Length + " processor=DDDDDSevenPartWardrobeProcessor");
        }

        [MenuItem("Tools/DDDDD/完整预检七组件资源")]
        public static void ScanImportedMeshes()
        {
            int passed = 0;
            int failed = 0;
            foreach (string modelName in NewModels)
            {
                GameObject prefab = Load(modelName);
                SkinnedMeshRenderer[] renderers = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var problems = new List<string>();
                if (renderers.Length != 1)
                {
                    problems.Add("SkinnedMeshRenderer 数量应为 1，实际=" + renderers.Length);
                    Debug.LogError($"DDDDD_PREFLIGHT_FAIL {modelName}: {string.Join(" | ", problems)}");
                    failed++;
                    continue;
                }
                SkinnedMeshRenderer renderer = renderers[0];
                if (renderer.sharedMesh == null)
                {
                    Debug.LogError($"DDDDD_PREFLIGHT_FAIL {modelName}: 缺少 Mesh");
                    failed++;
                    continue;
                }
                Mesh mesh = renderer.sharedMesh;
                if (!mesh.isReadable) problems.Add("Mesh Read/Write 未开启");
                if (mesh.bindposes.Length != renderer.bones.Length)
                    problems.Add($"BindPose/Bone 数量不一致={mesh.bindposes.Length}/{renderer.bones.Length}");
                if (renderer.bones.Length == 0) problems.Add("没有骨骼");
                if (renderer.bones.Any(bone => bone == null)) problems.Add("包含空骨骼引用");
                string[] boneKeys = renderer.bones.Where(bone => bone != null)
                    .Select(bone => BoneKey(bone.name)).ToArray();
                if (boneKeys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != boneKeys.Length)
                    problems.Add("规范化骨名存在重复，无法安全重定向");

                BoneWeight[] weights = mesh.boneWeights;
                if (weights.Length != mesh.vertexCount)
                {
                    problems.Add($"BoneWeight/顶点数量不一致={weights.Length}/{mesh.vertexCount}");
                }
                else
                {
                    int invalidWeightCount = 0;
                    for (int index = 0; index < weights.Length; index++)
                    {
                        BoneWeight value = weights[index];
                        float sum = value.weight0 + value.weight1 + value.weight2 + value.weight3;
                        bool badIndex =
                            (value.weight0 > 0f && (value.boneIndex0 < 0 || value.boneIndex0 >= renderer.bones.Length)) ||
                            (value.weight1 > 0f && (value.boneIndex1 < 0 || value.boneIndex1 >= renderer.bones.Length)) ||
                            (value.weight2 > 0f && (value.boneIndex2 < 0 || value.boneIndex2 >= renderer.bones.Length)) ||
                            (value.weight3 > 0f && (value.boneIndex3 < 0 || value.boneIndex3 >= renderer.bones.Length));
                        if (badIndex || !float.IsFinite(sum) || Mathf.Abs(sum - 1f) > 0.002f)
                            invalidWeightCount++;
                    }
                    if (invalidWeightCount > 0)
                        problems.Add("无效或未归一化蒙皮顶点=" + invalidWeightCount);
                }

                var uv2 = new List<Vector2>();
                mesh.GetUVs(1, uv2);
                if (uv2.Count != mesh.vertexCount)
                    problems.Add($"UV2/顶点数量不一致={uv2.Count}/{mesh.vertexCount}");
                var byRole = new Dictionary<int, HashSet<int>>();
                var roleIdVertices = new Dictionary<(int role, int id), List<int>>();
                int uvVertexCount = Mathf.Min(uv2.Count, mesh.vertexCount);
                for (int vertexIndex = 0; vertexIndex < uvVertexCount; vertexIndex++)
                {
                    Vector2 value = uv2[vertexIndex];
                    int role = Mathf.RoundToInt(value.x);
                    int id = Mathf.RoundToInt(value.y);
                    if (role < 1 || role > 12 || id < 1) continue;
                    if (!byRole.TryGetValue(role, out HashSet<int> ids))
                        byRole.Add(role, ids = new HashSet<int>());
                    ids.Add(id);
                    var key = (role, id);
                    if (!roleIdVertices.TryGetValue(key, out List<int> vertices))
                        roleIdVertices[key] = vertices = new List<int>();
                    vertices.Add(vertexIndex);
                }
                Dictionary<int, int> expected = ExpectedRoles(modelName);
                int splitRoleIdCount = 0;
                float maximumSplitSpread = 0f;
                Vector3[] meshVertices = mesh.vertices;
                foreach (KeyValuePair<int, int> item in expected)
                {
                    if (!byRole.TryGetValue(item.Key, out HashSet<int> ids))
                    {
                        problems.Add($"缺少 Role {item.Key}");
                        continue;
                    }
                    int[] missing = Enumerable.Range(1, item.Value).Where(id => !ids.Contains(id)).ToArray();
                    int[] unexpected = ids.Where(id => id > item.Value).OrderBy(id => id).ToArray();
                    if (ids.Count != item.Value || missing.Length > 0 || unexpected.Length > 0)
                        problems.Add($"Role {item.Key} 应为1..{item.Value}，实际count={ids.Count}，缺失={string.Join(",", missing.Take(8))}，越界={string.Join(",", unexpected.Take(8))}");
                    foreach (int id in Enumerable.Range(1, item.Value))
                    {
                        if (!roleIdVertices.TryGetValue((item.Key, id), out List<int> vertices) ||
                            vertices.Count < 2) continue;
                        splitRoleIdCount++;
                        Vector3 first = meshVertices[vertices[0]];
                        float spread = vertices.Max(index => Vector3.Distance(first, meshVertices[index]));
                        maximumSplitSpread = Mathf.Max(maximumSplitSpread, spread);
                        if (spread > SeamSplitVertexTolerance)
                            problems.Add($"Role {item.Key}/ID {id} 的拆顶不共点：{spread:F7}m");
                    }
                }
                foreach (int role in byRole.Keys.Where(role => !expected.ContainsKey(role)).OrderBy(role => role))
                    problems.Add($"出现不属于该部件的 Role {role}");

                string summary = string.Join("; ", byRole.OrderBy(item => item.Key)
                    .Select(item => $"R{item.Key}:count={item.Value.Count},min={item.Value.Min()},max={item.Value.Max()},missing={string.Join(",", Enumerable.Range(1, item.Value.Max()).Where(id => !item.Value.Contains(id)).Take(12))}"));
                if (problems.Count == 0)
                {
                    passed++;
                    Debug.Log($"DDDDD_PREFLIGHT_PASS {modelName} vertices={mesh.vertexCount} bones={renderer.bones.Length} bindposes={mesh.bindposes.Length} splitIds={splitRoleIdCount} maxSplitSpread={maximumSplitSpread:F7}m {summary}");
                }
                else
                {
                    failed++;
                    Debug.LogError($"DDDDD_PREFLIGHT_FAIL {modelName}: {string.Join(" | ", problems)}; {summary}");
                }
            }
            string result = $"DDDDD_PREFLIGHT_SUMMARY pass={passed}/{NewModels.Length} fail={failed}";
            if (failed == 0) Debug.Log(result);
            else
            {
                Debug.LogError(result);
                if (Application.isBatchMode)
                    throw new InvalidOperationException(result);
            }
        }

        static Dictionary<int, int> ExpectedRoles(string modelName)
        {
            bool female = IsFemaleModel(modelName);
            int neck = female ? 26 : 24;
            int waist = female ? 36 : 72;
            int wrist = female ? 14 : 64;
            int ankle = female ? 22 : 64;
            if (modelName.Contains("_H_")) return new Dictionary<int, int> { { 1, neck } };
            if (modelName.Contains("_T_")) return new Dictionary<int, int>
                { { 2, neck }, { 3, waist }, { 5, wrist }, { 7, wrist } };
            if (modelName.Contains("_GL_")) return new Dictionary<int, int> { { 6, wrist } };
            if (modelName.Contains("_GR_")) return new Dictionary<int, int> { { 8, wrist } };
            if (modelName.Contains("_P_")) return new Dictionary<int, int>
                { { 4, waist }, { 9, ankle }, { 11, ankle } };
            if (modelName.Contains("_SL_")) return new Dictionary<int, int> { { 10, ankle } };
            if (modelName.Contains("_SR_")) return new Dictionary<int, int> { { 12, ankle } };
            throw new InvalidOperationException("无法识别 DDDDD 部件后缀：" + modelName);
        }

        static DDDDDSevenPartOutfitSet ProcessorOutfit(string prefix, Material material,
            Material seamColorMaterial)
        {
            return new DDDDDSevenPartOutfitSet
            {
                displayName = prefix,
                material = material,
                seamColorMaterial = seamColorMaterial,
                parts = new DDDDDSevenPartParts
                {
                    head = Load(prefix + "_H_头部"),
                    top = Load(prefix + "_T_上衣"),
                    gloveLeft = Load(prefix + "_GL_左手套"),
                    gloveRight = Load(prefix + "_GR_右手套"),
                    pants = Load(prefix + "_P_裤子"),
                    shoeLeft = Load(prefix + "_SL_左鞋"),
                    shoeRight = Load(prefix + "_SR_右鞋"),
                    trackLimbPosition = true,
                },
            };
        }

        static GameObject Load(string name)
        {
            string path = SourcePath(name);
            return AssetDatabase.LoadAssetAtPath<GameObject>(path) ??
                   throw new InvalidOperationException("找不到 DDDDD 七组件模型：" + path);
        }

        static bool IsFemaleModel(string name) =>
            name.StartsWith("女", StringComparison.Ordinal);

        static string SourcePath(string name) =>
            (IsFemaleModel(name) ? FemaleSources : Sources) + "/" + name + ".fbx";

        static void ConfigureImporter(string path)
        {
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) throw new InvalidOperationException("找不到模型导入器：" + path);
            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.importAnimation = false;
            importer.isReadable = true;
            importer.weldVertices = false;
            importer.optimizeMeshPolygons = false;
            importer.optimizeMeshVertices = false;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.preserveHierarchy = true;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.humanDescription = BuildHumanDescription(path);
            importer.SaveAndReimport();
        }

        static HumanDescription BuildHumanDescription(string path)
        {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(path) ??
                               throw new InvalidOperationException("无法读取骨架：" + path);
            Transform[] transforms = model.GetComponentsInChildren<Transform>(true);
            var byKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Transform value in transforms)
            {
                string key = BoneKey(value.name);
                if (!byKey.ContainsKey(key)) byKey.Add(key, value.name);
            }
            string[,] map =
            {
                { "Hips", "hips" }, { "Spine", "spine" }, { "Chest", "spine1" },
                { "UpperChest", "spine2" }, { "Neck", "neck" }, { "Head", "head" },
                { "LeftShoulder", "leftshoulder" }, { "LeftUpperArm", "leftarm" },
                { "LeftLowerArm", "leftforearm" }, { "LeftHand", "lefthand" },
                { "RightShoulder", "rightshoulder" }, { "RightUpperArm", "rightarm" },
                { "RightLowerArm", "rightforearm" }, { "RightHand", "righthand" },
                { "LeftUpperLeg", "leftupleg" }, { "LeftLowerLeg", "leftleg" },
                { "LeftFoot", "leftfoot" }, { "LeftToes", "lefttoebase" },
                { "RightUpperLeg", "rightupleg" }, { "RightLowerLeg", "rightleg" },
                { "RightFoot", "rightfoot" }, { "RightToes", "righttoebase" },
            };
            var human = new List<HumanBone>();
            for (int index = 0; index < map.GetLength(0); index++)
            {
                if (!byKey.TryGetValue(map[index, 1], out string boneName)) continue;
                human.Add(new HumanBone
                {
                    humanName = map[index, 0],
                    boneName = boneName,
                    limit = new HumanLimit { useDefaultValues = true },
                });
            }
            SkeletonBone[] skeleton = transforms.Select(value => new SkeletonBone
            {
                name = value.name,
                position = value.localPosition,
                rotation = value.localRotation,
                scale = value.localScale,
            }).ToArray();
            return new HumanDescription
            {
                human = human.ToArray(), skeleton = skeleton,
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f,
                upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
                armStretch = 0.05f, legStretch = 0.05f,
                feetSpacing = 0f, hasTranslationDoF = false,
            };
        }

        static string BoneKey(string value)
        {
            int colon = value.LastIndexOf(':');
            if (colon >= 0) value = value.Substring(colon + 1);
            return new string(value.Where(char.IsLetterOrDigit)
                .Select(char.ToLowerInvariant).ToArray());
        }

        static Material EnsureMaterial(string name, string texturePath)
        {
            string path = Materials + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            else if (shader != null && material.shader != shader)
                material.shader = shader;
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
            material.color = Color.white;
            EditorUtility.SetDirty(material);
            return material;
        }

        static Material EnsureSeamColorMaterial(string name, Material source)
        {
            string path = Materials + "/" + name + "_接缝颜色.mat";
            Shader shader = Shader.Find("DDDDD/Seam Color Transition Lit") ??
                            throw new InvalidOperationException("找不到 DDDDD 接缝颜色着色器。");
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name + "_接缝颜色" };
                AssetDatabase.CreateAsset(material, path);
            }
            else material.shader = shader;
            if (source != null) material.CopyPropertiesFromMaterial(source);
            material.shader = shader;
            EditorUtility.SetDirty(material);
            return material;
        }

        static string Absolute(string assetPath) =>
            Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                assetPath.Replace('/', Path.DirectorySeparatorChar));
    }
}
