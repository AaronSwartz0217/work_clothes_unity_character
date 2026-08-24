using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Wasteland.Wardrobe.Editor;

public static class RealThreePartInspection
{
    const string SubjectPath = "Assets/h换装系统/StrictSourceRebuild/Prefabs/人_三段主体.prefab";
    const string SourcePath = "Assets/h换装系统/StrictSourceRebuild/Prefabs/久经沙场_三段来源.prefab";
    const string ReportPath = "Assets/h换装系统/SeamLoopTest/Reports/RealThreePartInspection.txt";

    public static void RunBatch()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        var lines = new List<string>();
        foreach (string path in new[] { SubjectPath, SourcePath })
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) throw new Exception("Missing prefab: " + path);
            lines.Add("PREFAB: " + path);
            var avatar = ChimeraBuildEngine.FindHumanAvatar(prefab);
            lines.Add("Avatar: " + (avatar == null ? "none" : $"{avatar.name}, human={avatar.isHuman}"));
            foreach (var renderer in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = renderer.sharedMesh;
                var uv2 = new List<Vector2>(); mesh.GetUVs(1, uv2);
                var roles = Enumerable.Range(1, 4).Select(role =>
                    $"R{role}={uv2.Where(v => Mathf.RoundToInt(v.x) == role && v.y > .5f).Select(v => Mathf.RoundToInt(v.y)).Distinct().Count()}");
                lines.Add($"  {renderer.name}: part={ChimeraBuildEngine.Classify(renderer)}, v={mesh.vertexCount}, sub={mesh.subMeshCount}, mats={renderer.sharedMaterials.Length}, bones={renderer.bones.Length}, bind={mesh.bindposes.Length}, uv2={uv2.Count}, {string.Join(",", roles)}");
            }
        }
        var absolute = Path.Combine(Directory.GetCurrentDirectory(), ReportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(absolute)); File.WriteAllLines(absolute, lines);
        AssetDatabase.ImportAsset(ReportPath, ImportAssetOptions.ForceUpdate); Debug.Log(string.Join("\n", lines));
    }
}
