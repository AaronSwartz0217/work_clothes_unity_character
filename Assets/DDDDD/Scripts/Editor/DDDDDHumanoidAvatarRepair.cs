#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DDDDD.Wardrobe.Editor
{
    /// <summary>
    /// Restores the complete Mixamo Humanoid mapping on DDDDD source FBXs.
    /// The mapping is copied from the original CCCCC Human avatar while every
    /// target FBX keeps its own skeleton pose, scale, mesh, skin and GUID.
    /// </summary>
    [InitializeOnLoad]
    public static class DDDDDHumanoidAvatarRepair
    {
        const string ReferenceModelPath =
            "Assets/CCCCC_SevenSlot_Experiment/BONE/Source/Human.fbx";
        const string MaleFolder = "Assets/DDDDD/SourceModels";
        const string FemaleFolder = "Assets/DDDDD/Female/SourceModels";
        const string TestScenePath =
            "Assets/DDDDD/Scenes/DDDDD_七组件五槽位换装测试.unity";
        const string LogPrefix = "DDDDD_AVATAR_REPAIR";
        const int ExpectedFingerMappings = 30;
        const int ExpectedHumanMappings = 52;

        static bool scheduled;
        static bool running;

        static DDDDDHumanoidAvatarRepair()
        {
            ScheduleAutomaticRepair();
        }

        [MenuItem("Tools/DDDDD/Repair Complete Humanoid Avatars")]
        public static void RepairFromMenu()
        {
            RepairAll(true);
        }

        [MenuItem("Tools/DDDDD/Validate Humanoid Avatars")]
        public static void ValidateFromMenu()
        {
            ValidateAll(true);
        }

        // Entry point for Unity -executeMethod and CI verification.
        public static void RepairBatch()
        {
            RepairAll(false);
            ValidationSummary summary = ValidateAll(false);
            if (summary.invalid > 0)
                throw new InvalidOperationException(
                    $"DDDDD Avatar 批处理验证失败：Valid={summary.valid}, Invalid={summary.invalid}");
        }

        // Builds one complete male and female outfit through the real runtime assembler.
        public static void ValidateRuntimeBuildBatch()
        {
            EditorSceneManager.OpenScene(TestScenePath, OpenSceneMode.Single);
            DDDDDSevenPartWardrobeProcessor processor = UnityEngine.Object
                .FindObjectOfType<DDDDDSevenPartWardrobeProcessor>(true);
            if (processor == null)
                throw new InvalidOperationException("测试场景缺少 DDDDDSevenPartWardrobeProcessor。");

            ValidateRuntimeGender(processor, DDDDDCharacterGender.Male,
                processor.MaleAnimatorController);
            if (!processor.FemaleProfileReady)
                throw new InvalidOperationException("测试场景中的女性配置尚未就绪。");
            ValidateRuntimeGender(processor, DDDDDCharacterGender.Female,
                processor.FemaleProfile.animatorController);
            Debug.Log($"{LogPrefix}_RUNTIME_COMPLETE Male=52/30 Female=52/30");
        }

        static void ScheduleAutomaticRepair()
        {
            if (scheduled) return;
            scheduled = true;
            EditorApplication.delayCall += RunAutomaticRepair;
        }

        static void RunAutomaticRepair()
        {
            scheduled = false;
            if (running || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                ScheduleAutomaticRepair();
                return;
            }

            try
            {
                string[] paths = FindTargetModels();
                if (paths.Any(NeedsRepair))
                    RepairAll(false);
                else
                    ValidateAll(false);
            }
            catch (Exception exception)
            {
                Debug.LogError($"{LogPrefix}_AUTO_FAIL {exception}");
            }
        }

        static void RepairAll(bool showDialog)
        {
            if (running) return;
            running = true;
            try
            {
                ModelImporter reference = GetImporter(ReferenceModelPath);
                HumanDescription referenceDescription = reference.humanDescription;
                int referenceFingerCount = CountFingerMappings(referenceDescription.human);
                if (referenceDescription.human == null ||
                    referenceDescription.human.Length < ExpectedHumanMappings ||
                    referenceFingerCount != ExpectedFingerMappings)
                    throw new InvalidOperationException(
                        $"原版 Avatar 映射不完整：Human={referenceDescription.human?.Length ?? 0}, " +
                        $"Finger={referenceFingerCount}，预期至少 {ExpectedHumanMappings}/{ExpectedFingerMappings}。");

                string[] paths = FindTargetModels();
                int repaired = 0;
                var failures = new List<string>();
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (string path in paths)
                    {
                        try
                        {
                            ModelImporter importer = GetImporter(path);
                            HumanDescription targetDescription = importer.humanDescription;
                            ValidateMappingFitsTarget(path, referenceDescription.human,
                                targetDescription.skeleton);

                            targetDescription.human = CloneHumanBones(referenceDescription.human);
                            importer.animationType = ModelImporterAnimationType.Human;
                            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                            importer.humanDescription = targetDescription;
                            importer.SaveAndReimport();
                            repaired++;
                        }
                        catch (Exception exception)
                        {
                            failures.Add(path + " => " + exception.Message);
                        }
                    }
                }
                finally
                {
                    AssetDatabase.StopAssetEditing();
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                }

                if (failures.Count > 0)
                    throw new InvalidOperationException(
                        $"已处理 {repaired}/{paths.Length} 个模型；失败：\n" +
                        string.Join("\n", failures));

                ValidationSummary summary = ValidateAll(false);
                string message =
                    $"修复完成 Models={repaired}, Valid={summary.valid}, " +
                    $"Invalid={summary.invalid}, Human={ExpectedHumanMappings}, " +
                    $"Finger={ExpectedFingerMappings}";
                Debug.Log($"{LogPrefix}_COMPLETE {message}");
                WriteResultReport(paths, summary, message);
                if (showDialog) EditorUtility.DisplayDialog("DDDDD Avatar 修复", message, "确定");
            }
            catch (Exception exception)
            {
                Debug.LogError($"{LogPrefix}_FAIL {exception}");
                if (showDialog)
                    EditorUtility.DisplayDialog("DDDDD Avatar 修复失败", exception.Message, "确定");
            }
            finally
            {
                running = false;
            }
        }

        static ValidationSummary ValidateAll(bool showDialog)
        {
            string[] paths = FindTargetModels();
            var summary = new ValidationSummary();
            var failures = new List<string>();
            foreach (string path in paths)
            {
                ModelImporter importer = GetImporter(path);
                HumanDescription description = importer.humanDescription;
                int humanCount = description.human?.Length ?? 0;
                int fingerCount = CountFingerMappings(description.human);
                Avatar avatar = AssetDatabase.LoadAllAssetsAtPath(path)
                    .OfType<Avatar>().FirstOrDefault();
                bool valid = humanCount >= ExpectedHumanMappings &&
                             fingerCount == ExpectedFingerMappings &&
                             avatar != null && avatar.isValid && avatar.isHuman;
                if (valid) summary.valid++;
                else
                {
                    summary.invalid++;
                    failures.Add($"{path}: Human={humanCount}, Finger={fingerCount}, " +
                                 $"AvatarValid={avatar != null && avatar.isValid}, " +
                                 $"AvatarHuman={avatar != null && avatar.isHuman}");
                }
            }

            string message = $"Models={paths.Length}, Valid={summary.valid}, Invalid={summary.invalid}";
            if (failures.Count == 0)
                Debug.Log($"{LogPrefix}_VALID {message}");
            else
                Debug.LogError($"{LogPrefix}_INVALID {message}\n{string.Join("\n", failures)}");
            if (showDialog)
                EditorUtility.DisplayDialog("DDDDD Avatar 验证",
                    message + (failures.Count == 0 ? string.Empty : "\n\n" + string.Join("\n", failures)),
                    "确定");
            return summary;
        }

        static bool NeedsRepair(string path)
        {
            ModelImporter importer = GetImporter(path);
            HumanDescription description = importer.humanDescription;
            if ((description.human?.Length ?? 0) < ExpectedHumanMappings ||
                CountFingerMappings(description.human) != ExpectedFingerMappings)
                return true;
            Avatar avatar = AssetDatabase.LoadAllAssetsAtPath(path)
                .OfType<Avatar>().FirstOrDefault();
            return avatar == null || !avatar.isValid || !avatar.isHuman;
        }

        static void ValidateRuntimeGender(DDDDDSevenPartWardrobeProcessor processor,
            DDDDDCharacterGender gender, RuntimeAnimatorController controller)
        {
            if (!processor.TrySelectGender(gender, out string reason))
                throw new InvalidOperationException($"无法选择{gender}模板：{reason}");
            GameObject result = null;
            try
            {
                DDDDDSevenPartParts parts = processor.Resolve("11111");
                result = DDDDDSevenPartAssembler.Build(processor.SubjectSkeletonPrefab,
                    parts, controller, gender + "_11111", out DDDDDSevenPartBuildReport report);
                Animator animator = result.GetComponentInChildren<Animator>(true);
                if (animator == null || animator.avatar == null ||
                    !animator.avatar.isValid || !animator.avatar.isHuman)
                    throw new InvalidOperationException($"{gender} 运行时结果缺少有效 Humanoid Avatar。");
                HumanDescription description = animator.avatar.humanDescription;
                int humanCount = description.human?.Length ?? 0;
                int fingerCount = CountFingerMappings(description.human);
                if (humanCount < ExpectedHumanMappings || fingerCount != ExpectedFingerMappings)
                    throw new InvalidOperationException(
                        $"{gender} 运行时 Avatar 映射不完整：Human={humanCount}, Finger={fingerCount}");
                if (report.boneCount != 65 || report.bindPoseCount != 65)
                    throw new InvalidOperationException(
                        $"{gender} 运行时骨骼/BindPose 异常：{report.boneCount}/{report.bindPoseCount}");
                Debug.Log($"{LogPrefix}_RUNTIME_VALID Gender={gender}, " +
                          $"Human={humanCount}, Finger={fingerCount}, " +
                          $"Bones={report.boneCount}, BindPoses={report.bindPoseCount}");
            }
            finally
            {
                if (result != null) DDDDDSevenPartAssembler.DestroyGeneratedCharacter(result);
            }
        }

        static void ValidateMappingFitsTarget(string path, HumanBone[] mapping,
            SkeletonBone[] targetSkeleton)
        {
            var names = new HashSet<string>((targetSkeleton ?? Array.Empty<SkeletonBone>())
                .Select(value => value.name), StringComparer.OrdinalIgnoreCase);
            string[] missing = (mapping ?? Array.Empty<HumanBone>())
                .Select(value => value.boneName)
                .Where(value => !string.IsNullOrEmpty(value) && !names.Contains(value))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (missing.Length > 0)
                throw new InvalidOperationException(
                    $"{path} 的骨架缺少原版映射骨骼：{string.Join(", ", missing)}");
        }

        static HumanBone[] CloneHumanBones(HumanBone[] source)
        {
            if (source == null) return Array.Empty<HumanBone>();
            var result = new HumanBone[source.Length];
            Array.Copy(source, result, source.Length);
            return result;
        }

        static int CountFingerMappings(IEnumerable<HumanBone> bones)
        {
            return (bones ?? Array.Empty<HumanBone>()).Count(value =>
            {
                string name = value.humanName ?? string.Empty;
                return name.IndexOf("Thumb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       name.IndexOf("Index", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       name.IndexOf("Middle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       name.IndexOf("Ring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       name.IndexOf("Little", StringComparison.OrdinalIgnoreCase) >= 0;
            });
        }

        static string[] FindTargetModels()
        {
            return AssetDatabase.FindAssets("t:Model", new[] { MaleFolder, FemaleFolder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        static ModelImporter GetImporter(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null)
                throw new InvalidOperationException("无法读取 ModelImporter：" + path);
            return importer;
        }

        static void WriteResultReport(IEnumerable<string> paths, ValidationSummary summary,
            string message)
        {
            const string reportDirectory = "Assets/DDDDD/Reports";
            if (!Directory.Exists(reportDirectory)) Directory.CreateDirectory(reportDirectory);
            string reportPath = reportDirectory + "/DDDDD_AvatarRepairResult.txt";
            File.WriteAllLines(reportPath, new[]
            {
                "DDDDD Humanoid Avatar Repair",
                "Date=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                "Reference=" + ReferenceModelPath,
                "Result=" + message,
                "TargetCount=" + paths.Count(),
                "Valid=" + summary.valid,
                "Invalid=" + summary.invalid,
                "ExpectedHumanMappings=" + ExpectedHumanMappings,
                "ExpectedFingerMappings=" + ExpectedFingerMappings,
            }.Concat(paths));
            AssetDatabase.ImportAsset(reportPath, ImportAssetOptions.ForceUpdate);
        }

        struct ValidationSummary
        {
            public int valid;
            public int invalid;
        }
    }
}
#endif
