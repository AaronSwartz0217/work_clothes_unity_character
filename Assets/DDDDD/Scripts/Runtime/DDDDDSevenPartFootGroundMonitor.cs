using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DDDDD.Wardrobe
{
    /// <summary>复刻 CCCCC 物理实验场景的只读脚底贴地监视器。</summary>
    [AddComponentMenu("DDDDD Wardrobe/Seven Part Foot Ground Monitor")]
    public sealed class DDDDDSevenPartFootGroundMonitor : MonoBehaviour
    {
        [SerializeField] DDDDDSevenPartWardrobeProcessor processor;
        [SerializeField] float groundY;
        [SerializeField, Min(0.001f)] float contactTolerance = 0.035f;
        [SerializeField, Min(0.001f)] float penetrationTolerance = 0.025f;
        [SerializeField] bool showOverlay = true;

        SkinnedMeshRenderer rendererToMeasure;
        Mesh bakedMesh;
        int[] leftFootVertices = Array.Empty<int>();
        int[] rightFootVertices = Array.Empty<int>();
        string status = "等待角色";

        public float LeftClearance { get; private set; } = float.NaN;
        public float RightClearance { get; private set; } = float.NaN;
        public string Status => status;

        public void Configure(DDDDDSevenPartWardrobeProcessor value, float floorY = 0f)
        {
            Unsubscribe();
            processor = value;
            groundY = floorY;
            Subscribe();
            SetCharacter(processor == null ? null : processor.CurrentCharacter);
        }

        void Awake()
        {
            if (processor == null) processor = FindObjectOfType<DDDDDSevenPartWardrobeProcessor>();
            Subscribe();
            SetCharacter(processor == null ? null : processor.CurrentCharacter);
        }

        void Subscribe()
        {
            if (processor == null) return;
            processor.CharacterReplaced -= SetCharacter;
            processor.CharacterReplaced += SetCharacter;
        }

        void Unsubscribe()
        {
            if (processor != null) processor.CharacterReplaced -= SetCharacter;
        }

        void SetCharacter(GameObject value)
        {
            rendererToMeasure = value == null ? null : value
                .GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(item => item.enabled && item.sharedMesh != null);
            leftFootVertices = Array.Empty<int>();
            rightFootVertices = Array.Empty<int>();
            if (rendererToMeasure == null)
            {
                status = "未找到最终蒙皮网格";
                return;
            }
            BuildFootVertexSets(rendererToMeasure, out leftFootVertices, out rightFootVertices);
            status = $"脚底采样就绪 L={leftFootVertices.Length} R={rightFootVertices.Length}";
        }

        void LateUpdate()
        {
            if (rendererToMeasure == null || rendererToMeasure.sharedMesh == null) return;
            if (bakedMesh == null)
            {
                bakedMesh = new Mesh { name = "DDDDD_CCCCC_Mode_FootGround_Baked" };
                bakedMesh.MarkDynamic();
            }
            rendererToMeasure.BakeMesh(bakedMesh);
            Vector3[] vertices = bakedMesh.vertices;
            LeftClearance = MinimumWorldY(vertices, leftFootVertices, rendererToMeasure.transform) - groundY;
            RightClearance = MinimumWorldY(vertices, rightFootVertices, rendererToMeasure.transform) - groundY;
            status = $"左脚 {Describe(LeftClearance)}  右脚 {Describe(RightClearance)}";
        }

        string Describe(float clearance)
        {
            if (float.IsNaN(clearance)) return "无采样";
            if (clearance < -penetrationTolerance) return $"穿地 {clearance:F3}m";
            if (Mathf.Abs(clearance) <= contactTolerance) return $"贴地 {clearance:F3}m";
            return $"离地 +{clearance:F3}m";
        }

        void OnGUI()
        {
            if (!showOverlay) return;
            var rect = new Rect(15f, Mathf.Max(15f, Screen.height - 76f), 540f, 56f);
            GUI.Box(rect, "DDDDD脚底实时检测（地面Y=" + groundY.ToString("F3") + "）\n" + status);
        }

        void OnDestroy()
        {
            Unsubscribe();
            if (bakedMesh != null) Destroy(bakedMesh);
        }

        static void BuildFootVertexSets(SkinnedMeshRenderer renderer,
            out int[] leftVertices, out int[] rightVertices)
        {
            bool[] leftBones = renderer.bones.Select(item => IsFootBone(item, true)).ToArray();
            bool[] rightBones = renderer.bones.Select(item => IsFootBone(item, false)).ToArray();
            BoneWeight[] weights = renderer.sharedMesh.boneWeights;
            var left = new List<int>();
            var right = new List<int>();
            for (int index = 0; index < weights.Length; index++)
            {
                float leftWeight = WeightFor(weights[index], leftBones);
                float rightWeight = WeightFor(weights[index], rightBones);
                if (leftWeight >= 0.05f && leftWeight >= rightWeight) left.Add(index);
                if (rightWeight >= 0.05f && rightWeight >= leftWeight) right.Add(index);
            }
            leftVertices = left.ToArray();
            rightVertices = right.ToArray();
        }

        static float MinimumWorldY(Vector3[] vertices, int[] indices, Transform meshTransform)
        {
            if (vertices == null || indices == null || indices.Length == 0 || meshTransform == null)
                return float.NaN;
            float minimum = float.PositiveInfinity;
            foreach (int index in indices)
                if ((uint)index < (uint)vertices.Length)
                    minimum = Mathf.Min(minimum, meshTransform.TransformPoint(vertices[index]).y);
            return float.IsPositiveInfinity(minimum) ? float.NaN : minimum;
        }

        static bool IsFootBone(Transform bone, bool left)
        {
            if (bone == null) return false;
            string key = new string(bone.name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
            string side = left ? "left" : "right";
            return key.Contains(side + "foot") || key.Contains(side + "toe");
        }

        static float WeightFor(BoneWeight value, bool[] mask)
        {
            float result = 0f;
            Add(value.boneIndex0, value.weight0, mask, ref result);
            Add(value.boneIndex1, value.weight1, mask, ref result);
            Add(value.boneIndex2, value.weight2, mask, ref result);
            Add(value.boneIndex3, value.weight3, mask, ref result);
            return result;
        }

        static void Add(int index, float weight, bool[] mask, ref float result)
        {
            if ((uint)index < (uint)mask.Length && mask[index]) result += weight;
        }
    }
}
