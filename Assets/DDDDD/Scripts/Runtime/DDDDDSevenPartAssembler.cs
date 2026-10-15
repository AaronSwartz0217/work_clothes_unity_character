using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace DDDDD.Wardrobe
{
    [Serializable]
    public sealed class DDDDDSevenPartParts
    {
        public GameObject head;
        public GameObject top;
        public GameObject gloves;
        public GameObject gloveLeft;
        public GameObject gloveRight;
        public GameObject pants;
        public GameObject shoes;
        public GameObject shoeLeft;
        public GameObject shoeRight;
        [Tooltip("旧版序列化兼容字段。七组件构建现在始终使用来源 BindPose 转换到主体骨架。")]
        public bool alreadyCanonicalHumanRig;
        [Tooltip("根据左右手腕和脚踝接缝坐标架，刚性追踪手套与鞋的整体位置和方向。不会修改拓扑或缩放部件。")]
        public bool trackLimbPosition = true;
        [NonSerialized] public DDDDDWardrobeAdjustmentRule[] adjustmentRules =
            Array.Empty<DDDDDWardrobeAdjustmentRule>();
        [NonSerialized] public DDDDDSeamConnectionRule[] seamRules =
            Array.Empty<DDDDDSeamConnectionRule>();
        [NonSerialized] public DDDDDSeamColorRule[] seamColorRules =
            Array.Empty<DDDDDSeamColorRule>();

        public bool UsesSplitLimbs => gloveLeft != null && gloveRight != null && shoeLeft != null && shoeRight != null;
        public GameObject[] ToArray() => UsesSplitLimbs
            ? new[] { head, top, gloveLeft, gloveRight, pants, shoeLeft, shoeRight }
            : new[] { head, top, gloves, pants, shoes };
        public bool IsComplete => ToArray().All(value => value != null);
    }

    public sealed class DDDDDSevenPartBuildReport
    {
        public string combination;
        public int vertexCount;
        public int subMeshCount;
        public int boneCount;
        public int bindPoseCount;
        public float maximumSeamError;
        public float maximumSeamSmoothingDisplacement;
        public float maximumSkeletonScaleDelta;
        public float maximumRestPoseCorrection;
        public float maximumLimbTrackingCorrection;
        public float maximumWardrobeAdjustment;
        public string wardrobeAdjustmentSummary;
        public int seamCorrespondenceRemapCount;
        public string seamCorrespondenceSummary;
        public long elapsedMilliseconds;

        public override string ToString() =>
            $"五槽位构建 {combination}：顶点={vertexCount}，SubMesh={subMeshCount}，骨骼/BindPose={boneCount}/{bindPoseCount}，" +
            $"接缝最大校正量={maximumSeamError:F7}m，骨架比例最大偏差={maximumSkeletonScaleDelta:F6}，" +
            $"接缝平滑最大位移={maximumSeamSmoothingDisplacement:F7}m，" +
            $"静止位最大适配={maximumRestPoseCorrection:F6}m，手脚位置追踪={maximumLimbTrackingCorrection:F6}m，" +
            $"搭配修正={maximumWardrobeAdjustment:F6}m，" +
            $"耗时={elapsedMilliseconds}ms，循环重映射={seamCorrespondenceRemapCount}";
    }

    /// <summary>五槽位唯一构建核心。T-Pose 预览和正式应用必须同时调用这里。</summary>
    public static class DDDDDSevenPartAssembler
    {
        public static string LastRuntimeProgress { get; private set; } = "IDLE";
        public static string LastSeamCorrespondenceSummary { get; private set; } = "";
        public static int LastSeamCorrespondenceRemapCount { get; private set; }

        public const float MaximumSeamSnapDistance = 0.12f;
        const int SeamSmoothingRings = 2;
        const int NeckTransitionRings = 3;
        const int SeamSmoothingIterations = 1;
        const float SeamSmoothingLambda = 0.32f;
        const float SeamSmoothingMu = -0.34f;
        const float SeamSmoothingMaximumEdgeRatio = 0.25f;
        const float LimbTrackingMaximumCorrection = 0.25f;
        const float LimbTrackingMaximumRotation = 25f;
        const float RobustFitKeepRatio = 0.80f;
        const float HandPcaMinimumAnisotropy = 0.015f;
        const float SeamCorrespondenceImprovementRatio = 0.85f;
        const float WristFirstRowPlanarizeLimit = 0.006f;
        const float AnkleFirstRowPlanarizeLimit = 0.012f;
        const float AnkleAdaptivePlaneMaximumOffset = 0.020f;
        const float SeamSplitVertexTolerance = 0.0001f;

        sealed class Part
        {
            public SkinnedMeshRenderer renderer;
            public Mesh mesh;
            public int offset;
        }

        readonly struct VertexReference
        {
            public readonly Part part;
            public readonly int index;
            public VertexReference(Part part, int index) { this.part = part; this.index = index; }
        }

        readonly struct BoundaryEdit
        {
            public readonly int index;
            public readonly Vector3 worldPosition;
            public readonly VertexReference weightSource;

            public BoundaryEdit(int index, Vector3 worldPosition,
                VertexReference weightSource)
            {
                this.index = index;
                this.worldPosition = worldPosition;
                this.weightSource = weightSource;
            }
        }

        readonly struct SeamRuntimeConfig
        {
            public readonly DDDDDSeamCorrespondenceMode correspondenceMode;
            public readonly int forcedShift;
            public readonly bool forcedReverse;
            public readonly float improvementRatio;
            public readonly bool trackLimb;
            public readonly float maximumTrackingCorrection;
            public readonly float maximumTrackingRotation;
            public readonly float minimumPcaAnisotropy;
            public readonly DDDDDSeamTransitionMode transitionMode;
            public readonly DDDDDSeamMeetingMode meetingMode;
            public readonly int transitionRings;
            public readonly float transitionRadius;
            public readonly bool smooth;
            public readonly int smoothingRings;
            public readonly bool planarize;
            public readonly float planarizeLimit;
            public readonly float maximumSnapDistance;
            public readonly bool syncBoundaryWeights;
            public readonly string ruleId;

            public SeamRuntimeConfig(DDDDDSeamConnectionRule rule, bool fallbackTrack,
                DDDDDSeamKind seam)
            {
                bool wrist = seam == DDDDDSeamKind.LeftWrist || seam == DDDDDSeamKind.RightWrist;
                bool ankle = seam == DDDDDSeamKind.LeftAnkle || seam == DDDDDSeamKind.RightAnkle;
                bool neck = seam == DDDDDSeamKind.Neck;
                correspondenceMode = rule?.correspondenceMode ?? DDDDDSeamCorrespondenceMode.Adaptive;
                forcedShift = rule?.forcedShift ?? 0;
                forcedReverse = rule != null && rule.forcedReverse;
                improvementRatio = rule == null ? SeamCorrespondenceImprovementRatio :
                    Mathf.Clamp01(rule.minimumImprovementRatio);
                trackLimb = fallbackTrack && (rule?.enableLimbTracking ?? (wrist || ankle));
                maximumTrackingCorrection = Mathf.Max(0f,
                    (rule?.maximumTrackingCorrectionMillimeters ?? 250f) * 0.001f);
                maximumTrackingRotation = Mathf.Max(0f,
                    rule?.maximumTrackingRotationDegrees ?? (wrist ? 25f : 20f));
                minimumPcaAnisotropy = Mathf.Max(0f,
                    rule?.minimumPcaAnisotropy ?? HandPcaMinimumAnisotropy);
                transitionMode = rule?.transitionMode ?? (neck
                    ? DDDDDSeamTransitionMode.TopologyRings
                    : wrist || ankle ? DDDDDSeamTransitionMode.SpatialRadius
                    : DDDDDSeamTransitionMode.None);
                meetingMode = rule?.meetingMode ?? DDDDDSeamMeetingMode.FirstPartAnchor;
                transitionRings = Mathf.Max(0, rule?.transitionRings ??
                    (neck ? NeckTransitionRings : SeamSmoothingRings));
                transitionRadius = Mathf.Max(0f,
                    (rule?.transitionRadiusMillimeters ?? (wrist ? 45f : ankle ? 60f : 0f)) * 0.001f);
                smooth = rule?.enableSmoothing ?? (neck || wrist || ankle);
                smoothingRings = Mathf.Max(0, rule?.smoothingRings ??
                    (neck ? NeckTransitionRings : SeamSmoothingRings));
                planarize = rule?.enablePlanarize ?? (wrist || ankle);
                planarizeLimit = Mathf.Max(0f,
                    (rule?.planarizeLimitMillimeters ??
                     (wrist ? WristFirstRowPlanarizeLimit * 1000f :
                      ankle ? AnkleFirstRowPlanarizeLimit * 1000f : 0f)) * 0.001f);
                maximumSnapDistance = Mathf.Max(0f,
                    (rule?.maximumSnapDistanceMillimeters ?? MaximumSeamSnapDistance * 1000f) * 0.001f);
                syncBoundaryWeights = rule?.syncBoundaryWeights ?? true;
                ruleId = rule?.ruleId ?? "fallback";
            }
        }

        static readonly (int anchor, int moving, DDDDDSeamKind seam, string label)[] SeamPairs =
        {
            (1, 2, DDDDDSeamKind.Neck, "颈部 Neck"),
            (3, 4, DDDDDSeamKind.Waist, "腰部 Waist"),
            (5, 6, DDDDDSeamKind.LeftWrist, "左手腕 Wrist"),
            (7, 8, DDDDDSeamKind.RightWrist, "右手腕 Wrist"),
            (9, 10, DDDDDSeamKind.LeftAnkle, "左脚踝 Ankle"),
            (11, 12, DDDDDSeamKind.RightAnkle, "右脚踝 Ankle"),
        };

        public static IEnumerator BuildOverFrames(GameObject subjectSkeletonPrefab, DDDDDSevenPartParts parts,
            RuntimeAnimatorController controller, string combination,
            Action<GameObject, DDDDDSevenPartBuildReport> completed)
        {
            ValidateInputs(subjectSkeletonPrefab, parts);
            LastSeamCorrespondenceSummary = "";
            LastSeamCorrespondenceRemapCount = 0;
            var stopwatch = Stopwatch.StartNew();
            var report = new DDDDDSevenPartBuildReport { combination = combination };
            GameObject root = null;
            bool handedOff = false;
            try
            {
            LastRuntimeProgress = combination + ":INSTANTIATE_SUBJECT:0ms";
            root = InstantiateSubject(subjectSkeletonPrefab);
            LastRuntimeProgress = combination + ":SUBJECT_READY:" + stopwatch.ElapsedMilliseconds + "ms";
            yield return null;

            LastRuntimeProgress = combination + ":BUILD_BONE_MAP:" + stopwatch.ElapsedMilliseconds + "ms";
            var boneMap = BuildBoneMap(root.transform);
            if (!boneMap.TryGetValue("hips", out Transform hips))
                throw new InvalidOperationException("五槽位主体骨架缺少 Hips。");
            var container = new GameObject("FiveSlotRuntimeParts");
            container.transform.SetParent(root.transform, false);
            yield return null;

            var sources = parts.ToArray();
            string[] labels = LabelsFor(parts);
            var renderers = new SkinnedMeshRenderer[sources.Length];
            for (int index = 0; index < renderers.Length; index++)
            {
                LastRuntimeProgress = combination + ":ATTACH_BEGIN:" + labels[index] + ":" +
                                      stopwatch.ElapsedMilliseconds + "ms";
                renderers[index] = Attach(sources[index], labels[index], container.transform, boneMap, hips,
                    out float skeletonScale, out float restCorrection);
                LastRuntimeProgress = combination + ":ATTACH_DONE:" + labels[index] + ":" +
                                      stopwatch.ElapsedMilliseconds + "ms";
                report.maximumSkeletonScaleDelta = Mathf.Max(report.maximumSkeletonScaleDelta, Mathf.Abs(1f - skeletonScale));
                report.maximumRestPoseCorrection = Mathf.Max(report.maximumRestPoseCorrection, restCorrection);
                yield return null;
            }

            float seamError = 0f;
            float smoothingDisplacement = 0f;
            float limbTrackingCorrection = 0f;
            LastRuntimeProgress = combination + ":ADJUST_BEGIN:" + stopwatch.ElapsedMilliseconds + "ms";
            report.maximumWardrobeAdjustment = ApplyAdjustmentRules(parts, renderers,
                out report.wardrobeAdjustmentSummary);
            LastRuntimeProgress = combination + ":ADJUST_DONE:" + stopwatch.ElapsedMilliseconds + "ms";
            yield return null;
            LastRuntimeProgress = combination + ":WELD_BEGIN:" + stopwatch.ElapsedMilliseconds + "ms";
            IEnumerator weld = WeldAllOverFrames(renderers, parts.seamRules, parts.seamColorRules,
                parts.trackLimbPosition,
                (error, smoothing, tracking) => { seamError = error; smoothingDisplacement = smoothing;
                    limbTrackingCorrection = tracking; });
            while (weld.MoveNext()) yield return weld.Current;
            LastRuntimeProgress = combination + ":WELD_DONE:" + stopwatch.ElapsedMilliseconds + "ms";
            report.maximumSeamError = seamError;
            report.maximumSeamSmoothingDisplacement = smoothingDisplacement;
            report.maximumLimbTrackingCorrection = limbTrackingCorrection;
            LastRuntimeProgress = combination + ":COMBINE_BEGIN:" + stopwatch.ElapsedMilliseconds + "ms";
            var combined = Combine(root, renderers, hips);
            LastRuntimeProgress = combination + ":COMBINE_DONE:" + stopwatch.ElapsedMilliseconds + "ms";
            yield return null;
            LastRuntimeProgress = combination + ":FINALIZE:" + stopwatch.ElapsedMilliseconds + "ms";
            FinishAnimator(root, subjectSkeletonPrefab, controller);
            ValidateResult(root, combined);
            stopwatch.Stop();
            PopulateReport(report, combined, stopwatch.ElapsedMilliseconds);
            LastRuntimeProgress = combination + ":COMPLETE";
            handedOff = true;
            completed?.Invoke(root, report);
            }
            finally
            {
                if (!handedOff && root != null)
                    DestroyGeneratedCharacter(root);
            }
        }

        public static GameObject Build(GameObject subjectSkeletonPrefab, DDDDDSevenPartParts parts,
            RuntimeAnimatorController controller, string combination, out DDDDDSevenPartBuildReport report)
        {
            ValidateInputs(subjectSkeletonPrefab, parts);
            LastSeamCorrespondenceSummary = "";
            LastSeamCorrespondenceRemapCount = 0;
            var stopwatch = Stopwatch.StartNew();
            report = new DDDDDSevenPartBuildReport { combination = combination };
            GameObject root = null;
            try
            {
                root = InstantiateSubject(subjectSkeletonPrefab);
                var boneMap = BuildBoneMap(root.transform);
                if (!boneMap.TryGetValue("hips", out Transform hips))
                    throw new InvalidOperationException("五槽位主体骨架缺少 Hips。");
                var container = new GameObject("FiveSlotRuntimeParts");
                container.transform.SetParent(root.transform, false);
                var sources = parts.ToArray();
                string[] labels = LabelsFor(parts);
                var renderers = new SkinnedMeshRenderer[sources.Length];
                for (int index = 0; index < renderers.Length; index++)
                {
                    renderers[index] = Attach(sources[index], labels[index], container.transform, boneMap, hips,
                        out float skeletonScale, out float restCorrection);
                    report.maximumSkeletonScaleDelta = Mathf.Max(report.maximumSkeletonScaleDelta, Mathf.Abs(1f - skeletonScale));
                    report.maximumRestPoseCorrection = Mathf.Max(report.maximumRestPoseCorrection, restCorrection);
                }
                report.maximumWardrobeAdjustment = ApplyAdjustmentRules(parts, renderers,
                    out report.wardrobeAdjustmentSummary);
                report.maximumSeamError = WeldAll(renderers, parts.seamRules, parts.seamColorRules,
                    parts.trackLimbPosition,
                    out float smoothingDisplacement, out float trackingCorrection);
                report.maximumSeamSmoothingDisplacement = smoothingDisplacement;
                report.maximumLimbTrackingCorrection = trackingCorrection;
                var combined = Combine(root, renderers, hips);
                FinishAnimator(root, subjectSkeletonPrefab, controller);
                ValidateResult(root, combined);
                stopwatch.Stop();
                PopulateReport(report, combined, stopwatch.ElapsedMilliseconds);
                return root;
            }
            catch
            {
                if (root != null) DestroyGeneratedCharacter(root);
                throw;
            }
        }

        static string[] LabelsFor(DDDDDSevenPartParts parts) => parts.UsesSplitLimbs
            ? new[] { "H_头部", "T_上衣", "GL_左手套", "GR_右手套", "P_裤子", "SL_左鞋", "SR_右鞋" }
            : new[] { "H_头部", "T_上衣", "G_手套", "P_裤子", "S_鞋子" };

        static GameObject InstantiateSubject(GameObject prefab)
        {
            var root = UnityEngine.Object.Instantiate(prefab);
            root.name = "五槽位完整换装角色";
            root.SetActive(false);
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            root.transform.localScale = Vector3.one;
            foreach (var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true)) renderer.enabled = false;
            foreach (var controller in root.GetComponentsInChildren<CharacterController>(true)) controller.enabled = false;
            foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour != null && behaviour.GetType().Name == "SimpleWASDController") behaviour.enabled = false;
            return root;
        }

        static SkinnedMeshRenderer Attach(GameObject prefab, string slot, Transform parent,
            Dictionary<string, Transform> targetBones, Transform targetHips,
            out float skeletonScale,
            out float maximumRestCorrection)
        {
            maximumRestCorrection = 0f;
            var temporary = UnityEngine.Object.Instantiate(prefab);
            temporary.SetActive(false);
            try
            {
                var candidates = temporary.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(value => value.enabled && value.sharedMesh != null).ToArray();
                if (candidates.Length != 1)
                    throw new InvalidOperationException($"{prefab.name} 必须且只能包含一个启用的蒙皮网格，当前={candidates.Length}。");
                var source = candidates[0];
                Transform sourceHips = source.bones.FirstOrDefault(value => value != null && NormalizeBoneName(value.name) == "hips");
                if (sourceHips == null) throw new InvalidOperationException(prefab.name + " 缺少来源 Hips。");
                skeletonScale = SkeletonScaleRatio(source.bones, targetBones, sourceHips, targetHips);

                var node = new GameObject(slot + "_" + source.name);
                node.transform.SetParent(parent, false);
                // The Blender preparation stage already places both outfits and all six canonical
                // seams in one shared model space. A second per-FBX Hips alignment would destroy
                // those exact coordinates because each separately exported FBX can contain a
                // slightly different armature bind matrix. Retarget weights by bone name, but keep
                // the authored shared model-space positions unchanged.
                Matrix4x4 sourceToTargetLocal = parent.worldToLocalMatrix * source.transform.localToWorldMatrix;
                node.transform.localPosition = Vector3.zero;
                node.transform.localRotation = Quaternion.identity;
                node.transform.localScale = Vector3.one;

                // Do not decompose a Blender FBX matrix into position/rotation/lossyScale here.
                // The imported matrix contains axis conversion/reflection; decomposition amplified
                // offsets by 100 on some separately exported slots. Bake that exact matrix into a
                // private mesh copy, then all five renderers share one identity transform.
                Transform[] mappedBones = source.bones.Select(bone =>
                {
                    string key = NormalizeBoneName(bone == null ? null : bone.name);
                    if (!targetBones.TryGetValue(key, out Transform mapped))
                        throw new InvalidOperationException($"主体缺少 {prefab.name} 使用的骨骼：{bone?.name}");
                    return mapped;
                }).ToArray();

                Mesh bakedMesh = UnityEngine.Object.Instantiate(source.sharedMesh);
                bakedMesh.name = source.sharedMesh.name + "_TargetSpace";
                Vector3[] bakedVertices = bakedMesh.vertices;
                Vector3[] bakedNormals = bakedMesh.normals;
                Vector4[] bakedTangents = bakedMesh.tangents;
                Matrix4x4 normalMatrix = sourceToTargetLocal.inverse.transpose;
                for (int index = 0; index < bakedVertices.Length; index++)
                {
                    bakedVertices[index] = sourceToTargetLocal.MultiplyPoint3x4(bakedVertices[index]);
                    if (bakedNormals.Length == bakedVertices.Length)
                        bakedNormals[index] = normalMatrix.MultiplyVector(bakedNormals[index]).normalized;
                    if (bakedTangents.Length == bakedVertices.Length)
                    {
                        Vector3 tangent = normalMatrix.MultiplyVector(new Vector3(
                            bakedTangents[index].x, bakedTangents[index].y, bakedTangents[index].z)).normalized;
                        bakedTangents[index] = new Vector4(tangent.x, tangent.y, tangent.z, bakedTangents[index].w);
                    }
                }
                bakedMesh.vertices = bakedVertices;
                if (bakedNormals.Length == bakedVertices.Length) bakedMesh.normals = bakedNormals;
                if (bakedTangents.Length == bakedVertices.Length) bakedMesh.tangents = bakedTangents;

                // Convert the source mesh from its original FBX bind matrices to
                // the one stable subject skeleton. Bone names alone are not enough:
                // the two outfits use different authored bind poses and armature
                // object matrices even though their hierarchy is identical.
                maximumRestCorrection = AdaptUsingBindPoses(bakedMesh,
                    source.sharedMesh.bindposes, sourceToTargetLocal,
                    node.transform, mappedBones);
                bakedMesh.RecalculateBounds();

                var renderer = node.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = bakedMesh;
                renderer.sharedMaterials = source.sharedMaterials;
                renderer.rootBone = targetHips;
                renderer.localBounds = bakedMesh.bounds;
                renderer.updateWhenOffscreen = true;
                renderer.bones = mappedBones;
                return renderer;
            }
            finally { UnityEngine.Object.DestroyImmediate(temporary); }
        }

        static float AdaptUsingBindPoses(Mesh mesh, Matrix4x4[] sourceBindposes,
            Matrix4x4 sourceToTarget, Transform meshTransform, Transform[] targetBones)
        {
            BoneWeight[] weights = mesh.boneWeights;
            Vector3[] vertices = mesh.vertices;
            if (sourceBindposes.Length != targetBones.Length || weights.Length != vertices.Length)
                throw new InvalidOperationException("DDDDD BindPose 适配输入不一致。");

            Matrix4x4 bakedToSource = sourceToTarget.inverse;
            var corrections = new Matrix4x4[targetBones.Length];
            var normalCorrections = new Matrix4x4[targetBones.Length];
            var targetBindposes = new Matrix4x4[targetBones.Length];
            for (int index = 0; index < targetBones.Length; index++)
            {
                if (targetBones[index] == null)
                    throw new InvalidOperationException("DDDDD BindPose 适配遇到空目标骨骼。");
                Matrix4x4 targetBindpose = targetBones[index].worldToLocalMatrix *
                                           meshTransform.localToWorldMatrix;
                targetBindposes[index] = targetBindpose;
                corrections[index] = targetBindpose.inverse * sourceBindposes[index] * bakedToSource;
                normalCorrections[index] = corrections[index].inverse.transpose;
                if (!Finite(targetBindposes[index]) || !Finite(corrections[index]) ||
                    !Finite(normalCorrections[index]))
                    throw new InvalidOperationException($"DDDDD BindPose {index} 产生非有限矩阵。");
            }

            Vector3[] normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            float maximum = 0f;
            for (int index = 0; index < vertices.Length; index++)
            {
                ValidateWeightIndices(weights[index], corrections.Length, index);
                Vector3 original = vertices[index];
                Vector3 adapted = WeightedPoint(original, weights[index], corrections);
                if (!Finite(adapted))
                    throw new InvalidOperationException($"DDDDD 顶点 {index} 的 BindPose 适配结果无效。");
                maximum = Mathf.Max(maximum, Vector3.Distance(original, adapted));
                vertices[index] = adapted;
                if (normals.Length == vertices.Length)
                    normals[index] = WeightedVector(normals[index], weights[index], normalCorrections).normalized;
                if (tangents.Length == vertices.Length)
                {
                    Vector3 tangent = WeightedVector(new Vector3(tangents[index].x,
                        tangents[index].y, tangents[index].z), weights[index], normalCorrections).normalized;
                    tangents[index] = new Vector4(tangent.x, tangent.y, tangent.z, tangents[index].w);
                }
            }
            mesh.vertices = vertices;
            if (normals.Length == vertices.Length) mesh.normals = normals;
            if (tangents.Length == vertices.Length) mesh.tangents = tangents;
            mesh.bindposes = targetBindposes;
            return maximum;
        }

        static Vector3 WeightedPoint(Vector3 value, BoneWeight weight, Matrix4x4[] matrices)
        {
            float total = WeightSum(weight);
            if (total <= 1e-8f) throw new InvalidOperationException("顶点没有有效骨骼权重。");
            return (matrices[weight.boneIndex0].MultiplyPoint3x4(value) * weight.weight0 +
                    matrices[weight.boneIndex1].MultiplyPoint3x4(value) * weight.weight1 +
                    matrices[weight.boneIndex2].MultiplyPoint3x4(value) * weight.weight2 +
                    matrices[weight.boneIndex3].MultiplyPoint3x4(value) * weight.weight3) / total;
        }

        static Vector3 WeightedVector(Vector3 value, BoneWeight weight, Matrix4x4[] matrices)
        {
            float total = WeightSum(weight);
            if (total <= 1e-8f) throw new InvalidOperationException("顶点没有有效骨骼权重。");
            return (matrices[weight.boneIndex0].MultiplyVector(value) * weight.weight0 +
                    matrices[weight.boneIndex1].MultiplyVector(value) * weight.weight1 +
                    matrices[weight.boneIndex2].MultiplyVector(value) * weight.weight2 +
                    matrices[weight.boneIndex3].MultiplyVector(value) * weight.weight3) / total;
        }

        static float WeightSum(BoneWeight weight) =>
            weight.weight0 + weight.weight1 + weight.weight2 + weight.weight3;

        static void ValidateWeightIndices(BoneWeight weight, int count, int vertexIndex)
        {
            if ((weight.weight0 > 0f && (weight.boneIndex0 < 0 || weight.boneIndex0 >= count)) ||
                (weight.weight1 > 0f && (weight.boneIndex1 < 0 || weight.boneIndex1 >= count)) ||
                (weight.weight2 > 0f && (weight.boneIndex2 < 0 || weight.boneIndex2 >= count)) ||
                (weight.weight3 > 0f && (weight.boneIndex3 < 0 || weight.boneIndex3 >= count)))
                throw new InvalidOperationException($"顶点 {vertexIndex} 引用了无效骨骼索引。");
        }

        static float SkeletonScaleRatio(Transform[] sourceBones, Dictionary<string, Transform> targetMap,
            Transform sourceHips, Transform targetHips)
        {
            string[] landmarks = { "head", "lefthand", "righthand", "leftfoot", "rightfoot" };
            var ratios = new List<float>();
            foreach (string landmark in landmarks)
            {
                Transform source = sourceBones.FirstOrDefault(value => value != null && NormalizeBoneName(value.name) == landmark);
                if (source == null || !targetMap.TryGetValue(landmark, out Transform target)) continue;
                float sourceDistance = Vector3.Distance(sourceHips.position, source.position);
                float targetDistance = Vector3.Distance(targetHips.position, target.position);
                if (sourceDistance > 1e-5f && targetDistance > 1e-5f) ratios.Add(targetDistance / sourceDistance);
            }
            if (ratios.Count == 0) return 1f;
            ratios.Sort();
            float ratio = ratios[ratios.Count / 2];
            if (!Finite(ratio) || ratio < 0.75f || ratio > 1.25f)
                throw new InvalidOperationException($"来源骨架比例异常：{ratio:F6}。FBX 必须已将最终尺寸烘焙为 Scale=1。");
            return ratio;
        }

        static float WeldAll(SkinnedMeshRenderer[] renderers, DDDDDSeamConnectionRule[] seamRules,
            DDDDDSeamColorRule[] seamColorRules,
            bool trackLimbPosition, out float maximumSmoothingDisplacement,
            out float maximumLimbTrackingCorrection)
        {
            var lookup = new Dictionary<(int role, int id), List<VertexReference>>();
            foreach (var renderer in renderers)
                RegisterWeldRenderer(renderer, lookup);
            float maximumError = 0f;
            maximumSmoothingDisplacement = 0f;
            maximumLimbTrackingCorrection = 0f;
            foreach (var pair in SeamPairs)
            {
                int count = ResolveSeamCount(lookup, pair.anchor, pair.moving, pair.label);
                string label = pair.label + count;
                SeamRuntimeConfig config = ResolveSeamConfig(seamRules, pair.seam, trackLimbPosition);
                maximumError = Mathf.Max(maximumError, WeldPair(lookup, pair.anchor, pair.moving,
                    count, label, config,
                    out float smoothing, out float tracking));
                maximumSmoothingDisplacement = Mathf.Max(maximumSmoothingDisplacement, smoothing);
                maximumLimbTrackingCorrection = Mathf.Max(maximumLimbTrackingCorrection, tracking);
            }
            ApplySeamColorRules(lookup, seamColorRules);
            FinalizeWeldMeshes(lookup);
            return maximumError;
        }

        static IEnumerator WeldAllOverFrames(SkinnedMeshRenderer[] renderers,
            DDDDDSeamConnectionRule[] seamRules,
            DDDDDSeamColorRule[] seamColorRules,
            bool trackLimbPosition, Action<float, float, float> completed)
        {
            var lookup = new Dictionary<(int role, int id), List<VertexReference>>();
            for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
            {
                LastRuntimeProgress = $"WELD_REGISTER_BEGIN:{rendererIndex + 1}/{renderers.Length}";
                RegisterWeldRenderer(renderers[rendererIndex], lookup);
                LastRuntimeProgress = $"WELD_REGISTER_DONE:{rendererIndex + 1}/{renderers.Length}";
                yield return null;
            }
            float maximumError = 0f;
            float maximumSmoothingDisplacement = 0f;
            float maximumLimbTrackingCorrection = 0f;
            for (int pairIndex = 0; pairIndex < SeamPairs.Length; pairIndex++)
            {
                var pair = SeamPairs[pairIndex];
                int count = ResolveSeamCount(lookup, pair.anchor, pair.moving, pair.label);
                string label = pair.label + count;
                SeamRuntimeConfig config = ResolveSeamConfig(seamRules, pair.seam, trackLimbPosition);
                LastRuntimeProgress = $"WELD_PAIR_BEGIN:{pairIndex + 1}/{SeamPairs.Length}:{label}";
                float pairError = 0f;
                float smoothing = 0f;
                float tracking = 0f;
                IEnumerator pairRoutine = WeldPairOverFrames(lookup, pair.anchor, pair.moving,
                    count, label, config,
                    (error, smooth, tracked) =>
                    {
                        pairError = error;
                        smoothing = smooth;
                        tracking = tracked;
                    });
                while (pairRoutine.MoveNext()) yield return pairRoutine.Current;
                maximumError = Mathf.Max(maximumError, pairError);
                maximumSmoothingDisplacement = Mathf.Max(maximumSmoothingDisplacement, smoothing);
                maximumLimbTrackingCorrection = Mathf.Max(maximumLimbTrackingCorrection, tracking);
                LastRuntimeProgress = $"WELD_PAIR_DONE:{pairIndex + 1}/{SeamPairs.Length}:{label}";
                yield return null;
            }
            LastRuntimeProgress = "SEAM_COLOR_BEGIN";
            ApplySeamColorRules(lookup, seamColorRules);
            LastRuntimeProgress = "SEAM_COLOR_DONE";
            yield return null;
            LastRuntimeProgress = "WELD_FINALIZE_BEGIN";
            FinalizeWeldMeshes(lookup);
            LastRuntimeProgress = "WELD_FINALIZE_DONE";
            yield return null;
            completed?.Invoke(maximumError, maximumSmoothingDisplacement, maximumLimbTrackingCorrection);
        }

        static void ApplySeamColorRules(
            Dictionary<(int role, int id), List<VertexReference>> lookup,
            IEnumerable<DDDDDSeamColorRule> rules)
        {
            if (rules == null) return;
            foreach (DDDDDSeamColorRule rule in rules
                         .Where(value => value != null && value.enabled &&
                                         value.mode == DDDDDSeamColorMode.SampledLinearMultiplier)
                         .OrderBy(value => value.priority))
            {
                int movingRole;
                switch (rule.seam)
                {
                    case DDDDDSeamKind.Neck: movingRole = 2; break;
                    case DDDDDSeamKind.LeftWrist: movingRole = 6; break;
                    case DDDDDSeamKind.RightWrist: movingRole = 8; break;
                    default:
                        UnityEngine.Debug.LogWarning($"DDDDD_SEAM_COLOR_SKIP rule={rule.ruleId} " +
                                                     $"unsupportedSeam={rule.seam}");
                        continue;
                }

                VertexReference[] boundary = lookup
                    .Where(item => item.Key.role == movingRole && item.Key.id > 0)
                    .SelectMany(item => item.Value)
                    .Distinct(new VertexReferenceComparer())
                    .ToArray();
                if (boundary.Length == 0)
                {
                    UnityEngine.Debug.LogWarning($"DDDDD_SEAM_COLOR_SKIP rule={rule.ruleId} " +
                                                 $"role={movingRole} boundary=0");
                    continue;
                }

                Color multiplier = rule.CorrectionMultiplier;
                int affected = 0;
                foreach (IGrouping<Part, VertexReference> group in boundary.GroupBy(value => value.part))
                {
                    Part part = group.Key;
                    Mesh mesh = part.mesh;
                    Color[] colors = Enumerable.Repeat(new Color(1f, 1f, 1f, 0f),
                        mesh.vertexCount).ToArray();
                    HashSet<int>[] adjacency = BuildVertexAdjacency(mesh);
                    var distances = new Dictionary<int, int>();
                    var frontier = new Queue<int>();
                    foreach (int index in group.Select(value => value.index).Distinct())
                    {
                        distances[index] = 0;
                        frontier.Enqueue(index);
                    }

                    int maximumRing = Mathf.Max(0, rule.transitionRings);
                    while (frontier.Count > 0)
                    {
                        int index = frontier.Dequeue();
                        int ring = distances[index];
                        if (ring >= maximumRing) continue;
                        foreach (int neighbour in adjacency[index])
                        {
                            if (distances.ContainsKey(neighbour)) continue;
                            distances[neighbour] = ring + 1;
                            frontier.Enqueue(neighbour);
                        }
                    }

                    foreach (var item in distances)
                    {
                        float falloff = 1f - item.Value / (float)(maximumRing + 1);
                        float weight = Mathf.Clamp01(rule.strength * falloff);
                        colors[item.Key] = new Color(multiplier.r, multiplier.g,
                            multiplier.b, weight);
                        affected++;
                    }
                    mesh.colors = colors;
                }

                UnityEngine.Debug.Log($"DDDDD_SEAM_COLOR_APPLIED rule={rule.ruleId} " +
                                      $"role={movingRole} vertices={affected} rings={rule.transitionRings} " +
                                      $"strength={rule.strength:F3} multiplier=" +
                                      $"({multiplier.r:F5},{multiplier.g:F5},{multiplier.b:F5}) " +
                                      $"sourceSamples={rule.sourceSampleCount} " +
                                      $"targetSamples={rule.targetSampleCount}");
            }
        }

        sealed class VertexReferenceComparer : IEqualityComparer<VertexReference>
        {
            public bool Equals(VertexReference x, VertexReference y) =>
                ReferenceEquals(x.part, y.part) && x.index == y.index;

            public int GetHashCode(VertexReference value) =>
                ((value.part == null ? 0 : value.part.GetHashCode()) * 397) ^ value.index;
        }

        static void RegisterWeldRenderer(SkinnedMeshRenderer renderer,
            Dictionary<(int role, int id), List<VertexReference>> lookup)
        {
            var ids = new List<Vector2>();
            renderer.sharedMesh.GetUVs(1, ids);
            if (ids.Count != renderer.sharedMesh.vertexCount)
                throw new InvalidOperationException($"{renderer.name} 缺少完整 UV2 接缝数据：UV2={ids.Count}，顶点={renderer.sharedMesh.vertexCount}。");
            // Attach already created a private _TargetSpace mesh for this build. Reusing it
            // avoids a second full mesh allocation for every slot before welding.
            var part = new Part { renderer = renderer, mesh = renderer.sharedMesh };
            var localIndices = new Dictionary<(int role, int id), List<int>>();
            for (int index = 0; index < ids.Count; index++)
            {
                int role = Mathf.RoundToInt(ids[index].x);
                int id = Mathf.RoundToInt(ids[index].y);
                if (role < 1 || role > 12 || id < 1) continue;
                if (!localIndices.TryGetValue((role, id), out List<int> indices))
                    localIndices[(role, id)] = indices = new List<int>();
                indices.Add(index);
                if (!lookup.TryGetValue((role, id), out var values))
                    lookup[(role, id)] = values = new List<VertexReference>();
                values.Add(new VertexReference(part, index));
            }

            // Unity may split one authored Blender vertex at UV/normal/tangent borders.
            // Such copies intentionally keep the same MODSEAM_ID and must all be edited.
            // Reject only a duplicated ID whose imported vertices are spatially different.
            Vector3[] vertices = renderer.sharedMesh.vertices;
            foreach (KeyValuePair<(int role, int id), List<int>> item in localIndices)
            {
                if (item.Value.Count < 2) continue;
                Vector3 first = vertices[item.Value[0]];
                float maximumSpread = item.Value.Max(index => Vector3.Distance(first, vertices[index]));
                if (maximumSpread > SeamSplitVertexTolerance)
                    throw new InvalidOperationException(
                        $"{renderer.name} 的 UV2 接缝 Role {item.Key.role}/ID {item.Key.id} 指向不同位置，" +
                        $"最大离散={maximumSpread:F7}m，允许={SeamSplitVertexTolerance:F7}m。");
            }
        }

        static int ResolveSeamCount(
            Dictionary<(int role, int id), List<VertexReference>> lookup,
            int anchorRole, int movingRole, string label)
        {
            return ResolveContiguousRolePairCount(lookup.Keys, anchorRole, movingRole, label);
        }

        static int ResolveContiguousRolePairCount(IEnumerable<(int role, int id)> keys,
            int anchorRole, int movingRole, string label)
        {
            int[] anchorIds = keys.Where(key => key.role == anchorRole).Select(key => key.id)
                .Distinct().OrderBy(id => id).ToArray();
            int[] movingIds = keys.Where(key => key.role == movingRole).Select(key => key.id)
                .Distinct().OrderBy(id => id).ToArray();
            if (anchorIds.Length < 3 || movingIds.Length < 3)
                throw new InvalidOperationException(
                    $"{label} 缺少完整接缝数据：Role {anchorRole}={anchorIds.Length}，" +
                    $"Role {movingRole}={movingIds.Length}。");
            if (!anchorIds.SequenceEqual(Enumerable.Range(1, anchorIds.Length)) ||
                !movingIds.SequenceEqual(Enumerable.Range(1, movingIds.Length)))
                throw new InvalidOperationException(
                    $"{label} 的接缝 ID 必须分别从 1 连续编号。");
            if (!anchorIds.SequenceEqual(movingIds))
                throw new InvalidOperationException(
                    $"{label} 两侧点数不一致：Role {anchorRole}={anchorIds.Length}，" +
                    $"Role {movingRole}={movingIds.Length}。");
            return anchorIds.Length;
        }

        static float TrackMovingPartBySeamFrame(
            Dictionary<(int role, int id), List<VertexReference>> lookup,
            int anchorRole, int movingRole, int count, string label,
            float maximumAllowedCorrection, float maximumRotation,
            float minimumPcaAnisotropy)
        {
            float maximumCorrection = 0f;
            Part[] movingParts = Enumerable.Range(1, count)
                .SelectMany(id => lookup[(movingRole, id)]).Select(value => value.part).Distinct().ToArray();
            foreach (Part part in movingParts)
            {
                var sourcePoints = new Vector3[count];
                var targetPoints = new Vector3[count];
                for (int id = 1; id <= count; id++)
                {
                    List<VertexReference> local = lookup[(movingRole, id)]
                        .Where(value => value.part == part).ToList();
                    if (local.Count == 0)
                        throw new InvalidOperationException($"{label} 的移动部件缺少接缝 ID {id}。");
                    sourcePoints[id - 1] = Average(local);
                    targetPoints[id - 1] = Average(lookup[(anchorRole, id)]);
                }

                Vector3 sourceCenter = sourcePoints.Aggregate(Vector3.zero, (sum, value) => sum + value) / count;
                Vector3 targetCenter = targetPoints.Aggregate(Vector3.zero, (sum, value) => sum + value) / count;
                float originalRms = RingRms(sourcePoints, targetPoints);
                bool isHand = movingRole == 6 || movingRole == 8;
                Quaternion frameRotation = Quaternion.identity;
                Vector3 sourceNormal = Vector3.zero;
                Vector3 targetNormal = Vector3.zero;
                bool boneGuided = isHand && TryBoneGuidedPcaRotation(lookup, anchorRole, movingRole,
                    sourcePoints, targetPoints, maximumRotation, minimumPcaAnisotropy,
                    out frameRotation, out sourceNormal, out targetNormal);
                if (!boneGuided)
                {
                    frameRotation = RingFrame(targetPoints) * Quaternion.Inverse(RingFrame(sourcePoints));
                    sourceNormal = RingPlaneNormal(sourcePoints);
                    targetNormal = RingPlaneNormal(targetPoints);
                    if (sourceNormal.sqrMagnitude > 1e-10f && targetNormal.sqrMagnitude > 1e-10f &&
                        Vector3.Dot(sourceNormal, targetNormal) < 0f)
                        sourceNormal = -sourceNormal;
                }
                frameRotation = Quaternion.RotateTowards(Quaternion.identity, frameRotation,
                    maximumRotation);
                float translatedRms = RingRms(sourcePoints, targetPoints, sourceCenter, targetCenter, Quaternion.identity);
                float rotatedRms = RingRms(sourcePoints, targetPoints, sourceCenter, targetCenter, frameRotation);

                Quaternion rotation = Quaternion.identity;
                bool useTransform = translatedRms + 1e-8f < originalRms;
                float selectedRms = useTransform ? translatedRms : originalRms;
                if (rotatedRms + 1e-8f < selectedRms)
                {
                    rotation = frameRotation;
                    selectedRms = rotatedRms;
                    useTransform = true;
                }
                if (isHand && TryDeterministicRobustRotation(sourcePoints, targetPoints,
                    sourceCenter, targetCenter, sourceNormal, targetNormal, out Quaternion robustRotation))
                {
                    robustRotation = Quaternion.RotateTowards(Quaternion.identity, robustRotation,
                        maximumRotation);
                    float robustRms = RingRms(sourcePoints, targetPoints,
                        sourceCenter, targetCenter, robustRotation);
                    if (robustRms + 1e-8f < selectedRms)
                    {
                        rotation = robustRotation;
                        selectedRms = robustRms;
                        useTransform = true;
                    }
                }
                if (!useTransform) continue;

                Mesh mesh = part.mesh;
                Vector3[] vertices = mesh.vertices;
                Vector3[] normals = mesh.normals;
                Vector4[] tangents = mesh.tangents;
                for (int index = 0; index < vertices.Length; index++)
                {
                    Vector3 world = part.renderer.transform.TransformPoint(vertices[index]);
                    Vector3 tracked = targetCenter + rotation * (world - sourceCenter);
                    maximumCorrection = Mathf.Max(maximumCorrection, Vector3.Distance(world, tracked));
                    vertices[index] = part.renderer.transform.InverseTransformPoint(tracked);
                    if (normals.Length == vertices.Length)
                    {
                        Vector3 worldNormal = part.renderer.transform.TransformDirection(normals[index]);
                        normals[index] = part.renderer.transform.InverseTransformDirection(rotation * worldNormal).normalized;
                    }
                    if (tangents.Length == vertices.Length)
                    {
                        Vector3 worldTangent = part.renderer.transform.TransformDirection(new Vector3(
                            tangents[index].x, tangents[index].y, tangents[index].z));
                        Vector3 localTangent = part.renderer.transform.InverseTransformDirection(
                            rotation * worldTangent).normalized;
                        tangents[index] = new Vector4(localTangent.x, localTangent.y, localTangent.z, tangents[index].w);
                    }
                }
                if (maximumCorrection > maximumAllowedCorrection)
                    throw new InvalidOperationException($"{label} 接缝坐标架追踪位移异常：{maximumCorrection:F6}m。");
                mesh.vertices = vertices;
                if (normals.Length == vertices.Length) mesh.normals = normals;
                if (tangents.Length == vertices.Length) mesh.tangents = tangents;
                mesh.RecalculateBounds();
            }
            return maximumCorrection;
        }

        static bool TryBoneGuidedPcaRotation(
            Dictionary<(int role, int id), List<VertexReference>> lookup,
            int anchorRole, int movingRole, IReadOnlyList<Vector3> source,
            IReadOnlyList<Vector3> target, float maximumRotation,
            float minimumPcaAnisotropy, out Quaternion rotation,
            out Vector3 sourceNormal, out Vector3 targetNormal)
        {
            rotation = Quaternion.identity;
            sourceNormal = RingPlaneNormal(source);
            targetNormal = RingPlaneNormal(target);
            string forearmName = movingRole == 6 ? "leftforearm" : "rightforearm";
            string handName = movingRole == 6 ? "lefthand" : "righthand";
            Part[] parts = lookup[(anchorRole, 1)].Select(value => value.part)
                .Concat(lookup[(movingRole, 1)].Select(value => value.part)).Distinct().ToArray();
            Transform forearm = FindMappedBone(parts, forearmName);
            Transform hand = FindMappedBone(parts, handName);
            if (forearm == null || hand == null) return false;
            Vector3 boneAxis = hand.position - forearm.position;
            if (boneAxis.sqrMagnitude < 1e-10f || sourceNormal.sqrMagnitude < 1e-10f ||
                targetNormal.sqrMagnitude < 1e-10f)
                return false;
            boneAxis.Normalize();
            if (Vector3.Dot(targetNormal, boneAxis) < 0f) targetNormal = -targetNormal;
            if (Vector3.Dot(sourceNormal, boneAxis) < 0f) sourceNormal = -sourceNormal;

            // The skeleton supplies the stable cut-plane normal.  Ring geometry contributes a
            // small correction without being allowed to turn a nearly circular wrist sideways.
            targetNormal = (boneAxis * 0.80f + targetNormal * 0.20f).normalized;
            Quaternion normalRotation = Quaternion.FromToRotation(sourceNormal, targetNormal);
            Vector3 sourceCenter = source.Aggregate(Vector3.zero, (sum, value) => sum + value) / source.Count;
            Vector3 targetCenter = target.Aggregate(Vector3.zero, (sum, value) => sum + value) / target.Count;
            Vector3 sourceTangent = PrincipalRingTangent(source, sourceCenter, sourceNormal,
                minimumPcaAnisotropy, out _);
            Vector3 targetTangent = PrincipalRingTangent(target, targetCenter, targetNormal,
                minimumPcaAnisotropy, out _);
            Vector3 rotatedSourceTangent = Vector3.ProjectOnPlane(
                normalRotation * sourceTangent, targetNormal);
            if (rotatedSourceTangent.sqrMagnitude < 1e-10f || targetTangent.sqrMagnitude < 1e-10f)
            {
                rotation = Quaternion.RotateTowards(Quaternion.identity, normalRotation,
                    maximumRotation);
                return true;
            }
            rotatedSourceTangent.Normalize();
            targetTangent.Normalize();
            float twist = Vector3.SignedAngle(rotatedSourceTangent, targetTangent, targetNormal);
            rotation = Quaternion.AngleAxis(twist, targetNormal) * normalRotation;
            rotation = Quaternion.RotateTowards(Quaternion.identity, rotation,
                maximumRotation);
            return Finite(rotation.x) && Finite(rotation.y) && Finite(rotation.z) && Finite(rotation.w);
        }

        static Transform FindMappedBone(IEnumerable<Part> parts, string normalizedName)
        {
            foreach (Part part in parts)
            {
                Transform found = part.renderer.bones.FirstOrDefault(value => value != null &&
                    NormalizeBoneName(value.name) == normalizedName);
                if (found != null) return found;
            }
            return null;
        }

        static Vector3 RingPlaneNormal(IReadOnlyList<Vector3> points)
        {
            Vector3 center = points.Aggregate(Vector3.zero, (sum, value) => sum + value) / points.Count;
            Vector3 normal = Vector3.zero;
            for (int index = 0; index < points.Count; index++)
                normal += Vector3.Cross(points[index] - center,
                    points[(index + 1) % points.Count] - center);
            return normal.sqrMagnitude < 1e-10f ? Vector3.zero : normal.normalized;
        }

        static Vector3 PrincipalRingTangent(IReadOnlyList<Vector3> points,
            Vector3 center, Vector3 normal, float minimumAnisotropy, out float anisotropy)
        {
            Vector3 fallback = Vector3.ProjectOnPlane(points[0] - center, normal);
            if (fallback.sqrMagnitude < 1e-10f)
                fallback = points.Select(value => Vector3.ProjectOnPlane(value - center, normal))
                    .OrderByDescending(value => value.sqrMagnitude).FirstOrDefault();
            if (fallback.sqrMagnitude < 1e-10f)
            {
                anisotropy = 0f;
                return Vector3.right;
            }
            Vector3 axisX = fallback.normalized;
            Vector3 axisY = Vector3.Cross(normal, axisX).normalized;
            double xx = 0.0;
            double xy = 0.0;
            double yy = 0.0;
            foreach (Vector3 point in points)
            {
                Vector3 value = point - center;
                double x = Vector3.Dot(value, axisX);
                double y = Vector3.Dot(value, axisY);
                xx += x * x;
                xy += x * y;
                yy += y * y;
            }
            double trace = xx + yy;
            double spread = Math.Sqrt(Math.Max(0.0, (xx - yy) * (xx - yy) + 4.0 * xy * xy));
            anisotropy = trace <= 1e-12 ? 0f : (float)(spread / trace);
            if (anisotropy < minimumAnisotropy) return axisX;
            double angle = 0.5 * Math.Atan2(2.0 * xy, xx - yy);
            Vector3 result = axisX * (float)Math.Cos(angle) + axisY * (float)Math.Sin(angle);
            if (Vector3.Dot(result, fallback) < 0f) result = -result;
            return result.normalized;
        }

        static bool TryDeterministicRobustRotation(IReadOnlyList<Vector3> source,
            IReadOnlyList<Vector3> target, Vector3 sourceCenter, Vector3 targetCenter,
            Vector3 sourceNormal, Vector3 targetNormal, out Quaternion rotation)
        {
            rotation = Quaternion.identity;
            if (source.Count != target.Count || source.Count < 3) return false;
            int[] all = Enumerable.Range(0, source.Count).ToArray();
            Quaternion first = SolveBestFitRotation(source, target, sourceCenter, targetCenter, all);
            if (!ValidNormalAlignment(first, sourceNormal, targetNormal)) return false;
            int keep = Mathf.Clamp(Mathf.CeilToInt(source.Count * RobustFitKeepRatio), 3, source.Count);
            int[] inliers = all.OrderBy(index =>
                (first * (source[index] - sourceCenter) - (target[index] - targetCenter)).sqrMagnitude)
                .Take(keep).ToArray();
            Quaternion refined = SolveBestFitRotation(source, target,
                sourceCenter, targetCenter, inliers);
            if (!ValidNormalAlignment(refined, sourceNormal, targetNormal)) refined = first;
            float firstRms = RingRms(source, target, sourceCenter, targetCenter, first);
            float refinedRms = RingRms(source, target, sourceCenter, targetCenter, refined);
            rotation = refinedRms <= firstRms ? refined : first;
            return Finite(rotation.x) && Finite(rotation.y) && Finite(rotation.z) && Finite(rotation.w);
        }

        static bool ValidNormalAlignment(Quaternion rotation, Vector3 sourceNormal, Vector3 targetNormal)
        {
            if (sourceNormal.sqrMagnitude < 1e-10f || targetNormal.sqrMagnitude < 1e-10f) return true;
            if (Vector3.Dot(sourceNormal, targetNormal) < 0f) sourceNormal = -sourceNormal;
            return Vector3.Angle(rotation * sourceNormal, targetNormal) <= 12f;
        }

        // Horn's quaternion form is mathematically equivalent to the rotational part of Kabsch/SVD.
        // A fixed Jacobi eigensolver keeps the result deterministic and allocation-free for Wrist64.
        static Quaternion SolveBestFitRotation(IReadOnlyList<Vector3> source,
            IReadOnlyList<Vector3> target, Vector3 sourceCenter, Vector3 targetCenter,
            IReadOnlyList<int> indices)
        {
            double sxx = 0.0, sxy = 0.0, sxz = 0.0;
            double syx = 0.0, syy = 0.0, syz = 0.0;
            double szx = 0.0, szy = 0.0, szz = 0.0;
            foreach (int index in indices)
            {
                Vector3 p = source[index] - sourceCenter;
                Vector3 q = target[index] - targetCenter;
                sxx += p.x * q.x; sxy += p.x * q.y; sxz += p.x * q.z;
                syx += p.y * q.x; syy += p.y * q.y; syz += p.y * q.z;
                szx += p.z * q.x; szy += p.z * q.y; szz += p.z * q.z;
            }
            var matrix = new double[4, 4];
            matrix[0, 0] = sxx + syy + szz;
            matrix[0, 1] = matrix[1, 0] = syz - szy;
            matrix[0, 2] = matrix[2, 0] = szx - sxz;
            matrix[0, 3] = matrix[3, 0] = sxy - syx;
            matrix[1, 1] = sxx - syy - szz;
            matrix[1, 2] = matrix[2, 1] = sxy + syx;
            matrix[1, 3] = matrix[3, 1] = szx + sxz;
            matrix[2, 2] = -sxx + syy - szz;
            matrix[2, 3] = matrix[3, 2] = syz + szy;
            matrix[3, 3] = -sxx - syy + szz;
            double[] eigen = LargestSymmetricEigenvector(matrix);
            var result = new Quaternion((float)eigen[1], (float)eigen[2],
                (float)eigen[3], (float)eigen[0]);
            float lengthSquared = result.x * result.x + result.y * result.y +
                                  result.z * result.z + result.w * result.w;
            return lengthSquared < 1e-12f ? Quaternion.identity : result.normalized;
        }

        static double[] LargestSymmetricEigenvector(double[,] matrix)
        {
            var vectors = new double[4, 4];
            for (int index = 0; index < 4; index++) vectors[index, index] = 1.0;
            for (int sweep = 0; sweep < 32; sweep++)
            {
                int p = 0;
                int q = 1;
                double largest = Math.Abs(matrix[p, q]);
                for (int row = 0; row < 4; row++)
                    for (int column = row + 1; column < 4; column++)
                    {
                        double value = Math.Abs(matrix[row, column]);
                        if (value <= largest) continue;
                        largest = value;
                        p = row;
                        q = column;
                    }
                if (largest < 1e-14) break;
                double angle = 0.5 * Math.Atan2(2.0 * matrix[p, q],
                    matrix[q, q] - matrix[p, p]);
                double cosine = Math.Cos(angle);
                double sine = Math.Sin(angle);
                double app = matrix[p, p];
                double aqq = matrix[q, q];
                double apq = matrix[p, q];
                for (int index = 0; index < 4; index++)
                {
                    if (index == p || index == q) continue;
                    double aip = matrix[index, p];
                    double aiq = matrix[index, q];
                    matrix[index, p] = matrix[p, index] = cosine * aip - sine * aiq;
                    matrix[index, q] = matrix[q, index] = sine * aip + cosine * aiq;
                }
                matrix[p, p] = cosine * cosine * app - 2.0 * sine * cosine * apq + sine * sine * aqq;
                matrix[q, q] = sine * sine * app + 2.0 * sine * cosine * apq + cosine * cosine * aqq;
                matrix[p, q] = matrix[q, p] = 0.0;
                for (int index = 0; index < 4; index++)
                {
                    double vip = vectors[index, p];
                    double viq = vectors[index, q];
                    vectors[index, p] = cosine * vip - sine * viq;
                    vectors[index, q] = sine * vip + cosine * viq;
                }
            }
            int largestIndex = 0;
            for (int index = 1; index < 4; index++)
                if (matrix[index, index] > matrix[largestIndex, largestIndex]) largestIndex = index;
            var result = new double[4];
            double length = 0.0;
            for (int index = 0; index < 4; index++)
            {
                result[index] = vectors[index, largestIndex];
                length += result[index] * result[index];
            }
            length = Math.Sqrt(length);
            if (length < 1e-14) return new[] { 1.0, 0.0, 0.0, 0.0 };
            for (int index = 0; index < 4; index++) result[index] /= length;
            return result;
        }

        static float RingRms(IReadOnlyList<Vector3> source, IReadOnlyList<Vector3> target)
        {
            float squared = 0f;
            for (int index = 0; index < source.Count; index++)
                squared += (source[index] - target[index]).sqrMagnitude;
            return Mathf.Sqrt(squared / source.Count);
        }

        static float RingRms(IReadOnlyList<Vector3> source, IReadOnlyList<Vector3> target,
            Vector3 sourceCenter, Vector3 targetCenter, Quaternion rotation)
        {
            float squared = 0f;
            for (int index = 0; index < source.Count; index++)
            {
                Vector3 tracked = targetCenter + rotation * (source[index] - sourceCenter);
                squared += (tracked - target[index]).sqrMagnitude;
            }
            return Mathf.Sqrt(squared / source.Count);
        }

        static Quaternion RingFrame(IReadOnlyList<Vector3> points)
        {
            Vector3 center = points.Aggregate(Vector3.zero, (sum, value) => sum + value) / points.Count;
            Vector3 radial = points[0] - center;
            if (radial.sqrMagnitude < 1e-10f)
                radial = points.OrderByDescending(value => (value - center).sqrMagnitude).First() - center;
            Vector3 normal = RingPlaneNormal(points);
            if (normal.sqrMagnitude < 1e-10f)
                return Quaternion.identity;
            radial = Vector3.ProjectOnPlane(radial, normal);
            if (radial.sqrMagnitude < 1e-10f) return Quaternion.identity;
            return Quaternion.LookRotation(normal, radial.normalized);
        }

        static float WeldPair(Dictionary<(int role, int id), List<VertexReference>> lookup,
            int anchorRole, int movingRole, int count, string label, SeamRuntimeConfig config,
            out float maximumSmoothingDisplacement,
            out float maximumLimbTrackingCorrection)
        {
            float maximumError = PrepareWeldPair(lookup, anchorRole, movingRole, count, label,
                config, out maximumLimbTrackingCorrection);
            maximumSmoothingDisplacement = 0f;

            bool requiresBlend = maximumError > 1e-5f || maximumLimbTrackingCorrection > 1e-5f;
            if (requiresBlend && config.transitionMode != DDDDDSeamTransitionMode.None)
            {
                if (DeformMovingSide(config))
                {
                    if (config.transitionMode == DDDDDSeamTransitionMode.TopologyRings)
                        BlendMovingTransitionTopologyBand(lookup, anchorRole, movingRole, count,
                            config.transitionRings, MeetingRetention(config), BlendTransitionWeights(config));
                    else
                        BlendMovingTransitionBand(lookup, anchorRole, movingRole, count,
                            config.transitionRadius, MeetingRetention(config), BlendTransitionWeights(config));
                }
                if (DeformAnchorSide(config))
                {
                    if (config.transitionMode == DDDDDSeamTransitionMode.TopologyRings)
                        BlendMovingTransitionTopologyBand(lookup, movingRole, anchorRole, count,
                            config.transitionRings, AnchorRetention(config), BlendTransitionWeights(config));
                    else
                        BlendMovingTransitionBand(lookup, movingRole, anchorRole, count,
                            config.transitionRadius, AnchorRetention(config), BlendTransitionWeights(config));
                }
            }
            if (requiresBlend && config.smooth && config.smoothingRings > 0)
            {
                if (DeformMovingSide(config))
                    maximumSmoothingDisplacement = SmoothSeamTopologyBand(
                        lookup, movingRole, count, config.smoothingRings);
                if (DeformAnchorSide(config))
                    maximumSmoothingDisplacement = Mathf.Max(maximumSmoothingDisplacement,
                        SmoothSeamTopologyBand(lookup, anchorRole, count, config.smoothingRings));
            }
            if (requiresBlend && config.planarize && config.planarizeLimit > 0f)
            {
                if (DeformMovingSide(config))
                    PlanarizeFirstTransitionRows(lookup, anchorRole, movingRole, count,
                        config.planarizeLimit);
                if (DeformAnchorSide(config))
                    PlanarizeFirstTransitionRows(lookup, movingRole, anchorRole, count,
                        config.planarizeLimit);
            }
            SnapWeldBoundary(lookup, anchorRole, movingRole, count, config);
            return maximumError;
        }

        static IEnumerator WeldPairOverFrames(
            Dictionary<(int role, int id), List<VertexReference>> lookup,
            int anchorRole, int movingRole, int count, string label, SeamRuntimeConfig config,
            Action<float, float, float> completed)
        {
            float maximumError = PrepareWeldPair(lookup, anchorRole, movingRole, count, label,
                config, out float tracking);
            LastRuntimeProgress = "WELD_PAIR_TRACK_DONE:" + label;
            yield return null;

            float smoothing = 0f;
            bool requiresBlend = maximumError > 1e-5f || tracking > 1e-5f;
            if (requiresBlend && config.transitionMode != DDDDDSeamTransitionMode.None)
            {
                if (DeformMovingSide(config))
                {
                    if (config.transitionMode == DDDDDSeamTransitionMode.TopologyRings)
                        BlendMovingTransitionTopologyBand(lookup, anchorRole, movingRole, count,
                            config.transitionRings, MeetingRetention(config), BlendTransitionWeights(config));
                    else
                        BlendMovingTransitionBand(lookup, anchorRole, movingRole, count,
                            config.transitionRadius, MeetingRetention(config), BlendTransitionWeights(config));
                }
                if (DeformAnchorSide(config))
                {
                    if (config.transitionMode == DDDDDSeamTransitionMode.TopologyRings)
                        BlendMovingTransitionTopologyBand(lookup, movingRole, anchorRole, count,
                            config.transitionRings, AnchorRetention(config), BlendTransitionWeights(config));
                    else
                        BlendMovingTransitionBand(lookup, movingRole, anchorRole, count,
                            config.transitionRadius, AnchorRetention(config), BlendTransitionWeights(config));
                }
                LastRuntimeProgress = "WELD_PAIR_TRANSITION_DONE:" + label;
                yield return null;
            }
            if (requiresBlend && config.smooth && config.smoothingRings > 0)
            {
                if (DeformMovingSide(config))
                    smoothing = SmoothSeamTopologyBand(
                        lookup, movingRole, count, config.smoothingRings);
                if (DeformAnchorSide(config))
                    smoothing = Mathf.Max(smoothing, SmoothSeamTopologyBand(
                        lookup, anchorRole, count, config.smoothingRings));
                LastRuntimeProgress = "WELD_PAIR_SMOOTH_DONE:" + label;
                yield return null;
            }
            if (requiresBlend && config.planarize && config.planarizeLimit > 0f)
            {
                if (DeformMovingSide(config))
                    PlanarizeFirstTransitionRows(lookup, anchorRole, movingRole, count,
                        config.planarizeLimit);
                if (DeformAnchorSide(config))
                    PlanarizeFirstTransitionRows(lookup, movingRole, anchorRole, count,
                        config.planarizeLimit);
                LastRuntimeProgress = "WELD_PAIR_PLANARIZE_DONE:" + label;
                yield return null;
            }

            SnapWeldBoundary(lookup, anchorRole, movingRole, count, config);
            LastRuntimeProgress = "WELD_PAIR_SNAP_DONE:" + label;
            yield return null;
            completed?.Invoke(maximumError, smoothing, tracking);
        }

        static float PrepareWeldPair(Dictionary<(int role, int id), List<VertexReference>> lookup,
            int anchorRole, int movingRole, int count, string label, SeamRuntimeConfig config,
            out float maximumLimbTrackingCorrection)
        {
            for (int id = 1; id <= count; id++)
                if (!lookup.ContainsKey((anchorRole, id)) || !lookup.ContainsKey((movingRole, id)))
                    throw new InvalidOperationException($"{label} 缺少接缝 ID {id}（Role {anchorRole}/{movingRole}）。");

            // Blender only owns topology count/order. Some legacy seven-part exports copied
            // the exact ankle template coordinates to every outfit, so those coordinates no
            // longer describe the selected pants or shoe. Reconstruct a pair-specific cut
            // plane from the first real topology row on both sides before tracking the shoe.
            if (movingRole == 10 || movingRole == 12)
                AdaptAnklePlaneToSelectedGeometry(lookup, anchorRole, movingRole, count);

            // Blender guarantees an ordered closed loop, but different meshes may use
            // another start vertex or the opposite traversal direction. Resolve this
            // discrete mapping before any spatial tracking or boundary snapping.
            // Every independently exported side can start at another vertex or
            // traverse the same physical ring in the opposite direction. This is
            // also true for recovered neck/waist boundaries, not only limbs.
            ResolveCyclicSeamCorrespondence(lookup, anchorRole, movingRole, count, config);

            maximumLimbTrackingCorrection = 0f;
            if (config.trackLimb)
            {
                int trackingTargetRole = anchorRole;
                int trackingMovingRole = movingRole;
                if (config.meetingMode == DDDDDSeamMeetingMode.SecondPartAnchor)
                {
                    trackingTargetRole = movingRole;
                    trackingMovingRole = anchorRole;
                }
                maximumLimbTrackingCorrection = TrackMovingPartBySeamFrame(lookup,
                    trackingTargetRole, trackingMovingRole, count, label,
                    config.maximumTrackingCorrection, config.maximumTrackingRotation,
                    config.minimumPcaAnisotropy);
            }

            float maximumError = 0f;
            for (int id = 1; id <= count; id++)
            {
                Vector3 target = Average(lookup[(anchorRole, id)]);
                foreach (var moving in lookup[(movingRole, id)])
                    maximumError = Mathf.Max(maximumError, Vector3.Distance(World(moving), target));
            }
            if (maximumError > config.maximumSnapDistance)
                throw new InvalidOperationException($"{label} 初始误差 {maximumError:F7}m 超过 {config.maximumSnapDistance:F7}m。");
            return maximumError;
        }

        static SeamRuntimeConfig ResolveSeamConfig(DDDDDSeamConnectionRule[] rules,
            DDDDDSeamKind seam, bool fallbackTrack)
        {
            DDDDDSeamConnectionRule selected = (rules ?? Array.Empty<DDDDDSeamConnectionRule>())
                .Where(rule => rule != null && rule.enabled && rule.seam == seam)
                .OrderByDescending(rule => rule.priority)
                .ThenBy(rule => rule.ruleId, StringComparer.Ordinal)
                .FirstOrDefault();
            var config = new SeamRuntimeConfig(selected, fallbackTrack, seam);
            UnityEngine.Debug.Log($"WARDROBE_SEAM_RULE seam={seam},rule={config.ruleId}," +
                                  $"mapping={config.correspondenceMode},tracking={config.trackLimb}," +
                                  $"transition={config.transitionMode},meeting={config.meetingMode}," +
                                  $"smooth={config.smooth}");
            return config;
        }

        static float MeetingRetention(SeamRuntimeConfig config) =>
            config.meetingMode == DDDDDSeamMeetingMode.SecondPartAnchor ? 1f :
            config.meetingMode == DDDDDSeamMeetingMode.SymmetricMidpoint ? 0.5f : 0f;

        static float AnchorRetention(SeamRuntimeConfig config) =>
            config.meetingMode == DDDDDSeamMeetingMode.SymmetricMidpoint ? 0.5f : 0f;

        static bool DeformMovingSide(SeamRuntimeConfig config) =>
            config.meetingMode != DDDDDSeamMeetingMode.SecondPartAnchor;

        static bool DeformAnchorSide(SeamRuntimeConfig config) =>
            config.meetingMode != DDDDDSeamMeetingMode.FirstPartAnchor;

        static bool BlendTransitionWeights(SeamRuntimeConfig config) =>
            config.syncBoundaryWeights;

        static void AdaptAnklePlaneToSelectedGeometry(
            Dictionary<(int role, int id), List<VertexReference>> lookup,
            int anchorRole, int movingRole, int count)
        {
            Vector3[] anchorRing = Enumerable.Range(1, count)
                .Select(id => Average(lookup[(anchorRole, id)])).ToArray();
            Vector3 center = anchorRing.Aggregate(Vector3.zero, (sum, value) => sum + value) / count;
            Vector3 normal = RingPlaneNormal(anchorRing);
            if (normal.sqrMagnitude < 1e-10f) return;

            List<float> anchorDepths = AdjacentRingDepths(lookup, anchorRole, count, center, normal);
            List<float> movingDepths = AdjacentRingDepths(lookup, movingRole, count, center, normal);
            if (anchorDepths.Count < 3 || movingDepths.Count < 3) return;

            float anchorDepth = Median(anchorDepths);
            float movingDepth = Median(movingDepths);
            // The two first rows must lie on opposite sides of a valid cut. If winding makes
            // both depths share a sign, the fixed boundary is safer than inventing a plane.
            if (anchorDepth * movingDepth >= 0f) return;
            float offset = Mathf.Clamp((anchorDepth + movingDepth) * 0.5f,
                -AnkleAdaptivePlaneMaximumOffset, AnkleAdaptivePlaneMaximumOffset);
            if (Mathf.Abs(offset) < 1e-6f) return;

            var edits = new Dictionary<Part, HashSet<int>>();
            foreach (int role in new[] { anchorRole, movingRole })
                for (int id = 1; id <= count; id++)
                    foreach (VertexReference reference in lookup[(role, id)])
                    {
                        if (!edits.TryGetValue(reference.part, out HashSet<int> indices))
                            edits[reference.part] = indices = new HashSet<int>();
                        indices.Add(reference.index);
                    }
            foreach (var edit in edits)
            {
                Vector3[] vertices = edit.Key.mesh.vertices;
                foreach (int index in edit.Value)
                {
                    Vector3 world = edit.Key.renderer.transform.TransformPoint(vertices[index]);
                    vertices[index] = edit.Key.renderer.transform.InverseTransformPoint(world + normal * offset);
                }
                edit.Key.mesh.vertices = vertices;
                edit.Key.mesh.RecalculateBounds();
            }
        }

        static List<float> AdjacentRingDepths(
            Dictionary<(int role, int id), List<VertexReference>> lookup,
            int role, int count, Vector3 center, Vector3 normal)
        {
            var result = new List<float>();
            Part[] parts = Enumerable.Range(1, count).SelectMany(id => lookup[(role, id)])
                .Select(reference => reference.part).Distinct().ToArray();
            foreach (Part part in parts)
            {
                var boundary = new HashSet<int>(Enumerable.Range(1, count)
                    .SelectMany(id => lookup[(role, id)])
                    .Where(reference => reference.part == part)
                    .Select(reference => reference.index));
                HashSet<int>[] adjacency = BuildVertexAdjacency(part.mesh);
                Vector3[] vertices = part.mesh.vertices;
                foreach (int index in boundary)
                    foreach (int neighbour in adjacency[index])
                    {
                        if (boundary.Contains(neighbour)) continue;
                        Vector3 world = part.renderer.transform.TransformPoint(vertices[neighbour]);
                        result.Add(Vector3.Dot(world - center, normal));
                    }
            }
            return result;
        }

        static float Median(List<float> values)
        {
            values.Sort();
            int middle = values.Count / 2;
            return values.Count % 2 == 0
                ? (values[middle - 1] + values[middle]) * 0.5f
                : values[middle];
        }

        static void PlanarizeFirstTransitionRows(
            Dictionary<(int role, int id), List<VertexReference>> lookup,
            int anchorRole, int movingRole, int count, float maximumCorrection)
        {
            PlanarizeRoleFirstRow(lookup, anchorRole, count, maximumCorrection);
            PlanarizeRoleFirstRow(lookup, movingRole, count, maximumCorrection);
        }

        static void PlanarizeRoleFirstRow(
            Dictionary<(int role, int id), List<VertexReference>> lookup,
            int role, int count, float maximumCorrection)
        {
            Part[] parts = Enumerable.Range(1, count)
                .SelectMany(id => lookup[(role, id)])
                .Select(reference => reference.part).Distinct().ToArray();
            foreach (Part part in parts)
            {
                var seam = new HashSet<int>(Enumerable.Range(1, count)
                    .SelectMany(id => lookup[(role, id)])
                    .Where(reference => reference.part == part)
                    .Select(reference => reference.index));
                if (seam.Count < 3) continue;

                Vector3[] vertices = part.mesh.vertices;
                Vector3 center = seam.Aggregate(Vector3.zero,
                    (sum, index) => sum + part.renderer.transform.TransformPoint(vertices[index])) / seam.Count;
                Vector3[] ordered = Enumerable.Range(1, count)
                    .Select(id => Average(lookup[(role, id)])).ToArray();
                Vector3 normal = RingPlaneNormal(ordered);
                if (normal.sqrMagnitude < 1e-10f) continue;

                var neighbours = new HashSet<int>();
                int[] triangles = part.mesh.triangles;
                for (int triangle = 0; triangle + 2 < triangles.Length; triangle += 3)
                {
                    int a = triangles[triangle];
                    int b = triangles[triangle + 1];
                    int c = triangles[triangle + 2];
                    bool sa = seam.Contains(a), sb = seam.Contains(b), sc = seam.Contains(c);
                    if (sa) { if (!sb) neighbours.Add(b); if (!sc) neighbours.Add(c); }
                    if (sb) { if (!sa) neighbours.Add(a); if (!sc) neighbours.Add(c); }
                    if (sc) { if (!sa) neighbours.Add(a); if (!sb) neighbours.Add(b); }
                }
                if (neighbours.Count == 0) continue;

                var depths = neighbours.Select(index => Vector3.Dot(
                    part.renderer.transform.TransformPoint(vertices[index]) - center, normal)).ToList();
                float dominantSign = depths.Sum() < 0f ? -1f : 1f;
                var signedDepths = depths.Where(value => value * dominantSign > 1e-5f)
                    .OrderBy(value => value).ToList();
                if (signedDepths.Count < 3) continue;
                float targetDepth = signedDepths[signedDepths.Count / 2];

                foreach (int index in neighbours)
                {
                    Vector3 world = part.renderer.transform.TransformPoint(vertices[index]);
                    float depth = Vector3.Dot(world - center, normal);
                    if (depth * dominantSign <= 1e-5f) continue;
                    float correction = Mathf.Clamp(targetDepth - depth,
                        -maximumCorrection, maximumCorrection);
                    world += normal * correction;
                    vertices[index] = part.renderer.transform.InverseTransformPoint(world);
                }
                part.mesh.vertices = vertices;
                part.mesh.RecalculateBounds();
            }
        }

        static void ResolveCyclicSeamCorrespondence(
            Dictionary<(int role, int id), List<VertexReference>> lookup,
            int anchorRole, int movingRole, int count, SeamRuntimeConfig config)
        {
            if (count < 3) return;
            var target = new Vector3[count];
            var sourceById = new Vector3[count];
            var original = new List<VertexReference>[count];
            for (int id = 1; id <= count; id++)
            {
                target[id - 1] = Average(lookup[(anchorRole, id)]);
                original[id - 1] = lookup[(movingRole, id)];
                sourceById[id - 1] = Average(original[id - 1]);
            }

            float direct = CorrespondenceScore(sourceById, target,
                config.maximumTrackingRotation);
            if (config.correspondenceMode == DDDDDSeamCorrespondenceMode.AuthoredIds)
            {
                AppendSeamCorrespondence(anchorRole, movingRole, direct, direct, 0, false, false);
                return;
            }
            float best = direct;
            int bestShift = config.correspondenceMode == DDDDDSeamCorrespondenceMode.Forced
                ? PositiveModulo(config.forcedShift, count) : 0;
            bool bestReverse = config.correspondenceMode == DDDDDSeamCorrespondenceMode.Forced &&
                               config.forcedReverse;
            var candidate = new Vector3[count];
            if (config.correspondenceMode == DDDDDSeamCorrespondenceMode.Forced)
            {
                for (int index = 0; index < count; index++)
                {
                    int sourceIndex = bestReverse
                        ? PositiveModulo(bestShift - index, count)
                        : PositiveModulo(bestShift + index, count);
                    candidate[index] = sourceById[sourceIndex];
                }
                best = CorrespondenceScore(candidate, target, config.maximumTrackingRotation);
            }
            else
            {
                for (int reverseValue = 0; reverseValue <= 1; reverseValue++)
                {
                    bool reverse = reverseValue == 1;
                    for (int shift = 0; shift < count; shift++)
                    {
                        for (int index = 0; index < count; index++)
                        {
                            int sourceIndex = reverse
                                ? PositiveModulo(shift - index, count)
                                : PositiveModulo(shift + index, count);
                            candidate[index] = sourceById[sourceIndex];
                        }
                        float score = CorrespondenceScore(candidate, target,
                            config.maximumTrackingRotation);
                        if (score + 1e-8f >= best) continue;
                        best = score;
                        bestShift = shift;
                        bestReverse = reverse;
                    }
                }
            }

            // Circular seams can have several numerically equivalent mappings. Keep the
            // authored IDs unless the alternative improves normalized error by at least 15%.
            bool applied = !(bestShift == 0 && !bestReverse) &&
                (config.correspondenceMode == DDDDDSeamCorrespondenceMode.Forced ||
                 (direct > 1e-8f && best <= direct * config.improvementRatio));
            AppendSeamCorrespondence(anchorRole, movingRole, direct, best,
                bestShift, bestReverse, applied);
            if (!applied) return;

            for (int id = 1; id <= count; id++) lookup.Remove((movingRole, id));
            for (int index = 0; index < count; index++)
            {
                int sourceIndex = bestReverse
                    ? PositiveModulo(bestShift - index, count)
                    : PositiveModulo(bestShift + index, count);
                lookup[(movingRole, index + 1)] = original[sourceIndex];
            }
        }

        static float CorrespondenceScore(IReadOnlyList<Vector3> source,
            IReadOnlyList<Vector3> target, float maximumRotation)
        {
            Vector3 sourceCenter = source.Aggregate(Vector3.zero, (sum, value) => sum + value) / source.Count;
            Vector3 targetCenter = target.Aggregate(Vector3.zero, (sum, value) => sum + value) / target.Count;
            Quaternion rotation = RingFrame(target) * Quaternion.Inverse(RingFrame(source));
            rotation = Quaternion.RotateTowards(Quaternion.identity, rotation,
                maximumRotation);
            float squared = 0f;
            float radiusSquared = 0f;
            for (int index = 0; index < source.Count; index++)
            {
                Vector3 aligned = rotation * (source[index] - sourceCenter);
                Vector3 expected = target[index] - targetCenter;
                squared += (aligned - expected).sqrMagnitude;
                radiusSquared += expected.sqrMagnitude;
            }
            return Mathf.Sqrt(squared / source.Count) /
                Mathf.Max(1e-6f, Mathf.Sqrt(radiusSquared / target.Count));
        }

        static int PositiveModulo(int value, int modulus)
        {
            int result = value % modulus;
            return result < 0 ? result + modulus : result;
        }

        static void AppendSeamCorrespondence(int anchorRole, int movingRole,
            float direct, float best, int shift, bool reverse, bool applied)
        {
            string item = $"{anchorRole}/{movingRole}:direct={direct:F4},best={best:F4}," +
                $"shift={shift},reverse={reverse},applied={applied}";
            LastSeamCorrespondenceSummary = string.IsNullOrEmpty(LastSeamCorrespondenceSummary)
                ? item : LastSeamCorrespondenceSummary + "; " + item;
            if (applied) LastSeamCorrespondenceRemapCount++;
            UnityEngine.Debug.Log("WARDROBE_SEAM_CORRESPONDENCE " + item);
        }

        static void SnapWeldBoundary(Dictionary<(int role, int id), List<VertexReference>> lookup,
            int anchorRole, int movingRole, int count, SeamRuntimeConfig config)
        {
            var editsByPart = new Dictionary<Part, List<BoundaryEdit>>();
            for (int id = 1; id <= count; id++)
            {
                var anchors = lookup[(anchorRole, id)];
                var movers = lookup[(movingRole, id)];
                Vector3 position = Vector3.Lerp(Average(anchors), Average(movers),
                    MeetingRetention(config));
                var source = anchors[0];

                if (DeformMovingSide(config))
                {
                    foreach (var moving in movers)
                    {
                        if (!editsByPart.TryGetValue(moving.part, out List<BoundaryEdit> edits))
                            editsByPart[moving.part] = edits = new List<BoundaryEdit>();
                        edits.Add(new BoundaryEdit(moving.index, position, source));
                    }
                }
                if (DeformAnchorSide(config))
                {
                    VertexReference anchorWeightSource =
                        config.meetingMode == DDDDDSeamMeetingMode.SecondPartAnchor
                            ? movers[0] : anchors[0];
                    foreach (var anchor in anchors)
                    {
                        if (!editsByPart.TryGetValue(anchor.part, out List<BoundaryEdit> edits))
                            editsByPart[anchor.part] = edits = new List<BoundaryEdit>();
                        edits.Add(new BoundaryEdit(anchor.index, position, anchorWeightSource));
                    }
                }
            }

            // Upload each mesh channel once per part. The previous implementation read and
            // reassigned the complete vertex/normal/tangent/weight arrays for every boundary
            // vertex, making a single wrist or ankle seam block the main thread for hundreds
            // of milliseconds even though only 40/64 vertices changed.
            foreach (var value in editsByPart)
            {
                Part part = value.Key;
                Mesh mesh = part.mesh;
                Vector3[] vertices = mesh.vertices;
                BoneWeight[] weights = mesh.boneWeights;
                bool writeWeights = config.syncBoundaryWeights && weights.Length == vertices.Length;
                var geometryChanged = new HashSet<int>();
                foreach (BoundaryEdit edit in value.Value)
                {
                    Vector3 localPosition = part.renderer.transform.InverseTransformPoint(edit.worldPosition);
                    if ((vertices[edit.index] - localPosition).sqrMagnitude > 1e-12f)
                        geometryChanged.Add(edit.index);
                    vertices[edit.index] = localPosition;
                    if (writeWeights)
                    {
                        BoneWeight[] sourceWeights = edit.weightSource.part.mesh.boneWeights;
                        if (sourceWeights.Length == edit.weightSource.part.mesh.vertexCount)
                            weights[edit.index] = RemapWeight(sourceWeights[edit.weightSource.index],
                                edit.weightSource.part.renderer.bones, part.renderer.bones);
                    }
                }
                mesh.vertices = vertices;
                if (writeWeights) mesh.boneWeights = weights;
                if (geometryChanged.Count > 0)
                {
                    HashSet<int>[] adjacency = BuildVertexAdjacency(mesh);
                    var normalBand = new HashSet<int>(geometryChanged);
                    foreach (int index in geometryChanged)
                        foreach (int neighbor in adjacency[index]) normalBand.Add(neighbor);
                    RecalculateBandNormals(mesh, normalBand);
                    ReorthogonalizeBandTangents(mesh, normalBand);
                }
                mesh.RecalculateBounds();
            }

            // Snapping closes the positional seam, but the two parts still retain separate
            // vertices. Recalculating each shell independently leaves different boundary
            // normals and produces a lighting line even when both vertex positions match.
            // Wrist skin is expected to be visually continuous, so give both copies of each
            // logical seam vertex one world-space normal and tangent frame after all geometry
            // edits are complete. UVs, positions and skin weights remain untouched.
            if ((anchorRole == 5 && movingRole == 6) ||
                (anchorRole == 7 && movingRole == 8))
                SynchronizeBoundaryShading(lookup, anchorRole, movingRole, count);
        }

        static float SmoothSeamTopologyBand(Dictionary<(int role, int id), List<VertexReference>> lookup,
            int movingRole, int count, int ringCount)
        {
            float maximum = 0f;
            var references = Enumerable.Range(1, count)
                .SelectMany(id => lookup[(movingRole, id)]).ToArray();
            foreach (Part part in references.Select(value => value.part).Distinct())
            {
                var boundary = new HashSet<int>(references
                    .Where(value => value.part == part).Select(value => value.index));
                maximum = Mathf.Max(maximum, SmoothPartTopologyBand(part, boundary, ringCount));
            }
            return maximum;
        }

        static float ApplyAdjustmentRules(DDDDDSevenPartParts parts,
            SkinnedMeshRenderer[] renderers, out string summary)
        {
            DDDDDWardrobeAdjustmentRule[] rules = parts.adjustmentRules ??
                Array.Empty<DDDDDWardrobeAdjustmentRule>();
            if (rules.Length == 0)
            {
                summary = "无启用的搭配修正";
                return 0f;
            }

            int pantsIndex = parts.UsesSplitLimbs ? 4 : 3;
            if (pantsIndex < 0 || pantsIndex >= renderers.Length)
                throw new InvalidOperationException("搭配修正无法找到裤子渲染器。");

            float maximum = 0f;
            var applied = new List<string>();
            foreach (DDDDDWardrobeAdjustmentRule rule in rules)
            {
                if (rule == null || !rule.enabled ||
                    rule.action == DDDDDWardrobeAdjustmentAction.None)
                    continue;

                switch (rule.action)
                {
                    case DDDDDWardrobeAdjustmentAction.RadialInset:
                    {
                        bool targetsPants = rule.firstSlot == DDDDDWardrobeSlot.Pants ||
                                            rule.secondSlot == DDDDDWardrobeSlot.Pants;
                        if (!targetsPants)
                            throw new InvalidOperationException(
                                $"规则 {rule.ruleId} 的 RadialInset 当前仅支持裤腰。");
                        float millimeters = Mathf.Clamp(rule.radialInsetMillimeters, 0f, 20f);
                        int rings = Mathf.Clamp(rule.transitionRings, 1, 8);
                        float moved = ApplyWaistRadialInset(renderers[pantsIndex],
                            millimeters * 0.001f, rings);
                        maximum = Mathf.Max(maximum, moved);
                        applied.Add($"{rule.ruleId}:裤腰内收{millimeters:F2}mm/{rings}圈/实际最大{moved * 1000f:F2}mm");
                        break;
                    }
                    default:
                        throw new InvalidOperationException(
                            $"规则 {rule.ruleId} 的动作 {rule.action} 尚未实现，已阻止静默忽略。");
                }
            }

            summary = applied.Count == 0 ? "规则已匹配但没有可执行动作" : string.Join("；", applied);
            UnityEngine.Debug.Log("DDDDD_WARDROBE_ADJUSTMENT " + summary);
            return maximum;
        }

        static float ApplyWaistRadialInset(SkinnedMeshRenderer pants, float insetMeters,
            int transitionRings)
        {
            if (pants == null || pants.sharedMesh == null || insetMeters <= 0f) return 0f;
            Mesh mesh = pants.sharedMesh;
            var seamIds = new List<Vector2>();
            mesh.GetUVs(1, seamIds);
            if (seamIds.Count != mesh.vertexCount)
                throw new InvalidOperationException(
                    $"{pants.name} 缺少完整 UV2，无法执行裤腰内收。");

            Vector3[] original = mesh.vertices;
            var boundary = new HashSet<int>();
            int[] waistIds = seamIds.Select(value =>
                    (role: Mathf.RoundToInt(value.x), id: Mathf.RoundToInt(value.y)))
                .Where(value => value.role == 4 && value.id >= 1)
                .Select(value => value.id).Distinct().OrderBy(value => value).ToArray();
            if (waistIds.Length < 3 ||
                !waistIds.SequenceEqual(Enumerable.Range(1, waistIds.Length)))
                throw new InvalidOperationException(
                    $"{pants.name} 的 Waist Role 4 必须从 1 连续编号。");
            var orderedRing = new Vector3[waistIds.Length];
            for (int id = 1; id <= orderedRing.Length; id++)
            {
                var indices = new List<int>();
                for (int vertex = 0; vertex < seamIds.Count; vertex++)
                    if (Mathf.RoundToInt(seamIds[vertex].x) == 4 &&
                        Mathf.RoundToInt(seamIds[vertex].y) == id)
                    {
                        indices.Add(vertex);
                        boundary.Add(vertex);
                    }
                if (indices.Count == 0)
                    throw new InvalidOperationException(
                        $"{pants.name} 缺少 Waist{orderedRing.Length} Role 4/ID {id}，无法执行裤腰内收。");
                orderedRing[id - 1] = indices.Aggregate(Vector3.zero,
                    (sum, index) => sum + original[index]) / indices.Count;
            }

            Vector3 center = orderedRing.Aggregate(Vector3.zero,
                (sum, value) => sum + value) / orderedRing.Length;
            Vector3 axis = Vector3.zero;
            for (int index = 0; index < orderedRing.Length; index++)
            {
                Vector3 current = orderedRing[index] - center;
                Vector3 next = orderedRing[(index + 1) % orderedRing.Length] - center;
                axis += Vector3.Cross(current, next);
            }
            if (axis.sqrMagnitude < 1e-10f)
                throw new InvalidOperationException(
                    $"{pants.name} 的 Waist{orderedRing.Length} 无法计算稳定截面方向。");
            axis.Normalize();

            HashSet<int>[] adjacency = BuildVertexAdjacency(mesh);
            var distance = new Dictionary<int, int>();
            var frontier = new HashSet<int>(boundary);
            foreach (int index in boundary) distance[index] = 0;
            for (int ring = 1; ring <= transitionRings; ring++)
            {
                var next = new HashSet<int>();
                foreach (int index in frontier)
                    foreach (int neighbor in adjacency[index])
                        if (!distance.ContainsKey(neighbor))
                        {
                            distance[neighbor] = ring;
                            next.Add(neighbor);
                        }
                frontier = next;
                if (frontier.Count == 0) break;
            }

            Vector3[] positions = (Vector3[])original.Clone();
            var affected = new HashSet<int>();
            float maximum = 0f;
            foreach (KeyValuePair<int, int> item in distance)
            {
                if (item.Value <= 0 || item.Value > transitionRings) continue;
                Vector3 fromCenter = original[item.Key] - center;
                Vector3 radial = fromCenter - Vector3.Dot(fromCenter, axis) * axis;
                if (radial.sqrMagnitude < 1e-10f) continue;
                float falloff = (transitionRings - item.Value + 1f) / transitionRings;
                Vector3 displacement = -radial.normalized * (insetMeters * falloff);
                positions[item.Key] = original[item.Key] + displacement;
                affected.Add(item.Key);
                maximum = Mathf.Max(maximum, displacement.magnitude);
            }

            // AI/DCC exported meshes frequently duplicate vertices at every UV, normal or
            // material split. Their index topology can therefore contain hundreds of tiny
            // islands even though the rendered garment is visually continuous. A pure BFS
            // from Waist72 only reaches one of those islands and leaves belts/buckles in
            // place. Supplement it with a seam-frame geometric band while keeping every
            // authored boundary position locked.
            float averageRingEdge = 0f;
            for (int index = 0; index < orderedRing.Length; index++)
                averageRingEdge += Vector3.Distance(orderedRing[index],
                    orderedRing[(index + 1) % orderedRing.Length]);
            averageRingEdge /= orderedRing.Length;
            float axialBand = Mathf.Max(0.02f,
                averageRingEdge * transitionRings * 4f);
            float maximumRingRadius = orderedRing.Max(value =>
            {
                Vector3 offset = value - center;
                return (offset - Vector3.Dot(offset, axis) * axis).magnitude;
            });
            float radialLimit = maximumRingRadius + Mathf.Max(0.025f, averageRingEdge * 4f);
            int geometricFallbackVertices = 0;
            for (int index = 0; index < original.Length; index++)
            {
                if (boundary.Contains(index)) continue;
                bool duplicatesBoundary = boundary.Any(boundaryIndex =>
                    Vector3.SqrMagnitude(original[index] - original[boundaryIndex]) <=
                    SeamSplitVertexTolerance * SeamSplitVertexTolerance);
                if (duplicatesBoundary) continue;

                Vector3 fromCenter = original[index] - center;
                float axialDistance = Mathf.Abs(Vector3.Dot(fromCenter, axis));
                if (axialDistance >= axialBand) continue;
                Vector3 radial = fromCenter - Vector3.Dot(fromCenter, axis) * axis;
                if (radial.sqrMagnitude < 1e-10f || radial.magnitude > radialLimit) continue;

                float geometricFalloff = 1f - axialDistance / axialBand;
                if (distance.TryGetValue(index, out int topologyRing) &&
                    topologyRing > 0 && topologyRing <= transitionRings)
                    geometricFalloff = Mathf.Max(geometricFalloff,
                        (transitionRings - topologyRing + 1f) / transitionRings);
                Vector3 displacement = -radial.normalized * (insetMeters * geometricFalloff);
                positions[index] = original[index] + displacement;
                if (affected.Add(index) && !distance.ContainsKey(index))
                    geometricFallbackVertices++;
                maximum = Mathf.Max(maximum, displacement.magnitude);
            }

            mesh.vertices = positions;
            RecalculateBandNormals(mesh, affected);
            ReorthogonalizeBandTangents(mesh, affected);
            mesh.RecalculateBounds();
            UnityEngine.Debug.Log($"DDDDD_WAIST_GEOMETRIC_FALLBACK moved={affected.Count} " +
                                  $"fragmented={geometricFallbackVertices} axialBand={axialBand:F5}m " +
                                  $"radialLimit={radialLimit:F5}m");
            return maximum;
        }

        static void ReorthogonalizeBandTangents(Mesh mesh, IEnumerable<int> band)
        {
            Vector3[] normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            if (normals.Length != mesh.vertexCount || tangents.Length != mesh.vertexCount) return;
            foreach (int index in band)
            {
                Vector3 tangent = new Vector3(tangents[index].x, tangents[index].y,
                    tangents[index].z);
                tangent -= normals[index] * Vector3.Dot(normals[index], tangent);
                if (tangent.sqrMagnitude < 1e-10f) continue;
                tangent.Normalize();
                tangents[index] = new Vector4(tangent.x, tangent.y, tangent.z,
                    tangents[index].w);
            }
            mesh.tangents = tangents;
        }

        static float SmoothPartTopologyBand(Part part, HashSet<int> boundary, int ringCount)
        {
            Mesh mesh = part.mesh;
            Vector3[] original = mesh.vertices;
            if (boundary.Count == 0 || original.Length == 0) return 0f;
            HashSet<int>[] adjacency = BuildVertexAdjacency(mesh);
            var distance = new Dictionary<int, int>();
            var frontier = new HashSet<int>(boundary);
            foreach (int index in boundary) distance[index] = 0;
            for (int ring = 1; ring <= ringCount; ring++)
            {
                var next = new HashSet<int>();
                foreach (int index in frontier)
                    foreach (int neighbor in adjacency[index])
                        if (!distance.ContainsKey(neighbor))
                        {
                            distance[neighbor] = ring;
                            next.Add(neighbor);
                        }
                frontier = next;
                if (frontier.Count == 0) break;
            }

            int[] active = distance.Where(value => value.Value > 0 && value.Value <= ringCount)
                .Select(value => value.Key).ToArray();
            if (active.Length == 0) return 0f;
            float averageEdge = AverageBandEdgeLength(original, adjacency, distance.Keys);
            float maximumDisplacement = Mathf.Max(1e-6f,
                averageEdge * SeamSmoothingMaximumEdgeRatio);
            Vector3[] positions = (Vector3[])original.Clone();
            for (int iteration = 0; iteration < SeamSmoothingIterations; iteration++)
            {
                positions = SmoothPass(positions, original, adjacency, distance, active,
                    ringCount, SeamSmoothingLambda, maximumDisplacement);
                positions = SmoothPass(positions, original, adjacency, distance, active,
                    ringCount, SeamSmoothingMu, maximumDisplacement);
            }

            float maximum = 0f;
            foreach (int index in active)
                maximum = Mathf.Max(maximum, Vector3.Distance(original[index], positions[index]));
            mesh.vertices = positions;
            RecalculateBandNormals(mesh, active);
            ReorthogonalizeBandTangents(mesh, active);
            mesh.RecalculateBounds();
            return maximum;
        }

        static Vector3[] SmoothPass(Vector3[] positions, Vector3[] original,
            HashSet<int>[] adjacency, Dictionary<int, int> distance, int[] active,
            int ringCount, float coefficient, float maximumDisplacement)
        {
            Vector3[] result = (Vector3[])positions.Clone();
            foreach (int index in active)
            {
                if (adjacency[index].Count == 0) continue;
                Vector3 average = Vector3.zero;
                foreach (int neighbor in adjacency[index]) average += positions[neighbor];
                average /= adjacency[index].Count;
                float falloff = 1f - distance[index] / (ringCount + 1f);
                Vector3 candidate = positions[index] +
                    (average - positions[index]) * (coefficient * falloff);
                Vector3 displacement = candidate - original[index];
                if (displacement.magnitude > maximumDisplacement)
                    candidate = original[index] + displacement.normalized * maximumDisplacement;
                result[index] = candidate;
            }
            return result;
        }

        static HashSet<int>[] BuildVertexAdjacency(Mesh mesh)
        {
            var adjacency = Enumerable.Range(0, mesh.vertexCount)
                .Select(_ => new HashSet<int>()).ToArray();
            for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
            {
                int[] triangles = mesh.GetTriangles(subMesh);
                for (int index = 0; index + 2 < triangles.Length; index += 3)
                {
                    AddAdjacency(adjacency, triangles[index], triangles[index + 1]);
                    AddAdjacency(adjacency, triangles[index + 1], triangles[index + 2]);
                    AddAdjacency(adjacency, triangles[index + 2], triangles[index]);
                }
            }
            return adjacency;
        }

        static void AddAdjacency(HashSet<int>[] adjacency, int a, int b)
        {
            if (a == b || a < 0 || b < 0 || a >= adjacency.Length || b >= adjacency.Length) return;
            adjacency[a].Add(b);
            adjacency[b].Add(a);
        }

        static float AverageBandEdgeLength(Vector3[] vertices, HashSet<int>[] adjacency,
            IEnumerable<int> band)
        {
            var included = new HashSet<int>(band);
            double total = 0.0;
            int count = 0;
            foreach (int index in included)
                foreach (int neighbor in adjacency[index])
                {
                    if (neighbor <= index || !included.Contains(neighbor)) continue;
                    total += Vector3.Distance(vertices[index], vertices[neighbor]);
                    count++;
                }
            return count == 0 ? 0.001f : (float)(total / count);
        }

        static void RecalculateBandNormals(Mesh mesh, IEnumerable<int> band)
        {
            var affected = new HashSet<int>(band);
            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            if (normals.Length != vertices.Length) normals = new Vector3[vertices.Length];

            // FBX meshes commonly duplicate one geometric vertex at UV, material and
            // imported-normal boundaries. Recalculating each duplicate independently
            // creates visible black triangular shards after a seam band moves. Expand the
            // requested band to every coincident split vertex, then give the whole spatial
            // group one area-weighted normal.
            float cellSize = SeamSplitVertexTolerance;
            var spatial = new Dictionary<Vector3Int, List<int>>();
            for (int index = 0; index < vertices.Length; index++)
            {
                Vector3Int cell = new Vector3Int(
                    Mathf.RoundToInt(vertices[index].x / cellSize),
                    Mathf.RoundToInt(vertices[index].y / cellSize),
                    Mathf.RoundToInt(vertices[index].z / cellSize));
                if (!spatial.TryGetValue(cell, out List<int> indices))
                    spatial[cell] = indices = new List<int>();
                indices.Add(index);
            }

            var expanded = new HashSet<int>(affected);
            foreach (int index in affected.ToArray())
            {
                Vector3Int cell = new Vector3Int(
                    Mathf.RoundToInt(vertices[index].x / cellSize),
                    Mathf.RoundToInt(vertices[index].y / cellSize),
                    Mathf.RoundToInt(vertices[index].z / cellSize));
                if (!spatial.TryGetValue(cell, out List<int> candidates)) continue;
                foreach (int candidate in candidates)
                    if ((vertices[candidate] - vertices[index]).sqrMagnitude <=
                        cellSize * cellSize)
                        expanded.Add(candidate);
            }

            var sums = new Vector3[vertices.Length];
            for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
            {
                int[] triangles = mesh.GetTriangles(subMesh);
                for (int index = 0; index + 2 < triangles.Length; index += 3)
                {
                    int a = triangles[index];
                    int b = triangles[index + 1];
                    int c = triangles[index + 2];
                    Vector3 face = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                    sums[a] += face;
                    sums[b] += face;
                    sums[c] += face;
                }
            }

            var visited = new HashSet<int>();
            foreach (int index in expanded)
            {
                if (!visited.Add(index)) continue;
                Vector3Int cell = new Vector3Int(
                    Mathf.RoundToInt(vertices[index].x / cellSize),
                    Mathf.RoundToInt(vertices[index].y / cellSize),
                    Mathf.RoundToInt(vertices[index].z / cellSize));
                var group = new List<int>();
                if (spatial.TryGetValue(cell, out List<int> candidates))
                    foreach (int candidate in candidates)
                        if (expanded.Contains(candidate) &&
                            (vertices[candidate] - vertices[index]).sqrMagnitude <=
                            cellSize * cellSize)
                        {
                            group.Add(candidate);
                            visited.Add(candidate);
                        }
                if (group.Count == 0) group.Add(index);
                Vector3 normal = Vector3.zero;
                foreach (int candidate in group) normal += sums[candidate];
                if (normal.sqrMagnitude <= 1e-12f) continue;
                normal.Normalize();
                foreach (int candidate in group) normals[candidate] = normal;
            }
            mesh.normals = normals;
        }

        static void FinalizeWeldMeshes(Dictionary<(int role, int id), List<VertexReference>> lookup)
        {
            foreach (Part part in lookup.Values.SelectMany(values => values)
                .Select(value => value.part).Distinct())
                part.mesh.RecalculateBounds();
        }

        static void BlendMovingTransitionBand(Dictionary<(int role, int id), List<VertexReference>> lookup,
            int anchorRole, int movingRole, int count, float bandWidth, float sourceRetention,
            bool blendWeights)
        {
            var movingParts = Enumerable.Range(1, count)
                .SelectMany(id => lookup[(movingRole, id)])
                .Select(value => value.part).Distinct().ToArray();
            foreach (Part part in movingParts)
            {
                var seam = new List<(Vector3 source, Vector3 target, BoneWeight weight)>();
                var boundary = new HashSet<int>();
                for (int id = 1; id <= count; id++)
                {
                    var anchor = lookup[(anchorRole, id)][0];
                    BoneWeight[] anchorWeights = anchor.part.mesh.boneWeights;
                    BoneWeight targetWeight = RemapWeight(anchorWeights[anchor.index],
                        anchor.part.renderer.bones, part.renderer.bones);
                    Vector3 target = Vector3.Lerp(Average(lookup[(anchorRole, id)]),
                        Average(lookup[(movingRole, id)]), sourceRetention);
                    foreach (VertexReference moving in lookup[(movingRole, id)].Where(value => value.part == part))
                    {
                        seam.Add((World(moving), target, targetWeight));
                        boundary.Add(moving.index);
                    }
                }
                if (seam.Count == 0) continue;

                var grid = new Dictionary<Vector3Int, List<int>>();
                for (int seamIndex = 0; seamIndex < seam.Count; seamIndex++)
                {
                    Vector3Int cell = GridCell(seam[seamIndex].source, bandWidth);
                    if (!grid.TryGetValue(cell, out var candidates))
                        grid[cell] = candidates = new List<int>();
                    candidates.Add(seamIndex);
                }

                Mesh mesh = part.mesh;
                Vector3[] vertices = mesh.vertices;
                BoneWeight[] weights = mesh.boneWeights;
                var affected = new HashSet<int>();
                if (blendWeights && weights.Length != vertices.Length)
                    throw new InvalidOperationException(part.renderer.name + " 过渡带缺少完整蒙皮权重。");
                for (int index = 0; index < vertices.Length; index++)
                {
                    if (boundary.Contains(index)) continue;
                    Vector3 world = part.renderer.transform.TransformPoint(vertices[index]);
                    int nearest = -1;
                    float nearestDistance = bandWidth;
                    Vector3Int center = GridCell(world, bandWidth);
                    for (int x = -1; x <= 1; x++)
                        for (int y = -1; y <= 1; y++)
                            for (int z = -1; z <= 1; z++)
                            {
                                var cell = new Vector3Int(center.x + x, center.y + y, center.z + z);
                                if (!grid.TryGetValue(cell, out var candidates)) continue;
                                foreach (int seamIndex in candidates)
                                {
                                    float distance = Vector3.Distance(world, seam[seamIndex].source);
                                    if (distance >= nearestDistance) continue;
                                    nearestDistance = distance;
                                    nearest = seamIndex;
                                }
                            }
                    if (nearest < 0) continue;
                    float normalized = 1f - nearestDistance / bandWidth;
                    float blend = normalized * normalized * (3f - 2f * normalized);
                    Vector3 correction = WeightedSeamCorrection(seam, world, nearest);
                    vertices[index] = part.renderer.transform.InverseTransformPoint(world + correction * blend);
                    affected.Add(index);
                    if (blendWeights)
                        weights[index] = BlendWeights(weights[index], seam[nearest].weight, blend);
                }
                mesh.vertices = vertices;
                if (blendWeights) mesh.boneWeights = weights;
                if (affected.Count > 0)
                {
                    RecalculateBandNormals(mesh, affected);
                    ReorthogonalizeBandTangents(mesh, affected);
                }
                mesh.RecalculateBounds();
            }

        }

        static void SynchronizeBoundaryShading(
            Dictionary<(int role, int id), List<VertexReference>> lookup,
            int anchorRole, int movingRole, int count)
        {
            var normalsByPart = new Dictionary<Part, Vector3[]>();
            var tangentsByPart = new Dictionary<Part, Vector4[]>();
            float angleTotal = 0f;
            float maximumAngle = 0f;
            int measured = 0;

            for (int id = 1; id <= count; id++)
            {
                List<VertexReference> anchors = lookup[(anchorRole, id)];
                List<VertexReference> movers = lookup[(movingRole, id)];
                Vector3 anchorNormal = AverageWorldNormal(anchors);
                Vector3 movingNormal = AverageWorldNormal(movers);
                if (anchorNormal.sqrMagnitude <= 1e-10f || movingNormal.sqrMagnitude <= 1e-10f)
                    continue;

                float angle = Vector3.Angle(anchorNormal, movingNormal);
                angleTotal += angle;
                maximumAngle = Mathf.Max(maximumAngle, angle);
                measured++;

                // A reversed imported normal must not cancel the valid anchor normal.
                if (Vector3.Dot(anchorNormal, movingNormal) < 0f)
                    movingNormal = -movingNormal;
                Vector3 sharedNormal = anchorNormal + movingNormal;
                if (sharedNormal.sqrMagnitude <= 1e-10f) sharedNormal = anchorNormal;
                sharedNormal.Normalize();

                Vector3 anchorTangent = AverageWorldTangent(anchors, sharedNormal);
                Vector3 movingTangent = AverageWorldTangent(movers, sharedNormal);
                if (anchorTangent.sqrMagnitude > 1e-10f && movingTangent.sqrMagnitude > 1e-10f &&
                    Vector3.Dot(anchorTangent, movingTangent) < 0f)
                    movingTangent = -movingTangent;
                Vector3 sharedTangent = anchorTangent + movingTangent;
                sharedTangent = Vector3.ProjectOnPlane(sharedTangent, sharedNormal);
                if (sharedTangent.sqrMagnitude <= 1e-10f)
                    sharedTangent = Vector3.Cross(sharedNormal,
                        Mathf.Abs(Vector3.Dot(sharedNormal, Vector3.up)) < 0.95f
                            ? Vector3.up : Vector3.right);
                sharedTangent.Normalize();

                foreach (VertexReference reference in anchors.Concat(movers))
                {
                    if (!normalsByPart.TryGetValue(reference.part, out Vector3[] normals))
                        normalsByPart[reference.part] = normals = reference.part.mesh.normals;
                    if (normals.Length == reference.part.mesh.vertexCount)
                        normals[reference.index] = reference.part.renderer.transform
                            .InverseTransformDirection(sharedNormal).normalized;

                    if (!tangentsByPart.TryGetValue(reference.part, out Vector4[] tangents))
                        tangentsByPart[reference.part] = tangents = reference.part.mesh.tangents;
                    if (tangents.Length == reference.part.mesh.vertexCount)
                    {
                        Vector3 local = reference.part.renderer.transform
                            .InverseTransformDirection(sharedTangent).normalized;
                        tangents[reference.index] = new Vector4(local.x, local.y, local.z,
                            tangents[reference.index].w);
                    }
                }
            }

            foreach (var item in normalsByPart)
                if (item.Value.Length == item.Key.mesh.vertexCount)
                    item.Key.mesh.normals = item.Value;
            foreach (var item in tangentsByPart)
                if (item.Value.Length == item.Key.mesh.vertexCount)
                    item.Key.mesh.tangents = item.Value;

            UnityEngine.Debug.Log($"WARDROBE_SEAM_NORMAL_SYNC roles={anchorRole}/{movingRole} " +
                                  $"count={measured} beforeMean=" +
                                  $"{(measured == 0 ? 0f : angleTotal / measured):F3}deg " +
                                  $"beforeMax={maximumAngle:F3}deg after=0deg");
        }

        static Vector3 AverageWorldNormal(IEnumerable<VertexReference> references)
        {
            Vector3 sum = Vector3.zero;
            int count = 0;
            foreach (VertexReference reference in references)
            {
                Vector3[] normals = reference.part.mesh.normals;
                if (normals.Length != reference.part.mesh.vertexCount) continue;
                sum += reference.part.renderer.transform.TransformDirection(
                    normals[reference.index]).normalized;
                count++;
            }
            return count == 0 || sum.sqrMagnitude <= 1e-10f
                ? Vector3.zero : sum.normalized;
        }

        static Vector3 AverageWorldTangent(IEnumerable<VertexReference> references,
            Vector3 normal)
        {
            Vector3 sum = Vector3.zero;
            int count = 0;
            foreach (VertexReference reference in references)
            {
                Vector4[] tangents = reference.part.mesh.tangents;
                if (tangents.Length != reference.part.mesh.vertexCount) continue;
                Vector4 tangent = tangents[reference.index];
                Vector3 world = reference.part.renderer.transform.TransformDirection(
                    new Vector3(tangent.x, tangent.y, tangent.z));
                world = Vector3.ProjectOnPlane(world, normal);
                if (world.sqrMagnitude <= 1e-10f) continue;
                sum += world.normalized;
                count++;
            }
            return count == 0 || sum.sqrMagnitude <= 1e-10f
                ? Vector3.zero : sum.normalized;
        }

        // The neck can differ by several centimetres between outfits. Distribute that
        // correction through a few connected topology rows instead of stretching only the
        // first triangle row. UVs, triangle indices and imported normal/tangent splits stay
        // untouched; only positions and the matching skin weights are blended.
        static void BlendMovingTransitionTopologyBand(
            Dictionary<(int role, int id), List<VertexReference>> lookup,
            int anchorRole, int movingRole, int count, int ringCount, float sourceRetention,
            bool blendWeights)
        {
            var movingParts = Enumerable.Range(1, count)
                .SelectMany(id => lookup[(movingRole, id)])
                .Select(value => value.part).Distinct().ToArray();
            foreach (Part part in movingParts)
            {
                var seam = new List<(Vector3 source, Vector3 target, BoneWeight weight)>();
                var boundary = new HashSet<int>();
                for (int id = 1; id <= count; id++)
                {
                    VertexReference anchor = lookup[(anchorRole, id)][0];
                    BoneWeight[] anchorWeights = anchor.part.mesh.boneWeights;
                    BoneWeight targetWeight = RemapWeight(anchorWeights[anchor.index],
                        anchor.part.renderer.bones, part.renderer.bones);
                    Vector3 target = Vector3.Lerp(Average(lookup[(anchorRole, id)]),
                        Average(lookup[(movingRole, id)]), sourceRetention);
                    foreach (VertexReference moving in lookup[(movingRole, id)]
                                 .Where(value => value.part == part))
                    {
                        seam.Add((World(moving), target, targetWeight));
                        boundary.Add(moving.index);
                    }
                }
                if (seam.Count == 0 || boundary.Count == 0) continue;

                Mesh mesh = part.mesh;
                HashSet<int>[] adjacency = BuildVertexAdjacency(mesh);
                var distance = new Dictionary<int, int>();
                var frontier = new HashSet<int>(boundary);
                foreach (int index in boundary) distance[index] = 0;
                for (int ring = 1; ring <= ringCount; ring++)
                {
                    var next = new HashSet<int>();
                    foreach (int index in frontier)
                    foreach (int neighbor in adjacency[index])
                    {
                        if (distance.ContainsKey(neighbor)) continue;
                        distance[neighbor] = ring;
                        next.Add(neighbor);
                    }
                    frontier = next;
                    if (frontier.Count == 0) break;
                }

                Vector3[] vertices = mesh.vertices;
                BoneWeight[] weights = mesh.boneWeights;
                var affected = new HashSet<int>();
                foreach (KeyValuePair<int, int> item in distance)
                {
                    if (item.Value == 0 || item.Value > ringCount) continue;
                    int index = item.Key;
                    Vector3 world = part.renderer.transform.TransformPoint(vertices[index]);
                    int nearest = 0;
                    float nearestDistance = float.MaxValue;
                    for (int seamIndex = 0; seamIndex < seam.Count; seamIndex++)
                    {
                        float value = (world - seam[seamIndex].source).sqrMagnitude;
                        if (value >= nearestDistance) continue;
                        nearestDistance = value;
                        nearest = seamIndex;
                    }
                    float normalized = 1f - item.Value / (ringCount + 1f);
                    float blend = normalized * normalized * (3f - 2f * normalized);
                    Vector3 correction = WeightedSeamCorrection(seam, world, nearest);
                    vertices[index] = part.renderer.transform.InverseTransformPoint(
                        world + correction * blend);
                    affected.Add(index);
                    if (blendWeights && weights.Length == vertices.Length)
                        weights[index] = BlendWeights(weights[index], seam[nearest].weight, blend);
                }
                mesh.vertices = vertices;
                if (blendWeights && weights.Length == vertices.Length) mesh.boneWeights = weights;
                if (affected.Count > 0)
                {
                    RecalculateBandNormals(mesh, affected);
                    ReorthogonalizeBandTangents(mesh, affected);
                }
                mesh.RecalculateBounds();
            }

        }

        static Vector3 WeightedSeamCorrection(
            IReadOnlyList<(Vector3 source, Vector3 target, BoneWeight weight)> seam,
            Vector3 point, int nearest)
        {
            float minimumSquared = (point - seam[nearest].source).sqrMagnitude;
            float thresholdSquared = Mathf.Max(minimumSquared * 4f, 1e-8f);
            Vector3 sum = Vector3.zero;
            float total = 0f;
            for (int index = 0; index < seam.Count; index++)
            {
                float squared = (point - seam[index].source).sqrMagnitude;
                if (squared > thresholdSquared) continue;
                float weight = 1f / (Mathf.Sqrt(squared) + 1e-5f);
                sum += (seam[index].target - seam[index].source) * weight;
                total += weight;
            }
            return total > 1e-8f ? sum / total :
                seam[nearest].target - seam[nearest].source;
        }

        static Vector3Int GridCell(Vector3 point, float size) => new Vector3Int(
            Mathf.FloorToInt(point.x / size), Mathf.FloorToInt(point.y / size), Mathf.FloorToInt(point.z / size));

        static BoneWeight BlendWeights(BoneWeight original, BoneWeight target, float blend)
        {
            var values = new Dictionary<int, float>(8);
            AddWeight(values, original.boneIndex0, original.weight0 * (1f - blend));
            AddWeight(values, original.boneIndex1, original.weight1 * (1f - blend));
            AddWeight(values, original.boneIndex2, original.weight2 * (1f - blend));
            AddWeight(values, original.boneIndex3, original.weight3 * (1f - blend));
            AddWeight(values, target.boneIndex0, target.weight0 * blend);
            AddWeight(values, target.boneIndex1, target.weight1 * blend);
            AddWeight(values, target.boneIndex2, target.weight2 * blend);
            AddWeight(values, target.boneIndex3, target.weight3 * blend);
            var ordered = values.Where(value => value.Value > 1e-8f)
                .OrderByDescending(value => value.Value).Take(4).ToArray();
            float total = ordered.Sum(value => value.Value);
            if (total <= 1e-8f) return original;
            var result = new BoneWeight();
            if (ordered.Length > 0) { result.boneIndex0 = ordered[0].Key; result.weight0 = ordered[0].Value / total; }
            if (ordered.Length > 1) { result.boneIndex1 = ordered[1].Key; result.weight1 = ordered[1].Value / total; }
            if (ordered.Length > 2) { result.boneIndex2 = ordered[2].Key; result.weight2 = ordered[2].Value / total; }
            if (ordered.Length > 3) { result.boneIndex3 = ordered[3].Key; result.weight3 = ordered[3].Value / total; }
            return result;
        }

        static void AddWeight(Dictionary<int, float> values, int bone, float weight)
        {
            if (weight <= 0f) return;
            values[bone] = values.TryGetValue(bone, out float current) ? current + weight : weight;
        }

        static SkinnedMeshRenderer Combine(GameObject root, SkinnedMeshRenderer[] renderers, Transform hips)
        {
            var parts = renderers.Select(renderer => new Part { renderer = renderer, mesh = renderer.sharedMesh }).ToList();
            Transform primary = renderers[0].transform;
            var node = new GameObject("FiveSlotCombinedCharacterMesh");
            node.transform.SetParent(primary.parent, false);
            node.transform.localPosition = primary.localPosition;
            node.transform.localRotation = primary.localRotation;
            node.transform.localScale = primary.localScale;

            var bones = new List<Transform>();
            var boneMap = new Dictionary<Transform, int>();
            foreach (var part in parts)
                foreach (Transform bone in part.renderer.bones)
                    if (bone != null && !boneMap.ContainsKey(bone)) { boneMap[bone] = bones.Count; bones.Add(bone); }

            int total = parts.Sum(part => part.mesh.vertexCount);
            int cursor = 0;
            foreach (Part part in parts)
            {
                part.offset = cursor;
                cursor += part.mesh.vertexCount;
            }
            cursor = 0;
            var vertices = new Vector3[total];
            var normals = new Vector3[total];
            var tangents = new Vector4[total];
            var colors = new Color[total];
            var weights = new BoneWeight[total];
            var uv = Enumerable.Range(0, 4).Select(_ => new Vector2[total]).ToArray();
            var triangles = new List<int[]>();
            var materials = new List<Material>();
            Transform[] destinationBones = bones.ToArray();

            foreach (var part in parts)
            {
                Mesh mesh = part.mesh;
                Matrix4x4 positionMatrix = node.transform.worldToLocalMatrix * part.renderer.transform.localToWorldMatrix;
                Matrix4x4 normalMatrix = positionMatrix.inverse.transpose;
                Vector3[] sourceVertices = mesh.vertices;
                Vector3[] sourceNormals = mesh.normals;
                Vector4[] sourceTangents = mesh.tangents;
                Color[] sourceColors = mesh.colors;
                BoneWeight[] sourceWeights = mesh.boneWeights;
                Vector2[][] sourceUv = ReadUvs(mesh);
                if (sourceWeights.Length != mesh.vertexCount)
                    throw new InvalidOperationException(part.renderer.name + " 蒙皮权重不完整。");
                for (int index = 0; index < mesh.vertexCount; index++, cursor++)
                {
                    vertices[cursor] = positionMatrix.MultiplyPoint3x4(sourceVertices[index]);
                    normals[cursor] = sourceNormals.Length == mesh.vertexCount
                        ? normalMatrix.MultiplyVector(sourceNormals[index]).normalized : Vector3.up;
                    if (sourceTangents.Length == mesh.vertexCount)
                    {
                        Vector3 value = normalMatrix.MultiplyVector(new Vector3(sourceTangents[index].x,
                            sourceTangents[index].y, sourceTangents[index].z)).normalized;
                        tangents[cursor] = new Vector4(value.x, value.y, value.z, sourceTangents[index].w);
                    }
                    else tangents[cursor] = new Vector4(1f, 0f, 0f, 1f);
                    colors[cursor] = sourceColors.Length == mesh.vertexCount ? sourceColors[index] : Color.white;
                    for (int channel = 0; channel < 4; channel++) uv[channel][cursor] = sourceUv[channel][index];
                    weights[cursor] = RemapWeight(sourceWeights[index], part.renderer.bones, boneMap);
                }
                for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
                {
                    triangles.Add(mesh.GetTriangles(subMesh)
                        .Select(value => value + part.offset).ToArray());
                    materials.Add(subMesh < part.renderer.sharedMaterials.Length ? part.renderer.sharedMaterials[subMesh] : null);
                }
            }

            var combinedMesh = new Mesh
            {
                name = root.name + "_FiveSlotCombined",
                indexFormat = total > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                vertices = vertices,
                normals = normals,
                tangents = tangents,
                colors = colors,
                boneWeights = weights,
                bindposes = bones.Select(bone => bone.worldToLocalMatrix * node.transform.localToWorldMatrix).ToArray(),
                subMeshCount = triangles.Count,
            };
            SynchronizeCombinedWristBoundaryChannels(vertices, normals, tangents, weights, uv[1]);
            combinedMesh.vertices = vertices;
            combinedMesh.normals = normals;
            combinedMesh.tangents = tangents;
            combinedMesh.boneWeights = weights;
            for (int channel = 0; channel < 4; channel++) combinedMesh.SetUVs(channel, uv[channel].ToList());
            for (int subMesh = 0; subMesh < triangles.Count; subMesh++) combinedMesh.SetTriangles(triangles[subMesh], subMesh, false);
            combinedMesh.RecalculateBounds();

            var target = node.AddComponent<SkinnedMeshRenderer>();
            target.sharedMesh = combinedMesh;
            target.sharedMaterials = materials.ToArray();
            target.bones = destinationBones;
            target.rootBone = hips;
            target.localBounds = combinedMesh.bounds;
            target.updateWhenOffscreen = true;
            foreach (var renderer in renderers)
            {
                renderer.enabled = false;
                Mesh obsolete = renderer.sharedMesh;
                renderer.sharedMesh = null;
                DestroyRuntimeObject(obsolete);
                DestroyRuntimeObject(renderer.gameObject);
            }
            return target;
        }

        static void SynchronizeCombinedWristBoundaryChannels(Vector3[] vertices,
            Vector3[] normals, Vector4[] tangents, BoneWeight[] weights, Vector2[] seamIds)
        {
            if (vertices == null || normals == null || seamIds == null ||
                normals.Length != vertices.Length || seamIds.Length != vertices.Length)
                return;

            float toleranceSquared = SeamSplitVertexTolerance * SeamSplitVertexTolerance;
            foreach (var roles in new[] { (anchor: 5, moving: 6), (anchor: 7, moving: 8) })
            {
                int[] anchors = Enumerable.Range(0, vertices.Length)
                    .Where(index => Mathf.RoundToInt(seamIds[index].x) == roles.anchor &&
                                    Mathf.RoundToInt(seamIds[index].y) > 0).ToArray();
                int[] movers = Enumerable.Range(0, vertices.Length)
                    .Where(index => Mathf.RoundToInt(seamIds[index].x) == roles.moving &&
                                    Mathf.RoundToInt(seamIds[index].y) > 0).ToArray();
                var handled = new HashSet<int>();
                foreach (int anchor in anchors)
                {
                    if (!handled.Add(anchor)) continue;
                    var group = anchors.Where(index =>
                            (vertices[index] - vertices[anchor]).sqrMagnitude <= toleranceSquared)
                        .Concat(movers.Where(index =>
                            (vertices[index] - vertices[anchor]).sqrMagnitude <= toleranceSquared))
                        .Distinct().ToArray();
                    if (!group.Any(index => Mathf.RoundToInt(seamIds[index].x) == roles.moving))
                        continue;
                    foreach (int index in group) handled.Add(index);

                    Vector3 referenceNormal = normals[anchor].normalized;
                    Vector3 normalSum = Vector3.zero;
                    foreach (int index in group)
                    {
                        Vector3 value = normals[index].normalized;
                        if (Vector3.Dot(referenceNormal, value) < 0f) value = -value;
                        normalSum += value;
                    }
                    Vector3 sharedNormal = normalSum.sqrMagnitude <= 1e-10f
                        ? referenceNormal : normalSum.normalized;

                    Vector3 referenceTangent = tangents.Length == vertices.Length
                        ? new Vector3(tangents[anchor].x, tangents[anchor].y,
                            tangents[anchor].z).normalized : Vector3.zero;
                    Vector3 tangentSum = Vector3.zero;
                    if (tangents.Length == vertices.Length)
                        foreach (int index in group)
                        {
                            Vector3 value = new Vector3(tangents[index].x,
                                tangents[index].y, tangents[index].z);
                            value = Vector3.ProjectOnPlane(value, sharedNormal);
                            if (value.sqrMagnitude <= 1e-10f) continue;
                            value.Normalize();
                            if (referenceTangent.sqrMagnitude > 1e-10f &&
                                Vector3.Dot(referenceTangent, value) < 0f) value = -value;
                            tangentSum += value;
                        }
                    Vector3 sharedTangent = Vector3.ProjectOnPlane(tangentSum, sharedNormal);
                    if (sharedTangent.sqrMagnitude <= 1e-10f)
                        sharedTangent = Vector3.ProjectOnPlane(referenceTangent, sharedNormal);
                    if (sharedTangent.sqrMagnitude <= 1e-10f)
                        sharedTangent = Vector3.Cross(sharedNormal,
                            Mathf.Abs(Vector3.Dot(sharedNormal, Vector3.up)) < 0.95f
                                ? Vector3.up : Vector3.right);
                    sharedTangent.Normalize();
                    float sharedHandedness = tangents.Length == vertices.Length && tangents[anchor].w < 0f
                        ? -1f : 1f;
                    BoneWeight sharedWeight = weights != null && weights.Length == vertices.Length
                        ? weights[anchor] : default;

                    foreach (int index in group)
                    {
                        normals[index] = sharedNormal;
                        if (tangents.Length == vertices.Length)
                            tangents[index] = new Vector4(sharedTangent.x, sharedTangent.y,
                                sharedTangent.z, sharedHandedness);
                        if (weights != null && weights.Length == vertices.Length)
                            weights[index] = sharedWeight;
                    }
                }
            }
        }

        public static void ReleaseGeneratedMeshes(GameObject root)
        {
            if (root == null) return;
            var meshes = new HashSet<Mesh>();
            foreach (SkinnedMeshRenderer renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Mesh mesh = renderer.sharedMesh;
                if (mesh == null || (!mesh.name.EndsWith("_TargetSpace", StringComparison.Ordinal) &&
                                     !mesh.name.EndsWith("_FiveSlotCombined", StringComparison.Ordinal)))
                    continue;
                renderer.sharedMesh = null;
                meshes.Add(mesh);
            }
            foreach (Mesh mesh in meshes) DestroyRuntimeObject(mesh);
        }

        public static void DestroyGeneratedCharacter(GameObject root)
        {
            if (root == null) return;
            ReleaseGeneratedMeshes(root);
            DestroyRuntimeObject(root);
        }

        static void DestroyRuntimeObject(UnityEngine.Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }

        static void FinishAnimator(GameObject root, GameObject subjectPrefab, RuntimeAnimatorController controller)
        {
            var animator = root.GetComponentInChildren<Animator>(true) ?? root.AddComponent<Animator>();
            if (animator.avatar == null)
            {
                var source = subjectPrefab.GetComponentInChildren<Animator>(true);
                if (source != null) animator.avatar = source.avatar;
            }
            ValidateCompleteHumanoidAvatar(animator.avatar);
            if (controller == null)
                throw new InvalidOperationException("DDDDD 角色缺少 RuntimeAnimatorController，无法播放状态机。");
            animator.runtimeAnimatorController = controller;
            animator.enabled = true;
            animator.applyRootMotion = false;
            animator.updateMode = AnimatorUpdateMode.Normal;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }

        static void ValidateCompleteHumanoidAvatar(Avatar avatar)
        {
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
                throw new InvalidOperationException("DDDDD 主体缺少有效 Humanoid Avatar。");
            HumanBone[] mapping = avatar.humanDescription.human ?? Array.Empty<HumanBone>();
            int fingerMappings = mapping.Count(value =>
            {
                string name = value.humanName ?? string.Empty;
                return name.IndexOf("Thumb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       name.IndexOf("Index", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       name.IndexOf("Middle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       name.IndexOf("Ring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       name.IndexOf("Little", StringComparison.OrdinalIgnoreCase) >= 0;
            });
            if (fingerMappings != 30)
                throw new InvalidOperationException(
                    $"DDDDD Humanoid Avatar 手指映射不完整：{fingerMappings}/30。" +
                    "请先执行 Tools/DDDDD/Repair Complete Humanoid Avatars。");
        }

        public static Animator ActivateAnimator(GameObject root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            Animator animator = root.GetComponentInChildren<Animator>(true);
            if (animator == null || animator.avatar == null || !animator.avatar.isValid)
                throw new InvalidOperationException("DDDDD 当前角色缺少有效 Animator/Avatar。");
            if (animator.runtimeAnimatorController == null)
                throw new InvalidOperationException("DDDDD 当前角色没有状态机 Controller。");

            animator.enabled = true;
            animator.applyRootMotion = false;
            animator.updateMode = AnimatorUpdateMode.Normal;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.Rebind();
            animator.Update(0f);
            animator.Play(0, 0, 0f);
            animator.Update(0f);
            return animator;
        }

        static void ValidateResult(GameObject root, SkinnedMeshRenderer renderer)
        {
            if (renderer == null || renderer.sharedMesh == null) throw new InvalidOperationException("五槽位结果没有合并网格。");
            Mesh mesh = renderer.sharedMesh;
            var hierarchy = new HashSet<Transform>(root.GetComponentsInChildren<Transform>(true));
            int nullBones = renderer.bones.Count(value => value == null);
            int externalBones = renderer.bones.Count(value => value != null && !hierarchy.Contains(value));
            if (nullBones != 0 || externalBones != 0)
                throw new InvalidOperationException($"五槽位结果骨骼引用异常：null={nullBones}，external={externalBones}。");
            if (renderer.bones.Length != mesh.bindposes.Length)
                throw new InvalidOperationException($"骨骼/BindPose 不一致：{renderer.bones.Length}/{mesh.bindposes.Length}。");
            for (int index = 0; index < mesh.bindposes.Length; index++)
                if (!Finite(mesh.bindposes[index]))
                    throw new InvalidOperationException($"最终 BindPose {index} 包含非有限值。");
            Vector3[] vertices = mesh.vertices;
            BoneWeight[] weights = mesh.boneWeights;
            if (weights.Length != vertices.Length)
                throw new InvalidOperationException($"最终权重/顶点数量不一致：{weights.Length}/{vertices.Length}。");
            for (int index = 0; index < vertices.Length; index++)
            {
                if (!Finite(vertices[index]))
                    throw new InvalidOperationException($"最终顶点 {index} 包含非有限值。");
                ValidateWeightIndices(weights[index], renderer.bones.Length, index);
                float total = WeightSum(weights[index]);
                if (!Finite(total) || Mathf.Abs(total - 1f) > 0.002f)
                    throw new InvalidOperationException($"最终顶点 {index} 权重和异常：{total:F6}。");
            }
            Bounds bounds = mesh.bounds;
            if (!Finite(bounds.center) || !Finite(bounds.extents) ||
                bounds.extents.magnitude < 0.20f || bounds.extents.magnitude > 5f)
                throw new InvalidOperationException($"最终网格 Bounds 异常：center={bounds.center} extents={bounds.extents}。");
            var animator = root.GetComponentInChildren<Animator>(true);
            if (animator == null || animator.avatar == null || !animator.avatar.isValid)
                throw new InvalidOperationException("五槽位结果 Avatar 无效。");
        }

        static void PopulateReport(DDDDDSevenPartBuildReport report, SkinnedMeshRenderer renderer, long elapsed)
        {
            report.vertexCount = renderer.sharedMesh.vertexCount;
            report.subMeshCount = renderer.sharedMesh.subMeshCount;
            report.boneCount = renderer.bones.Length;
            report.bindPoseCount = renderer.sharedMesh.bindposes.Length;
            report.elapsedMilliseconds = elapsed;
            report.seamCorrespondenceRemapCount = LastSeamCorrespondenceRemapCount;
            report.seamCorrespondenceSummary = LastSeamCorrespondenceSummary;
        }

        static void ValidateInputs(GameObject subject, DDDDDSevenPartParts parts)
        {
            if (subject == null) throw new ArgumentNullException(nameof(subject));
            if (parts == null || !parts.IsComplete) throw new ArgumentNullException(nameof(parts), "五个槽位必须全部指定。");
            if ((subject.transform.localScale - Vector3.one).sqrMagnitude > 1e-6f)
                throw new InvalidOperationException("主体 Prefab 根节点必须是 Scale=(1,1,1)。");
            foreach (GameObject part in parts.ToArray())
                if ((part.transform.localScale - Vector3.one).sqrMagnitude > 1e-6f)
                    throw new InvalidOperationException(part.name + " 的 Prefab 根节点不是 Scale=(1,1,1)。");
        }

        static Dictionary<string, Transform> BuildBoneMap(Transform root)
        {
            var result = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            foreach (Transform value in root.GetComponentsInChildren<Transform>(true))
            {
                string key = NormalizeBoneName(value.name);
                if (!string.IsNullOrEmpty(key) && !result.ContainsKey(key)) result[key] = value;
            }
            return result;
        }

        public static string NormalizeBoneName(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            int colon = value.LastIndexOf(':');
            if (colon >= 0) value = value.Substring(colon + 1);
            return new string(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        }

        static Vector2[][] ReadUvs(Mesh mesh)
        {
            var result = Enumerable.Range(0, 4).Select(_ => new Vector2[mesh.vertexCount]).ToArray();
            for (int channel = 0; channel < 4; channel++)
            {
                var values = new List<Vector2>();
                mesh.GetUVs(channel, values);
                if (values.Count == mesh.vertexCount) result[channel] = values.ToArray();
            }
            return result;
        }

        static Vector3 World(VertexReference value) =>
            value.part.renderer.transform.TransformPoint(value.part.mesh.vertices[value.index]);

        static Vector3 Average(List<VertexReference> values) =>
            values.Aggregate(Vector3.zero, (sum, value) => sum + World(value)) / values.Count;

        static BoneWeight RemapWeight(BoneWeight weight, Transform[] source, Transform[] destination) =>
            new BoneWeight
            {
                boneIndex0 = Map(weight.boneIndex0, source, destination), weight0 = weight.weight0,
                boneIndex1 = Map(weight.boneIndex1, source, destination), weight1 = weight.weight1,
                boneIndex2 = Map(weight.boneIndex2, source, destination), weight2 = weight.weight2,
                boneIndex3 = Map(weight.boneIndex3, source, destination), weight3 = weight.weight3,
            };

        static BoneWeight RemapWeight(BoneWeight weight, Transform[] source, Dictionary<Transform, int> destination) =>
            new BoneWeight
            {
                boneIndex0 = destination[source[weight.boneIndex0]], weight0 = weight.weight0,
                boneIndex1 = destination[source[weight.boneIndex1]], weight1 = weight.weight1,
                boneIndex2 = destination[source[weight.boneIndex2]], weight2 = weight.weight2,
                boneIndex3 = destination[source[weight.boneIndex3]], weight3 = weight.weight3,
            };

        static int Map(int index, Transform[] source, Transform[] destination)
        {
            if (index < 0 || index >= source.Length) return 0;
            int mapped = Array.IndexOf(destination, source[index]);
            if (mapped < 0) throw new InvalidOperationException("接缝权重骨骼无法映射：" + source[index]?.name);
            return mapped;
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
        static bool Finite(Matrix4x4 value)
        {
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++)
                    if (!Finite(value[row, column])) return false;
            return true;
        }
    }
}
