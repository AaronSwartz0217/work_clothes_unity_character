using System;
using UnityEngine;

namespace Wasteland.Wardrobe
{
    [Serializable]
    public sealed class 服装选项
    {
        public string 名称;
        public GameObject Prefab;
    }

    /// <summary>C 键开关界面。切换选项只修改待应用状态，点击应用才调用服装处理。</summary>
    [AddComponentMenu("Wasteland Wardrobe/简单换装界面")]
    public sealed class 简单换装界面 : MonoBehaviour
    {
        [SerializeField] 服装处理 处理器;
        [SerializeField] T姿势服装预览 预览器;
        [SerializeField] 服装选项[] 上部选项 = Array.Empty<服装选项>();
        [SerializeField] 服装选项[] 中部选项 = Array.Empty<服装选项>();
        [SerializeField] 服装选项[] 下部选项 = Array.Empty<服装选项>();
        [SerializeField] KeyCode 开关键 = KeyCode.C;
        [SerializeField] bool 启动时显示;

        bool visible;
        int pendingTop;
        int pendingMiddle;
        int pendingBottom;
        string status = "选择服装后点击应用";

        public void 配置(服装处理 processor, T姿势服装预览 previewer,
            服装选项[] top, 服装选项[] middle, 服装选项[] bottom)
        {
            处理器 = processor;
            预览器 = previewer;
            上部选项 = top ?? Array.Empty<服装选项>();
            中部选项 = middle ?? Array.Empty<服装选项>();
            下部选项 = bottom ?? Array.Empty<服装选项>();
        }

        void Awake() => visible = 启动时显示;

        void Update()
        {
            if (Input.GetKeyDown(开关键))
            {
                visible = !visible;
                if (visible) RefreshPreview(); else 预览器?.清除();
            }
            if (visible && Input.GetKeyDown(KeyCode.F1)) { pendingTop = Next(上部选项, pendingTop); RefreshPreview(); }
            if (visible && Input.GetKeyDown(KeyCode.F2)) { pendingMiddle = Next(中部选项, pendingMiddle); RefreshPreview(); }
            if (visible && Input.GetKeyDown(KeyCode.F3)) { pendingBottom = Next(下部选项, pendingBottom); RefreshPreview(); }
            if (visible && Input.GetKeyDown(KeyCode.Return)) ApplyPending();
        }

        void OnGUI()
        {
            if (!visible) return;
            float width = Mathf.Min(420f, Screen.width - 30f);
            GUILayout.BeginArea(new Rect(15f, 15f, width, Screen.height - 30f), "服装处理", GUI.skin.window);
            GUILayout.Label("C：关闭界面");
            GUILayout.Label("Enter：应用当前搭配");
            GUILayout.Label("F1/F2/F3：切换头部/上衣/下装");
            GUILayout.Space(8f);
            int oldTop = pendingTop, oldMiddle = pendingMiddle, oldBottom = pendingBottom;
            pendingTop = DrawOptions("上部/头部", 上部选项, pendingTop);
            pendingMiddle = DrawOptions("中部/上衣", 中部选项, pendingMiddle);
            pendingBottom = DrawOptions("下部/裤装", 下部选项, pendingBottom);
            if (oldTop != pendingTop || oldMiddle != pendingMiddle || oldBottom != pendingBottom)
                RefreshPreview();
            GUILayout.Space(12f);
            bool complete = TryGet(上部选项, pendingTop, out var selectedTop) &&
                            TryGet(中部选项, pendingMiddle, out var selectedMiddle) &&
                            TryGet(下部选项, pendingBottom, out var selectedBottom) &&
                            处理器 != null && 处理器.可应用(selectedTop, selectedMiddle, selectedBottom);
            GUI.backgroundColor = complete ? new Color(.35f, .8f, .45f) : new Color(.6f, .25f, .25f);
            using (new GUIEnabledScope(complete))
                if (GUILayout.Button(complete ? "应用插件验证成品" : "此组合未通过插件验证", GUILayout.Height(42f))) ApplyPending();
            GUI.backgroundColor = Color.white;
            if (!complete) GUILayout.Label("输入数据不完整，无法执行运行时完整处理。");
            GUILayout.Label(status);
            GUILayout.EndArea();
        }

        static int DrawOptions(string title, 服装选项[] options, int selected)
        {
            GUILayout.Label(title);
            if (options == null || options.Length == 0)
            {
                GUILayout.Label("没有可用数据");
                return 0;
            }
            string[] labels = new string[options.Length];
            for (int i = 0; i < options.Length; i++) labels[i] = string.IsNullOrWhiteSpace(options[i]?.名称) ? $"选项 {i + 1}" : options[i].名称;
            return GUILayout.SelectionGrid(Mathf.Clamp(selected, 0, options.Length - 1), labels, 2);
        }

        void ApplyPending()
        {
            if (处理器 == null) { status = "失败：没有服装处理器"; return; }
            if (处理器.IsProcessing) { status = "正在分帧处理，请稍候……"; return; }
            if (!TryGet(上部选项, pendingTop, out var top) ||
                !TryGet(中部选项, pendingMiddle, out var middle) ||
                !TryGet(下部选项, pendingBottom, out var bottom))
            { status = "失败：上、中、下数据不完整"; return; }
            status = "正在分帧处理服装……";
            预览器?.清除();
            处理器.ApplyOverFrames(top, middle, bottom,
                result => { status = "已生成并替换：" + result.name; visible = false; },
                exception => { status = "应用失败：" + exception.Message; Debug.LogException(exception, this); });
        }

        void RefreshPreview()
        {
            if (预览器 == null) return;
            if (TryGet(上部选项, pendingTop, out var top) &&
                TryGet(中部选项, pendingMiddle, out var middle) &&
                TryGet(下部选项, pendingBottom, out var bottom))
                预览器.显示(top, middle, bottom);
        }

        static bool TryGet(服装选项[] values, int index, out GameObject prefab)
        {
            prefab = null;
            if (values == null || values.Length == 0) return false;
            index = Mathf.Clamp(index, 0, values.Length - 1);
            prefab = values[index]?.Prefab;
            return prefab != null;
        }

        static int Next(服装选项[] values, int current) => values == null || values.Length == 0 ? 0 : (current + 1) % values.Length;

        readonly struct GUIEnabledScope : IDisposable
        {
            readonly bool previous;
            public GUIEnabledScope(bool enabled) { previous = GUI.enabled; GUI.enabled = enabled; }
            public void Dispose() => GUI.enabled = previous;
        }
    }
}
