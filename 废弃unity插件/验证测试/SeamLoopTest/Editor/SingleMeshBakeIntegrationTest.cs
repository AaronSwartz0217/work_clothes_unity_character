using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Wasteland.Wardrobe.Editor;

public static class SingleMeshBakeIntegrationTest
{
    const string ModelPath = "Assets/h换装系统/SeamLoopTest/RealFbx/GP_Waist72_RoundTrip.fbx";
    const string ReportPath = "Assets/h换装系统/SeamLoopTest/Reports/SingleMeshBakeReport.txt";

    public static void RunBatch()
    {
        AssetDatabase.ImportAsset(ModelPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        var root = UnityEngine.Object.Instantiate(prefab);
        try
        {
            var original = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).OrderByDescending(r => r.sharedMesh.vertexCount).First();
            var secondObject = new GameObject("SecondSkinnedPart"); secondObject.transform.SetParent(original.transform.parent, false);
            secondObject.transform.localPosition = original.transform.localPosition;
            secondObject.transform.localRotation = original.transform.localRotation;
            secondObject.transform.localScale = original.transform.localScale;
            var second = secondObject.AddComponent<SkinnedMeshRenderer>();
            second.sharedMesh = original.sharedMesh; second.sharedMaterials = original.sharedMaterials;
            second.bones = original.bones; second.rootBone = original.rootBone; second.localBounds = original.localBounds;

            int expectedVertices = original.sharedMesh.vertexCount * 2;
            int expectedSubMeshes = original.sharedMesh.subMeshCount * 2;
            var target = SingleSkinnedMeshBaker.Bake(root, out var report);
            var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (renderers.Length != 1 || renderers[0] != target) throw new Exception("Output is not exactly one SkinnedMeshRenderer.");
            if (target.sharedMesh.vertexCount != expectedVertices) throw new Exception("Vertex count changed unexpectedly.");
            if (target.sharedMesh.subMeshCount != expectedSubMeshes || target.sharedMaterials.Length != expectedSubMeshes)
                throw new Exception("SubMesh/material mapping was not preserved.");
            if (target.bones.Length != 65 || target.sharedMesh.bindposes.Length != 65) throw new Exception("Subject skeleton/bindposes invalid.");
            if (target.sharedMesh.boneWeights.Length != expectedVertices) throw new Exception("Bone weights missing.");
            var uv2 = new List<Vector2>(); target.sharedMesh.GetUVs(1, uv2);
            if (uv2.Count != expectedVertices) throw new Exception("UV2 seam payload lost.");

            Pose(root, "mixamorig:LeftArm", new Vector3(0, 0, 75));
            Pose(root, "mixamorig:RightUpLeg", new Vector3(65, 0, 0));
            Pose(root, "mixamorig:Spine1", new Vector3(20, 30, 0));
            var baked = new Mesh(); target.BakeMesh(baked);
            bool finite = baked.vertices.All(v => Finite(v.x) && Finite(v.y) && Finite(v.z));
            Vector3 size = baked.bounds.size;
            Vector3 worldSize = target.bounds.size;
            UnityEngine.Object.DestroyImmediate(baked);
            if (!finite || size.x < .05f || size.y < .05f || size.z < .02f) throw new Exception("Combined animation pose collapsed.");
            if (worldSize.x < .05f || worldSize.y < .05f || worldSize.z < .02f || worldSize.magnitude > 5f)
                throw new Exception("Combined renderer world bounds are invalid: " + worldSize);

            const string outputFolder = "Assets/h换装系统/test/SingleMeshBakeIntegration";
            if (AssetDatabase.IsValidFolder(outputFolder)) AssetDatabase.DeleteAsset(outputFolder);
            string prefabPath = ChimeraBuildEngine.SaveAssets(root, outputFolder, "CombinedCharacter_Test");
            var saved = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var savedRenderers = saved.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (savedRenderers.Length != 1 || !AssetDatabase.Contains(savedRenderers[0].sharedMesh))
                throw new Exception("Saved prefab did not persist one standalone combined Mesh asset.");
            string savedCheck = ChimeraBuildEngine.ValidateAndRepairSavedPrefab(prefabPath);

            var lines = new[]
            {
                "RESULT: PASS", report.ToString(), $"Output renderers: {renderers.Length}",
                $"Vertices: {target.sharedMesh.vertexCount}", $"SubMeshes/materials: {target.sharedMesh.subMeshCount}/{target.sharedMaterials.Length}",
                $"Bones/bindposes: {target.bones.Length}/{target.sharedMesh.bindposes.Length}",
                $"UV2: {uv2.Count}", $"Posed local bounds: ({size.x:F3},{size.y:F3},{size.z:F3})",
                $"Posed world bounds: ({worldSize.x:F3},{worldSize.y:F3},{worldSize.z:F3})", "Finite posed vertices: true",
                $"Saved prefab: {prefabPath}", savedCheck,
            };
            var absolute = Path.Combine(Directory.GetCurrentDirectory(), ReportPath);
            Directory.CreateDirectory(Path.GetDirectoryName(absolute)); File.WriteAllLines(absolute, lines);
            AssetDatabase.ImportAsset(ReportPath, ImportAssetOptions.ForceUpdate); Debug.Log(string.Join("\n", lines));
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    static void Pose(GameObject root, string name, Vector3 value)
    {
        var bone = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);
        if (bone == null) throw new Exception("Missing bone " + name); bone.localRotation *= Quaternion.Euler(value);
    }
    static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
