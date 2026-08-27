#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    public enum ChimeraRetargetMode
    {
        DirectBoneRedirect,
        RebuildBindPoses
    }

    public enum CharacterPart { Head, UpperBody, LowerBody, Unknown }

    [Serializable]
    public sealed class ChimeraPartSelection
    {
        public CharacterPart part;
        public GameObject prefab;
        public string rendererPath;
        public string displayName;
    }

    public static class ChimeraBuildEngine
    {
        public static Avatar FindHumanAvatar(GameObject prefab)
        {
            if(prefab==null)return null;
            var direct=prefab.GetComponentInChildren<Animator>(true)?.avatar;
            if(direct!=null&&direct.isHuman)return direct;
            string path=AssetDatabase.GetAssetPath(prefab);
            foreach(string dependency in AssetDatabase.GetDependencies(path,true))
                foreach(var asset in AssetDatabase.LoadAllAssetsAtPath(dependency))
                    if(asset is Avatar avatar&&avatar.isHuman)return avatar;
            // Model Prefab itself may contain the Avatar as a subasset without dependency traversal.
            foreach(var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if(asset is Avatar avatar&&avatar.isHuman)return avatar;
            return null;
        }
        public static GameObject BuildComposite(GameObject subjectPrefab, ChimeraPartSelection[] selections,
            ChimeraRetargetMode mode, out string report, SeamWeldSettings seamSettings=null, bool combineToSingleMesh=false)
        {
            if(subjectPrefab==null)throw new ArgumentNullException(nameof(subjectPrefab));
            var result=UnityEngine.Object.Instantiate(subjectPrefab);result.name=subjectPrefab.name+"_ChimeraPreview";
            var targetBones=BuildBoneMap(result.transform);
            var lines=new List<string>();
            foreach(var selection in selections)
            {
                if(selection==null||selection.prefab==null||string.IsNullOrEmpty(selection.rendererPath))continue;
                // Selecting a subject part means "keep original". Never rebind the subject to itself.
                if(selection.prefab==subjectPrefab){lines.Add($"{selection.part}：保留主体原部件 {selection.displayName}");continue;}
                SkinnedMeshRenderer reference=null;
                foreach(var old in result.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if(Classify(old)==selection.part){reference=old;break;}
                if(reference==null)throw new InvalidOperationException("主体缺少对应参照部件："+PartLabel(selection.part));

                var imported=UnityEngine.Object.Instantiate(selection.prefab);imported.hideFlags=HideFlags.HideAndDontSave;
                try
                {
                    var source=FindRenderer(imported.transform,selection.rendererPath);
                    if(source==null)throw new InvalidOperationException("找不到部件："+selection.displayName);
                    var root=result.transform.Find("ChimeraParts");
                    if(root==null){var g=new GameObject("ChimeraParts");g.transform.SetParent(result.transform,false);root=g.transform;}
                    CreateRetargetedRenderer(source,reference,root,targetBones,result.transform,imported.transform,mode);
                    UnityEngine.Object.DestroyImmediate(reference.gameObject);
                    lines.Add($"{selection.part}：{selection.displayName}");
                }
                finally{UnityEngine.Object.DestroyImmediate(imported);}
            }
            result.hideFlags=HideFlags.HideAndDontSave;
            seamSettings ??= new SeamWeldSettings{enabled=false};
            string legacyReport="";
            if(seamSettings.enabled&&seamSettings.autoGenerateLegacyIds)
            {
                if(!LegacySeamIdGenerator.TryGenerate(result,out legacyReport))
                {
                    UnityEngine.Object.DestroyImmediate(result);
                    throw new InvalidOperationException("旧素材接缝识别失败：\n"+legacyReport);
                }
                seamSettings.requireComplete72PointWaist=false;
                seamSettings.requireComplete24PointNeck=false;
                seamSettings.allowLegacyCyclicRealignment=true;
            }
            var seamReport=SeamEdgeWelder.Weld(result,seamSettings);
            report="已组合：\n"+string.Join("\n",lines)+(string.IsNullOrEmpty(legacyReport)?"":"\n旧素材迁移：\n"+legacyReport)+"\n"+seamReport;
            if(!seamReport.success)
            {
                UnityEngine.Object.DestroyImmediate(result);
                throw new InvalidOperationException(seamReport.ToString());
            }
            if(combineToSingleMesh)
            {
                SingleSkinnedMeshBaker.Bake(result,out var bakeReport);
                report+="\n"+bakeReport;
            }
            return result;
        }

        static void CreateRetargetedRenderer(SkinnedMeshRenderer source,SkinnedMeshRenderer reference,Transform parent,
            Dictionary<string,Transform> targetBones,Transform subjectRoot,Transform sourcePrefabRoot,ChimeraRetargetMode mode)
        {
            var mapped=new Transform[source.bones.Length];
            for(int i=0;i<mapped.Length;i++)
            {
                string key=WardrobeController.NormalizeBoneName(source.bones[i]?.name);
                if(!targetBones.TryGetValue(key,out mapped[i]))throw new InvalidOperationException("主体缺少骨骼："+source.bones[i]?.name);
            }
            var go=new GameObject(source.name+"_Retargeted");go.transform.SetParent(parent,false);
            // Preserve the source renderer transform relative to its prefab root. Copying the
            // reference renderer transform can apply an FBX origin offset twice (commonly ~0.5m).
            go.transform.position=subjectRoot.TransformPoint(sourcePrefabRoot.InverseTransformPoint(source.transform.position));
            go.transform.rotation=subjectRoot.rotation*(Quaternion.Inverse(sourcePrefabRoot.rotation)*source.transform.rotation);
            Vector3 desiredWorldScale=new Vector3(
                subjectRoot.lossyScale.x*source.transform.lossyScale.x/Mathf.Max(1e-8f,sourcePrefabRoot.lossyScale.x),
                subjectRoot.lossyScale.y*source.transform.lossyScale.y/Mathf.Max(1e-8f,sourcePrefabRoot.lossyScale.y),
                subjectRoot.lossyScale.z*source.transform.lossyScale.z/Mathf.Max(1e-8f,sourcePrefabRoot.lossyScale.z));
            go.transform.localScale=new Vector3(
                desiredWorldScale.x/Mathf.Max(1e-8f,parent.lossyScale.x),
                desiredWorldScale.y/Mathf.Max(1e-8f,parent.lossyScale.y),
                desiredWorldScale.z/Mathf.Max(1e-8f,parent.lossyScale.z));
            var target=go.AddComponent<SkinnedMeshRenderer>();target.sharedMaterials=source.sharedMaterials;
            target.bones=mapped;target.rootBone=FindHips(subjectRoot);target.localBounds=source.localBounds;target.updateWhenOffscreen=true;
            if(mode==ChimeraRetargetMode.DirectBoneRedirect)
            {
                target.sharedMesh=source.sharedMesh;
            }
            else
            {
                var mesh=BakeMeshSpace(source,go.transform);mesh.name=source.sharedMesh.name+"_Rebound";
                var referencePoses=BuildReferenceBindPoseMap(reference);
                var poses=new Matrix4x4[mapped.Length];
                for(int i=0;i<poses.Length;i++)
                    poses[i]=referencePoses.TryGetValue(mapped[i],out var pose)?pose:mapped[i].worldToLocalMatrix*go.transform.localToWorldMatrix;
                mesh.bindposes=poses;mesh.RecalculateBounds();target.sharedMesh=mesh;
            }
        }

        static Dictionary<Transform,Matrix4x4> BuildReferenceBindPoseMap(SkinnedMeshRenderer reference)
        {
            var result=new Dictionary<Transform,Matrix4x4>();
            if(reference.sharedMesh==null)return result;
            var poses=reference.sharedMesh.bindposes;
            int count=Mathf.Min(reference.bones.Length,poses.Length);
            for(int i=0;i<count;i++)if(reference.bones[i]!=null&&!result.ContainsKey(reference.bones[i]))result.Add(reference.bones[i],poses[i]);
            return result;
        }

        static Mesh BakeMeshSpace(SkinnedMeshRenderer source,Transform destination)
        {
            Mesh mesh=UnityEngine.Object.Instantiate(source.sharedMesh);
            Matrix4x4 matrix=destination.worldToLocalMatrix*source.transform.localToWorldMatrix;
            Matrix4x4 normalMatrix=matrix.inverse.transpose;
            Vector3[] vertices=mesh.vertices;
            for(int i=0;i<vertices.Length;i++)vertices[i]=matrix.MultiplyPoint3x4(vertices[i]);
            mesh.vertices=vertices;
            Vector3[] normals=mesh.normals;
            if(normals!=null&&normals.Length==vertices.Length)
            {
                for(int i=0;i<normals.Length;i++)normals[i]=normalMatrix.MultiplyVector(normals[i]).normalized;
                mesh.normals=normals;
            }
            Vector4[] tangents=mesh.tangents;
            if(tangents!=null&&tangents.Length==vertices.Length)
            {
                for(int i=0;i<tangents.Length;i++)
                {Vector3 t=normalMatrix.MultiplyVector(new Vector3(tangents[i].x,tangents[i].y,tangents[i].z)).normalized;tangents[i]=new Vector4(t.x,t.y,t.z,tangents[i].w);}
                mesh.tangents=tangents;
            }
            // BlendShape deltas live in the old mesh space. They cannot be edited in-place;
            // rebuild each frame after capturing it from the cloned mesh.
            int shapeCount=mesh.blendShapeCount;
            if(shapeCount>0)
            {
                var shapes=new List<(string name,float weight,Vector3[] dv,Vector3[] dn,Vector3[] dt)>();
                for(int s=0;s<shapeCount;s++)for(int f=0;f<mesh.GetBlendShapeFrameCount(s);f++)
                {
                    var dv=new Vector3[vertices.Length];var dn=new Vector3[vertices.Length];var dt=new Vector3[vertices.Length];
                    mesh.GetBlendShapeFrameVertices(s,f,dv,dn,dt);
                    for(int i=0;i<vertices.Length;i++){dv[i]=matrix.MultiplyVector(dv[i]);dn[i]=normalMatrix.MultiplyVector(dn[i]);dt[i]=normalMatrix.MultiplyVector(dt[i]);}
                    shapes.Add((mesh.GetBlendShapeName(s),mesh.GetBlendShapeFrameWeight(s,f),dv,dn,dt));
                }
                mesh.ClearBlendShapes();foreach(var s in shapes)mesh.AddBlendShapeFrame(s.name,s.weight,s.dv,s.dn,s.dt);
            }
            mesh.RecalculateBounds();return mesh;
        }

        public static List<ChimeraPartSelection> CollectParts(GameObject prefab)
        {
            var list=new List<ChimeraPartSelection>();if(prefab==null)return list;
            foreach(var r in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var part=Classify(r);if(part==CharacterPart.Unknown)continue;
                list.Add(new ChimeraPartSelection{part=part,prefab=prefab,rendererPath=RelativePath(prefab.transform,r.transform),
                    displayName=$"{prefab.name} / {PartLabel(part)} / {r.name}"});
            }
            return list;
        }

        public static string PartLabel(CharacterPart part)=>part switch
        {CharacterPart.Head=>"头部",CharacterPart.UpperBody=>"上身",CharacterPart.LowerBody=>"下身",_=>"未识别"};
        public static GameObject BuildPreview(GameObject subjectPrefab, GameObject sourcePrefab,
            string sourceRendererPath, ChimeraRetargetMode mode, out string report)
        {
            if (subjectPrefab == null || sourcePrefab == null) throw new ArgumentNullException("主体和来源不能为空。");
            var result = UnityEngine.Object.Instantiate(subjectPrefab);
            result.name = subjectPrefab.name + "_ChimeraPreview";
            var source = UnityEngine.Object.Instantiate(sourcePrefab);
            source.hideFlags = HideFlags.HideAndDontSave;

            try
            {
                var targetBones = BuildBoneMap(result.transform);
                var sourceRenderer = FindRenderer(source.transform, sourceRendererPath);
                if (sourceRenderer == null) throw new InvalidOperationException("找不到指定的来源蒙皮网格。");
                CharacterPart sourcePart = Classify(sourceRenderer);
                if (sourcePart == CharacterPart.Unknown)
                    throw new InvalidOperationException("无法自动识别来源部件属于头、上身还是下身。");

                // This is replacement, not overlay: remove the subject renderer for the same semantic part.
                int removed = 0;
                foreach (var renderer in result.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (Classify(renderer) == sourcePart) { UnityEngine.Object.DestroyImmediate(renderer.gameObject); removed++; }

                var container = new GameObject("ChimeraParts");
                container.transform.SetParent(result.transform, false);
                var part = new GameObject(sourceRenderer.name + "_Retargeted");
                part.transform.SetParent(container.transform, false);
                var target = part.AddComponent<SkinnedMeshRenderer>();

                var mapped = new Transform[sourceRenderer.bones.Length];
                var missing = new List<string>();
                for (int i = 0; i < mapped.Length; i++)
                {
                    string key = WardrobeController.NormalizeBoneName(sourceRenderer.bones[i]?.name);
                    if (!targetBones.TryGetValue(key, out mapped[i])) missing.Add(sourceRenderer.bones[i]?.name ?? "<null>");
                }
                if (missing.Count > 0) throw new InvalidOperationException("主体缺少骨骼：" + string.Join(", ", missing));

                target.sharedMaterials = sourceRenderer.sharedMaterials;
                target.bones = mapped;
                target.rootBone = FindHips(result.transform);
                target.localBounds = sourceRenderer.localBounds;
                target.updateWhenOffscreen = true;

                if (mode == ChimeraRetargetMode.DirectBoneRedirect)
                {
                    target.sharedMesh = sourceRenderer.sharedMesh;
                    report = $"直接模式：已自动拆除主体 {sourcePart}（{removed} 个Renderer），保留来源 Mesh、权重和原 Bind Pose并重定向骨骼。";
                }
                else
                {
                    Mesh mesh = UnityEngine.Object.Instantiate(sourceRenderer.sharedMesh);
                    mesh.name = sourceRenderer.sharedMesh.name + "_Rebound";
                    var poses = new Matrix4x4[mapped.Length];
                    for (int i = 0; i < poses.Length; i++)
                        poses[i] = mapped[i].worldToLocalMatrix * part.transform.localToWorldMatrix;
                    mesh.bindposes = poses;
                    mesh.RecalculateBounds();
                    target.sharedMesh = mesh;
                    report = $"拼装模式：已自动拆除主体 {sourcePart}（{removed} 个Renderer），克隆来源 Mesh并按主体骨架重建 Bind Pose。";
                }

                // Hide the subject renderer occupying the same semantic region only when explicitly selected by user later.
                result.hideFlags = HideFlags.HideAndDontSave;
                return result;
            }
            finally { UnityEngine.Object.DestroyImmediate(source); }
        }

        public static string SaveAssets(GameObject previewObject, string folder, string name)
        {
            if (previewObject == null) throw new ArgumentNullException(nameof(previewObject));
            EnsureFolder(folder);
            foreach (var renderer in previewObject.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (renderer.sharedMesh == null ||
                    (!renderer.sharedMesh.name.EndsWith("_Rebound", StringComparison.Ordinal) &&
                     !renderer.sharedMesh.name.EndsWith("_SeamWelded", StringComparison.Ordinal) &&
                     !renderer.sharedMesh.name.EndsWith("_CombinedSkinnedMesh", StringComparison.Ordinal))) continue;
                var copy = UnityEngine.Object.Instantiate(renderer.sharedMesh);
                copy.name = renderer.sharedMesh.name;
                string meshPath = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}_{renderer.name}.asset");
                AssetDatabase.CreateAsset(copy, meshPath);
                renderer.sharedMesh = copy;
            }
            previewObject.hideFlags = HideFlags.None;
            string prefabPath = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}.prefab");
            PrefabUtility.SaveAsPrefabAsset(previewObject, prefabPath);
            previewObject.hideFlags = HideFlags.HideAndDontSave;
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            ValidateAndRepairSavedPrefab(prefabPath);
            return prefabPath;
        }

        public static string ValidateAndRepairSavedPrefab(string prefabPath)
        {
            GameObject root=PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var map=BuildBoneMap(root.transform);Transform hips=FindHips(root.transform);
                int renderers=0,repaired=0,errors=0;
                foreach(var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    renderers++;
                    if(renderer.sharedMesh==null){errors++;continue;}
                    var bones=new Transform[renderer.bones.Length];bool changed=false;
                    for(int i=0;i<bones.Length;i++)
                    {
                        string key=WardrobeController.NormalizeBoneName(renderer.bones[i]?.name);
                        if(string.IsNullOrEmpty(key)||!map.TryGetValue(key,out bones[i])){errors++;continue;}
                        if(renderer.bones[i]!=bones[i])changed=true;
                    }
                    if(changed){renderer.bones=bones;repaired++;}
                    renderer.rootBone=hips;
                    if(renderer.sharedMesh.bindposes.Length!=renderer.bones.Length)errors++;
                    renderer.updateWhenOffscreen=true;
                }
                var animator=root.GetComponentInChildren<Animator>(true);
                if(animator==null){animator=root.AddComponent<Animator>();errors++;}
                PrefabUtility.SaveAsPrefabAsset(root,prefabPath);
                string avatar=animator.avatar==null?"无 Avatar（Generic 可用；Humanoid 动作需手动指定主体 Avatar）":"Avatar="+animator.avatar.name;
                string message=$"Prefab复检：Renderer={renderers}，二次绑定={repaired}，错误={errors}，{avatar}";
                if(errors>0)Debug.LogWarning(message,AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath));else Debug.Log(message,AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath));
                return message;
            }
            finally{PrefabUtility.UnloadPrefabContents(root);}
        }

        public static string[] RendererPaths(GameObject prefab)
        {
            if (prefab == null) return Array.Empty<string>();
            var list = new List<string>();
            foreach (var renderer in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                list.Add(RelativePath(prefab.transform, renderer.transform));
            return list.ToArray();
        }

        public static CharacterPart Classify(SkinnedMeshRenderer renderer)
        {
            if(renderer==null)return CharacterPart.Unknown;
            // Production rule: classification is explicit and deterministic.
            // 上=upper/head window, 中=middle/torso window, 下=lower-body window.
            string n=renderer.gameObject.name.Trim();
            if(n.EndsWith("上",StringComparison.Ordinal))return CharacterPart.Head;
            if(n.EndsWith("中",StringComparison.Ordinal))return CharacterPart.UpperBody;
            if(n.EndsWith("下",StringComparison.Ordinal))return CharacterPart.LowerBody;
            return CharacterPart.Unknown;
        }

        public static Vector3 DetectFront(GameObject prefab)
        {
            if (prefab == null) return Vector3.back;
            Transform hips=null, head=null, left=null, right=null;
            foreach(var t in prefab.GetComponentsInChildren<Transform>(true))
            {
                string n=WardrobeController.NormalizeBoneName(t.name);
                if(n=="hips") hips=t; else if(n=="head") head=t;
                else if(n=="leftshoulder") left=t; else if(n=="rightshoulder") right=t;
            }
            if(hips!=null && head!=null && left!=null && right!=null)
            {
                Vector3 up=(head.position-hips.position).normalized;
                Vector3 across=(right.position-left.position).normalized;
                Vector3 front=Vector3.Cross(across,up).normalized;
                // Unity/Mixamo convention normally faces -Z. Resolve the cross-product ambiguity accordingly.
                if(Vector3.Dot(front,prefab.transform.forward)>0) front=-front;
                return front;
            }
            return -prefab.transform.forward;
        }

        public static Bounds CalculateRenderBounds(GameObject value)
        {
            bool initialized=false;Bounds result=new Bounds(value.transform.position,Vector3.one);
            foreach(var renderer in value.GetComponentsInChildren<Renderer>(true))
            {
                if(!renderer.enabled)continue;
                if(!initialized){result=renderer.bounds;initialized=true;}else result.Encapsulate(renderer.bounds);
            }
            return result;
        }

        static SkinnedMeshRenderer FindRenderer(Transform root, string path)
        {
            foreach (var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (RelativePath(root, renderer.transform) == path) return renderer;
            return null;
        }

        static Dictionary<string, Transform> BuildBoneMap(Transform root)
        {
            var map = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                string key = WardrobeController.NormalizeBoneName(t.name);
                if (!string.IsNullOrEmpty(key) && !map.ContainsKey(key)) map.Add(key, t);
            }
            return map;
        }

        static Transform FindHips(Transform root)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (WardrobeController.NormalizeBoneName(t.name) == "hips") return t;
            throw new InvalidOperationException("主体中找不到 Mixamo Hips。");
        }

        static string RelativePath(Transform root, Transform value)
        {
            if (value == root) return value.name;
            var parts = new List<string>();
            for (var t = value; t != null && t != root; t = t.parent) parts.Add(t.name);
            parts.Reverse(); return string.Join("/", parts);
        }

        public static string RelativeRendererPath(Transform root, Transform value) => RelativePath(root, value);

        static void EnsureFolder(string folder)
        {
            string[] parts = folder.Split('/'); string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    }
}
#endif
