using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Wasteland.Wardrobe.Editor;

public static class RealThreePartSingleMeshTest
{
    const string SubjectPath = "Assets/h换装系统/StrictSourceRebuild/Prefabs/人_三段主体.prefab";
    const string SourcePath = "Assets/h换装系统/StrictSourceRebuild/Prefabs/久经沙场_三段来源.prefab";
    const string OutputFolder = "Assets/h换装系统/test/RealThreePartSingleMesh";
    const string ReportPath = "Assets/h换装系统/SeamLoopTest/Reports/RealThreePartSingleMeshReport.txt";

    public static void RunBatch()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        var subject = AssetDatabase.LoadAssetAtPath<GameObject>(SubjectPath);
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath);
        if (subject == null || source == null) throw new Exception("Real subject/source prefab missing.");

        var subjectParts = ChimeraBuildEngine.CollectParts(subject);
        var sourceParts = ChimeraBuildEngine.CollectParts(source);
        ChimeraPartSelection Pick(List<ChimeraPartSelection> list, CharacterPart part) =>
            list.FirstOrDefault(value => value.part == part) ?? throw new Exception("Missing real part " + part);
        var selections = new[]
        {
            Pick(subjectParts, CharacterPart.Head),
            Pick(sourceParts, CharacterPart.UpperBody),
            Pick(subjectParts, CharacterPart.LowerBody),
        };

        GameObject result = null;
        try
        {
            result = ChimeraBuildEngine.BuildComposite(subject, selections, ChimeraRetargetMode.DirectBoneRedirect,
                out string buildReport, new SeamWeldSettings { enabled = false }, combineToSingleMesh: true);
            var animator = result.GetComponentInChildren<Animator>(true) ?? result.AddComponent<Animator>();
            animator.avatar = ChimeraBuildEngine.FindHumanAvatar(subject);
            if (animator.avatar == null || !animator.avatar.isHuman) throw new Exception("Subject Humanoid Avatar was not retained.");
            var renderers = result.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (renderers.Length != 1) throw new Exception("Real output is not a single renderer: " + renderers.Length);
            var renderer = renderers[0];
            if (renderer.bones.Length != 65 || renderer.sharedMesh.bindposes.Length != 65) throw new Exception("Real skeleton/bindpose count mismatch.");
            if (renderer.sharedMesh.subMeshCount != 3 || renderer.sharedMaterials.Length != 3) throw new Exception("Three real material sections were not retained.");

            Pose(result, "mixamorig:LeftArm", new Vector3(0, 0, 75));
            Pose(result, "mixamorig:RightArm", new Vector3(0, 0, -75));
            Pose(result, "mixamorig:LeftUpLeg", new Vector3(65, 0, 0));
            Pose(result, "mixamorig:Spine1", new Vector3(20, 30, 0));
            var baked = new Mesh(); renderer.BakeMesh(baked);
            bool finite = baked.vertices.All(v => Finite(v.x) && Finite(v.y) && Finite(v.z));
            Vector3 worldSize = renderer.bounds.size; UnityEngine.Object.DestroyImmediate(baked);
            if (!finite || worldSize.magnitude < .1f || worldSize.magnitude > 5f) throw new Exception("Real animated output collapsed or scaled incorrectly: " + worldSize);

            if (AssetDatabase.IsValidFolder(OutputFolder)) AssetDatabase.DeleteAsset(OutputFolder);
            string prefabPath = ChimeraBuildEngine.SaveAssets(result, OutputFolder, "人主体_久经沙场上身_单一网格");
            var saved = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var savedRenderer = saved.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
            var savedAnimator = saved.GetComponentInChildren<Animator>(true);
            if (!AssetDatabase.Contains(savedRenderer.sharedMesh) || savedAnimator == null || savedAnimator.avatar == null || !savedAnimator.avatar.isHuman)
                throw new Exception("Saved real prefab lost Mesh asset or Humanoid Avatar.");
            string validation = ChimeraBuildEngine.ValidateAndRepairSavedPrefab(prefabPath);

            var lines = new[]
            {
                "RESULT: PASS_WITH_SEAM_LIMITATION",
                "Combination: 主体头部 + 久经沙场上身 + 主体下身",
                buildReport,
                $"Output renderer count: 1",
                $"Vertices: {savedRenderer.sharedMesh.vertexCount}",
                $"SubMeshes/materials: {savedRenderer.sharedMesh.subMeshCount}/{savedRenderer.sharedMaterials.Length}",
                $"Bones/bindposes: {savedRenderer.bones.Length}/{savedRenderer.sharedMesh.bindposes.Length}",
                $"Avatar: {savedAnimator.avatar.name}, humanoid={savedAnimator.avatar.isHuman}",
                $"Posed world bounds: ({worldSize.x:F3},{worldSize.y:F3},{worldSize.z:F3})",
                "Finite posed vertices: true",
                "Seam weld: NOT RUN — real legacy FBXs contain no UV2 seam IDs.",
                $"Saved prefab: {prefabPath}", validation,
            };
            string absolute = Path.Combine(Directory.GetCurrentDirectory(), ReportPath);
            Directory.CreateDirectory(Path.GetDirectoryName(absolute)); File.WriteAllLines(absolute, lines);
            AssetDatabase.ImportAsset(ReportPath, ImportAssetOptions.ForceUpdate); Debug.Log(string.Join("\n", lines));
        }
        finally { if (result != null) UnityEngine.Object.DestroyImmediate(result); }
    }

    static void Pose(GameObject root, string name, Vector3 value)
    {
        var bone = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);
        if (bone == null) throw new Exception("Missing bone " + name); bone.localRotation *= Quaternion.Euler(value);
    }
    static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
