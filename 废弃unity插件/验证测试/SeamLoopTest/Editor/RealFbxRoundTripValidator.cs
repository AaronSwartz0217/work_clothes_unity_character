using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class RealFbxRoundTripValidator
{
    private const string ModelPath = "Assets/h换装系统/SeamLoopTest/RealFbx/GP_Waist72_RoundTrip.fbx";
    private const string ReportPath = "Assets/h换装系统/SeamLoopTest/Reports/RealFbxRoundTripReport.txt";

    public static void RunBatch()
    {
        AssetDatabase.ImportAsset(ModelPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (root == null) Fail("FBX root could not be imported.");

        var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        if (renderers.Length == 0) Fail("No SkinnedMeshRenderer found.");
        var renderer = renderers.OrderByDescending(r => r.sharedMesh.vertexCount).First();
        var mesh = renderer.sharedMesh;
        var uv2 = new List<Vector2>();
        mesh.GetUVs(1, uv2);

        var role3 = Decode(uv2, 3);
        var role4 = Decode(uv2, 4);
        var bones = renderer.bones.Where(b => b != null).Select(b => b.name).Distinct().ToArray();
        var weights = mesh.boneWeights;
        var invalidWeights = weights.Count(w =>
            !Finite(w.weight0) || !Finite(w.weight1) || !Finite(w.weight2) || !Finite(w.weight3) ||
            Math.Abs((w.weight0 + w.weight1 + w.weight2 + w.weight3) - 1f) > 0.002f);
        var invalidBoneIndices = weights.Count(w =>
            w.boneIndex0 >= mesh.bindposes.Length || w.boneIndex1 >= mesh.bindposes.Length ||
            w.boneIndex2 >= mesh.bindposes.Length || w.boneIndex3 >= mesh.bindposes.Length);
        var poseResult = RunPoseStress(root);

        var pass = uv2.Count == mesh.vertexCount &&
                   role3.SetEquals(Enumerable.Range(1, 72)) &&
                   role4.SetEquals(Enumerable.Range(1, 72)) &&
                   bones.Length == 65 && mesh.bindposes.Length == 65 &&
                   invalidWeights == 0 && invalidBoneIndices == 0 && poseResult.pass;

        var lines = new[]
        {
            $"RESULT: {(pass ? "PASS" : "FAIL")}",
            $"Model: {ModelPath}",
            $"Renderer: {renderer.name}",
            $"Vertices: {mesh.vertexCount}",
            $"SubMeshes: {mesh.subMeshCount}",
            $"MaterialSlots: {renderer.sharedMaterials.Length}",
            $"UV2 count: {uv2.Count}",
            $"Role 3 unique IDs: {role3.Count}/72; missing: {Missing(role3)}",
            $"Role 4 unique IDs: {role4.Count}/72; missing: {Missing(role4)}",
            $"Renderer bones: {bones.Length}/65",
            $"Bindposes: {mesh.bindposes.Length}/65",
            $"Invalid normalized weights: {invalidWeights}",
            $"Invalid bone indices: {invalidBoneIndices}",
            $"Pose stress: {(poseResult.pass ? "PASS" : "FAIL")}; {poseResult.detail}",
            "Policy: UV2 stores seam role in X and stable 1-based ring order in Y.",
            "Policy: visual weld preserves UV-split vertices; runtime uses multiple SMRs on one skeleton.",
        };
        var absolute = Path.Combine(Directory.GetCurrentDirectory(), ReportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(absolute));
        File.WriteAllLines(absolute, lines);
        AssetDatabase.ImportAsset(ReportPath, ImportAssetOptions.ForceUpdate);
        Debug.Log(string.Join("\n", lines));
        if (!pass) throw new Exception("Real FBX round-trip validation failed. See report.");
    }

    private static HashSet<int> Decode(List<Vector2> uv2, int role)
    {
        return new HashSet<int>(uv2.Where(v => Mathf.Abs(v.x - role) < 0.01f && v.y > 0.5f)
            .Select(v => Mathf.RoundToInt(v.y)));
    }

    private static string Missing(HashSet<int> values)
    {
        var missing = Enumerable.Range(1, 72).Where(v => !values.Contains(v)).ToArray();
        return missing.Length == 0 ? "none" : string.Join(",", missing);
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static (bool pass, string detail) RunPoseStress(GameObject prefab)
    {
        var instance = UnityEngine.Object.Instantiate(prefab);
        instance.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            var renderer = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .OrderByDescending(r => r.sharedMesh.vertexCount).First();
            var rotations = renderer.bones.Where(b => b != null)
                .ToDictionary(b => b, b => b.localRotation);
            var poses = new[]
            {
                new Dictionary<string, Vector3> { ["mixamorig:LeftArm"] = new Vector3(0, 0, 70), ["mixamorig:RightArm"] = new Vector3(0, 0, -70) },
                new Dictionary<string, Vector3> { ["mixamorig:LeftUpLeg"] = new Vector3(65, 0, 0), ["mixamorig:RightLeg"] = new Vector3(-75, 0, 0) },
                new Dictionary<string, Vector3> { ["mixamorig:Spine1"] = new Vector3(25, 30, 0), ["mixamorig:LeftForeArm"] = new Vector3(0, -80, 0) },
            };
            var details = new List<string>();
            for (var poseIndex = 0; poseIndex < poses.Length; poseIndex++)
            {
                foreach (var pair in rotations) pair.Key.localRotation = pair.Value;
                foreach (var edit in poses[poseIndex])
                {
                    var bone = renderer.bones.FirstOrDefault(b => b != null && b.name == edit.Key);
                    if (bone == null) return (false, $"missing pose bone {edit.Key}");
                    bone.localRotation *= Quaternion.Euler(edit.Value);
                }
                var baked = new Mesh();
                renderer.BakeMesh(baked);
                var vertices = baked.vertices;
                var finite = vertices.All(v => Finite(v.x) && Finite(v.y) && Finite(v.z));
                var size = baked.bounds.size;
                var nonCollapsed = size.x > 0.05f && size.y > 0.05f && size.z > 0.02f;
                details.Add($"pose{poseIndex + 1}=({size.x:F3},{size.y:F3},{size.z:F3})");
                UnityEngine.Object.DestroyImmediate(baked);
                if (!finite || !nonCollapsed) return (false, $"pose {poseIndex + 1} invalid/collapsed; {string.Join("; ", details)}");
            }
            return (true, string.Join("; ", details));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(instance);
        }
    }

    private static void Fail(string message) => throw new Exception(message);
}
