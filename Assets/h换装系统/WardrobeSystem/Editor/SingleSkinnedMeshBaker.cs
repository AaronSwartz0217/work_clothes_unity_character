#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Wasteland.Wardrobe.Editor
{
    public sealed class SingleMeshBakeReport
    {
        public int sourceRenderers;
        public int vertices;
        public int subMeshes;
        public int bones;
        public int blendShapes;
        public override string ToString() =>
            $"单网格烘焙：Renderer {sourceRenderers}→1，顶点={vertices}，SubMesh={subMeshes}，骨骼={bones}，BlendShape={blendShapes}";
    }

    /// <summary>Combines all skinned parts into one renderer bound to the existing subject skeleton.</summary>
    public static class SingleSkinnedMeshBaker
    {
        sealed class Source
        {
            public SkinnedMeshRenderer renderer;
            public Mesh mesh;
            public int vertexOffset;
        }

        public static SkinnedMeshRenderer Bake(GameObject characterRoot, out SingleMeshBakeReport report)
        {
            if (characterRoot == null) throw new ArgumentNullException(nameof(characterRoot));
            var sources = characterRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(r => r.enabled && r.sharedMesh != null).Select(r => new Source { renderer = r, mesh = r.sharedMesh }).ToList();
            if (sources.Count == 0) throw new InvalidOperationException("角色中没有可合并的 SkinnedMeshRenderer。");

            Transform skeletonRoot = FindHips(characterRoot.transform);
            var container = new GameObject("CombinedCharacterMesh");
            // Preserve the primary FBX renderer's unit-compensation transform (commonly 0.01/100).
            // Placing the output directly at characterRoot can silently scale the final mesh by 100x.
            Transform primary = sources[0].renderer.transform;
            container.transform.SetParent(primary.parent, false);
            container.transform.localPosition = primary.localPosition;
            container.transform.localRotation = primary.localRotation;
            container.transform.localScale = primary.localScale;
            Transform destination = container.transform;

            var unifiedBones = new List<Transform>();
            var boneLookup = new Dictionary<Transform, int>();
            foreach (var source in sources)
                foreach (var bone in source.renderer.bones)
                    if (bone != null && !boneLookup.ContainsKey(bone))
                    { boneLookup.Add(bone, unifiedBones.Count); unifiedBones.Add(bone); }

            int vertexCount = sources.Sum(s => s.mesh.vertexCount);
            var vertices = new Vector3[vertexCount];
            var normals = new Vector3[vertexCount];
            var tangents = new Vector4[vertexCount];
            var colors = new Color[vertexCount];
            var weights = new BoneWeight[vertexCount];
            var uv = NewUvSets(vertexCount);
            var materials = new List<Material>();
            var triangles = new List<int[]>();
            int cursor = 0;

            foreach (var source in sources)
            {
                source.vertexOffset = cursor;
                Mesh mesh = source.mesh;
                Matrix4x4 pointMatrix = destination.worldToLocalMatrix * source.renderer.transform.localToWorldMatrix;
                Matrix4x4 normalMatrix = pointMatrix.inverse.transpose;
                var sourceVertices = mesh.vertices;
                var sourceNormals = mesh.normals;
                var sourceTangents = mesh.tangents;
                var sourceColors = mesh.colors;
                var sourceWeights = mesh.boneWeights;
                var sourceUv = ReadUvSets(mesh);
                if (sourceWeights.Length != mesh.vertexCount)
                    throw new InvalidOperationException($"{source.renderer.name} 没有完整的蒙皮权重。");

                for (int i = 0; i < mesh.vertexCount; i++, cursor++)
                {
                    vertices[cursor] = pointMatrix.MultiplyPoint3x4(sourceVertices[i]);
                    normals[cursor] = sourceNormals.Length == mesh.vertexCount ? normalMatrix.MultiplyVector(sourceNormals[i]).normalized : Vector3.up;
                    if (sourceTangents.Length == mesh.vertexCount)
                    {
                        Vector3 t = normalMatrix.MultiplyVector(new Vector3(sourceTangents[i].x, sourceTangents[i].y, sourceTangents[i].z)).normalized;
                        tangents[cursor] = new Vector4(t.x, t.y, t.z, sourceTangents[i].w);
                    }
                    else tangents[cursor] = new Vector4(1, 0, 0, 1);
                    colors[cursor] = sourceColors.Length == mesh.vertexCount ? sourceColors[i] : Color.white;
                    for (int channel = 0; channel < uv.Length; channel++) uv[channel][cursor] = sourceUv[channel][i];
                    weights[cursor] = RemapWeight(sourceWeights[i], source.renderer.bones, boneLookup);
                }

                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    triangles.Add(mesh.GetTriangles(sub).Select(index => index + source.vertexOffset).ToArray());
                    materials.Add(sub < source.renderer.sharedMaterials.Length ? source.renderer.sharedMaterials[sub] : null);
                }
            }

            var combined = new Mesh
            {
                name = characterRoot.name + "_CombinedSkinnedMesh",
                indexFormat = vertexCount > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                vertices = vertices,
                normals = normals,
                tangents = tangents,
                colors = colors,
                boneWeights = weights,
                bindposes = unifiedBones.Select(b => b.worldToLocalMatrix * destination.localToWorldMatrix).ToArray(),
                subMeshCount = triangles.Count,
            };
            for (int channel = 0; channel < uv.Length; channel++) combined.SetUVs(channel, uv[channel].ToList());
            for (int sub = 0; sub < triangles.Count; sub++) combined.SetTriangles(triangles[sub], sub, false);
            CopyBlendShapes(sources, combined, vertexCount, pointSpace: destination);
            combined.RecalculateBounds();

            var target = container.AddComponent<SkinnedMeshRenderer>();
            target.sharedMesh = combined;
            target.sharedMaterials = materials.ToArray();
            target.bones = unifiedBones.ToArray();
            target.rootBone = skeletonRoot;
            target.localBounds = combined.bounds;
            target.updateWhenOffscreen = true;

            // Keep hierarchy nodes and sockets; remove only the old renderer components.
            foreach (var source in sources) UnityEngine.Object.DestroyImmediate(source.renderer);
            report = new SingleMeshBakeReport
            {
                sourceRenderers = sources.Count, vertices = vertexCount, subMeshes = triangles.Count,
                bones = unifiedBones.Count, blendShapes = combined.blendShapeCount,
            };
            return target;
        }

        static Vector2[][] NewUvSets(int count)
        {
            var result = new Vector2[4][];
            for (int i = 0; i < result.Length; i++) result[i] = new Vector2[count];
            return result;
        }

        static Vector2[][] ReadUvSets(Mesh mesh)
        {
            var result = NewUvSets(mesh.vertexCount);
            for (int channel = 0; channel < result.Length; channel++)
            {
                var values = new List<Vector2>(); mesh.GetUVs(channel, values);
                if (values.Count == mesh.vertexCount) result[channel] = values.ToArray();
            }
            return result;
        }

        static BoneWeight RemapWeight(BoneWeight value, Transform[] sourceBones, Dictionary<Transform, int> target)
        {
            return new BoneWeight
            {
                boneIndex0 = RemapIndex(value.boneIndex0, sourceBones, target), weight0 = value.weight0,
                boneIndex1 = RemapIndex(value.boneIndex1, sourceBones, target), weight1 = value.weight1,
                boneIndex2 = RemapIndex(value.boneIndex2, sourceBones, target), weight2 = value.weight2,
                boneIndex3 = RemapIndex(value.boneIndex3, sourceBones, target), weight3 = value.weight3,
            };
        }

        static int RemapIndex(int index, Transform[] sourceBones, Dictionary<Transform, int> target)
        {
            if (index < 0 || index >= sourceBones.Length || sourceBones[index] == null || !target.TryGetValue(sourceBones[index], out int mapped))
                throw new InvalidOperationException($"合并网格时无法映射骨骼索引 {index}。");
            return mapped;
        }

        static void CopyBlendShapes(List<Source> sources, Mesh target, int totalVertices, Transform pointSpace)
        {
            foreach (var source in sources)
            {
                Mesh mesh = source.mesh;
                Matrix4x4 vectorMatrix = pointSpace.worldToLocalMatrix * source.renderer.transform.localToWorldMatrix;
                Matrix4x4 normalMatrix = vectorMatrix.inverse.transpose;
                for (int shape = 0; shape < mesh.blendShapeCount; shape++)
                {
                    string name = mesh.GetBlendShapeName(shape);
                    if (target.GetBlendShapeIndex(name) >= 0) name = source.renderer.name + "/" + name;
                    for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(shape); frame++)
                    {
                        var localDv = new Vector3[mesh.vertexCount]; var localDn = new Vector3[mesh.vertexCount]; var localDt = new Vector3[mesh.vertexCount];
                        mesh.GetBlendShapeFrameVertices(shape, frame, localDv, localDn, localDt);
                        var dv = new Vector3[totalVertices]; var dn = new Vector3[totalVertices]; var dt = new Vector3[totalVertices];
                        for (int i = 0; i < mesh.vertexCount; i++)
                        {
                            int dst = source.vertexOffset + i;
                            dv[dst] = vectorMatrix.MultiplyVector(localDv[i]);
                            dn[dst] = normalMatrix.MultiplyVector(localDn[i]);
                            dt[dst] = normalMatrix.MultiplyVector(localDt[i]);
                        }
                        target.AddBlendShapeFrame(name, mesh.GetBlendShapeFrameWeight(shape, frame), dv, dn, dt);
                    }
                }
            }
        }

        static Transform FindHips(Transform root)
        {
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                if (WardrobeController.NormalizeBoneName(transform.name) == "hips") return transform;
            throw new InvalidOperationException("主体中找不到 Mixamo Hips。");
        }
    }
}
#endif
