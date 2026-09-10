using System;
using System.Collections;
using UnityEngine;

namespace DDDDD.Wardrobe
{
    /// <summary>预览和正式应用共享同一个 DDDDD 处理器与组装核心。</summary>
    [AddComponentMenu("DDDDD Wardrobe/Seven Part T-Pose Preview")]
    public sealed class DDDDDSevenPartTPosePreview : MonoBehaviour
    {
        [SerializeField] DDDDDSevenPartWardrobeProcessor processor;
        [SerializeField] Transform previewRoot;
        GameObject previewCharacter;
        string queuedCombination;
        bool waitingForProcessor;

        public GameObject PreviewCharacter => previewCharacter;

        public void Configure(DDDDDSevenPartWardrobeProcessor value, Transform root)
        {
            processor = value;
            previewRoot = root;
        }

        public void Show(string combination, Action<DDDDDSevenPartBuildReport> completed,
            Action<Exception> failed)
        {
            if (processor == null)
            {
                failed?.Invoke(new InvalidOperationException("预览缺少 DDDDD 七组件处理器。"));
                return;
            }
            if (processor.IsProcessing)
            {
                queuedCombination = combination;
                if (!waitingForProcessor) StartCoroutine(WaitAndRunQueued(completed, failed));
                return;
            }
            processor.BuildPreviewOverFrames(combination, (result, report) =>
            {
                Clear();
                previewCharacter = result;
                previewCharacter.name = "DDDDD_T姿势预览_" + combination;
                previewCharacter.transform.SetParent(previewRoot, false);
                previewCharacter.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                previewCharacter.transform.localScale = Vector3.one;
                foreach (CharacterController controller in
                         previewCharacter.GetComponentsInChildren<CharacterController>(true))
                    controller.enabled = false;
                Animator animator = previewCharacter.GetComponentInChildren<Animator>(true);
                if (animator != null)
                {
                    animator.Rebind();
                    animator.Update(0f);
                    animator.enabled = false;
                }
                previewCharacter.SetActive(true);
                completed?.Invoke(report);
            }, exception =>
            {
                failed?.Invoke(exception);
            });
        }

        IEnumerator WaitAndRunQueued(Action<DDDDDSevenPartBuildReport> completed,
            Action<Exception> failed)
        {
            waitingForProcessor = true;
            while (processor != null && processor.IsProcessing) yield return null;
            waitingForProcessor = false;
            RunQueued(completed, failed);
        }

        void RunQueued(Action<DDDDDSevenPartBuildReport> completed, Action<Exception> failed)
        {
            if (string.IsNullOrEmpty(queuedCombination)) return;
            string value = queuedCombination;
            queuedCombination = null;
            Show(value, completed, failed);
        }

        public void Clear()
        {
            if (previewCharacter == null) return;
            if (Application.isPlaying) Destroy(previewCharacter); else DestroyImmediate(previewCharacter);
            previewCharacter = null;
        }

        void OnDestroy() => Clear();
    }
}
