using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Wasteland.Wardrobe.Editor;

public static class SeamWelderIntegrationTest
{
    const string ModelPath = "Assets/h换装系统/SeamLoopTest/RealFbx/GP_Waist72_RoundTrip.fbx";
    const string ReportPath = "Assets/h换装系统/SeamLoopTest/Reports/SeamWelderIntegrationReport.txt";

    public static void RunBatch()
    {
        AssetDatabase.ImportAsset(ModelPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (prefab == null) throw new Exception("Missing real FBX fixture.");
        var lines = new List<string>();

        var valid = UnityEngine.Object.Instantiate(prefab);
        try
        {
            var report = SeamEdgeWelder.Weld(valid, new SeamWeldSettings { enabled = true, maximumSnapDistance = .03f });
            if (!report.success || report.weldedInterfaces != 1) throw new Exception("Valid waist weld was rejected: " + report);
            float restError = MeasureWaist(valid, false);
            Pose(valid, "mixamorig:LeftUpLeg", new Vector3(70, 0, 0));
            Pose(valid, "mixamorig:Spine1", new Vector3(25, 35, 0));
            float posedError = MeasureWaist(valid, true);
            if (restError > 0.00001f || posedError > 0.00005f)
                throw new Exception($"Weld opened: rest={restError}, posed={posedError}");
            lines.Add($"PASS valid weld: rest max={restError:F8}m, posed max={posedError:F8}m");
            lines.Add(report.ToString());
        }
        finally { UnityEngine.Object.DestroyImmediate(valid); }

        var invalid = UnityEngine.Object.Instantiate(prefab);
        try
        {
            var renderer = Largest(invalid);
            var clone = UnityEngine.Object.Instantiate(renderer.sharedMesh);
            var uv2 = new List<Vector2>(); clone.GetUVs(1, uv2);
            var vertices = clone.vertices;
            Vector3 localTenCentimetres = renderer.transform.InverseTransformVector(Vector3.right * .1f);
            for (int i = 0; i < vertices.Length; i++) if (Mathf.RoundToInt(uv2[i].x) == 4) vertices[i] += localTenCentimetres;
            clone.vertices = vertices; renderer.sharedMesh = clone;
            var report = SeamEdgeWelder.Weld(invalid, new SeamWeldSettings { enabled = true, maximumSnapDistance = .03f });
            if (report.success) throw new Exception("Invalid 10cm seam was incorrectly accepted.");
            lines.Add("PASS failure guard: 10cm mismatch rejected without snapping.");
            lines.Add(report.ToString());
        }
        finally { UnityEngine.Object.DestroyImmediate(invalid); }

        lines.Insert(0, "RESULT: PASS");
        var absolute = Path.Combine(Directory.GetCurrentDirectory(), ReportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(absolute));
        File.WriteAllLines(absolute, lines);
        AssetDatabase.ImportAsset(ReportPath, ImportAssetOptions.ForceUpdate);
        Debug.Log(string.Join("\n", lines));
    }

    static SkinnedMeshRenderer Largest(GameObject root) => root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
        .OrderByDescending(r => r.sharedMesh.vertexCount).First();

    static void Pose(GameObject root, string name, Vector3 rotation)
    {
        var bone = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);
        if (bone == null) throw new Exception("Missing pose bone " + name);
        bone.localRotation *= Quaternion.Euler(rotation);
    }

    static float MeasureWaist(GameObject root, bool bake)
    {
        var renderer = Largest(root);
        Mesh mesh;
        if (bake) { mesh = new Mesh(); renderer.BakeMesh(mesh); }
        else mesh = renderer.sharedMesh;
        try
        {
            var uv2 = new List<Vector2>(); renderer.sharedMesh.GetUVs(1, uv2);
            var vertices = mesh.vertices;
            float maximum = 0;
            for (int id = 1; id <= 72; id++)
            {
                var a = Indices(uv2, 3, id).Select(i => vertices[i]).Aggregate(Vector3.zero, (s, v) => s + v) / Indices(uv2, 3, id).Count;
                var b = Indices(uv2, 4, id).Select(i => vertices[i]).Aggregate(Vector3.zero, (s, v) => s + v) / Indices(uv2, 4, id).Count;
                maximum = Mathf.Max(maximum, Vector3.Distance(a, b));
            }
            return maximum;
        }
        finally { if (bake) UnityEngine.Object.DestroyImmediate(mesh); }
    }

    static List<int> Indices(List<Vector2> uv2, int role, int id)
    {
        var result = new List<int>();
        for (int i = 0; i < uv2.Count; i++)
            if (Mathf.RoundToInt(uv2[i].x) == role && Mathf.RoundToInt(uv2[i].y) == id) result.Add(i);
        if (result.Count == 0) throw new Exception($"Missing seam role={role} id={id}");
        return result;
    }
}
