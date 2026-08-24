using UnityEngine;

namespace Wasteland.Wardrobe
{
    /// <summary>
    /// 轻量预览层：把三个已准备好的单部件 Prefab 在同一 T-Pose 原点重叠显示。
    /// 不调用服装处理，不重定向骨骼，也不修改正式场景角色。
    /// </summary>
    [AddComponentMenu("Wasteland Wardrobe/T姿势服装预览")]
    public sealed class T姿势服装预览 : MonoBehaviour
    {
        [SerializeField] Transform 预览根节点;
        [SerializeField] 服装处理 正式处理器;
        GameObject preview;

        public void 配置(Transform previewRoot, 服装处理 processor)
        {
            预览根节点 = previewRoot;
            正式处理器 = processor;
        }

        public void 显示(GameObject 上, GameObject 中, GameObject 下)
        {
            清除();
            if (预览根节点 == null || 上 == null || 中 == null || 下 == null) return;
            if (正式处理器 != null && 正式处理器.CurrentCharacter != null)
                正式处理器.CurrentCharacter.SetActive(false);
            preview = new GameObject("T姿势服装预览");
            preview.transform.SetParent(预览根节点, false);
            Add(上, "预览_上");
            Add(中, "预览_中");
            Add(下, "预览_下");
        }

        public void 清除()
        {
            if (preview != null) SafeDestroy(preview);
            preview = null;
            if (正式处理器 != null && 正式处理器.CurrentCharacter != null)
                正式处理器.CurrentCharacter.SetActive(true);
        }

        void Add(GameObject source, string objectName)
        {
            var item = Instantiate(source, preview.transform);
            item.name = objectName;
            item.transform.localPosition = Vector3.zero;
            item.transform.localRotation = Quaternion.identity;
            item.transform.localScale = Vector3.one;
            foreach (var animator in item.GetComponentsInChildren<Animator>(true))
            {
                animator.enabled = false;
                animator.Rebind();
                animator.Update(0f);
            }
        }

        void OnDisable() => 清除();

        static void SafeDestroy(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value); else DestroyImmediate(value);
        }
    }
}
