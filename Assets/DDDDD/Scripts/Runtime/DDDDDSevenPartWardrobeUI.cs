using System;
using UnityEngine;

namespace DDDDD.Wardrobe
{
    /// <summary>
    /// 与 CCCCC 物理实验场景一致的 C 键五槽位界面。
    /// 选择只刷新同算法 T-Pose 预览，点击应用后才替换 PlayerRoot 下的正式角色。
    /// </summary>
    [AddComponentMenu("DDDDD Wardrobe/Seven Part Wardrobe UI")]
    public sealed class DDDDDSevenPartWardrobeUI : MonoBehaviour
    {
        [SerializeField] DDDDDSevenPartWardrobeProcessor processor;
        [SerializeField] DDDDDSevenPartTPosePreview preview;
        [SerializeField] KeyCode toggleKey = KeyCode.C;
        [SerializeField] bool visible;
        [SerializeField] DDDDDCharacterGender selectedGender = DDDDDCharacterGender.Male;

        readonly int[] selections = { 1, 1, 1, 1, 1 };
        readonly string[] labels = { "头部", "上衣", "手套（左右）", "裤子", "鞋子（左右）" };
        string status = "按 C 打开换装";

        public string Combination => string.Concat(
            selections[0], selections[1], selections[2], selections[3], selections[4]);

        public void Configure(DDDDDSevenPartWardrobeProcessor value,
            DDDDDSevenPartTPosePreview previewer)
        {
            processor = value;
            preview = previewer;
            if (processor != null) selectedGender = processor.SelectedGender;
        }

        public void SetCombination(string value, bool refreshPreview = true)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 5)
                throw new ArgumentException("换装组合必须是5位代码，例如12121。", nameof(value));
            for (int index = 0; index < selections.Length; index++)
            {
                if (value[index] != '1' && value[index] != '2')
                    throw new ArgumentException("换装组合的每一位只能是1或2。", nameof(value));
                selections[index] = value[index] - '0';
            }
            if (refreshPreview) RefreshPreview();
        }

        void Update()
        {
            if (!Input.GetKeyDown(toggleKey)) return;
            visible = !visible;
            if (visible) RefreshPreview();
            else preview?.Clear();
        }

        void OnGUI()
        {
            if (!visible) return;
            if (processor != null) selectedGender = processor.SelectedGender;
            GUILayout.BeginArea(new Rect(15f, 15f, 420f, 500f),
                "DDDDD FULL 男女主五槽位服装系统", GUI.skin.window);
            GUILayout.Label("主角模板（男女资源与尺寸标准相互独立）");
            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(selectedGender == DDDDDCharacterGender.Male,
                    "男性主角", GUI.skin.button))
                SelectGender(DDDDDCharacterGender.Male);
            if (GUILayout.Toggle(selectedGender == DDDDDCharacterGender.Female,
                    processor != null && processor.FemaleProfileReady ? "女性主角" : "女性主角（待导入）",
                    GUI.skin.button))
                SelectGender(DDDDDCharacterGender.Female);
            GUILayout.EndHorizontal();
            if (processor != null)
            {
                GUILayout.Label(processor.DescribeGenderAvailability(selectedGender));
                GUILayout.Label("当前尺寸表：" + processor.AdjustmentTableName);
            }
            GUILayout.Label("组合顺序：头部－上衣－手套－裤子－鞋子");
            GUILayout.Label("当前选择：" + Combination);
            GUILayout.Label("正式角色：" + (processor == null
                ? "无处理器"
                : processor.AppliedGenderName + " / " + processor.CurrentCombination));
            GUILayout.Label("尺寸规则：" + (processor == null
                ? "无处理器"
                : processor.DescribeAdjustment(Combination, true)));

            for (int index = 0; index < selections.Length; index++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(labels[index], GUILayout.Width(105f));
                string firstName = processor == null ? "服装1" : processor.Outfit1Name;
                string secondName = processor == null ? "服装2" : processor.Outfit2Name;
                if (GUILayout.Toggle(selections[index] == 1, firstName, GUI.skin.button)) Set(index, 1);
                if (GUILayout.Toggle(selections[index] == 2, secondName, GUI.skin.button)) Set(index, 2);
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(12f);
            GUI.enabled = processor != null && !processor.IsProcessing;
            if (GUILayout.Button("刷新同算法 T-Pose 预览", GUILayout.Height(34f))) RefreshPreview();
            if (GUILayout.Button("应用到当前场景角色", GUILayout.Height(44f))) Apply();
            GUI.enabled = true;
            GUILayout.Space(8f);
            GUILayout.Label(status);
            if (processor != null)
                GUILayout.Label($"缓存：{processor.CacheCount}/{processor.CacheCapacity}\n{processor.Status}");
            GUILayout.EndArea();
        }

        void SelectGender(DDDDDCharacterGender gender)
        {
            if (selectedGender == gender || processor == null) return;
            if (!processor.TrySelectGender(gender, out string reason))
            {
                status = reason;
                return;
            }
            selectedGender = gender;
            for (int index = 0; index < selections.Length; index++) selections[index] = 1;
            status = "已选择" + processor.SelectedGenderName + "主角模板";
            RefreshPreview();
        }

        void Set(int slot, int value)
        {
            if (selections[slot] == value) return;
            selections[slot] = value;
            RefreshPreview();
        }

        void RefreshPreview()
        {
            if (preview == null)
            {
                status = "缺少预览器。";
                return;
            }
            status = "正在构建预览 " + Combination + "…";
            preview.Show(Combination,
                report => status = "预览完成：" + report,
                exception => status = "预览失败：" + exception.Message);
        }

        void Apply()
        {
            if (processor == null)
            {
                status = "缺少处理器。";
                return;
            }
            status = "正在分帧应用 " + Combination + "…";
            processor.ApplyOverFrames(Combination,
                (character, report) =>
                {
                    status = "应用完成：" + report;
                    preview?.Clear();
                },
                exception => status = "应用失败：" + exception.Message);
        }
    }
}
