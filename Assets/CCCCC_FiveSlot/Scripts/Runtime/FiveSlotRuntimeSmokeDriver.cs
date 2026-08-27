using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Wasteland.Wardrobe.FiveSlot
{
    /// <summary>仅在命令行带 -fiveSlotSmoke 时运行，不影响普通场景。</summary>
    public sealed class FiveSlotRuntimeSmokeDriver : MonoBehaviour
    {
        [SerializeField] FiveSlotWardrobeProcessor processor;
        [SerializeField] FiveSlotTPosePreview preview;

        public void Configure(FiveSlotWardrobeProcessor value, FiveSlotTPosePreview previewer)
        {
            processor = value;
            preview = previewer;
        }

        IEnumerator Start()
        {
            if (!Environment.GetCommandLineArgs().Contains("-fiveSlotSmoke")) yield break;
            yield return null;
            Exception error = null;
            bool completed = false;
            preview.Show("11111", report => completed = true, exception => { error = exception; completed = true; });
            while (!completed) yield return null;
            if (error != null) { Fail(error); yield break; }
            ValidateCharacter(preview.PreviewCharacter, "预览11111");
            preview.Clear();

            completed = false;
            FiveSlotBuildReport appliedReport = null;
            processor.ApplyOverFrames("21212", (character, report) => { appliedReport = report; completed = true; },
                exception => { error = exception; completed = true; });
            while (!completed) yield return null;
            if (error != null) { Fail(error); yield break; }
            ValidateCharacter(processor.CurrentCharacter, "应用21212");

            completed = false;
            preview.Show("21212", report => completed = true, exception => { error = exception; completed = true; });
            while (!completed) yield return null;
            if (error != null) { Fail(error); yield break; }
            ValidateCharacter(preview.PreviewCharacter, "缓存预览21212");
            WriteResult("# 五槽位场景运行时烟雾测试\n\n- 结果：PASS\n- 预览 11111：PASS\n- 正式应用 21212：PASS\n- 应用后缓存预览 21212：PASS\n- 预览与应用：同一 FiveSlotRuntimeAssembler\n- " + appliedReport + "\n");
            Debug.Log("FIVE_SLOT_PLAYMODE_SMOKE_PASS");
            ExitEditor(0);
        }

        static void ValidateCharacter(GameObject root, string label)
        {
            if (root == null) throw new InvalidOperationException(label + " 没有角色。");
            var enabled = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(value => value.enabled && value.sharedMesh != null).ToArray();
            if (enabled.Length != 1) throw new InvalidOperationException(label + " 启用网格不是 1。");
            if (enabled[0].bones.Length != 65 || enabled[0].sharedMesh.bindposes.Length != 65)
                throw new InvalidOperationException(label + " 骨骼/BindPose 不是 65/65。");
        }

        static void WriteResult(string text)
        {
            string[] args = Environment.GetCommandLineArgs();
            int outputIndex = Array.IndexOf(args, "-fiveSlotSmokeOutput");
            string path = outputIndex >= 0 && outputIndex + 1 < args.Length
                ? args[outputIndex + 1]
                : Path.Combine(Application.persistentDataPath, "五槽位场景运行时烟雾测试.md");
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, text);
        }

        static void Fail(Exception exception)
        {
            WriteResult("# 五槽位场景运行时烟雾测试\n\n- 结果：FAIL\n\n```text\n" + exception + "\n```\n");
            Debug.LogException(exception);
            ExitEditor(1);
        }

        static void ExitEditor(int code)
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(code);
#else
            Application.Quit(code);
#endif
        }
    }
}
