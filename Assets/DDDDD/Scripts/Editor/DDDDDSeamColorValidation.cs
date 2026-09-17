using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace DDDDD.Wardrobe.Editor
{
    public static class DDDDDSeamColorValidation
    {
        const string Root = "Assets/DDDDD";
        const string MaleTablePath = Root + "/Compatibility/DDDDD_WardrobeAdjustmentTable.asset";
        const string FemaleTablePath = Root + "/Compatibility/DDDDD_Female_WardrobeAdjustmentTable.asset";
        const string ReportPath = Root + "/Validation/2026-09-17_DDDDD接缝颜色采样验证.txt";

        public static void RunForBatch()
        {
            DDDDDWardrobeAdjustmentCsvImporter.ImportDefaultForBatch();
            DDDDDSevenPartSceneBuilder.Build();
            var report = new List<string>
            {
                "DDDDD seam color sampling validation",
                "Date: 2026-09-17",
            };

            DDDDDWardrobeAdjustmentTable male =
                AssetDatabase.LoadAssetAtPath<DDDDDWardrobeAdjustmentTable>(MaleTablePath);
            DDDDDWardrobeAdjustmentTable female =
                AssetDatabase.LoadAssetAtPath<DDDDDWardrobeAdjustmentTable>(FemaleTablePath);
            Require(male != null && female != null, "Male/female tables must exist.");
            Require(male.Version == "2.5" && female.Version == "2.5",
                "Both gender tables must be v2.5.");

            int maleMatchedCombinations = 0;
            int femaleMatchedCombinations = 0;
            foreach (string combination in EnumerateCombinations())
            {
                DDDDDSeamColorRule[] maleRules = male.ResolveSeamColors(combination, false);
                DDDDDSeamColorRule[] femaleRules = female.ResolveSeamColors(combination, false);
                bool expectedMaleWrist = combination[1] == '1' && combination[2] == '2';
                int expectedMale = 1 + (expectedMaleWrist ? 2 : 0);
                Require(maleRules.Length == expectedMale,
                    $"Male {combination} expected {expectedMale} color rules, got {maleRules.Length}.");
                Require(maleRules.Count(rule => rule.seam == DDDDDSeamKind.Neck) == 1,
                    $"Male {combination} must resolve exactly one neck color rule.");
                Require(femaleRules.Length == 1 && femaleRules[0].seam == DDDDDSeamKind.Neck,
                    $"Female {combination} must resolve exactly one neck color rule.");
                if (maleRules.Length > 0) maleMatchedCombinations++;
                if (femaleRules.Length > 0) femaleMatchedCombinations++;
            }
            report.Add($"Male matching combinations: {maleMatchedCombinations}/32 (expected 32)");
            report.Add($"Female matching combinations: {femaleMatchedCombinations}/32 (expected 32)");

            Shader shader = Shader.Find("DDDDD/Seam Color Transition Lit");
            Require(shader != null, "Seam color shader not found.");
            report.Add("Shader found: " + shader.name + "; supported=" + shader.isSupported);
            foreach (string materialName in new[] { "初始", "久经沙场", "女初始", "女运动" })
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(
                    Root + "/Materials/" + materialName + "_接缝颜色.mat");
                Require(material != null && material.shader == shader,
                    materialName + " is not using the seam color shader.");
            }

            DDDDDSevenPartWardrobeProcessor processor =
                UnityEngine.Object.FindObjectOfType<DDDDDSevenPartWardrobeProcessor>();
            Require(processor != null, "Processor was not created by the scene builder.");
            ValidateBuild(processor, shader, DDDDDCharacterGender.Male, "11211",
                new[] { 1, 2, 3 }, report);
            ValidateBuild(processor, shader, DDDDDCharacterGender.Female, "12111",
                new[] { 1 }, report);
            Require(processor.TrySelectGender(DDDDDCharacterGender.Male, out string restoreReason),
                "Could not restore male profile after validation: " + restoreReason);

            string absolute = Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                ReportPath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(absolute));
            File.WriteAllLines(absolute, report);
            AssetDatabase.ImportAsset(ReportPath, ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.SaveAssets();
            Debug.Log("DDDDD_SEAM_COLOR_VALIDATION_PASS\n" + string.Join("\n", report));
        }

        static void ValidateBuild(DDDDDSevenPartWardrobeProcessor processor, Shader shader,
            DDDDDCharacterGender gender, string combination, int[] expectedShaderSlots,
            List<string> report)
        {
            Require(processor.TrySelectGender(gender, out string reason),
                $"Could not select {gender}: {reason}");
            DDDDDSevenPartParts parts = processor.Resolve(combination);
            parts.adjustmentRules = processor.ResolveAdjustmentRules(combination, false);
            parts.seamRules = processor.ResolveSeamRules(combination, false);
            parts.seamColorRules = processor.ResolveSeamColorRules(combination, false);
            RuntimeAnimatorController controller = gender == DDDDDCharacterGender.Female
                ? processor.FemaleProfile.animatorController
                : processor.MaleAnimatorController;
            GameObject built = DDDDDSevenPartAssembler.Build(processor.SubjectSkeletonPrefab,
                parts, controller, combination, out DDDDDSevenPartBuildReport buildReport);
            try
            {
                SkinnedMeshRenderer renderer = built.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .First(value => value.enabled && value.sharedMesh != null);
                MethodInfo applyMaterials = typeof(DDDDDSevenPartWardrobeProcessor).GetMethod(
                    "ApplySelectedMaterials", BindingFlags.Instance | BindingFlags.NonPublic);
                Require(applyMaterials != null, "ApplySelectedMaterials interface was not found.");
                applyMaterials.Invoke(processor,
                    new object[] { built, combination, parts.seamColorRules });
                Material[] appliedMaterials = renderer.sharedMaterials;
                Require(appliedMaterials.Length == 7,
                    $"{gender} {combination} must keep seven material/submesh slots.");
                var expected = new HashSet<int>(expectedShaderSlots);
                for (int slot = 0; slot < appliedMaterials.Length; slot++)
                {
                    bool hasShader = appliedMaterials[slot] != null &&
                                     appliedMaterials[slot].shader == shader;
                    Require(hasShader == expected.Contains(slot),
                        $"{gender} {combination} slot {slot} seam shader state was {hasShader}.");
                }
                Color[] colors = renderer.sharedMesh.colors;
                int colored = colors.Count(value => value.a > 0.0001f &&
                    (Mathf.Abs(value.r - 1f) > 0.0001f ||
                     Mathf.Abs(value.g - 1f) > 0.0001f ||
                     Mathf.Abs(value.b - 1f) > 0.0001f));
                Require(colored > 0,
                    $"{gender} {combination} produced no sampled vertex-color transition vertices.");
                float maximumWeight = colors.Max(value => value.a);
                report.Add($"Build {gender}/{combination}: coloredVertices={colored}; " +
                           $"maximumWeight={maximumWeight:F4}; seamShaderSlots=" +
                           $"{string.Join(",", expectedShaderSlots)}; {buildReport}");
            }
            finally
            {
                DDDDDSevenPartAssembler.DestroyGeneratedCharacter(built);
            }
        }

        static IEnumerable<string> EnumerateCombinations()
        {
            for (int head = 1; head <= 2; head++)
            for (int top = 1; top <= 2; top++)
            for (int gloves = 1; gloves <= 2; gloves++)
            for (int pants = 1; pants <= 2; pants++)
            for (int shoes = 1; shoes <= 2; shoes++)
                yield return $"{head}{top}{gloves}{pants}{shoes}";
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
