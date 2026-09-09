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

        GameObject current;
        string currentCode = "未应用";
        string status = "等待应用";
        readonly Dictionary<string, SkinnedMeshRenderer> activeRenderers =
            new Dictionary<string, SkinnedMeshRenderer>(StringComparer.Ordinal);

        public void Configure(GameObject initialBody, GameObject initialLeftHand, GameObject initialRightHand,
            GameObject initialLeftShoe, GameObject initialRightShoe, GameObject veteranBody,
            GameObject veteranLeftHand, GameObject veteranRightHand, GameObject veteranLeftShoe,
            GameObject veteranRightShoe, Material initialMaterial, Material veteranMaterial)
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
        }

        void Start()
        {
            if (applyOnStart) Apply(1, 1);
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Alpha1)) Apply(1, 1);
            if (Input.GetKeyDown(KeyCode.Alpha2)) Apply(2, 2);
            if (Input.GetKeyDown(KeyCode.Alpha3)) Apply(1, 2);
            if (Input.GetKeyDown(KeyCode.Alpha4)) Apply(2, 1);
        }

        public void Apply(int bodyStyle, int limbStyle)
        {
            Outfit bodyOutfit = bodyStyle == 1 ? initial : veteran;
            Outfit limbOutfit = limbStyle == 1 ? initial : veteran;
            Validate(bodyOutfit);
            Validate(limbOutfit);

            if (current != null) Destroy(current);
            activeRenderers.Clear();

            current = Instantiate(bodyOutfit.body, transform);
            current.name = $"DDDDD_应用结果_{bodyStyle}{limbStyle}";
            current.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            current.transform.localScale = Vector3.one;
            current.SetActive(false);

            SkinnedMeshRenderer bodyRenderer = FindSingleRenderer(current, bodyOutfit.body.name);
            ApplyMaterial(bodyRenderer, bodyOutfit.material);
            activeRenderers.Add("BODY", bodyRenderer);
            Dictionary<string, Transform> targetBones = BuildBoneMap(current);

            AttachPart(limbOutfit.gloveLeft, "GL", current.transform, targetBones, bodyRenderer, 5, 6, limbOutfit.material);
            AttachPart(limbOutfit.gloveRight, "GR", current.transform, targetBones, bodyRenderer, 7, 8, limbOutfit.material);
            AttachPart(limbOutfit.shoeLeft, "SL", current.transform, targetBones, bodyRenderer, 9, 10, limbOutfit.material);
            AttachPart(limbOutfit.shoeRight, "SR", current.transform, targetBones, bodyRenderer, 11, 12, limbOutfit.material);

            foreach (Animator animator in current.GetComponentsInChildren<Animator>(true))
                animator.applyRootMotion = false;
            current.SetActive(true);
            currentCode = $"主体{bodyStyle} / 手脚{limbStyle}";
            status = $"已应用 {currentCode}；5 个蒙皮对象共用主体骨架，已重建 BindPose 并按接缝环对齐。";
            Debug.Log("DDDDD_APPLY_PASS " + status);
        }

        void AttachPart(GameObject sourcePrefab, string slot, Transform destination,
            Dictionary<string, Transform> targetBones, SkinnedMeshRenderer bodyRenderer,
            int bodyRole, int partRole, Material material)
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

                var renderer = rendererObject.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = sourceRenderer.sharedMaterials;
                ApplyMaterial(renderer, material);
                renderer.bones = remapped;
                renderer.rootBone = sourceRenderer.rootBone != null &&
                                    targetBones.TryGetValue(BoneKey(sourceRenderer.rootBone.name), out Transform rootBone)
                    ? rootBone
                    : remapped.FirstOrDefault();
                mesh.bindposes = BuildBindposesFromBody(bodyRenderer, renderer, remapped);
                AlignMeshBySeamRing(bodyRenderer, bodyRole, renderer, partRole, slot);
                SnapSeamRing(bodyRenderer, bodyRole, renderer, partRole, slot);
                mesh.RecalculateBounds();
                renderer.localBounds = mesh.bounds;
                renderer.quality = sourceRenderer.quality;
                renderer.updateWhenOffscreen = true;
                renderer.shadowCastingMode = sourceRenderer.shadowCastingMode;
                renderer.receiveShadows = sourceRenderer.receiveShadows;
                renderer.enabled = true;
                activeRenderers.Add(slot, renderer);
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

        static Matrix4x4[] BuildBindposesFromBody(SkinnedMeshRenderer body,
            SkinnedMeshRenderer part, Transform[] mappedBones)
        {
            Matrix4x4[] sourceBindposes = body.sharedMesh.bindposes;
            if (sourceBindposes.Length != body.bones.Length)
                throw new InvalidOperationException($"BODY 骨骼/BindPose 不一致：{body.bones.Length}/{sourceBindposes.Length}");

            var bodyByBone = new Dictionary<string, Matrix4x4>(StringComparer.OrdinalIgnoreCase);
            Matrix4x4 bodyToPart = body.transform.worldToLocalMatrix * part.transform.localToWorldMatrix;
            for (int i = 0; i < body.bones.Length; i++)
            {
                Transform bone = body.bones[i];
                if (bone == null) continue;
                bodyByBone[BoneKey(bone.name)] = sourceBindposes[i] * bodyToPart;
            }

            var result = new Matrix4x4[mappedBones.Length];
            for (int i = 0; i < mappedBones.Length; i++)
            {
                string key = BoneKey(mappedBones[i].name);
                if (!bodyByBone.TryGetValue(key, out result[i]))
                    throw new InvalidOperationException("BODY BindPose 缺少骨骼：" + mappedBones[i].name);
            }
            return result;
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
            GUILayout.BeginArea(new Rect(18, 18, 650, 150), GUI.skin.box);
            GUILayout.Label("DDDDD 五对象接缝应用测试（当前阶段）");
            GUILayout.Label("1：全套初始　2：全套久经沙场　3：初始主体＋久经沙场手脚　4：久经沙场主体＋初始手脚");
            GUILayout.Label(status.Replace("接缝最大距离", "接缝几何近邻最大距离"));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1 初始")) Apply(1, 1);
            if (GUILayout.Button("2 久经沙场")) Apply(2, 2);
            if (GUILayout.Button("3 交叉 A")) Apply(1, 2);
            if (GUILayout.Button("4 交叉 B")) Apply(2, 1);
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }
    }
}
