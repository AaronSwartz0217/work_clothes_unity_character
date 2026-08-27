using UnityEngine;

namespace Wasteland.Wardrobe.FiveSlot
{
    /// <summary>C 键打开的最小五槽位界面。切换只更新预览，只有“应用”才替换场景角色。</summary>
    [AddComponentMenu("Wasteland Wardrobe/Five Slot Wardrobe UI")]
    public sealed class FiveSlotWardrobeUI : MonoBehaviour
    {
        [SerializeField] FiveSlotWardrobeProcessor processor;
        [SerializeField] FiveSlotTPosePreview preview;
        [SerializeField] KeyCode toggleKey = KeyCode.C;
        [SerializeField] bool visible;
        readonly int[] selections = { 1, 1, 1, 1, 1 };
        readonly string[] labels = { "头部", "上衣", "手套", "裤子", "鞋子" };
        string status = "按 C 打开换装";

        public void Configure(FiveSlotWardrobeProcessor value, FiveSlotTPosePreview previewer)
        {
            processor = value;
            preview = previewer;
        }

        void Update()
        {
            if (!Input.GetKeyDown(toggleKey)) return;
            visible = !visible;
            if (visible) RefreshPreview(); else preview?.Clear();
        }

        void OnGUI()
        {
            if (!visible) return;
            GUILayout.BeginArea(new Rect(15f, 15f, 330f, 410f), "五槽位服装系统", GUI.skin.window);
            GUILayout.Label("组合编码：" + Combination);
            for (int index = 0; index < selections.Length; index++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(labels[index], GUILayout.Width(70f));
                if (GUILayout.Toggle(selections[index] == 1, "第一套", GUI.skin.button)) Set(index, 1);
                if (GUILayout.Toggle(selections[index] == 2, "第二套", GUI.skin.button)) Set(index, 2);
                GUILayout.EndHorizontal();
            }
            GUILayout.Space(12f);
            GUI.enabled = processor != null && !processor.IsProcessing;
            if (GUILayout.Button("刷新同算法 T-Pose 预览", GUILayout.Height(34f))) RefreshPreview();
            if (GUILayout.Button("应用到当前场景角色", GUILayout.Height(44f))) Apply();
            GUI.enabled = true;
            GUILayout.Space(8f);
            GUILayout.Label(status);
            GUILayout.EndArea();
        }

        void Set(int slot, int value)
        {
            if (selections[slot] == value) return;
            selections[slot] = value;
            RefreshPreview();
        }

        void RefreshPreview()
        {
            if (preview == null) { status = "缺少预览器"; return; }
            status = "正在构建预览 " + Combination + "…";
            preview.Show(Combination,
                report => status = "预览完成：" + report,
                exception => status = "预览失败：" + exception.Message);
        }

        void Apply()
        {
            if (processor == null) { status = "缺少处理器"; return; }
            status = "正在分帧应用 " + Combination + "…";
            processor.ApplyOverFrames(Combination,
                (character, report) => { status = "应用完成：" + report; preview?.Clear(); },
                exception => status = "应用失败：" + exception.Message);
        }

        string Combination => string.Concat(selections[0], selections[1], selections[2], selections[3], selections[4]);
    }
}
