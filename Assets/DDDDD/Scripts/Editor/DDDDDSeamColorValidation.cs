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
            Require(male.Version == "2.4" && female.Version == "2.4",
                "Both gender tables must be v2.4.");

            int maleMatchedCombinations = 0;
            int femaleMatchedCombinations = 0;
            foreach (string combination in EnumerateCombinations())
            {
                DDDDDSeamColorRule[] maleRules = male.ResolveSeamColors(combination, false);
                DDDDDSeamColorRule[] femaleRules = female.ResolveSeamColors(combination, false);
                bool expectedMale = combination[1] == '1' && combination[2] == '2';
                Require(maleRules.Length == (expectedMale ? 2 : 0),
                    $"Male {combination} expected {(expectedMale ? 2 : 0)} color rules, got {maleRules.Length}.");
                Require(femaleRules.Length == 0,
                    $"Female {combination} must keep reserved color rules disabled.");
                if (maleRules.Length > 0) maleMatchedCombinations++;
                if (femaleRules.Length > 0) femaleMatchedCombinations++;
            }
            report.Add($"Male matching combinations: {maleMatchedCombinations}/32 (expected 8)");
            report.Add($"Female matching combinations: {femaleMatchedCombinations}/32 (expected 0, reserved only)");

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
            const string sampleCombination = "11211";
            DDDDDSevenPartParts parts = processor.Resolve(sampleCombination);
            parts.adjustmentRules = processor.ResolveAdjustmentRules(sampleCombination, false);
            parts.seamRules = processor.ResolveSeamRules(sampleCombination, false);
            parts.seamColorRules = processor.ResolveSeamColorRules(sampleCombination, false);
            GameObject built = DDDDDSevenPartAssembler.Build(processor.SubjectSkeletonPrefab,
                parts, processor.MaleAnimatorController, sampleCombination,
                out DDDDDSevenPartBuildReport buildReport);
            try
            {
                SkinnedMeshRenderer renderer = built.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .First(value => value.enabled && value.sharedMesh != null);
                MethodInfo applyMaterials = typeof(DDDDDSevenPartWardrobeProcessor).GetMethod(
                    "ApplySelectedMaterials", BindingFlags.Instance | BindingFlags.NonPublic);
                Require(applyMaterials != null, "ApplySelectedMaterials interface was not found.");
                applyMaterials.Invoke(processor,
                    new object[] { built, sampleCombination, parts.seamColorRules });
                Material[] appliedMaterials = renderer.sharedMaterials;
                Require(appliedMaterials.Length == 7,
                    "11211 must keep seven material/submesh slots.");
                Require(appliedMaterials[2] != null && appliedMaterials[2].shader == shader &&
                        appliedMaterials[3] != null && appliedMaterials[3].shader == shader,
                    "Only the two hand slots must receive the seam color shader.");
                Require(appliedMaterials.Where((value, index) => index != 2 && index != 3)
                    .All(value => value == null || value.shader != shader),
                    "Non-hand slots unexpectedly received the seam color shader.");
                Color[] colors = renderer.sharedMesh.colors;
                int colored = colors.Count(value => value.a > 0.0001f &&
                    (Mathf.Abs(value.r - 1f) > 0.0001f ||
                     Mathf.Abs(value.g - 1f) > 0.0001f ||
                     Mathf.Abs(value.b - 1f) > 0.0001f));
                Require(colored > 0, "11211 produced no sampled vertex-color transition vertices.");
                float maximumWeight = colors.Max(value => value.a);
                report.Add($"Build {sampleCombination}: coloredVertices={colored}; " +
                           $"maximumWeight={maximumWeight:F4}; seamShaderSlots=2,3 only; " +
                           $"{buildReport}");
            }
            finally
            {
                DDDDDSevenPartAssembler.DestroyGeneratedCharacter(built);
            }

            string absolute = Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                ReportPath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(absolute));
            File.WriteAllLines(absolute, report);
            AssetDatabase.ImportAsset(ReportPath, ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.SaveAssets();
            Debug.Log("DDDDD_SEAM_COLOR_VALIDATION_PASS\n" + string.Join("\n", report));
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
