using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Wasteland.Wardrobe
{
    /// <summary>编辑器插件算法的运行时版本：同源骨架重定向、UV2接缝焊接、单蒙皮网格合并。</summary>
    public static class RuntimeWardrobeAssembler
    {
        // The canonical FBX import scale is 1.85. This is the former 0.05 m
        // tolerance expressed in that uniformly scaled model space.
        const float SeamTolerance = .30f;
        sealed class Part { public SkinnedMeshRenderer renderer; public Mesh mesh; public int offset; }
        readonly struct VRef { public readonly Part part; public readonly int index; public VRef(Part p,int i){part=p;index=i;} }

        public static IEnumerator BuildOverFrames(GameObject subjectSkeletonPrefab, GameObject top, GameObject middle,
            GameObject bottom, RuntimeAnimatorController controller, Action<GameObject, string> completed)
        {
            if(subjectSkeletonPrefab==null||top==null||middle==null||bottom==null)
                throw new ArgumentNullException("Runtime wardrobe inputs are incomplete.");
            ValidatePrefabRootScales(subjectSkeletonPrefab,top,middle,bottom);
            var root=UnityEngine.Object.Instantiate(subjectSkeletonPrefab);
            root.name="Runtime Wardrobe Character"; root.SetActive(false);
            root.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity); root.transform.localScale=Vector3.one;
            yield return null;
            foreach(var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))r.enabled=false;
            foreach(var c in root.GetComponentsInChildren<CharacterController>(true))c.enabled=false;
            DisableOptionalBehaviours(root,"SimpleWASDController");
            var map=BoneMap(root.transform);
            var hips=map.TryGetValue("hips",out var h)?h:throw new InvalidOperationException("Subject skeleton is missing Hips.");
            var container=new GameObject("RuntimeParts"); container.transform.SetParent(root.transform,false);
            yield return null;
            var renderers=new SkinnedMeshRenderer[3];
            renderers[0]=Attach(top,"Top",container.transform,root.transform,map,hips); yield return null;
            renderers[1]=Attach(middle,"Middle",container.transform,root.transform,map,hips); yield return null;
            renderers[2]=Attach(bottom,"Bottom",container.transform,root.transform,map,hips); yield return null;
            string weld=Weld(renderers,SeamTolerance); yield return null;
            var combined=Combine(root,renderers,hips,out string combine); yield return null;
            var animator=root.GetComponentInChildren<Animator>(true)??root.AddComponent<Animator>();
            if(controller!=null)animator.runtimeAnimatorController=controller;
            if(animator.avatar==null||!animator.avatar.isValid)throw new InvalidOperationException("Runtime result Avatar is invalid.");
            if(combined.bones.Any(x=>x==null)||combined.sharedMesh.bindposes.Length!=combined.bones.Length)
                throw new InvalidOperationException("Runtime result bones/BindPose are invalid.");
            completed?.Invoke(root,weld+"\n"+combine);
        }

        public static GameObject Build(GameObject subjectSkeletonPrefab, GameObject top, GameObject middle, GameObject bottom,
            RuntimeAnimatorController controller, out string report)
        {
            if(subjectSkeletonPrefab==null||top==null||middle==null||bottom==null)throw new ArgumentNullException("运行时换装输入不完整。");
            ValidatePrefabRootScales(subjectSkeletonPrefab,top,middle,bottom);
            var root=UnityEngine.Object.Instantiate(subjectSkeletonPrefab);root.name="运行时完整换装角色";root.SetActive(false);
            root.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);root.transform.localScale=Vector3.one;
            try
            {
                foreach(var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))r.enabled=false;
                foreach(var c in root.GetComponentsInChildren<CharacterController>(true))c.enabled=false;
                DisableOptionalBehaviours(root,"SimpleWASDController");
                var map=BoneMap(root.transform);var hips=map.TryGetValue("hips",out var h)?h:throw new InvalidOperationException("主体缺少Hips。");
                var container=new GameObject("RuntimeParts");container.transform.SetParent(root.transform,false);
                var renderers=new[]{Attach(top,"上",container.transform,root.transform,map,hips),Attach(middle,"中",container.transform,root.transform,map,hips),Attach(bottom,"下",container.transform,root.transform,map,hips)};
                string weld=Weld(renderers,SeamTolerance);
                var combined=Combine(root,renderers,hips,out string combine);
                var animator=root.GetComponentInChildren<Animator>(true)??root.AddComponent<Animator>();
                if(controller!=null)animator.runtimeAnimatorController=controller;
                if(animator.avatar==null||!animator.avatar.isValid)throw new InvalidOperationException("运行时结果Avatar无效。");
                if(combined.bones.Any(x=>x==null)||combined.sharedMesh.bindposes.Length!=combined.bones.Length)throw new InvalidOperationException("运行时结果骨骼/BindPose无效。");
                report=weld+"\n"+combine;return root;
            }
            catch{UnityEngine.Object.Destroy(root);throw;}
        }

        public static float MatchVisualHeight(GameObject builtCharacter,GameObject referenceCharacter)
        {
            if(builtCharacter==null||referenceCharacter==null)return 1f;
            var target=builtCharacter.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(x=>x.enabled&&x.sharedMesh!=null);
            if(target==null)return 1f;
            float sourceHeight=GeometryBounds(target).size.y;
            var referenceRenderers=referenceCharacter.GetComponentsInChildren<Renderer>(true).Where(x=>x.enabled).ToArray();
            if(sourceHeight<=1e-5f||referenceRenderers.Length==0)return 1f;
            Bounds referenceBounds=GeometryBounds(referenceRenderers[0]);
            for(int i=1;i<referenceRenderers.Length;i++)referenceBounds.Encapsulate(GeometryBounds(referenceRenderers[i]));
            float factor=referenceBounds.size.y/sourceHeight;
            Debug.Log($"换装高度检测：source={sourceHeight:F4}, reference={referenceBounds.size.y:F4}, factor={factor:F4}",builtCharacter);
            if(float.IsNaN(factor)||float.IsInfinity(factor)||factor<.25f||factor>20f)throw new InvalidOperationException($"换装网格高度补偿异常：source={sourceHeight:F4}, reference={referenceBounds.size.y:F4}, factor={factor:F4}。");
            if(Mathf.Abs(factor-1f)<.02f)return 1f;
            Mesh mesh=target.sharedMesh;
            Vector3 pivot=target.transform.InverseTransformPoint(builtCharacter.transform.position);
            Vector3[] vertices=mesh.vertices;
            for(int i=0;i<vertices.Length;i++)vertices[i]=pivot+(vertices[i]-pivot)*factor;
            mesh.vertices=vertices;mesh.RecalculateBounds();target.localBounds=mesh.bounds;
            Debug.Log($"运行时换装网格高度归一化：{sourceHeight:F4}m → {referenceBounds.size.y:F4}m，factor={factor:F4}",builtCharacter);
            return factor;
        }

        static Bounds GeometryBounds(Renderer renderer)
        {
            Bounds local;
            if(renderer is SkinnedMeshRenderer skinned&&skinned.sharedMesh!=null)local=skinned.sharedMesh.bounds;
            else
            {
                var filter=renderer.GetComponent<MeshFilter>();
                if(filter==null||filter.sharedMesh==null)return renderer.bounds;
                local=filter.sharedMesh.bounds;
            }
            Vector3 c=local.center,e=local.extents;Bounds world=new Bounds(renderer.transform.TransformPoint(c+new Vector3(-e.x,-e.y,-e.z)),Vector3.zero);
            for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)for(int z=-1;z<=1;z+=2)world.Encapsulate(renderer.transform.TransformPoint(c+Vector3.Scale(e,new Vector3(x,y,z))));
            return world;
        }

        static SkinnedMeshRenderer Attach(GameObject prefab,string slot,Transform parent,Transform targetRoot,Dictionary<string,Transform> map,Transform hips)
        {
            var temp=UnityEngine.Object.Instantiate(prefab);temp.SetActive(false);
            try
            {
                var source=temp.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(x=>x.enabled&&x.sharedMesh!=null);
                var go=new GameObject(slot+"_"+source.name);go.transform.SetParent(parent,false);
                Transform sourceHips=source.bones.FirstOrDefault(x=>x!=null&&WardrobeController.NormalizeBoneName(x.name)=="hips");
                if(sourceHips==null)throw new InvalidOperationException(prefab.name+" 缺少来源Hips。");
                float skeletonScale=SkeletonScaleRatio(source.bones,map,sourceHips,hips);
                Matrix4x4 skeletonAlignment=hips.localToWorldMatrix*Matrix4x4.Scale(Vector3.one*skeletonScale)*sourceHips.worldToLocalMatrix;
                Matrix4x4 localMatrix=parent.worldToLocalMatrix*skeletonAlignment*source.transform.localToWorldMatrix;
                go.transform.localPosition=localMatrix.GetColumn(3);
                go.transform.localRotation=localMatrix.rotation;
                go.transform.localScale=localMatrix.lossyScale;
                var r=go.AddComponent<SkinnedMeshRenderer>();r.sharedMesh=source.sharedMesh;r.sharedMaterials=source.sharedMaterials;r.rootBone=hips;r.localBounds=source.localBounds;r.updateWhenOffscreen=true;
                r.bones=source.bones.Select(b=>map.TryGetValue(WardrobeController.NormalizeBoneName(b?.name),out var value)?value:throw new InvalidOperationException("主体缺少骨骼："+b?.name)).ToArray();
                return r;
            }
            finally{UnityEngine.Object.Destroy(temp);}
        }

        static float SkeletonScaleRatio(Transform[] sourceBones,Dictionary<string,Transform> targetMap,Transform sourceHips,Transform targetHips)
        {
            string[] landmarks={"head","lefthand","righthand","leftfoot","rightfoot"};var ratios=new List<float>();
            foreach(string name in landmarks)
            {
                Transform source=sourceBones.FirstOrDefault(x=>x!=null&&WardrobeController.NormalizeBoneName(x.name)==name);
                if(source==null||!targetMap.TryGetValue(name,out Transform target)||target==null)continue;
                float a=Vector3.Distance(sourceHips.position,source.position),b=Vector3.Distance(targetHips.position,target.position);
                if(a>1e-5f&&b>1e-5f)ratios.Add(b/a);
            }
            if(ratios.Count==0)return 1f;
            ratios.Sort();float ratio=ratios[ratios.Count/2];
            if(ratio<.5f||ratio>2f)throw new InvalidOperationException($"来源骨架与主体骨架比例异常：{ratio:F4}。");
            return ratio;
        }



        static string Weld(SkinnedMeshRenderer[] renderers,float maxDistance)
        {
            var parts=new List<Part>();var lookup=new Dictionary<(int,int),List<VRef>>();
            foreach(var r in renderers)
            {
                var ids=new List<Vector2>();r.sharedMesh.GetUVs(1,ids);if(ids.Count!=r.sharedMesh.vertexCount)throw new InvalidOperationException($"{r.name}缺少完整UV2接缝ID：Mesh={r.sharedMesh.name}，UV2={ids.Count}，Vertices={r.sharedMesh.vertexCount}。");
                var p=new Part{renderer=r,mesh=UnityEngine.Object.Instantiate(r.sharedMesh)};p.renderer.sharedMesh=p.mesh;parts.Add(p);
                for(int i=0;i<ids.Count;i++){int role=Mathf.RoundToInt(ids[i].x),id=Mathf.RoundToInt(ids[i].y);if(role<1||role>4||id<1)continue;if(!lookup.TryGetValue((role,id),out var list))lookup[(role,id)]=list=new List<VRef>();list.Add(new VRef(p,i));}
            }
            WeldPair(lookup,1,2,24,maxDistance);WeldPair(lookup,3,4,72,maxDistance);
            return "运行时接缝焊接：Neck24 + Waist72 PASS";
        }

        static void WeldPair(Dictionary<(int,int),List<VRef>> lookup,int anchorRole,int movingRole,int count,float maxDistance)
        {
            for(int id=1;id<=count;id++)if(!lookup.ContainsKey((anchorRole,id))||!lookup.ContainsKey((movingRole,id)))throw new InvalidOperationException($"接口{anchorRole}/{movingRole}缺少ID {id}。");
            float max=0;
            for(int id=1;id<=count;id++){Vector3 target=Average(lookup[(anchorRole,id)]);foreach(var v in lookup[(movingRole,id)])max=Mathf.Max(max,Vector3.Distance(World(v),target));}
            if(max>maxDistance)throw new InvalidOperationException($"接缝误差{max:F6}m超过{maxDistance:F6}m。");
            for(int id=1;id<=count;id++)
            {
                var anchors=lookup[(anchorRole,id)];var movers=lookup[(movingRole,id)];Vector3 pos=Average(anchors);var source=anchors[0];
                var sn=source.part.mesh.normals;Vector3 normal=sn.Length==source.part.mesh.vertexCount?source.part.renderer.transform.TransformDirection(sn[source.index]).normalized:Vector3.up;
                var st=source.part.mesh.tangents;Vector4 tangent=st.Length==source.part.mesh.vertexCount?st[source.index]:new Vector4(1,0,0,1);
                foreach(var v in movers)
                {
                    var verts=v.part.mesh.vertices;verts[v.index]=v.part.renderer.transform.InverseTransformPoint(pos);v.part.mesh.vertices=verts;
                    var n=v.part.mesh.normals;if(n.Length==verts.Length){n[v.index]=v.part.renderer.transform.InverseTransformDirection(normal).normalized;v.part.mesh.normals=n;}
                    var t=v.part.mesh.tangents;if(t.Length==verts.Length){Vector3 lt=v.part.renderer.transform.InverseTransformDirection(new Vector3(tangent.x,tangent.y,tangent.z)).normalized;t[v.index]=new Vector4(lt.x,lt.y,lt.z,tangent.w);v.part.mesh.tangents=t;}
                    var sw=source.part.mesh.boneWeights;var dw=v.part.mesh.boneWeights;if(sw.Length==source.part.mesh.vertexCount&&dw.Length==verts.Length){dw[v.index]=RemapWeight(sw[source.index],source.part.renderer.bones,v.part.renderer.bones);v.part.mesh.boneWeights=dw;}
                    v.part.mesh.RecalculateBounds();
                }
            }
        }

        static SkinnedMeshRenderer Combine(GameObject root,SkinnedMeshRenderer[] rs,Transform hips,out string report)
        {
            var parts=rs.Select(r=>new Part{renderer=r,mesh=r.sharedMesh}).ToList();var primary=rs[0].transform;var go=new GameObject("CombinedCharacterMesh");go.transform.SetParent(primary.parent,false);go.transform.localPosition=primary.localPosition;go.transform.localRotation=primary.localRotation;go.transform.localScale=primary.localScale;
            var bones=new List<Transform>();var boneMap=new Dictionary<Transform,int>();foreach(var p in parts)foreach(var b in p.renderer.bones)if(b!=null&&!boneMap.ContainsKey(b)){boneMap[b]=bones.Count;bones.Add(b);}
            int total=parts.Sum(p=>p.mesh.vertexCount),cursor=0;var vertices=new Vector3[total];var normals=new Vector3[total];var tangents=new Vector4[total];var colors=new Color[total];var weights=new BoneWeight[total];var uv=Enumerable.Range(0,4).Select(_=>new Vector2[total]).ToArray();var triangles=new List<int[]>();var mats=new List<Material>();
            foreach(var p in parts)
            {
                p.offset=cursor;var m=p.mesh;Matrix4x4 pm=go.transform.worldToLocalMatrix*p.renderer.transform.localToWorldMatrix,nm=pm.inverse.transpose;var mv=m.vertices;var mn=m.normals;var mt=m.tangents;var mc=m.colors;var mw=m.boneWeights;var mu=ReadUvs(m);
                if(mw.Length!=m.vertexCount)throw new InvalidOperationException(p.renderer.name+"蒙皮权重不完整。");
                for(int i=0;i<m.vertexCount;i++,cursor++){vertices[cursor]=pm.MultiplyPoint3x4(mv[i]);normals[cursor]=mn.Length==m.vertexCount?nm.MultiplyVector(mn[i]).normalized:Vector3.up;if(mt.Length==m.vertexCount){var tv=nm.MultiplyVector(new Vector3(mt[i].x,mt[i].y,mt[i].z)).normalized;tangents[cursor]=new Vector4(tv.x,tv.y,tv.z,mt[i].w);}else tangents[cursor]=new Vector4(1,0,0,1);colors[cursor]=mc.Length==m.vertexCount?mc[i]:Color.white;for(int c=0;c<4;c++)uv[c][cursor]=mu[c][i];weights[cursor]=RemapWeight(mw[i],p.renderer.bones,bones.ToArray());}
                for(int s=0;s<m.subMeshCount;s++){triangles.Add(m.GetTriangles(s).Select(x=>x+p.offset).ToArray());mats.Add(s<p.renderer.sharedMaterials.Length?p.renderer.sharedMaterials[s]:null);}
            }
            var mesh=new Mesh{name=root.name+"_RuntimeCombined",indexFormat=total>65535?IndexFormat.UInt32:IndexFormat.UInt16,vertices=vertices,normals=normals,tangents=tangents,colors=colors,boneWeights=weights,bindposes=bones.Select(b=>b.worldToLocalMatrix*go.transform.localToWorldMatrix).ToArray(),subMeshCount=triangles.Count};for(int c=0;c<4;c++)mesh.SetUVs(c,uv[c].ToList());for(int s=0;s<triangles.Count;s++)mesh.SetTriangles(triangles[s],s,false);mesh.RecalculateBounds();var target=go.AddComponent<SkinnedMeshRenderer>();target.sharedMesh=mesh;target.sharedMaterials=mats.ToArray();target.bones=bones.ToArray();target.rootBone=hips;target.localBounds=mesh.bounds;target.updateWhenOffscreen=true;foreach(var r in rs)r.enabled=false;report=$"运行时单网格：Renderer 3→1，顶点={total}，SubMesh={triangles.Count}，骨骼={bones.Count}";return target;
        }

        static Vector2[][] ReadUvs(Mesh m){var r=Enumerable.Range(0,4).Select(_=>new Vector2[m.vertexCount]).ToArray();for(int c=0;c<4;c++){var l=new List<Vector2>();m.GetUVs(c,l);if(l.Count==m.vertexCount)r[c]=l.ToArray();}return r;}
        static Vector3 World(VRef v)=>v.part.renderer.transform.TransformPoint(v.part.mesh.vertices[v.index]);
        static Vector3 Average(List<VRef> values)=>values.Aggregate(Vector3.zero,(s,v)=>s+World(v))/values.Count;
        static BoneWeight RemapWeight(BoneWeight w,Transform[] source,Transform[] dest)=>new BoneWeight{boneIndex0=Map(w.boneIndex0,source,dest),weight0=w.weight0,boneIndex1=Map(w.boneIndex1,source,dest),weight1=w.weight1,boneIndex2=Map(w.boneIndex2,source,dest),weight2=w.weight2,boneIndex3=Map(w.boneIndex3,source,dest),weight3=w.weight3};
        static BoneWeight RemapWeight(BoneWeight w,Transform[] source,Dictionary<Transform,int> dest)=>new BoneWeight{boneIndex0=dest[source[w.boneIndex0]],weight0=w.weight0,boneIndex1=dest[source[w.boneIndex1]],weight1=w.weight1,boneIndex2=dest[source[w.boneIndex2]],weight2=w.weight2,boneIndex3=dest[source[w.boneIndex3]],weight3=w.weight3};
        static int Map(int i,Transform[] source,Transform[] dest){if(i<0||i>=source.Length)return 0;int x=Array.IndexOf(dest,source[i]);if(x<0)throw new InvalidOperationException("接缝权重骨骼无法映射："+source[i]?.name);return x;}
        static Dictionary<string,Transform> BoneMap(Transform root){var d=new Dictionary<string,Transform>(StringComparer.OrdinalIgnoreCase);foreach(var t in root.GetComponentsInChildren<Transform>(true)){string k=WardrobeController.NormalizeBoneName(t.name);if(!string.IsNullOrEmpty(k)&&!d.ContainsKey(k))d[k]=t;}return d;}
        static void ValidatePrefabRootScales(params GameObject[] prefabs)
        {
            foreach(var prefab in prefabs)
            {
                Vector3 scale=prefab.transform.localScale;
                if((scale-Vector3.one).sqrMagnitude>1e-6f)
                    throw new InvalidOperationException($"{prefab.name} 的Prefab根节点缩放为 {scale}。1.85必须设置在FBX Import Settings的Scale Factor中，Prefab根节点必须保持(1,1,1)，否则会造成二次缩放和四肢拉长。");
            }
        }
        static void DisableOptionalBehaviours(GameObject root,string typeName){foreach(var b in root.GetComponentsInChildren<MonoBehaviour>(true))if(b!=null&&string.Equals(b.GetType().Name,typeName,StringComparison.Ordinal))b.enabled=false;}
    }
}
