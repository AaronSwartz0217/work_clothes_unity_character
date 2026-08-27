#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    public static class LegacySeamIdGenerator
    {
        const float Tolerance = .00001f;
        sealed class Loop
        {
            public List<int> nodes;
            public Dictionary<int,List<int>> nodeVertices;
            public List<Vector3> positions;
            public float centerY;
        }

        public static bool TryGenerate(GameObject root, out string report)
        {
            var lines=new List<string>();bool success=true;
            foreach(var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                CharacterPart part=ChimeraBuildEngine.Classify(renderer);if(part==CharacterPart.Unknown)continue;
                var loops=FindSimpleLoops(renderer.sharedMesh).Where(x=>x.nodes.Count>=16).OrderBy(x=>x.centerY).ToList();
                var roles=new List<(Loop loop,int role)>();
                if(part==CharacterPart.Head)
                {
                    if(loops.Count<1){success=false;lines.Add($"{renderer.name}：未找到简单颈口闭环。");continue;}
                    roles.Add((loops.First(),1));
                }
                else if(part==CharacterPart.LowerBody)
                {
                    if(loops.Count<1){success=false;lines.Add($"{renderer.name}：未找到简单腰口闭环。");continue;}
                    roles.Add((loops.Last(),4));
                }
                else
                {
                    if(loops.Count<2){success=false;lines.Add($"{renderer.name}：上身需要颈口和腰口两个简单闭环，当前仅 {loops.Count} 个。");continue;}
                    roles.Add((loops.First(),3));roles.Add((loops.Last(),2));
                }
                Mesh clone=UnityEngine.Object.Instantiate(renderer.sharedMesh);clone.name=renderer.sharedMesh.name+"_LegacySeamTagged";
                var uv2=new List<Vector2>();clone.GetUVs(1,uv2);while(uv2.Count<clone.vertexCount)uv2.Add(Vector2.zero);
                foreach(var item in roles)
                {
                    Vector3 center=item.loop.positions.Aggregate(Vector3.zero,(s,v)=>s+v)/item.loop.positions.Count;
                    var ordered=item.loop.nodes.OrderBy(node=>Mathf.Atan2(item.loop.positions[node].z-center.z,item.loop.positions[node].x-center.x)).ToArray();
                    for(int order=0;order<ordered.Length;order++)foreach(int vertex in item.loop.nodeVertices[ordered[order]])uv2[vertex]=new Vector2(item.role,order+1);
                    lines.Add($"{renderer.name}：角色 {item.role} 自动编号 {ordered.Length} 点。");
                }
                clone.SetUVs(1,uv2);renderer.sharedMesh=clone;
            }
            report=string.Join("\n",lines);return success;
        }

        static List<Loop> FindSimpleLoops(Mesh mesh)
        {
            var vertices=mesh.vertices;var keyNode=new Dictionary<(int,int,int),int>();var positions=new List<Vector3>();var nodeVertices=new Dictionary<int,List<int>>();var vertexNode=new int[vertices.Length];
            for(int i=0;i<vertices.Length;i++)
            {
                Vector3 p=vertices[i];var key=(Mathf.RoundToInt(p.x/Tolerance),Mathf.RoundToInt(p.y/Tolerance),Mathf.RoundToInt(p.z/Tolerance));
                if(!keyNode.TryGetValue(key,out int node)){node=positions.Count;keyNode.Add(key,node);positions.Add(p);nodeVertices[node]=new List<int>();}vertexNode[i]=node;nodeVertices[node].Add(i);
            }
            var use=new Dictionary<(int,int),int>();void Add(int va,int vb){int a=vertexNode[va],b=vertexNode[vb];if(a==b)return;var key=a<b?(a,b):(b,a);use[key]=use.TryGetValue(key,out int n)?n+1:1;}
            for(int sub=0;sub<mesh.subMeshCount;sub++){var t=mesh.GetTriangles(sub);for(int i=0;i<t.Length;i+=3){Add(t[i],t[i+1]);Add(t[i+1],t[i+2]);Add(t[i+2],t[i]);}}
            var adj=new Dictionary<int,List<int>>();foreach(var edge in use.Where(x=>x.Value==1).Select(x=>x.Key)){if(!adj.TryGetValue(edge.Item1,out var a))adj[edge.Item1]=a=new();if(!adj.TryGetValue(edge.Item2,out var b))adj[edge.Item2]=b=new();a.Add(edge.Item2);b.Add(edge.Item1);}
            var result=new List<Loop>();var remaining=new HashSet<int>(adj.Keys);
            while(remaining.Count>0){int seed=remaining.First();var set=new HashSet<int>();var q=new Queue<int>();q.Enqueue(seed);remaining.Remove(seed);while(q.Count>0){int v=q.Dequeue();set.Add(v);foreach(int n in adj[v])if(remaining.Remove(n))q.Enqueue(n);}if(!set.All(n=>adj[n].Count==2))continue;var list=set.ToList();result.Add(new Loop{nodes=list,nodeVertices=nodeVertices,positions=positions,centerY=list.Average(n=>positions[n].y)});}
            return result;
        }
    }
}
#endif
