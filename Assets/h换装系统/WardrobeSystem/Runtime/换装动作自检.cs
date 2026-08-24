using UnityEngine;

namespace Wasteland.Wardrobe
{
    [AddComponentMenu("Wasteland Wardrobe/换装动作自检")]
    public sealed class 换装动作自检 : MonoBehaviour
    {
        [SerializeField] 服装处理 处理器;

        public void 配置(服装处理 processor) => 处理器 = processor;

        void Start()
        {
            if (处理器 == null) { Debug.LogError("换装动作自检：缺少服装处理器。", this); return; }
            处理器.CharacterReplaced += Validate;
            Validate(处理器.CurrentCharacter);
        }

        void OnDestroy()
        {
            if (处理器 != null) 处理器.CharacterReplaced -= Validate;
        }

        static void Validate(GameObject character)
        {
            if (character == null) { Debug.LogError("换装动作自检：当前角色为空。"); return; }
            var animator = character.GetComponentInChildren<Animator>(true);
            if (animator == null) { Debug.LogError("换装动作自检：角色没有 Animator。", character); return; }
            if (animator.avatar == null) { Debug.LogError("换装动作自检：Animator 没有 Avatar。", animator); return; }
            if (!animator.avatar.isValid) { Debug.LogError("换装动作自检：Avatar 无效。", animator); return; }
            if (animator.runtimeAnimatorController == null)
            { Debug.LogError("换装动作自检：缺少 Runtime Animator Controller，动作无法播放。", animator); return; }
            var renderer = character.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (renderer == null || renderer.bones == null || renderer.bones.Length == 0)
            { Debug.LogError("换装动作自检：角色没有有效蒙皮骨骼。", character); return; }
            Debug.Log($"换装动作自检：PASS，角色={character.name}，Avatar={animator.avatar.name}，Controller={animator.runtimeAnimatorController.name}，骨骼={renderer.bones.Length}。", character);
        }
    }
}
