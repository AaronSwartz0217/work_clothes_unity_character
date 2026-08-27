using System;
using UnityEngine;

namespace Wasteland.Wardrobe.FiveSlot
{
    /// <summary>预览与正式应用共享 FiveSlotWardrobeProcessor，因此不会再出现“预览能接、应用裂开”。</summary>
    [AddComponentMenu("Wasteland Wardrobe/Five Slot T-Pose Preview")]
    public sealed class FiveSlotTPosePreview : MonoBehaviour
    {
        [SerializeField] FiveSlotWardrobeProcessor processor;
        [SerializeField] Transform previewRoot;
        GameObject previewCharacter;
        string queuedCombination;

        public GameObject PreviewCharacter => previewCharacter;

        public void Configure(FiveSlotWardrobeProcessor value, Transform root)
        {
            processor = value;
            previewRoot = root;
        }

        public void Show(string combination, Action<FiveSlotBuildReport> completed, Action<Exception> failed)
        {
            if (processor == null) { failed?.Invoke(new InvalidOperationException("预览缺少五槽位处理器。")); return; }
            if (processor.IsProcessing) { queuedCombination = combination; return; }
            processor.BuildPreviewOverFrames(combination, (result, report) =>
            {
                Clear();
                previewCharacter = result;
                previewCharacter.name = "五槽位T姿势预览_" + combination;
                previewCharacter.transform.SetParent(previewRoot, false);
                previewCharacter.transform.localPosition = Vector3.zero;
                previewCharacter.transform.localRotation = Quaternion.identity;
                previewCharacter.transform.localScale = Vector3.one;
                foreach (var controller in previewCharacter.GetComponentsInChildren<CharacterController>(true)) controller.enabled = false;
                var animator = previewCharacter.GetComponentInChildren<Animator>(true);
                if (animator != null)
                {
                    animator.Rebind();
                    animator.Update(0f);
                    animator.enabled = false;
                }
                previewCharacter.SetActive(true);
                completed?.Invoke(report);
                RunQueuedIfNeeded(completed, failed);
            }, exception =>
            {
                failed?.Invoke(exception);
                RunQueuedIfNeeded(completed, failed);
            });
        }

        void RunQueuedIfNeeded(Action<FiveSlotBuildReport> completed, Action<Exception> failed)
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
