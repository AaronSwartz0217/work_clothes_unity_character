#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    [Serializable]
    public sealed class SeamWeldSettings
    {
        public bool enabled = true;
        [Min(0.00001f)] public float maximumSnapDistance = 0.03f;
        public bool copyNormals = true;
        public bool copyTangents = true;
        public bool copyBoneWeights = true;
        public bool requireComplete72PointWaist = true;
        public bool autoGenerateLegacyIds = false;
        public bool allowLegacyCyclicRealignment = false;
        public bool weldNeck = true;
        public bool weldWaist = true;
        public bool requireComplete24PointNeck = true;
    }

    public sealed class SeamWeldReport
    {
        public bool success;
        public int weldedInterfaces;
        public int weldedVertexCopies;
        public readonly List<string> messages = new();
        public override string ToString() =>
            $"接缝焊接：{(success ? "通过" : "失败")}，接口={weldedInterfaces}，顶点副本={weldedVertexCopies}\n" +
            string.Join("\n", messages);
    }

    /// <summary>
    /// Visually welds separate skinned renderers. UV2.x is role (1..4), UV2.y is stable 1-based seam ID.
    /// It deliberately keeps UV-split vertices and separate renderers, while making their position,
    /// normal, tangent and deformation weights agree at the interface.
    /// </summary>
    public static class SeamEdgeWelder
    {
        sealed class EditableRenderer
        {
            public SkinnedMeshRenderer renderer;
            public Mesh mesh;
            public Vector3[] vertices;
            public Vector3[] normals;
            public Vector4[] tangents;
            public BoneWeight[] weights;
            public List<Vector2> ids;
            public bool dirty;
        }

        readonly struct VertexRef
        {
            public readonly EditableRenderer owner;
            public readonly int index;
            public VertexRef(EditableRenderer owner, int index) { this.owner = owner; this.index = index; }
        }

        public static SeamWeldReport Weld(GameObject root, SeamWeldSettings settings)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            settings ??= new SeamWeldSettings();
            var report = new SeamWeldReport { success = true };
            if (!settings.enabled) { report.messages.Add("已关闭接缝焊接。"); return report; }

            var editables = BuildEditableRenderers(root);
            var lookup = BuildLookup(editables);
            if(settings.weldNeck) WeldPair(lookup, 1, 2, "上中（中连上）", settings.requireComplete24PointNeck, 24, settings, report);
            else report.messages.Add("上中：已关闭颈部焊接。");
            if(settings.weldWaist) WeldPair(lookup, 3, 4, "中下（下连中）", settings.requireComplete72PointWaist, 72, settings, report);
            else report.messages.Add("中下：已关闭腰部焊接。");

            foreach (var editable in editables.Where(e => e.dirty))
            {
                editable.mesh.vertices = editable.vertices;
                if (settings.copyNormals && editable.normals.Length == editable.vertices.Length) editable.mesh.normals = editable.normals;
                if (settings.copyTangents && editable.tangents.Length == editable.vertices.Length) editable.mesh.tangents = editable.tangents;
                if (settings.copyBoneWeights && editable.weights.Length == editable.vertices.Length) editable.mesh.boneWeights = editable.weights;
                editable.mesh.RecalculateBounds();
                editable.renderer.sharedMesh = editable.mesh;
            }
            return report;
        }

        static List<EditableRenderer> BuildEditableRenderers(GameObject root)
        {
            var result = new List<EditableRenderer>();
            foreach (var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (renderer.sharedMesh == null) continue;
                var ids = new List<Vector2>();
                renderer.sharedMesh.GetUVs(1, ids);
                if (ids.Count != renderer.sharedMesh.vertexCount) continue;
                var clone = UnityEngine.Object.Instantiate(renderer.sharedMesh);
                clone.name = renderer.sharedMesh.name + "_SeamWelded";
                result.Add(new EditableRenderer
                {
                    renderer = renderer, mesh = clone, ids = ids, vertices = clone.vertices,
                    normals = clone.normals, tangents = clone.tangents, weights = clone.boneWeights,
                });
            }
            return result;
        }

        static Dictionary<(int role, int id), List<VertexRef>> BuildLookup(IEnumerable<EditableRenderer> editables)
        {
            var result = new Dictionary<(int, int), List<VertexRef>>();
            foreach (var editable in editables)
                for (var i = 0; i < editable.ids.Count; i++)
                {
                    var payload = editable.ids[i];
                    int role = Mathf.RoundToInt(payload.x), id = Mathf.RoundToInt(payload.y);
                    if (role < 1 || role > 4 || id < 1) continue;
                    var key = (role, id);
                    if (!result.TryGetValue(key, out var list)) result[key] = list = new List<VertexRef>();
                    list.Add(new VertexRef(editable, i));
                }
            return result;
        }

        static void WeldPair(Dictionary<(int role, int id), List<VertexRef>> lookup, int anchorRole, int movingRole,
            string label, bool requireCanonical, int canonicalCount, SeamWeldSettings settings, SeamWeldReport report)
        {
            var anchorIds = lookup.Keys.Where(k => k.role == anchorRole).Select(k => k.id).Distinct().OrderBy(v => v).ToArray();
            var movingIds = lookup.Keys.Where(k => k.role == movingRole).Select(k => k.id).Distinct().OrderBy(v => v).ToArray();
            if (anchorIds.Length == 0 && movingIds.Length == 0)
            {
                if (requireCanonical)
                {
                    report.success = false;
                    report.messages.Add($"{label}：未提供正式腰部接缝 ID，已拒绝焊接。");
                }
                else report.messages.Add($"{label}：未提供接缝 ID，跳过。");
                return;
            }
            if (!anchorIds.SequenceEqual(movingIds))
            {
                report.success = false;
                report.messages.Add($"{label}：两侧编号不一致（锚定={anchorIds.Length}，移动={movingIds.Length}），已拒绝焊接。");
                return;
            }
            if (requireCanonical && (anchorIds.Length != canonicalCount || !anchorIds.SequenceEqual(Enumerable.Range(1, canonicalCount))))
            {
                report.success = false;
                report.messages.Add($"{label}：正式接口必须为连续 1..{canonicalCount}，当前={anchorIds.Length}，已拒绝焊接。");
                return;
            }

            var movingByAnchor=anchorIds.ToDictionary(id=>id,id=>id);
            if(settings.allowLegacyCyclicRealignment&&anchorIds.Length==movingIds.Length)
                movingByAnchor=FindBestCyclicMapping(lookup,anchorRole,movingRole,anchorIds,movingIds);
            float maximum = 0f;
            foreach (int id in anchorIds)
            {
                var anchors = lookup[(anchorRole, id)];
                var movers = lookup[(movingRole, movingByAnchor[id])];
                Vector3 target = AverageWorldPosition(anchors);
                maximum = Mathf.Max(maximum, movers.Max(v => Vector3.Distance(WorldPosition(v), target)));
            }
            if (maximum > settings.maximumSnapDistance)
            {
                report.success = false;
                report.messages.Add($"{label}：最大错位 {maximum:F6}m 超过阈值 {settings.maximumSnapDistance:F6}m，可能选错圈或体型未对齐，已拒绝焊接。");
                return;
            }

            foreach (int id in anchorIds)
            {
                var anchors = lookup[(anchorRole, id)];
                var movers = lookup[(movingRole, movingByAnchor[id])];
                Vector3 position = AverageWorldPosition(anchors);
                Vector3 normal = AverageWorldNormal(anchors);
                Vector4 tangent = AverageWorldTangent(anchors);
                var weightSource = anchors[0];
                foreach (var mover in movers)
                {
                    mover.owner.vertices[mover.index] = mover.owner.renderer.transform.InverseTransformPoint(position);
                    if (settings.copyNormals && mover.owner.normals.Length == mover.owner.vertices.Length)
                        mover.owner.normals[mover.index] = mover.owner.renderer.transform.InverseTransformDirection(normal).normalized;
                    if (settings.copyTangents && mover.owner.tangents.Length == mover.owner.vertices.Length)
                    {
                        Vector3 local = mover.owner.renderer.transform.InverseTransformDirection(new Vector3(tangent.x, tangent.y, tangent.z)).normalized;
                        mover.owner.tangents[mover.index] = new Vector4(local.x, local.y, local.z, tangent.w);
                    }
                    if (settings.copyBoneWeights && mover.owner.weights.Length == mover.owner.vertices.Length)
                        mover.owner.weights[mover.index] = RemapWeight(weightSource, mover.owner);
                    mover.owner.dirty = true;
                    report.weldedVertexCopies++;
                }
            }
            report.weldedInterfaces++;
            report.messages.Add($"{label}：{anchorIds.Length} 个 ID 已吸附，焊接前最大错位={maximum:F6}m。");
        }

        static Dictionary<int,int> FindBestCyclicMapping(Dictionary<(int role,int id),List<VertexRef>> lookup,int anchorRole,int movingRole,int[] anchors,int[] movers)
        {
            int n=anchors.Length,bestShift=0;bool bestReverse=false;float best=float.PositiveInfinity;
            for(int reverse=0;reverse<2;reverse++)for(int shift=0;shift<n;shift++)
            {
                float error=0;
                for(int i=0;i<n;i++)
                {
                    int j=reverse==0?(i+shift)%n:(shift-i+n)%n;
                    error+=Vector3.SqrMagnitude(AverageWorldPosition(lookup[(anchorRole,anchors[i])])-AverageWorldPosition(lookup[(movingRole,movers[j])]));
                }
                if(error<best){best=error;bestShift=shift;bestReverse=reverse==1;}
            }
            var result=new Dictionary<int,int>();
            for(int i=0;i<n;i++){int j=!bestReverse?(i+bestShift)%n:(bestShift-i+n)%n;result[anchors[i]]=movers[j];}
            return result;
        }

        static Vector3 WorldPosition(VertexRef value) => value.owner.renderer.transform.TransformPoint(value.owner.vertices[value.index]);
        static Vector3 AverageWorldPosition(List<VertexRef> values) => values.Aggregate(Vector3.zero, (sum, v) => sum + WorldPosition(v)) / values.Count;
        static Vector3 AverageWorldNormal(List<VertexRef> values)
        {
            Vector3 sum = Vector3.zero;
            foreach (var value in values)
                if (value.owner.normals.Length == value.owner.vertices.Length)
                    sum += value.owner.renderer.transform.TransformDirection(value.owner.normals[value.index]);
            return sum.sqrMagnitude > 1e-12f ? sum.normalized : Vector3.up;
        }
        static Vector4 AverageWorldTangent(List<VertexRef> values)
        {
            Vector3 sum = Vector3.zero; float sign = 1f;
            foreach (var value in values)
                if (value.owner.tangents.Length == value.owner.vertices.Length)
                {
                    var t = value.owner.tangents[value.index]; sign = t.w;
                    sum += value.owner.renderer.transform.TransformDirection(new Vector3(t.x, t.y, t.z));
                }
            sum = sum.sqrMagnitude > 1e-12f ? sum.normalized : Vector3.right;
            return new Vector4(sum.x, sum.y, sum.z, sign);
        }

        static BoneWeight RemapWeight(VertexRef source, EditableRenderer destination)
        {
            if (source.owner.weights.Length != source.owner.vertices.Length)
                return new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            BoneWeight original = source.owner.weights[source.index];
            return new BoneWeight
            {
                boneIndex0 = RemapBone(source.owner, destination, original.boneIndex0), weight0 = original.weight0,
                boneIndex1 = RemapBone(source.owner, destination, original.boneIndex1), weight1 = original.weight1,
                boneIndex2 = RemapBone(source.owner, destination, original.boneIndex2), weight2 = original.weight2,
                boneIndex3 = RemapBone(source.owner, destination, original.boneIndex3), weight3 = original.weight3,
            };
        }
        static int RemapBone(EditableRenderer source, EditableRenderer destination, int sourceIndex)
        {
            if (sourceIndex < 0 || sourceIndex >= source.renderer.bones.Length) return 0;
            Transform bone = source.renderer.bones[sourceIndex];
            int index = Array.IndexOf(destination.renderer.bones, bone);
            if (index < 0) throw new InvalidOperationException($"接缝权重无法映射骨骼：{bone?.name ?? "<null>"}");
            return index;
        }
    }
}
#endif
