using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DDDDD.Wardrobe
{
    [DisallowMultipleComponent]
    public sealed class DDDDDSevenPartWardrobeDemo : MonoBehaviour
    {
        [Serializable]
        public sealed class Outfit
        {
            public string displayName;
            public GameObject head;
            public GameObject top;
            public GameObject gloveLeft;
            public GameObject gloveRight;
            public GameObject pants;
            public GameObject shoeLeft;
            public GameObject shoeRight;
            public Material material;

            public GameObject ForSlot(int slot)
            {
                switch (slot)
                {
                    case 0: return head;
                    case 1: return top;
                    case 2: return gloveLeft;
                    case 3: return gloveRight;
                    case 4: return pants;
                    case 5: return shoeLeft;
                    case 6: return shoeRight;
                    default: throw new ArgumentOutOfRangeException(nameof(slot));
                }
            }
        }

        [SerializeField] Outfit initial = new Outfit { displayName = "初始" };
        [SerializeField] Outfit veteran = new Outfit { displayName = "久经沙场" };
        [SerializeField] GameObject subjectSkeletonPrefab;
        [SerializeField] RuntimeAnimatorController animatorController;
        [SerializeField] KeyCode toggleKey = KeyCode.C;
        [SerializeField] bool panelVisible;
        [SerializeField] bool applyOnStart = true;
        [SerializeField] bool splitWorkAcrossFrames = true;

        readonly int[] pending = { 1, 1, 1, 1, 1 };
        GameObject current;
        Coroutine buildRoutine;
        string currentCode = "未应用";
        string status = "等待应用";
        DDDDDSevenPartBuildReport lastReport;

        public bool IsBuilding => buildRoutine != null;
        public string CurrentCode => currentCode;
        public string Status => status;
        public DDDDDSevenPartBuildReport LastReport => lastReport;
        public GameObject CurrentCharacter => current;

        public void Configure(GameObject subject, Outfit initialOutfit, Outfit veteranOutfit,
            RuntimeAnimatorController controller)
        {
            subjectSkeletonPrefab = subject;
            initial = initialOutfit;
            veteran = veteranOutfit;
            animatorController = controller;
        }

        void Start()
        {
            if (applyOnStart) Apply(1, 1, 1, 1, 1);
        }

        void Update()
        {
            if (Input.GetKeyDown(toggleKey)) panelVisible = !panelVisible;
            if (!panelVisible || IsBuilding) return;
            if (Input.GetKeyDown(KeyCode.F1)) Toggle(0);
            if (Input.GetKeyDown(KeyCode.F2)) Toggle(1);
            if (Input.GetKeyDown(KeyCode.F3)) Toggle(2);
            if (Input.GetKeyDown(KeyCode.F4)) Toggle(3);
            if (Input.GetKeyDown(KeyCode.F5)) Toggle(4);
            if (Input.GetKeyDown(KeyCode.Alpha1)) SelectPreset(1, 1, 1, 1, 1);
            if (Input.GetKeyDown(KeyCode.Alpha2)) SelectPreset(2, 2, 2, 2, 2);
            if (Input.GetKeyDown(KeyCode.Alpha3)) SelectPreset(2, 2, 2, 1, 2);
            if (Input.GetKeyDown(KeyCode.Alpha4)) SelectPreset(1, 2, 1, 2, 1);
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                ApplyPending();
        }

        public void Apply(int head, int top, int gloves, int pants, int shoes)
        {
            SelectPreset(head, top, gloves, pants, shoes);
            ApplyPending();
        }

        public void SelectPreset(int head, int top, int gloves, int pants, int shoes)
        {
            pending[0] = ValidateStyle(head);
            pending[1] = ValidateStyle(top);
            pending[2] = ValidateStyle(gloves);
            pending[3] = ValidateStyle(pants);
            pending[4] = ValidateStyle(shoes);
            status = "待应用 " + PendingCode();
        }

        public void ApplyPending()
        {
            if (IsBuilding)
            {
                status = "上一套仍在处理中";
                return;
            }
            string code = PendingCode();
            DDDDDSevenPartParts parts = BuildParts();
            buildRoutine = StartCoroutine(BuildAndReplace(parts, code));
        }

        IEnumerator BuildAndReplace(DDDDDSevenPartParts parts, string code)
        {
            status = "正在构建 " + code;
            GameObject built = null;
            DDDDDSevenPartBuildReport report = null;
            Exception failure = null;
            IEnumerator operation = splitWorkAcrossFrames
                ? DDDDDSevenPartAssembler.BuildOverFrames(subjectSkeletonPrefab, parts,
                    animatorController, code, (result, value) => { built = result; report = value; })
                : BuildImmediate(parts, code, (result, value) => { built = result; report = value; });
            try
            {
                while (true)
                {
                    object yielded;
                    try
                    {
                        if (!operation.MoveNext()) break;
                        yielded = operation.Current;
                        status = DDDDDSevenPartAssembler.LastRuntimeProgress;
                    }
                    catch (Exception exception)
                    {
                        failure = exception;
                        break;
                    }
                    yield return yielded;
                }
            }
            finally
            {
                (operation as IDisposable)?.Dispose();
            }
            if (failure != null)
            {
                status = "构建失败：" + failure.Message;
                Debug.LogException(failure);
                buildRoutine = null;
                yield break;
            }
            if (built == null)
            {
                status = "构建失败：未返回角色";
                buildRoutine = null;
                yield break;
            }

            built.transform.SetParent(transform, false);
            built.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            built.transform.localScale = Vector3.one;
            ApplySelectedMaterials(built);
            built.SetActive(true);
            DDDDDSevenPartAssembler.ActivateAnimator(built);
            GameObject old = current;
            current = built;
            currentCode = code;
            lastReport = report;
            status = report == null ? "已应用 " + code : report.ToString();
            GetComponentInParent<DDDDDPlayerController>()?.RefreshAnimator(current);
            if (old != null) DDDDDSevenPartAssembler.DestroyGeneratedCharacter(old);
            buildRoutine = null;
            Debug.Log("DDDDD_SEVEN_APPLY_PASS " + status);
        }

        void OnDestroy()
        {
            if (current != null) DDDDDSevenPartAssembler.ReleaseGeneratedMeshes(current);
        }

        IEnumerator BuildImmediate(DDDDDSevenPartParts parts, string code,
            Action<GameObject, DDDDDSevenPartBuildReport> completed)
        {
            GameObject result = DDDDDSevenPartAssembler.Build(subjectSkeletonPrefab, parts,
                animatorController, code, out DDDDDSevenPartBuildReport report);
            completed?.Invoke(result, report);
            yield break;
        }

        DDDDDSevenPartParts BuildParts()
        {
            Outfit head = GetOutfit(pending[0]);
            Outfit top = GetOutfit(pending[1]);
            Outfit gloves = GetOutfit(pending[2]);
            Outfit pants = GetOutfit(pending[3]);
            Outfit shoes = GetOutfit(pending[4]);
            ValidateOutfit(head);
            ValidateOutfit(top);
            ValidateOutfit(gloves);
            ValidateOutfit(pants);
            ValidateOutfit(shoes);
            return new DDDDDSevenPartParts
            {
                head = head.head,
                top = top.top,
                gloveLeft = gloves.gloveLeft,
                gloveRight = gloves.gloveRight,
                pants = pants.pants,
                shoeLeft = shoes.shoeLeft,
                shoeRight = shoes.shoeRight,
                // Both outfits are converted from their authored FBX BindPose to
                // the single subject skeleton by DDDDDSevenPartAssembler.
                trackLimbPosition = true,
            };
        }

        void ApplySelectedMaterials(GameObject root)
        {
            SkinnedMeshRenderer combined = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(value => value.enabled && value.sharedMesh != null);
            if (combined == null) return;
            Outfit[] slotOutfits =
            {
                GetOutfit(pending[0]), GetOutfit(pending[1]),
                GetOutfit(pending[2]), GetOutfit(pending[2]),
                GetOutfit(pending[3]), GetOutfit(pending[4]), GetOutfit(pending[4]),
            };
            var materials = new List<Material>();
            for (int slot = 0; slot < slotOutfits.Length; slot++)
            {
                GameObject prefab = slotOutfits[slot].ForSlot(slot);
                SkinnedMeshRenderer source = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
                int count = source == null || source.sharedMesh == null ? 1 : source.sharedMesh.subMeshCount;
                for (int subMesh = 0; subMesh < count; subMesh++)
                    materials.Add(slotOutfits[slot].material);
            }
            if (materials.Count == combined.sharedMesh.subMeshCount)
                combined.sharedMaterials = materials.ToArray();
            else
                Debug.LogWarning($"DDDDD 材质槽数量不一致：{materials.Count}/{combined.sharedMesh.subMeshCount}");
        }

        static void ValidateOutfit(Outfit outfit)
        {
            if (outfit == null || outfit.head == null || outfit.top == null ||
                outfit.gloveLeft == null || outfit.gloveRight == null || outfit.pants == null ||
                outfit.shoeLeft == null || outfit.shoeRight == null)
                throw new InvalidOperationException("DDDDD 七组件套装数据不完整。");
        }

        Outfit GetOutfit(int style) => style == 1 ? initial : veteran;

        static int ValidateStyle(int style)
        {
            if (style != 1 && style != 2)
                throw new ArgumentOutOfRangeException(nameof(style), "款式只能是 1 或 2。");
            return style;
        }

        void Toggle(int index)
        {
            pending[index] = pending[index] == 1 ? 2 : 1;
            status = "待应用 " + PendingCode();
        }

        string PendingCode() => string.Concat(pending.Select(value => value.ToString()));

        void OnGUI()
        {
            if (!panelVisible) return;
            const float width = 560f;
            GUILayout.BeginArea(new Rect(18f, 18f, width, 295f), GUI.skin.box);
            GUILayout.Label("DDDDD 七物理组件 / 五逻辑槽位换装（C 关闭）");
            GUILayout.Label("F1 头部  F2 上衣  F3 手套（左右）  F4 裤子  F5 鞋子（左右）");
            GUILayout.Label("1=11111  2=22222  3=22212  4=12121  Enter=应用");
            GUILayout.Space(6f);
            string[] names = { "头部", "上衣", "手套（左右）", "裤子", "鞋子（左右）" };
            GUILayout.BeginHorizontal();
            for (int index = 0; index < pending.Length; index++)
            {
                GUI.enabled = !IsBuilding;
                if (GUILayout.Button($"{names[index]}\n款式 {pending[index]}", GUILayout.Height(52f)))
                    Toggle(index);
            }
            GUILayout.EndHorizontal();
            GUI.enabled = !IsBuilding;
            if (GUILayout.Button(IsBuilding ? "处理中……" : "应用到当前角色", GUILayout.Height(38f)))
                ApplyPending();
            GUI.enabled = true;
            GUILayout.Label("当前：" + currentCode + "    待应用：" + PendingCode());
            GUILayout.Label(status);
            GUILayout.Label(GroundingSummary());
            GUILayout.EndArea();
        }

        string GroundingSummary()
        {
            if (current == null) return "贴地诊断：角色尚未生成";
            SkinnedMeshRenderer[] renderers = current.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(value => value.enabled && value.sharedMesh != null).ToArray();
            float meshBottom = renderers.Length == 0 ? float.NaN : renderers.Min(value => value.bounds.min.y);
            Animator valueAnimator = current.GetComponentInChildren<Animator>(true);
            Transform leftFoot = valueAnimator != null && valueAnimator.isHuman
                ? valueAnimator.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
            Transform rightFoot = valueAnimator != null && valueAnimator.isHuman
                ? valueAnimator.GetBoneTransform(HumanBodyBones.RightFoot) : null;
            string left = leftFoot == null ? "--" : leftFoot.position.y.ToString("F4");
            string right = rightFoot == null ? "--" : rightFoot.position.y.ToString("F4");
            string bottom = float.IsNaN(meshBottom) ? "--" : meshBottom.ToString("F4");
            return $"贴地诊断（世界Y）：网格最低={bottom}，左脚骨={left}，右脚骨={right}，地面=0.0000";
        }
    }
}
