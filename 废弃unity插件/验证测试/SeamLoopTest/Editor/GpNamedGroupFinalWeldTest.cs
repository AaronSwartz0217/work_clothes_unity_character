using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Wasteland.Wardrobe.Editor;

public static class GpNamedGroupFinalWeldTest
{
    const string Root="Assets/h换装系统/gp用来测试了/02_导出/人工四接口v08完整角色/";
    const string SubjectPath=Root+"人_Neck24_Waist72三段.fbx";
    const string SourcePath=Root+"久经沙场_Neck24_Waist72三段.fbx";
    const string Output="Assets/h换装系统/test/GpManualFullV08";
    const string ReportPath="Assets/h换装系统/SeamLoopTest/Reports/GpManualFullV08Report.txt";
    public static void RunBatch()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        ConfigureHumanoid(SubjectPath);ConfigureHumanoid(SourcePath);
        var subject=AssetDatabase.LoadAssetAtPath<GameObject>(SubjectPath);var source=AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath);
        if(subject==null||source==null)throw new Exception("Named-group FBX import failed.");
        var subjectParts=ChimeraBuildEngine.CollectParts(subject);var sourceParts=ChimeraBuildEngine.CollectParts(source);
        var selections=new[]{Pick(subjectParts,CharacterPart.Head),Pick(sourceParts,CharacterPart.UpperBody),Pick(subjectParts,CharacterPart.LowerBody)};
        GameObject result=null;
        try
        {
            var settings=new SeamWeldSettings{enabled=true,weldNeck=true,weldWaist=true,maximumSnapDistance=.05f,requireComplete24PointNeck=true,requireComplete72PointWaist=true};
            result=ChimeraBuildEngine.BuildComposite(subject,selections,ChimeraRetargetMode.DirectBoneRedirect,out string buildReport,settings,true);
            var animator=result.GetComponentInChildren<Animator>(true)??result.AddComponent<Animator>();animator.avatar=ChimeraBuildEngine.FindHumanAvatar(subject);
            var renderer=result.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
            float restNeck=Measure(renderer,false,1,2,24),restWaist=Measure(renderer,false,3,4,72);
            Pose(result,"mixamorig:Neck",new Vector3(18,35,12));Pose(result,"mixamorig:LeftUpLeg",new Vector3(70,0,0));Pose(result,"mixamorig:Spine1",new Vector3(25,35,0));Pose(result,"mixamorig:RightArm",new Vector3(0,0,-75));
            float posedNeck=Measure(renderer,true,1,2,24),posedWaist=Measure(renderer,true,3,4,72);
            if(restNeck>.00001f||restWaist>.00001f||posedNeck>.00005f||posedWaist>.00005f)throw new Exception($"Final seam opened: neck={restNeck}/{posedNeck}, waist={restWaist}/{posedWaist}");
            if(animator.avatar==null||!animator.avatar.isHuman||renderer.bones.Length!=65||renderer.sharedMesh.bindposes.Length!=65)throw new Exception("Final skeleton/avatar invalid.");
            if(AssetDatabase.IsValidFolder(Output))AssetDatabase.DeleteAsset(Output);
            string prefabPath=ChimeraBuildEngine.SaveAssets(result,Output,"人头_久经沙场上身_人下身_Neck24_Waist72完整单网格");
            var saved=AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);var savedRenderer=saved.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();var savedAnimator=saved.GetComponentInChildren<Animator>(true);
            if(savedAnimator==null||savedAnimator.avatar==null||!AssetDatabase.Contains(savedRenderer.sharedMesh))throw new Exception("Saved final prefab lost Avatar or Mesh.");
            string validation=ChimeraBuildEngine.ValidateAndRepairSavedPrefab(prefabPath);
            var manifests=AssetDatabase.FindAssets("t:SeamGroupManifestAsset",new[]{Root}).Select(AssetDatabase.GUIDToAssetPath).ToArray();
            if(manifests.Length!=6)throw new Exception("Expected six imported seam manifests, got "+manifests.Length);
            var lines=new[]{"RESULT: PASS","Combination: 人头 + 久经沙场上身 + 人下身","Interfaces: Neck24 + Waist72",buildReport,$"Renderer: 1",$"Vertices: {savedRenderer.sharedMesh.vertexCount}",$"SubMeshes/materials: {savedRenderer.sharedMesh.subMeshCount}/{savedRenderer.sharedMaterials.Length}",$"Bones/bindposes: {savedRenderer.bones.Length}/{savedRenderer.sharedMesh.bindposes.Length}",$"Rest neck max: {restNeck:F8}m",$"Posed neck max: {posedNeck:F8}m",$"Rest waist max: {restWaist:F8}m",$"Posed waist max: {posedWaist:F8}m",$"Imported seam manifests: {manifests.Length}","Manifest paths: "+string.Join(", ",manifests),$"Saved prefab: {prefabPath}",validation};
            string absolute=Path.Combine(Directory.GetCurrentDirectory(),ReportPath);Directory.CreateDirectory(Path.GetDirectoryName(absolute));File.WriteAllLines(absolute,lines);AssetDatabase.ImportAsset(ReportPath,ImportAssetOptions.ForceUpdate);Debug.Log(string.Join("\n",lines));
        }
        finally{if(result!=null)UnityEngine.Object.DestroyImmediate(result);}
    }
    static ChimeraPartSelection Pick(List<ChimeraPartSelection> list,CharacterPart part)=>list.FirstOrDefault(x=>x.part==part)??throw new Exception("Missing part "+part);
    static void ConfigureHumanoid(string path){var importer=AssetImporter.GetAtPath(path) as ModelImporter;if(importer==null)throw new Exception("Missing ModelImporter "+path);if(importer.animationType!=ModelImporterAnimationType.Human||importer.avatarSetup!=ModelImporterAvatarSetup.CreateFromThisModel){importer.animationType=ModelImporterAnimationType.Human;importer.avatarSetup=ModelImporterAvatarSetup.CreateFromThisModel;importer.SaveAndReimport();}}
    static void Pose(GameObject root,string name,Vector3 value){var bone=root.GetComponentsInChildren<Transform>(true).First(t=>t.name==name);bone.localRotation*=Quaternion.Euler(value);}
    static float Measure(SkinnedMeshRenderer renderer,bool bake,int anchorRole,int movingRole,int count)
    {
        Mesh mesh;if(bake){mesh=new Mesh();renderer.BakeMesh(mesh);}else mesh=renderer.sharedMesh;
        try{var uv2=new List<Vector2>();renderer.sharedMesh.GetUVs(1,uv2);var vertices=mesh.vertices;float max=0;for(int id=1;id<=count;id++){var a=Indices(uv2,anchorRole,id);var b=Indices(uv2,movingRole,id);Vector3 pa=a.Aggregate(Vector3.zero,(s,i)=>s+vertices[i])/a.Count;Vector3 pb=b.Aggregate(Vector3.zero,(s,i)=>s+vertices[i])/b.Count;max=Mathf.Max(max,Vector3.Distance(pa,pb));}return max;}
        finally{if(bake)UnityEngine.Object.DestroyImmediate(mesh);}
    }
    static List<int> Indices(List<Vector2> uv,int role,int id){var r=new List<int>();for(int i=0;i<uv.Count;i++)if(Mathf.RoundToInt(uv[i].x)==role&&Mathf.RoundToInt(uv[i].y)==id)r.Add(i);if(r.Count==0)throw new Exception($"Missing role {role} id {id}");return r;}
}
