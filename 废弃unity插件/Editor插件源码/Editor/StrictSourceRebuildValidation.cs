#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    public static class StrictSourceRebuildValidation
    {
        const string Root="Assets/h换装系统/StrictSourceRebuild";
        const string SubjectPath=Root+"/Models/人_合并后切分.fbx";
        const string SourcePath=Root+"/Models/久经沙场_合并后切分.fbx";
        const string RunPath="Assets/h换装系统/Generated/Run Forward.fbx";
        const string SubjectMaterialPath="Assets/h换装系统/Models/tripo_mat_f25f0e96-aa8f-4666-b2f9-a1839016050f.mat";
        const string SourceMaterialPath="Assets/h换装系统/Models/tripo_mat_897c01ae.mat";

        public static void RunBatch(){try{Run();EditorApplication.Exit(0);}catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}

        static void Run()
        {
            EnsureFolder(Root);ResetFolder(Root+"/Prefabs");ResetFolder(Root+"/Generated");ResetFolder(Root+"/Reports");
            foreach(string path in new[]{SubjectPath,SourcePath})ConfigureHumanoid(path);
            var subject=AssetDatabase.LoadAssetAtPath<GameObject>(SubjectPath);var source=AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath);
            var run=AssetDatabase.LoadAllAssetsAtPath(RunPath).OfType<AnimationClip>().FirstOrDefault(c=>!c.name.StartsWith("__preview__"));
            if(subject==null||source==null||run==null)throw new InvalidOperationException($"Subject={subject!=null}, Source={source!=null}, Run={run!=null}");
            var subjectAvatar=FindHumanAvatar(SubjectPath);var sourceAvatar=FindHumanAvatar(SourcePath);
            if(subjectAvatar==null||sourceAvatar==null)throw new InvalidOperationException($"SubjectAvatar={subjectAvatar!=null}, SourceAvatar={sourceAvatar!=null}");
            var subjectMaterial=AssetDatabase.LoadAssetAtPath<Material>(SubjectMaterialPath);var sourceMaterial=AssetDatabase.LoadAssetAtPath<Material>(SourceMaterialPath);
            if(subjectMaterial==null||sourceMaterial==null)throw new InvalidOperationException($"SubjectMaterial={subjectMaterial!=null}, SourceMaterial={sourceMaterial!=null}");

            string subjectPrefab=SaveModelPrefab(subject,subjectAvatar,subjectMaterial,Root+"/Prefabs/人_三段主体.prefab");
            string sourcePrefab=SaveModelPrefab(source,sourceAvatar,sourceMaterial,Root+"/Prefabs/久经沙场_三段来源.prefab");
            var subjectAsset=AssetDatabase.LoadAssetAtPath<GameObject>(subjectPrefab);var sourceAsset=AssetDatabase.LoadAssetAtPath<GameObject>(sourcePrefab);
            var subjectParts=ChimeraBuildEngine.CollectParts(subjectAsset);var sourceParts=ChimeraBuildEngine.CollectParts(sourceAsset);
            RequireParts(subjectParts,"人");RequireParts(sourceParts,"久经沙场");
            var selections=new[]{subjectParts.First(x=>x.part==CharacterPart.Head),sourceParts.First(x=>x.part==CharacterPart.UpperBody),subjectParts.First(x=>x.part==CharacterPart.LowerBody)};
            var composite=ChimeraBuildEngine.BuildComposite(subjectAsset,selections,ChimeraRetargetMode.DirectBoneRedirect,out string buildReport);
            Validation result;
            try
            {
                var animator=composite.GetComponentInChildren<Animator>(true)??composite.AddComponent<Animator>();animator.avatar=subjectAvatar;
                result=Analyze(composite,run,subjectAvatar);
                ChimeraBuildEngine.SaveAssets(composite,Root+"/Generated","人主体_换久经沙场上身");
            }
            finally{UnityEngine.Object.DestroyImmediate(composite);}

            var regular=TestRegular(subjectAsset,sourceAsset,run,subjectAvatar);
            string report=$"严格原文件重做 Unity 换装验证\r\n\r\n主体：{subjectPrefab}\r\n来源：{sourcePrefab}\r\n\r\n[三段嵌合] {(result.usable?"可用":"不可用")}\r\n{result}\r\n\r\n[普通换上身] {(regular.usable?"可用":"不可用")}\r\n{regular}\r\n\r\n构建详情：\r\n{buildReport}";
            File.WriteAllText(Root+"/Reports/Unity换装验证.txt",report);AssetDatabase.Refresh();Debug.Log(report);
        }

        static void ConfigureHumanoid(string path)
        {
            var importer=AssetImporter.GetAtPath(path) as ModelImporter;if(importer==null)throw new InvalidOperationException("无法读取 "+path);
            importer.animationType=ModelImporterAnimationType.Human;importer.avatarSetup=ModelImporterAvatarSetup.CreateFromThisModel;importer.optimizeGameObjects=false;importer.importAnimation=false;importer.SaveAndReimport();
        }
        static Avatar FindHumanAvatar(string path)=>AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault(a=>a.isHuman);
        static string SaveModelPrefab(GameObject model,Avatar avatar,Material material,string path)
        {
            var instance=PrefabUtility.InstantiatePrefab(model) as GameObject;try{var animator=instance.GetComponentInChildren<Animator>(true)??instance.AddComponent<Animator>();animator.avatar=avatar;foreach(var renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true)){int count=Mathf.Max(1,renderer.sharedMaterials.Length);renderer.sharedMaterials=Enumerable.Repeat(material,count).ToArray();}PrefabUtility.SaveAsPrefabAsset(instance,path);return path;}finally{UnityEngine.Object.DestroyImmediate(instance);}
        }
        static void RequireParts(List<ChimeraPartSelection> parts,string name){foreach(var part in new[]{CharacterPart.Head,CharacterPart.UpperBody,CharacterPart.LowerBody})if(!parts.Any(x=>x.part==part))throw new InvalidOperationException($"{name} 缺少 {part}，请检查上/中/下后缀。");}

        static Validation TestRegular(GameObject subject,GameObject source,AnimationClip clip,Avatar avatar)
        {
            var instance=UnityEngine.Object.Instantiate(subject);WardrobeItem item=null;try
            {
                var controller=instance.GetComponent<WardrobeController>()??instance.AddComponent<WardrobeController>();var hips=instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>WardrobeController.NormalizeBoneName(t.name)=="hips");controller.Configure(hips);
                var animator=instance.GetComponentInChildren<Animator>(true)??instance.AddComponent<Animator>();animator.avatar=avatar;
                var upper=ChimeraBuildEngine.CollectParts(source).First(x=>x.part==CharacterPart.UpperBody);item=ScriptableObject.CreateInstance<WardrobeItem>();item.itemId="strict_source_upper_test";item.slot=WardrobeSlot.Top;item.prefab=source;item.rendererPath=upper.rendererPath;
                bool equipped=controller.Equip(item);var equipment=instance.transform.Find("Equipment");var renderers=equipment?equipment.GetComponentsInChildren<SkinnedMeshRenderer>(true):Array.Empty<SkinnedMeshRenderer>();
                var validation=AnalyzeRenderers(instance,renderers,clip,avatar);validation.usable&=equipped&&renderers.Length==1;return validation;
            }
            finally{if(item)UnityEngine.Object.DestroyImmediate(item);UnityEngine.Object.DestroyImmediate(instance);}
        }
        static Validation Analyze(GameObject root,AnimationClip clip,Avatar avatar)=>AnalyzeRenderers(root,root.GetComponentsInChildren<SkinnedMeshRenderer>(true),clip,avatar);
        static Validation AnalyzeRenderers(GameObject root,SkinnedMeshRenderer[] renderers,AnimationClip clip,Avatar avatar)
        {
            var hierarchy=new HashSet<Transform>(root.GetComponentsInChildren<Transform>(true));int nullBones=renderers.Sum(r=>r.bones.Count(b=>b==null));int external=renderers.Sum(r=>r.bones.Count(b=>b!=null&&!hierarchy.Contains(b)));int bind=renderers.Count(r=>!r.sharedMesh||r.sharedMesh.bindposes.Length!=r.bones.Length);int materials=renderers.Sum(r=>r.sharedMaterials.Count(m=>m!=null));
            var animator=root.GetComponentInChildren<Animator>(true);int human=0;if(animator&&avatar&&avatar.isHuman)foreach(HumanBodyBones bone in Enum.GetValues(typeof(HumanBodyBones)))if(bone!=HumanBodyBones.LastBone&&animator.GetBoneTransform(bone))human++;
            float rest=Mathf.Max(.0001f,Bake(renderers).size.magnitude),min=float.MaxValue,max=0;int invalid=0;foreach(float t in Enumerable.Range(0,21).Select(i=>i/20f)){clip.SampleAnimation(root,clip.length*t);float ratio=Bake(renderers).size.magnitude/rest;min=Mathf.Min(min,ratio);max=Mathf.Max(max,ratio);if(float.IsNaN(ratio)||float.IsInfinity(ratio)||ratio<.65f||ratio>1.35f)invalid++;}
            return new Validation{rendererCount=renderers.Length,nullBones=nullBones,externalBones=external,bindErrors=bind,materialSlots=materials,humanBones=human,minRatio=min,maxRatio=max,invalidFrames=invalid,usable=renderers.Length>0&&nullBones==0&&external==0&&bind==0&&materials>=renderers.Length&&avatar&&avatar.isHuman&&human>=15&&invalid==0};
        }
        static Bounds Bake(IEnumerable<SkinnedMeshRenderer> renderers){bool init=false;Bounds result=new Bounds();foreach(var r in renderers){var mesh=new Mesh();r.BakeMesh(mesh,true);var b=TransformBounds(r.transform.localToWorldMatrix,mesh.bounds);UnityEngine.Object.DestroyImmediate(mesh);if(!init){result=b;init=true;}else result.Encapsulate(b);}return result;}
        static Bounds TransformBounds(Matrix4x4 m,Bounds b){Vector3 c=m.MultiplyPoint3x4(b.center),e=b.extents;Vector3 x=m.MultiplyVector(new Vector3(e.x,0,0)),y=m.MultiplyVector(new Vector3(0,e.y,0)),z=m.MultiplyVector(new Vector3(0,0,e.z));e=new Vector3(Mathf.Abs(x.x)+Mathf.Abs(y.x)+Mathf.Abs(z.x),Mathf.Abs(x.y)+Mathf.Abs(y.y)+Mathf.Abs(z.y),Mathf.Abs(x.z)+Mathf.Abs(y.z)+Mathf.Abs(z.z));return new Bounds(c,e*2);}
        static void EnsureFolder(string path){string[] p=path.Split('/');string current=p[0];for(int i=1;i<p.Length;i++){string next=current+"/"+p[i];if(!AssetDatabase.IsValidFolder(next))AssetDatabase.CreateFolder(current,p[i]);current=next;}}
        static void ResetFolder(string path){if(AssetDatabase.IsValidFolder(path))AssetDatabase.DeleteAsset(path);EnsureFolder(path);}
        sealed class Validation{public int rendererCount,nullBones,externalBones,bindErrors,materialSlots,humanBones,invalidFrames;public float minRatio,maxRatio;public bool usable;public override string ToString()=>$"Renderer={rendererCount}, 材质槽={materialSlots}, 空骨骼={nullBones}, 外部骨骼={externalBones}, BindPose错误={bindErrors}, Humanoid骨骼={humanBones}, 动画比率={minRatio:F4}~{maxRatio:F4}, 异常21帧={invalidFrames}";}
    }
}
#endif
