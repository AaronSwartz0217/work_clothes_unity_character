#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    [InitializeOnLoad]
    public static class WardrobeAutomatedTest
    {
        const string Marker="Assets/h换装系统/test/run_test.txt";
        const string SubjectPath="Assets/h换装系统/Models/换模测试_角色1.prefab";
        const string SourcePath="Assets/h换装系统/Models/换模测试_角色2.prefab";
        static WardrobeAutomatedTest(){EditorApplication.delayCall+=TryRun;}

        [MenuItem("Tools/Wasteland Wardrobe/运行两种模式自动测试")]
        public static void RequestRun(){Directory.CreateDirectory(Path.GetDirectoryName(Marker));File.WriteAllText(Marker,"run");AssetDatabase.Refresh();TryRun();}
        public static void RunBatch(){Run();EditorApplication.Exit(0);}
        public static void DiagnoseLegacyPrefabBatch()
        {
            const string legacy="Assets/h换装系统/test/RebuildBindPoses/角色1主体_角色2上身_RebuildBindPoses.prefab";
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(legacy);
            var subject=AssetDatabase.LoadAssetAtPath<GameObject>(SubjectPath);
            var source=AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath);
            if(prefab==null||subject==null||source==null)throw new InvalidOperationException("无法加载旧 Prefab 或源角色。");
            var generated=prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r=>r.name.StartsWith("2中"));
            var sourceUpper=source.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r=>r.name.EndsWith("中"));
            var subjectUpper=subject.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r=>r.name.EndsWith("中"));
            string Describe(SkinnedMeshRenderer r)=>r==null?"缺失":$"{r.name}: mesh={r.sharedMesh?.name}, vertices={r.sharedMesh?.vertexCount}, bounds={r.sharedMesh?.bounds.size}, materials=[{string.Join(",",r.sharedMaterials.Select(m=>m?m.name:"空"))}], bones={r.bones.Length}";
            var animator=prefab.GetComponentInChildren<Animator>(true);
            string text=$"旧Prefab: {Describe(generated)}\r\n角色2源上身: {Describe(sourceUpper)}\r\n角色1原上身: {Describe(subjectUpper)}\r\nAvatar={(animator&&animator.avatar?animator.avatar.name:"空")}, Human={(animator&&animator.avatar&&animator.avatar.isHuman)}";
            Directory.CreateDirectory("Assets/h换装系统/test/Reports");File.WriteAllText("Assets/h换装系统/test/Reports/旧Prefab诊断.txt",text);Debug.Log(text);AssetDatabase.Refresh();EditorApplication.Exit(0);
        }

        static void TryRun()
        {
            if(!File.Exists(Marker)||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
            File.Delete(Marker);
            try{Run();}catch(Exception e){Debug.LogException(e);File.WriteAllText("Assets/h换装系统/test/Reports/FATAL.txt",e.ToString());}
            AssetDatabase.Refresh();
        }

        static void Run()
        {
            const string root="Assets/h换装系统/test";
            EnsureFolder(root);EnsureFolder(root+"/DirectBoneRedirect");EnsureFolder(root+"/Reports");
            var subject=AssetDatabase.LoadAssetAtPath<GameObject>(SubjectPath);var source=AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath);
            if(subject==null||source==null)throw new InvalidOperationException("找不到角色1/角色2 Prefab。");
            var all=ChimeraBuildEngine.CollectParts(subject).Concat(ChimeraBuildEngine.CollectParts(source)).ToList();
            var selections=new[]{Pick(all,subject,CharacterPart.Head),Pick(all,source,CharacterPart.UpperBody),Pick(all,subject,CharacterPart.LowerBody)};
            var reports=new List<ModeReport>();
            var wardrobeReport=TestRegularWardrobe(subject,source,root+"/Reports");
            foreach(ChimeraRetargetMode mode in new[]{ChimeraRetargetMode.DirectBoneRedirect})
            {
                string folder=root+"/"+mode;string name="角色1主体_角色2上身_"+mode;
                GameObject preview=ChimeraBuildEngine.BuildComposite(subject,selections,mode,out string build);
                try
                {
                    var animator=preview.GetComponentInChildren<Animator>(true);
                    if(animator==null)animator=preview.AddComponent<Animator>();animator.avatar=ChimeraBuildEngine.FindHumanAvatar(subject);
                    string prefab=ChimeraBuildEngine.SaveAssets(preview,folder,name);
                    reports.Add(Analyze(prefab,mode,build));
                }
                finally{UnityEngine.Object.DestroyImmediate(preview);}
            }
            var wrapper=new TestReport{generatedAt=DateTime.Now.ToString("s"),subject=SubjectPath,source=SourcePath,regularWardrobe=wardrobeReport,modes=reports.ToArray()};
            File.WriteAllText(root+"/Reports/换装自动测试报告.json",JsonUtility.ToJson(wrapper,true));
            File.WriteAllText(root+"/Reports/结论.txt",BuildConclusion(wrapper));
            AssetDatabase.Refresh();Debug.Log("换装自动测试完成："+root+"/Reports/结论.txt");
        }

        static RegularWardrobeReport TestRegularWardrobe(GameObject subject,GameObject source,string reportFolder)
        {
            var instance=UnityEngine.Object.Instantiate(subject);
            WardrobeItem item=null;
            try
            {
                Transform hips=instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>WardrobeController.NormalizeBoneName(t.name)=="hips");
                var controller=instance.GetComponent<WardrobeController>()??instance.AddComponent<WardrobeController>();
                var animator=instance.GetComponentInChildren<Animator>(true)??instance.AddComponent<Animator>();animator.avatar=ChimeraBuildEngine.FindHumanAvatar(subject);
                controller.Configure(hips);
                var upper=ChimeraBuildEngine.CollectParts(source).First(x=>x.part==CharacterPart.UpperBody);
                item=ScriptableObject.CreateInstance<WardrobeItem>();item.itemId="auto_test_upper";item.slot=WardrobeSlot.Top;item.prefab=source;item.rendererPath=upper.rendererPath;
                int before=instance.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length;
                bool equipped=controller.Equip(item);
                var equipment=instance.transform.Find("Equipment");
                var renderers=equipment!=null?equipment.GetComponentsInChildren<SkinnedMeshRenderer>(true):Array.Empty<SkinnedMeshRenderer>();
                int nullBones=renderers.Sum(r=>r.bones.Count(b=>b==null));
                var hierarchy=new HashSet<Transform>(instance.GetComponentsInChildren<Transform>(true));
                int externalBones=renderers.Sum(r=>r.bones.Count(b=>b!=null&&!hierarchy.Contains(b)));
                int materialSlots=renderers.Sum(r=>r.sharedMaterials.Count(m=>m!=null));
                bool visibleBounds=renderers.Any(r=>r.sharedMesh!=null&&r.sharedMesh.bounds.size.sqrMagnitude>.000001f);
                int animationSamples=0,invalidAnimatedFrames=0;float animationMinRatio=float.MaxValue,animationMaxRatio=0;
                var clip=FindRunClip();float restSize=renderers.Length>0?BakeBounds(renderers).size.magnitude:0;
                if(clip!=null&&restSize>.0001f)
                {
                    foreach(float normalizedTime in Enumerable.Range(0,21).Select(i=>i/20f))
                    {
                        clip.SampleAnimation(instance,clip.length*normalizedTime);
                        float ratio=BakeBounds(renderers).size.magnitude/restSize;
                        animationSamples++;animationMinRatio=Mathf.Min(animationMinRatio,ratio);animationMaxRatio=Mathf.Max(animationMaxRatio,ratio);
                        if(!IsFinite(ratio)||ratio<.65f||ratio>1.35f||renderers.Any(r=>r.bones.Any(b=>b==null||!IsFinite(b.position))))invalidAnimatedFrames++;
                    }
                }
                return new RegularWardrobeReport{equipped=equipped,subjectRendererCountBefore=before,equipmentRendererCount=renderers.Length,nullBones=nullBones,materialSlots=materialSlots,visibleBounds=visibleBounds,
                    externalBones=externalBones,animationSamples=animationSamples,invalidAnimatedFrames=invalidAnimatedFrames,
                    animationMinRatio=animationMinRatio==float.MaxValue?0:animationMinRatio,animationMaxRatio=animationMaxRatio,
                    usable=equipped&&renderers.Length==1&&nullBones==0&&externalBones==0&&materialSlots>0&&visibleBounds&&animationSamples==21&&invalidAnimatedFrames==0};
            }
            finally{if(item!=null)UnityEngine.Object.DestroyImmediate(item);UnityEngine.Object.DestroyImmediate(instance);}
        }

        static ChimeraPartSelection Pick(List<ChimeraPartSelection> list,GameObject prefab,CharacterPart part)
            =>list.FirstOrDefault(x=>x.prefab==prefab&&x.part==part)??throw new InvalidOperationException($"{prefab.name} 缺少 {part}");

        static ModeReport Analyze(string path,ChimeraRetargetMode mode,string build)
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);var instance=PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            try
            {
                var renderers=instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);var allTransforms=new HashSet<Transform>(instance.GetComponentsInChildren<Transform>(true));
                int external=0,nullBones=0,bindMismatch=0;foreach(var r in renderers){foreach(var b in r.bones){if(b==null)nullBones++;else if(!allTransforms.Contains(b))external++;}if(r.sharedMesh==null||r.sharedMesh.bindposes.Length!=r.bones.Length)bindMismatch++;}
                Bounds rest=BakeBounds(renderers);
                var saved=new Dictionary<Transform,Quaternion>();
                foreach(var t in instance.GetComponentsInChildren<Transform>(true))
                {
                    string n=WardrobeController.NormalizeBoneName(t.name);
                    float angle=n.Contains("leftarm")?80:n.Contains("rightarm")?-75:n.Contains("leftforearm")?95:n.Contains("rightforearm")?-90:n.Contains("leftupleg")?55:n.Contains("rightupleg")?-50:n.Contains("leftleg")?85:n.Contains("rightleg")?75:0;
                    if(angle!=0){saved[t]=t.localRotation;t.localRotation*=Quaternion.Euler(angle,angle*.25f,0);}
                }
                Bounds posed=BakeBounds(renderers);foreach(var p in saved)p.Key.localRotation=p.Value;
                float restDiag=rest.size.magnitude,posedDiag=posed.size.magnitude,ratio=restDiag>.0001f?posedDiag/restDiag:0;
                bool collapsed=ratio<.45f||ratio>2.5f||float.IsNaN(ratio);
                var animator=instance.GetComponentInChildren<Animator>(true);
                bool animationSampled=false;float animationRatio=0,animationMinRatio=float.MaxValue,animationMaxRatio=0;
                int animationSamples=0,invalidAnimatedFrames=0,mappedHumanoidBones=0;
                if(animator!=null&&animator.avatar!=null&&animator.avatar.isHuman)
                {
                    foreach(HumanBodyBones bone in Enum.GetValues(typeof(HumanBodyBones)))
                        if(bone!=HumanBodyBones.LastBone&&animator.GetBoneTransform(bone)!=null)mappedHumanoidBones++;
                }
                var clip=FindRunClip();
                if(clip!=null)
                {
                    foreach(float normalizedTime in Enumerable.Range(0,21).Select(i=>i/20f))
                    {
                        clip.SampleAnimation(instance,clip.length*normalizedTime);Bounds animated=BakeBounds(renderers);
                        float sampleRatio=restDiag>.0001f?animated.size.magnitude/restDiag:0;
                        animationSamples++;animationMinRatio=Mathf.Min(animationMinRatio,sampleRatio);animationMaxRatio=Mathf.Max(animationMaxRatio,sampleRatio);
                        bool invalid=!IsFinite(sampleRatio)||sampleRatio<.65f||sampleRatio>1.35f;
                        if(renderers.Any(r=>r.bones.Any(b=>b==null||!IsFinite(b.position))))invalid=true;
                        if(invalid)invalidAnimatedFrames++;
                    }
                    animationRatio=(animationMinRatio+animationMaxRatio)*.5f;animationSampled=true;
                    if(invalidAnimatedFrames>0)collapsed=true;
                }
                return new ModeReport{mode=mode.ToString(),prefabPath=path,buildReport=build,rendererCount=renderers.Length,externalBoneReferences=external,nullBones=nullBones,bindPoseMismatches=bindMismatch,
                    hasAnimator=animator!=null,hasAvatar=animator!=null&&animator.avatar!=null,isHumanAvatar=animator!=null&&animator.avatar!=null&&animator.avatar.isHuman,
                    restBoundsSize=rest.size,posedBoundsSize=posed.size,posedToRestDiagonal=ratio,animationSampled=animationSampled,animationToRestDiagonal=animationRatio,
                    animationMinRatio=animationMinRatio==float.MaxValue?0:animationMinRatio,animationMaxRatio=animationMaxRatio,animationSamples=animationSamples,
                    invalidAnimatedFrames=invalidAnimatedFrames,mappedHumanoidBones=mappedHumanoidBones,collapsed=collapsed,
                    usable=external==0&&nullBones==0&&bindMismatch==0&&!collapsed&&mappedHumanoidBones>=15};
            }
            finally{UnityEngine.Object.DestroyImmediate(instance);}
        }

        static Bounds BakeBounds(SkinnedMeshRenderer[] renderers)
        {
            bool init=false;Bounds result=new Bounds();
            foreach(var r in renderers){var mesh=new Mesh();r.BakeMesh(mesh,true);var b=TransformBounds(r.transform.localToWorldMatrix,mesh.bounds);UnityEngine.Object.DestroyImmediate(mesh);if(!init){result=b;init=true;}else result.Encapsulate(b);}
            return result;
        }
        static Bounds TransformBounds(Matrix4x4 m,Bounds b){Vector3 c=m.MultiplyPoint3x4(b.center),e=b.extents;Vector3 ax=m.MultiplyVector(new Vector3(e.x,0,0)),ay=m.MultiplyVector(new Vector3(0,e.y,0)),az=m.MultiplyVector(new Vector3(0,0,e.z));e=new Vector3(Mathf.Abs(ax.x)+Mathf.Abs(ay.x)+Mathf.Abs(az.x),Mathf.Abs(ax.y)+Mathf.Abs(ay.y)+Mathf.Abs(az.y),Mathf.Abs(ax.z)+Mathf.Abs(ay.z)+Mathf.Abs(az.z));return new Bounds(c,e*2);}
        static bool IsFinite(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
        static bool IsFinite(Vector3 value)=>IsFinite(value.x)&&IsFinite(value.y)&&IsFinite(value.z);
        static AnimationClip FindRunClip(){foreach(var a in AssetDatabase.LoadAllAssetsAtPath("Assets/h换装系统/Generated/Run Forward.fbx"))if(a is AnimationClip c&&!c.name.StartsWith("__preview__"))return c;return null;}
        static string BuildConclusion(TestReport r){var w=r.regularWardrobe;var lines=new List<string>{"换装系统自动测试",$"主体：{r.subject}",$"来源：{r.source}","",$"[普通换装] {(w.usable?"可用":"不可用/需修复")}",$"Equip={w.equipped}, 装备Renderer={w.equipmentRendererCount}, 空骨骼={w.nullBones}, 外部骨骼={w.externalBones}, 材质={w.materialSlots}, Bounds有效={w.visibleBounds}",$"换装后动画21帧：尺寸比={w.animationMinRatio:F4}~{w.animationMaxRatio:F4}, 异常帧={w.invalidAnimatedFrames}","","[三段嵌合] 角色1头 + 角色2上身 + 角色1下身",""};foreach(var m in r.modes){lines.Add($"[{m.mode}] {(m.usable?"可用":"不可用/需修复")}");lines.Add($"Prefab: {m.prefabPath}");lines.Add($"Renderer={m.rendererCount}, 外部骨骼={m.externalBoneReferences}, 空骨骼={m.nullBones}, BindPose错误={m.bindPoseMismatches}");lines.Add($"大幅度姿势尺寸={m.posedBoundsSize}, 比率={m.posedToRestDiagonal:F4}, 塌缩={m.collapsed}");lines.Add($"动画21帧采样={m.animationSampled}, 尺寸比范围={m.animationMinRatio:F4}~{m.animationMaxRatio:F4}, 异常帧={m.invalidAnimatedFrames}");lines.Add($"Animator={m.hasAnimator}, Avatar={m.hasAvatar}, Human={m.isHumanAvatar}, Humanoid骨骼={m.mappedHumanoidBones}");lines.Add("");}return string.Join("\r\n",lines);}
        static void EnsureFolder(string p){string[] a=p.Split('/');string c=a[0];for(int i=1;i<a.Length;i++){string n=c+"/"+a[i];if(!AssetDatabase.IsValidFolder(n))AssetDatabase.CreateFolder(c,a[i]);c=n;}}
    }
    [Serializable]public class TestReport{public string generatedAt,subject,source;public RegularWardrobeReport regularWardrobe;public ModeReport[] modes;}
    [Serializable]public class RegularWardrobeReport{public bool equipped,visibleBounds,usable;public int subjectRendererCountBefore,equipmentRendererCount,nullBones,externalBones,materialSlots,animationSamples,invalidAnimatedFrames;public float animationMinRatio,animationMaxRatio;}
    [Serializable]public class ModeReport{public string mode,prefabPath,buildReport;public int rendererCount,externalBoneReferences,nullBones,bindPoseMismatches,animationSamples,invalidAnimatedFrames,mappedHumanoidBones;public bool hasAnimator,hasAvatar,isHumanAvatar,animationSampled,collapsed,usable;public Vector3 restBoundsSize,posedBoundsSize;public float posedToRestDiagonal,animationToRestDiagonal,animationMinRatio,animationMaxRatio;}
}
#endif
