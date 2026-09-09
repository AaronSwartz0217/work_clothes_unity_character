using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace DDDDD.Wardrobe
{
    [DisallowMultipleComponent]
    public sealed class DDDDDFiveObjectWardrobeDemo : MonoBehaviour
    {
        [Serializable]
        public sealed class Outfit
        {
            public string displayName;
            public GameObject body;
            public GameObject gloveLeft;
            public GameObject gloveRight;
            public GameObject shoeLeft;
            public GameObject shoeRight;
            public Material material;
        }

        [SerializeField] Outfit initial = new Outfit { displayName = "初始" };
        [SerializeField] Outfit veteran = new Outfit { displayName = "久经沙场" };
        [SerializeField] bool applyOnStart = true;
        [SerializeField] RuntimeAnimatorController animatorController;
        [SerializeField] KeyCode toggleKey = KeyCode.C;
        [SerializeField] bool panelVisible;

        GameObject current;
        string currentCode = "未应用";
        string status = "等待应用";
        int pendingBody = 1;
        int pendingGloveLeft = 1;
        int pendingGloveRight = 1;
        int pendingShoeLeft = 1;
        int pendingShoeRight = 1;
        readonly Dictionary<string, SkinnedMeshRenderer> activeRenderers =
            new Dictionary<string, SkinnedMeshRenderer>(StringComparer.Ordinal);

        public void Configure(GameObject initialBody, GameObject initialLeftHand,
            GameObject initialRightHand,
            GameObject initialLeftShoe, GameObject initialRightShoe, GameObject veteranBody,
            GameObject veteranLeftHand, GameObject veteranRightHand, GameObject veteranLeftShoe,
            GameObject veteranRightShoe, Material initialMaterial, Material veteranMaterial,
            RuntimeAnimatorController locomotionController)
        {
            initial = new Outfit
            {
                displayName = "初始",
                body = initialBody,
                gloveLeft = initialLeftHand,
                gloveRight = initialRightHand,
                shoeLeft = initialLeftShoe,
                shoeRight = initialRightShoe,
                material = initialMaterial,
            };
            veteran = new Outfit
            {
                displayName = "久经沙场",
                body = veteranBody,
                gloveLeft = veteranLeftHand,
                gloveRight = veteranRightHand,
                shoeLeft = veteranLeftShoe,
                shoeRight = veteranRightShoe,
                material = veteranMaterial,
            };
            animatorController = locomotionController;
        }

        void Start()
        {
            if (applyOnStart) Apply(1, 1);
        }

        void Update()
        {
            if (Input.GetKeyDown(toggleKey)) panelVisible = !panelVisible;
            if (!panelVisible) return;
            if (Input.GetKeyDown(KeyCode.F1)) TogglePending(ref pendingBody);
            if (Input.GetKeyDown(KeyCode.F2)) TogglePending(ref pendingGloveLeft);
            if (Input.GetKeyDown(KeyCode.F3)) TogglePending(ref pendingGloveRight);
            if (Input.GetKeyDown(KeyCode.F4)) TogglePending(ref pendingShoeLeft);
            if (Input.GetKeyDown(KeyCode.F5)) TogglePending(ref pendingShoeRight);
            if (Input.GetKeyDown(KeyCode.Alpha1)) SelectPreset(1, 1, 1, 1, 1);
            if (Input.GetKeyDown(KeyCode.Alpha2)) SelectPreset(2, 2, 2, 2, 2);
            if (Input.GetKeyDown(KeyCode.Alpha3)) SelectPreset(1, 2, 2, 2, 2);
            if (Input.GetKeyDown(KeyCode.Alpha4)) SelectPreset(2, 1, 1, 1, 1);
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                ApplyPending();
        }

        public void Apply(int bodyStyle, int limbStyle)
        {
            Apply(bodyStyle, limbStyle, limbStyle, limbStyle, limbStyle);
        }

        public void Apply(int bodyStyle, int gloveLeftStyle, int gloveRightStyle,
            int shoeLeftStyle, int shoeRightStyle)
        {
            pendingBody = bodyStyle;
            pendingGloveLeft = gloveLeftStyle;
            pendingGloveRight = gloveRightStyle;
            pendingShoeLeft = shoeLeftStyle;
            pendingShoeRight = shoeRightStyle;
            Outfit bodyOutfit = GetOutfit(bodyStyle);
            Outfit gloveLeftOutfit = GetOutfit(gloveLeftStyle);
            Outfit gloveRightOutfit = GetOutfit(gloveRightStyle);
            Outfit shoeLeftOutfit = GetOutfit(shoeLeftStyle);
            Outfit shoeRightOutfit = GetOutfit(shoeRightStyle);
            Validate(bodyOutfit);
            Validate(gloveLeftOutfit);
            Validate(gloveRightOutfit);
            Validate(shoeLeftOutfit);
            Validate(shoeRightOutfit);

            if (current != null) Destroy(current);
            activeRenderers.Clear();

            // The initial BODY is the one stable animation skeleton.  Every selected
            // visual mesh is converted from its own FBX bind space into this skeleton.
            current = Instantiate(initial.body, transform);
            current.name = $"DDDDD_应用结果_{bodyStyle}{gloveLeftStyle}{gloveRightStyle}{shoeLeftStyle}{shoeRightStyle}";
            current.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            current.transform.localScale = Vector3.one;
            current.SetActive(false);

            foreach (SkinnedMeshRenderer oldRenderer in current.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                oldRenderer.enabled = false;
            Dictionary<string, Transform> targetBones = BuildBoneMap(current);
            if (!targetBones.TryGetValue("hips", out Transform targetHips))
                throw new InvalidOperationException("DDDDD BODY 骨架缺少 Hips。");
            GameObject partsContainer = new GameObject("DDDDD_RuntimeParts");
            partsContainer.transform.SetParent(current.transform, false);
            SkinnedMeshRenderer bodyRenderer = CreatePartRenderer(bodyOutfit.body, "BODY",
                partsContainer.transform, targetBones, targetHips, bodyOutfit.material);
            activeRenderers.Add("BODY", bodyRenderer);

            AttachPart(gloveLeftOutfit.gloveLeft, "GL", partsContainer.transform, targetBones, targetHips,
                bodyRenderer, 5, 6, gloveLeftOutfit.material);
            AttachPart(gloveRightOutfit.gloveRight, "GR", partsContainer.transform, targetBones, targetHips,
                bodyRenderer, 7, 8, gloveRightOutfit.material);
            AttachPart(shoeLeftOutfit.shoeLeft, "SL", partsContainer.transform, targetBones, targetHips,
                bodyRenderer, 9, 10, shoeLeftOutfit.material);
            AttachPart(shoeRightOutfit.shoeRight, "SR", partsContainer.transform, targetBones, targetHips,
                bodyRenderer, 11, 12, shoeRightOutfit.material);

            SkinnedMeshRenderer combined = CombineParts(current,
                new[] { activeRenderers["BODY"], activeRenderers["GL"], activeRenderers["GR"],
                    activeRenderers["SL"], activeRenderers["SR"] }, targetHips);

            Animator[] animators = current.GetComponentsInChildren<Animator>(true);
            if (animators.Length == 0) animators = new[] { current.AddComponent<Animator>() };
            foreach (Animator animator in animators)
            {
                animator.applyRootMotion = false;
                if (animatorController != null) animator.runtimeAnimatorController = animatorController;
            }
            current.SetActive(true);
            GetComponentInParent<DDDDDPlayerController>()?.RefreshAnimator(current);
            currentCode = $"{bodyStyle}{gloveLeftStyle}{gloveRightStyle}{shoeLeftStyle}{shoeRightStyle}";
            status = $"已应用 {currentCode}；5 个蒙皮对象共用主体骨架，已重建 BindPose 并按接缝环对齐。";
            Animator activeAnimator = current.GetComponentInChildren<Animator>(true);
            string avatarState = activeAnimator != null && activeAnimator.avatar != null
                ? $"avatarValid={activeAnimator.avatar.isValid}, avatarHuman={activeAnimator.avatar.isHuman}, controller={(activeAnimator.runtimeAnimatorController != null)}"
                : "animator/avatar missing";
            Debug.Log($"DDDDD_APPLY_PASS {status} combinedBounds={combined.sharedMesh.bounds.size} {avatarState}");
        }

        Outfit GetOutfit(int style)
        {
            if (style == 1) return initial;
            if (style == 2) return veteran;
            throw new ArgumentOutOfRangeException(nameof(style), style, "DDDDD 款式编号只能是 1 或 2。");
        }

        static void TogglePending(ref int value)
        {
            value = value == 1 ? 2 : 1;
        }

        void SelectPreset(int body, int gloveLeft, int gloveRight, int shoeLeft, int shoeRight)
        {
            pendingBody = body;
            pendingGloveLeft = gloveLeft;
            pendingGloveRight = gloveRight;
            pendingShoeLeft = shoeLeft;
            pendingShoeRight = shoeRight;
            status = $"待应用 {PendingCode()}";
        }

        void ApplyPending()
        {
            Apply(pendingBody, pendingGloveLeft, pendingGloveRight, pendingShoeLeft, pendingShoeRight);
        }

        string PendingCode() =>
            $"{pendingBody}{pendingGloveLeft}{pendingGloveRight}{pendingShoeLeft}{pendingShoeRight}";

        void AttachPart(GameObject sourcePrefab, string slot, Transform destination,
            Dictionary<string, Transform> targetBones, Transform targetHips,
            SkinnedMeshRenderer bodyRenderer,
            int bodyRole, int partRole, Material material)
        {
            SkinnedMeshRenderer renderer = CreatePartRenderer(sourcePrefab, slot, destination,
                targetBones, targetHips, material);
            AlignMeshBySeamRing(bodyRenderer, bodyRole, renderer, partRole, slot);
            SnapSeamRing(bodyRenderer, bodyRole, renderer, partRole, slot);
            renderer.sharedMesh.RecalculateBounds();
            renderer.localBounds = renderer.sharedMesh.bounds;
            activeRenderers.Add(slot, renderer);
        }

        static SkinnedMeshRenderer CreatePartRenderer(GameObject sourcePrefab, string slot,
            Transform destination, Dictionary<string, Transform> targetBones,
            Transform targetHips, Material material)
        {
            GameObject source = Instantiate(sourcePrefab);
            source.SetActive(false);
            try
            {
                SkinnedMeshRenderer sourceRenderer = FindSingleRenderer(source, sourcePrefab.name);
                Transform[] remapped = new Transform[sourceRenderer.bones.Length];
                for (int i = 0; i < remapped.Length; i++)
                {
                    Transform sourceBone = sourceRenderer.bones[i];
                    if (sourceBone == null || !targetBones.TryGetValue(BoneKey(sourceBone.name), out remapped[i]))
                        throw new InvalidOperationException($"{slot} 无法映射骨骼：{sourceBone?.name ?? "<null>"}");
                }

                var rendererObject = new GameObject("Part_" + slot);
                rendererObject.transform.SetParent(destination, false);
                rendererObject.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                rendererObject.transform.localScale = Vector3.one;

                // FBX 的轴转换和 0.01/100 互逆缩放不能拆成 position/rotation/lossyScale；
                // 直接把完整矩阵烘入私有网格，之后所有部件都位于 BODY 的同一模型空间。
                Matrix4x4 sourceToTarget = destination.worldToLocalMatrix *
                                                sourceRenderer.transform.localToWorldMatrix;
                Mesh mesh = Instantiate(sourceRenderer.sharedMesh);
                mesh.name = sourceRenderer.sharedMesh.name + "_DDDDD_TargetSpace";
                TransformMesh(mesh, sourceToTarget);
                AdaptUsingBindPoses(mesh, sourceRenderer.sharedMesh.bindposes,
                    sourceToTarget, rendererObject.transform, remapped);

                var renderer = rendererObject.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = sourceRenderer.sharedMaterials;
                ApplyMaterial(renderer, material);
                renderer.bones = remapped;
                renderer.rootBone = targetHips;
                mesh.RecalculateBounds();
                renderer.localBounds = mesh.bounds;
                renderer.quality = sourceRenderer.quality;
                renderer.updateWhenOffscreen = true;
                renderer.shadowCastingMode = sourceRenderer.shadowCastingMode;
                renderer.receiveShadows = sourceRenderer.receiveShadows;
                renderer.enabled = true;
                return renderer;
            }
            finally
            {
                Destroy(source);
            }
        }

        static void ApplyMaterial(SkinnedMeshRenderer renderer, Material material)
        {
            if (material == null) return;
            renderer.sharedMaterials = Enumerable.Repeat(material,
                Mathf.Max(1, renderer.sharedMesh.subMeshCount)).ToArray();
        }

        static void AdaptToCanonicalRestPose(Mesh mesh, Transform meshTransform,
            Transform[] sourceBones, Transform[] targetBones)
        {
            BoneWeight[] weights = mesh.boneWeights;
            Vector3[] vertices = mesh.vertices;
            if (weights.Length != vertices.Length || sourceBones.Length != targetBones.Length)
                throw new InvalidOperationException("DDDDD 静止位适配失败：顶点权重或骨骼数量不一致。");
            var corrections = new Matrix4x4[sourceBones.Length];
            var normalCorrections = new Matrix4x4[sourceBones.Length];
            Matrix4x4 meshToWorld = meshTransform.localToWorldMatrix;
            Matrix4x4 worldToMesh = meshTransform.worldToLocalMatrix;
            for (int i = 0; i < corrections.Length; i++)
            {
                Matrix4x4 sourceRest = Matrix4x4.TRS(sourceBones[i].position,
                    sourceBones[i].rotation, Vector3.one);
                Matrix4x4 targetRest = Matrix4x4.TRS(targetBones[i].position,
                    targetBones[i].rotation, Vector3.one);
                corrections[i] = worldToMesh * targetRest * sourceRest.inverse * meshToWorld;
                normalCorrections[i] = corrections[i].inverse.transpose;
            }
            Vector3[] normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            for (int i = 0; i < vertices.Length; i++)
            {
                BoneWeight weight = weights[i];
                float total = WeightSum(weight);
                if (total <= 1e-8f) throw new InvalidOperationException($"DDDDD 顶点 {i} 没有有效骨骼权重。");
                Vector3 original = vertices[i];
                vertices[i] = WeightedPoint(original, weight, corrections) / total;
                if (normals.Length == vertices.Length)
                    normals[i] = (WeightedVector(normals[i], weight, normalCorrections) / total).normalized;
                if (tangents.Length == vertices.Length)
                {
                    Vector3 tangent = (WeightedVector(new Vector3(tangents[i].x,
                        tangents[i].y, tangents[i].z), weight, normalCorrections) / total).normalized;
                    tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, tangents[i].w);
                }
            }
            mesh.vertices = vertices;
            if (normals.Length == vertices.Length) mesh.normals = normals;
            if (tangents.Length == vertices.Length) mesh.tangents = tangents;
        }

        static void AdaptUsingBindPoses(Mesh mesh, Matrix4x4[] sourceBindposes,
            Matrix4x4 sourceToTarget, Transform meshTransform, Transform[] targetBones)
        {
            BoneWeight[] weights = mesh.boneWeights;
            Vector3[] vertices = mesh.vertices;
            if (sourceBindposes.Length != targetBones.Length || weights.Length != vertices.Length)
                throw new InvalidOperationException("DDDDD BindPose 适配输入不一致。");

            Matrix4x4 bakedToSource = sourceToTarget.inverse;
            var corrections = new Matrix4x4[targetBones.Length];
            var normalCorrections = new Matrix4x4[targetBones.Length];
            for (int i = 0; i < targetBones.Length; i++)
            {
                Matrix4x4 targetBindpose = targetBones[i].worldToLocalMatrix *
                                           meshTransform.localToWorldMatrix;
                corrections[i] = targetBindpose.inverse * sourceBindposes[i] * bakedToSource;
                normalCorrections[i] = corrections[i].inverse.transpose;
            }

            Vector3[] normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            for (int i = 0; i < vertices.Length; i++)
            {
                BoneWeight weight = weights[i];
                float total = WeightSum(weight);
                if (total <= 1e-8f)
                    throw new InvalidOperationException($"DDDDD 顶点 {i} 没有有效骨骼权重。");
                vertices[i] = WeightedPoint(vertices[i], weight, corrections) / total;
                if (normals.Length == vertices.Length)
                    normals[i] = (WeightedVector(normals[i], weight, normalCorrections) / total).normalized;
                if (tangents.Length == vertices.Length)
                {
                    Vector3 tangent = (WeightedVector(new Vector3(tangents[i].x,
                        tangents[i].y, tangents[i].z), weight, normalCorrections) / total).normalized;
                    tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, tangents[i].w);
                }
            }
            mesh.vertices = vertices;
            if (normals.Length == vertices.Length) mesh.normals = normals;
            if (tangents.Length == vertices.Length) mesh.tangents = tangents;
        }

        static float WeightSum(BoneWeight weight) =>
            weight.weight0 + weight.weight1 + weight.weight2 + weight.weight3;

        static Vector3 WeightedPoint(Vector3 value, BoneWeight weight, Matrix4x4[] matrices) =>
            matrices[weight.boneIndex0].MultiplyPoint3x4(value) * weight.weight0 +
            matrices[weight.boneIndex1].MultiplyPoint3x4(value) * weight.weight1 +
            matrices[weight.boneIndex2].MultiplyPoint3x4(value) * weight.weight2 +
            matrices[weight.boneIndex3].MultiplyPoint3x4(value) * weight.weight3;

        static Vector3 WeightedVector(Vector3 value, BoneWeight weight, Matrix4x4[] matrices) =>
            matrices[weight.boneIndex0].MultiplyVector(value) * weight.weight0 +
            matrices[weight.boneIndex1].MultiplyVector(value) * weight.weight1 +
            matrices[weight.boneIndex2].MultiplyVector(value) * weight.weight2 +
            matrices[weight.boneIndex3].MultiplyVector(value) * weight.weight3;

        static SkinnedMeshRenderer CombineParts(GameObject root,
            SkinnedMeshRenderer[] renderers, Transform hips)
        {
            GameObject node = new GameObject("DDDDD_CombinedCharacterMesh");
            // Never inherit an FBX renderer parent's reciprocal 0.01/100 scale.
            // The combined renderer lives directly under the runtime character root;
            // every source renderer matrix is baked into this identity model space.
            node.transform.SetParent(root.transform, false);
            node.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            node.transform.localScale = Vector3.one;

            var bones = new List<Transform>();
            var boneMap = new Dictionary<Transform, int>();
            foreach (SkinnedMeshRenderer renderer in renderers)
            foreach (Transform bone in renderer.bones)
                if (bone != null && !boneMap.ContainsKey(bone))
                {
                    boneMap.Add(bone, bones.Count);
                    bones.Add(bone);
                }

            int total = renderers.Sum(value => value.sharedMesh.vertexCount);
            int cursor = 0;
            var vertices = new Vector3[total];
            var normals = new Vector3[total];
            var tangents = new Vector4[total];
            var colors = new Color[total];
            var weights = new BoneWeight[total];
            var uvs = Enumerable.Range(0, 4).Select(_ => new Vector2[total]).ToArray();
            var triangles = new List<int[]>();
            var materials = new List<Material>();

            foreach (SkinnedMeshRenderer renderer in renderers)
            {
                Mesh mesh = renderer.sharedMesh;
                int offset = cursor;
                Matrix4x4 positionMatrix = node.transform.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                Matrix4x4 normalMatrix = positionMatrix.inverse.transpose;
                Vector3[] sourceVertices = mesh.vertices;
                Vector3[] sourceNormals = mesh.normals;
                Vector4[] sourceTangents = mesh.tangents;
                Color[] sourceColors = mesh.colors;
                BoneWeight[] sourceWeights = mesh.boneWeights;
                var sourceUvs = new Vector2[4][];
                for (int channel = 0; channel < 4; channel++)
                {
                    var list = new List<Vector2>();
                    mesh.GetUVs(channel, list);
                    sourceUvs[channel] = list.Count == mesh.vertexCount ? list.ToArray() : new Vector2[mesh.vertexCount];
                }
                for (int i = 0; i < mesh.vertexCount; i++, cursor++)
                {
                    vertices[cursor] = positionMatrix.MultiplyPoint3x4(sourceVertices[i]);
                    normals[cursor] = sourceNormals.Length == mesh.vertexCount
                        ? normalMatrix.MultiplyVector(sourceNormals[i]).normalized : Vector3.up;
                    if (sourceTangents.Length == mesh.vertexCount)
                    {
                        Vector3 tangent = normalMatrix.MultiplyVector(new Vector3(sourceTangents[i].x,
                            sourceTangents[i].y, sourceTangents[i].z)).normalized;
                        tangents[cursor] = new Vector4(tangent.x, tangent.y, tangent.z, sourceTangents[i].w);
                    }
                    else tangents[cursor] = new Vector4(1f, 0f, 0f, 1f);
                    colors[cursor] = sourceColors.Length == mesh.vertexCount ? sourceColors[i] : Color.white;
                    for (int channel = 0; channel < 4; channel++) uvs[channel][cursor] = sourceUvs[channel][i];
                    weights[cursor] = RemapWeight(sourceWeights[i], renderer.bones, boneMap);
                }
                for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
                {
                    triangles.Add(mesh.GetTriangles(subMesh).Select(value => value + offset).ToArray());
                    materials.Add(subMesh < renderer.sharedMaterials.Length
                        ? renderer.sharedMaterials[subMesh] : null);
                }
            }

            Transform[] destinationBones = bones.ToArray();
            var combinedMesh = new Mesh
            {
                name = root.name + "_DDDDD_Combined",
                indexFormat = total > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                vertices = vertices,
                normals = normals,
                tangents = tangents,
                colors = colors,
                boneWeights = weights,
                bindposes = destinationBones.Select(bone =>
                    bone.worldToLocalMatrix * node.transform.localToWorldMatrix).ToArray(),
                subMeshCount = triangles.Count,
            };
            for (int channel = 0; channel < 4; channel++)
                combinedMesh.SetUVs(channel, uvs[channel].ToList());
            for (int subMesh = 0; subMesh < triangles.Count; subMesh++)
                combinedMesh.SetTriangles(triangles[subMesh], subMesh, false);
            combinedMesh.RecalculateBounds();

            var result = node.AddComponent<SkinnedMeshRenderer>();
            result.sharedMesh = combinedMesh;
            result.sharedMaterials = materials.ToArray();
            result.bones = destinationBones;
            result.rootBone = hips;
            result.localBounds = combinedMesh.bounds;
            result.updateWhenOffscreen = true;
            foreach (SkinnedMeshRenderer renderer in renderers) renderer.enabled = false;
            return result;
        }

        static BoneWeight RemapWeight(BoneWeight source, Transform[] sourceBones,
            Dictionary<Transform, int> destination)
        {
            return new BoneWeight
            {
                boneIndex0 = destination[sourceBones[source.boneIndex0]], weight0 = source.weight0,
                boneIndex1 = destination[sourceBones[source.boneIndex1]], weight1 = source.weight1,
                boneIndex2 = destination[sourceBones[source.boneIndex2]], weight2 = source.weight2,
                boneIndex3 = destination[sourceBones[source.boneIndex3]], weight3 = source.weight3,
            };
        }

        static void TransformMesh(Mesh mesh, Matrix4x4 matrix)
        {
            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            Matrix4x4 normalMatrix = matrix.inverse.transpose;
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = matrix.MultiplyPoint3x4(vertices[i]);
                if (normals.Length == vertices.Length)
                    normals[i] = normalMatrix.MultiplyVector(normals[i]).normalized;
                if (tangents.Length == vertices.Length)
                {
                    Vector3 tangent = normalMatrix.MultiplyVector(
                        new Vector3(tangents[i].x, tangents[i].y, tangents[i].z)).normalized;
                    tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, tangents[i].w);
                }
            }
            mesh.vertices = vertices;
            if (normals.Length == vertices.Length) mesh.normals = normals;
            if (tangents.Length == vertices.Length) mesh.tangents = tangents;
        }

        static void AlignMeshBySeamRing(SkinnedMeshRenderer body, int bodyRole,
            SkinnedMeshRenderer part, int partRole, string slot)
        {
            Vector3[] target = ReadRoleStatic(body, bodyRole);
            Vector3[] source = ReadRoleStatic(part, partRole);
            if (target.Length != 64 || source.Length != 64)
                throw new InvalidOperationException($"{slot} 逻辑接缝点不是 64：{target.Length}/{source.Length}");

            Vector3 sourceCenter = Average(source);
            Vector3 targetCenter = Average(target);
            Quaternion rotation = BestRingRotation(source, target, sourceCenter, targetCenter);

            Mesh mesh = part.sharedMesh;
            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 world = part.transform.TransformPoint(vertices[i]);
                Vector3 aligned = targetCenter + rotation * (world - sourceCenter);
                vertices[i] = part.transform.InverseTransformPoint(aligned);
                if (normals.Length == vertices.Length)
                    normals[i] = part.transform.InverseTransformDirection(
                        rotation * part.transform.TransformDirection(normals[i])).normalized;
                if (tangents.Length == vertices.Length)
                {
                    Vector3 worldTangent = part.transform.TransformDirection(
                        new Vector3(tangents[i].x, tangents[i].y, tangents[i].z));
                    Vector3 localTangent = part.transform.InverseTransformDirection(rotation * worldTangent).normalized;
                    tangents[i] = new Vector4(localTangent.x, localTangent.y, localTangent.z, tangents[i].w);
                }
            }
            mesh.vertices = vertices;
            if (normals.Length == vertices.Length) mesh.normals = normals;
            if (tangents.Length == vertices.Length) mesh.tangents = tangents;
        }

        static Quaternion BestRingRotation(Vector3[] source, Vector3[] target,
            Vector3 sourceCenter, Vector3 targetCenter)
        {
            Vector3 sourceNormal = RingNormal(source, sourceCenter);
            Vector3 targetNormal = RingNormal(target, targetCenter);
            if (Vector3.Dot(sourceNormal, targetNormal) < 0f) sourceNormal = -sourceNormal;
            Quaternion normalRotation = Quaternion.FromToRotation(sourceNormal, targetNormal);
            Vector3 sourceAxis = Vector3.ProjectOnPlane(source[0] - sourceCenter, sourceNormal).normalized;
            Vector3 targetAxis = Vector3.ProjectOnPlane(target[0] - targetCenter, targetNormal).normalized;
            Vector3 rotatedAxis = Vector3.ProjectOnPlane(normalRotation * sourceAxis, targetNormal).normalized;
            float twist = Vector3.SignedAngle(rotatedAxis, targetAxis, targetNormal);
            Quaternion candidate = Quaternion.AngleAxis(twist, targetNormal) * normalRotation;
            candidate = Quaternion.RotateTowards(Quaternion.identity, candidate, 30f);
            return RingRms(source, target, sourceCenter, targetCenter, candidate) <
                   RingRms(source, target, sourceCenter, targetCenter, Quaternion.identity)
                ? candidate
                : Quaternion.identity;
        }

        static void SnapSeamRing(SkinnedMeshRenderer body, int bodyRole,
            SkinnedMeshRenderer part, int partRole, string slot)
        {
            Vector3[] target = ReadRoleStatic(body, bodyRole);
            Vector3[] source = ReadRoleStatic(part, partRole);
            if (target.Length != 64 || source.Length != 64)
                throw new InvalidOperationException($"{slot} 无法贴合：逻辑点 {target.Length}/{source.Length}");

            int bestShift = 0;
            int bestDirection = 1;
            double bestError = double.PositiveInfinity;
            for (int direction = -1; direction <= 1; direction += 2)
            for (int shift = 0; shift < 64; shift++)
            {
                double error = 0.0;
                for (int i = 0; i < 64; i++)
                {
                    int targetIndex = Mod(direction * i + shift, 64);
                    error += (source[i] - target[targetIndex]).sqrMagnitude;
                }
                if (error >= bestError) continue;
                bestError = error;
                bestShift = shift;
                bestDirection = direction;
            }

            Mesh mesh = part.sharedMesh;
            Vector2[] uv2 = mesh.uv2;
            Vector3[] vertices = mesh.vertices;
            int[] orders = Enumerable.Range(0, uv2.Length)
                .Where(i => Mathf.RoundToInt(uv2[i].x) == partRole)
                .Select(i => Mathf.RoundToInt(uv2[i].y)).Distinct().OrderBy(value => value).ToArray();
            if (orders.Length != 64)
                throw new InvalidOperationException($"{slot} 无法贴合：唯一 Order 数为 {orders.Length}");
            var orderToIndex = new Dictionary<int, int>();
            for (int i = 0; i < orders.Length; i++) orderToIndex.Add(orders[i], i);

            for (int i = 0; i < uv2.Length; i++)
            {
                if (Mathf.RoundToInt(uv2[i].x) != partRole) continue;
                int sourceIndex = orderToIndex[Mathf.RoundToInt(uv2[i].y)];
                int targetIndex = Mod(bestDirection * sourceIndex + bestShift, 64);
                vertices[i] = part.transform.InverseTransformPoint(target[targetIndex]);
            }
            mesh.vertices = vertices;
            Debug.Log($"DDDDD_SEAM_SNAP slot={slot} direction={bestDirection} shift={bestShift} " +
                      $"preSnapRms={Math.Sqrt(bestError / 64.0):F6}m");
        }

        static int Mod(int value, int modulus)
        {
            int result = value % modulus;
            return result < 0 ? result + modulus : result;
        }

        static Vector3 RingNormal(Vector3[] points, Vector3 center)
        {
            Vector3 normal = Vector3.zero;
            for (int i = 0; i < points.Length; i++)
                normal += Vector3.Cross(points[i] - center, points[(i + 1) % points.Length] - center);
            return normal.sqrMagnitude > 1e-12f ? normal.normalized : Vector3.forward;
        }

        static float RingRms(Vector3[] source, Vector3[] target, Vector3 sourceCenter,
            Vector3 targetCenter, Quaternion rotation)
        {
            double sum = 0.0;
            for (int i = 0; i < source.Length; i++)
            {
                float distance = Vector3.Distance(target[i],
                    targetCenter + rotation * (source[i] - sourceCenter));
                sum += distance * distance;
            }
            return Mathf.Sqrt((float)(sum / source.Length));
        }

        static Vector3 Average(Vector3[] values)
        {
            Vector3 total = Vector3.zero;
            foreach (Vector3 value in values) total += value;
            return total / values.Length;
        }

        static Dictionary<string, Transform> BuildBoneMap(GameObject root)
        {
            var result = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            foreach (Transform value in root.GetComponentsInChildren<Transform>(true))
            {
                string key = BoneKey(value.name);
                if (!result.ContainsKey(key)) result.Add(key, value);
            }
            return result;
        }

        static string BoneKey(string value)
        {
            int colon = value.LastIndexOf(':');
            if (colon >= 0) value = value.Substring(colon + 1);
            return new string(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        }

        static SkinnedMeshRenderer FindSingleRenderer(GameObject root, string label)
        {
            SkinnedMeshRenderer[] renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(value => value.sharedMesh != null).ToArray();
            if (renderers.Length != 1)
                throw new InvalidOperationException($"{label} 预期 1 个蒙皮网格，实际 {renderers.Length}");
            return renderers[0];
        }

        static void Validate(Outfit outfit)
        {
            if (outfit == null || outfit.body == null || outfit.gloveLeft == null || outfit.gloveRight == null ||
                outfit.shoeLeft == null || outfit.shoeRight == null)
                throw new InvalidOperationException("DDDDD 套装资源未配置完整。");
        }

        void LateUpdate()
        {
            if (current == null || activeRenderers.Count != 5) return;
            try
            {
                float leftWrist = MeasurePair("BODY", 5, "GL", 6);
                float rightWrist = MeasurePair("BODY", 7, "GR", 8);
                float leftAnkle = MeasurePair("BODY", 9, "SL", 10);
                float rightAnkle = MeasurePair("BODY", 11, "SR", 12);
                status = $"{currentCode} | 接缝最大距离(m)：左腕 {leftWrist:F5}，右腕 {rightWrist:F5}，左踝 {leftAnkle:F5}，右踝 {rightAnkle:F5}";
            }
            catch (Exception exception)
            {
                status = "接缝检测失败：" + exception.Message;
            }
        }

        float MeasurePair(string aSlot, int aRole, string bSlot, int bRole)
        {
            Vector3[] a = ReadRoleStatic(activeRenderers[aSlot], aRole);
            Vector3[] b = ReadRoleStatic(activeRenderers[bSlot], bRole);
            if (a.Length != 64 || b.Length != 64)
                throw new InvalidOperationException($"{aSlot}/{bSlot} 标记点不是 64：{a.Length}/{b.Length}");
            // FBX may reverse or cyclically shift an edge-loop's Order.  For the visible seam gap
            // use a symmetric nearest-point distance; Order is still retained for rigid fitting.
            float maximum = 0f;
            foreach (Vector3 point in a)
                maximum = Mathf.Max(maximum, b.Min(other => Vector3.Distance(point, other)));
            foreach (Vector3 point in b)
                maximum = Mathf.Max(maximum, a.Min(other => Vector3.Distance(point, other)));
            return maximum;
        }

        static Vector3[] ReadRole(SkinnedMeshRenderer renderer, int role)
        {
            Mesh source = renderer.sharedMesh;
            Vector2[] uv2 = source.uv2;
            if (uv2 == null || uv2.Length != source.vertexCount)
                throw new InvalidOperationException(renderer.name + " 缺少 MODSEAM_ID/UV2");
            var baked = new Mesh();
            renderer.BakeMesh(baked);
            Vector3[] vertices = baked.vertices;
            var values = new Dictionary<int, List<Vector3>>();
            for (int i = 0; i < uv2.Length; i++)
                if (Mathf.RoundToInt(uv2[i].x) == role)
                {
                    int order = Mathf.RoundToInt(uv2[i].y);
                    if (!values.TryGetValue(order, out List<Vector3> duplicates))
                        values.Add(order, duplicates = new List<Vector3>());
                    duplicates.Add(renderer.transform.TransformPoint(vertices[i]));
                }
            Destroy(baked);
            return values.OrderBy(value => value.Key).Select(value => Average(value.Value.ToArray())).ToArray();
        }

        static Vector3[] ReadRoleStatic(SkinnedMeshRenderer renderer, int role)
        {
            Mesh mesh = renderer.sharedMesh;
            Vector2[] uv2 = mesh.uv2;
            Vector3[] vertices = mesh.vertices;
            if (uv2 == null || uv2.Length != vertices.Length)
                throw new InvalidOperationException(renderer.name + " 缺少 MODSEAM_ID/UV2");
            var values = new Dictionary<int, List<Vector3>>();
            for (int i = 0; i < uv2.Length; i++)
            {
                if (Mathf.RoundToInt(uv2[i].x) != role) continue;
                int order = Mathf.RoundToInt(uv2[i].y);
                if (!values.TryGetValue(order, out List<Vector3> duplicates))
                    values.Add(order, duplicates = new List<Vector3>());
                duplicates.Add(renderer.transform.TransformPoint(vertices[i]));
            }
            return values.OrderBy(value => value.Key)
                .Select(value => Average(value.Value.ToArray())).ToArray();
        }

        void OnGUI()
        {
            if (!panelVisible)
            {
                GUILayout.BeginArea(new Rect(18, 18, 250, 34), GUI.skin.box);
                GUILayout.Label("按 C 打开 DDDDD 换装面板");
                GUILayout.EndArea();
                return;
            }

            GUILayout.BeginArea(new Rect(18, 18, 500, 390), "DDDDD 手动换装系统", GUI.skin.window);
            GUILayout.Label("C：关闭面板　WASD：移动　Shift：奔跑　Space：跳跃　Q/E：相机缩放");
            GUILayout.Label("F1–F5：依次切换五个对象　Enter：应用当前选择");
            GUILayout.Label("数字 1–4：载入快捷搭配（载入后仍需点击应用或按 Enter）");
            GUILayout.Label(status.Replace("接缝最大距离", "接缝几何近邻最大距离"));
            GUILayout.Space(6f);
            int oldBody = pendingBody;
            int oldGloveLeft = pendingGloveLeft;
            int oldGloveRight = pendingGloveRight;
            int oldShoeLeft = pendingShoeLeft;
            int oldShoeRight = pendingShoeRight;
            pendingBody = DrawStyle("主体", pendingBody);
            pendingGloveLeft = DrawStyle("左手", pendingGloveLeft);
            pendingGloveRight = DrawStyle("右手", pendingGloveRight);
            pendingShoeLeft = DrawStyle("左鞋", pendingShoeLeft);
            pendingShoeRight = DrawStyle("右鞋", pendingShoeRight);
            if (oldBody != pendingBody || oldGloveLeft != pendingGloveLeft ||
                oldGloveRight != pendingGloveRight || oldShoeLeft != pendingShoeLeft ||
                oldShoeRight != pendingShoeRight)
                status = $"待应用 {PendingCode()}";
            GUILayout.Space(6f);
            GUI.backgroundColor = new Color(.35f, .8f, .45f);
            if (GUILayout.Button($"应用当前选择：{PendingCode()}", GUILayout.Height(36f))) ApplyPending();
            GUI.backgroundColor = Color.white;
            GUILayout.Label("快捷搭配：");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1 初始")) SelectPreset(1, 1, 1, 1, 1);
            if (GUILayout.Button("2 久经沙场")) SelectPreset(2, 2, 2, 2, 2);
            if (GUILayout.Button("3 交叉 A")) SelectPreset(1, 2, 2, 2, 2);
            if (GUILayout.Button("4 交叉 B")) SelectPreset(2, 1, 1, 1, 1);
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        static int DrawStyle(string label, int selected)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(60f));
            int result = GUILayout.SelectionGrid(Mathf.Clamp(selected, 1, 2) - 1,
                new[] { "初始", "久经沙场" }, 2);
            GUILayout.EndHorizontal();
            return result + 1;
        }
    }
}
