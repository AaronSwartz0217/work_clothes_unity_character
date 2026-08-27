using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Wasteland.Wardrobe
{
    [Serializable]
    public sealed class 完整服装方案
    {
        public GameObject 上;
        public GameObject 中;
        public GameObject 下;
        public GameObject 完整人物Prefab;
    }

    /// <summary>
    /// 解耦的运行时服装处理工具：接收主体骨架与上/中/下三个部件，返回一个新的场景角色。
    /// 选择阶段不会调用；只有界面确认“应用”时才执行。
    /// </summary>
    [AddComponentMenu("Wasteland Wardrobe/服装处理")]
    public sealed class 服装处理 : MonoBehaviour
    {
        [Header("主体与输出")]
        [SerializeField] GameObject 主体骨架Prefab;
        [SerializeField] Transform 输出父节点;
        [SerializeField] GameObject 当前角色;
        [SerializeField] 完整服装方案[] 已烘焙方案 = Array.Empty<完整服装方案>();

        public GameObject CurrentCharacter => 当前角色;
        public bool IsProcessing { get; private set; }
        public event Action<GameObject> CharacterReplaced;

        public void ApplyOverFrames(GameObject top, GameObject middle, GameObject bottom,
            Action<GameObject> completed, Action<Exception> failed)
        {
            if (IsProcessing) return;
            StartCoroutine(ApplyRoutine(top, middle, bottom, completed, failed));
        }

        IEnumerator ApplyRoutine(GameObject top, GameObject middle, GameObject bottom,
            Action<GameObject> completed, Action<Exception> failed)
        {
            IsProcessing = true;
            GameObject next = null;
            string runtimeReport = null;
            Exception error = null;
            var templateAnimator = 当前角色 == null ? null : 当前角色.GetComponentInChildren<Animator>(true);
            IEnumerator build = null;
            try
            {
                build = RuntimeWardrobeAssembler.BuildOverFrames(主体骨架Prefab, top, middle, bottom,
                    templateAnimator == null ? null : templateAnimator.runtimeAnimatorController,
                    (result, report) => { next = result; runtimeReport = report; });
            }
            catch (Exception exception) { error = exception; }

            while (error == null && build != null)
            {
                bool more = false;
                try { more = build.MoveNext(); }
                catch (Exception exception) { error = exception; }
                if (!more || error != null) break;
                yield return build.Current;
            }

            if (error == null && next != null)
            {
                try
                {
                    RuntimeWardrobeAssembler.MatchVisualHeight(next, 当前角色);
                    next.transform.SetParent(输出父节点, false);
                    Debug.Log(runtimeReport, next);
                    next.name = "当前换装角色";
                    next.transform.localPosition = Vector3.zero;
                    next.transform.localRotation = Quaternion.identity;
                    next.transform.localScale = Vector3.one;
                    DisableOptionalBehaviours(next, "SimpleWASDController");
                    foreach (var c in next.GetComponentsInChildren<CharacterController>(true)) c.enabled = false;
                    next.SetActive(true);
                    GameObject previous = 当前角色;
                    if (previous != null) previous.SetActive(false);
                    当前角色 = next; next = null;
                    if (previous != null) SafeDestroy(previous);
                    NotifyCharacterVisualChanged();
                    CharacterReplaced?.Invoke(当前角色);
                }
                catch (Exception exception) { error = exception; }
            }
            else if (error == null) error = new InvalidOperationException("分帧换装没有生成角色。");

            if (next != null) SafeDestroy(next);
            IsProcessing = false;
            if (error != null) failed?.Invoke(error); else completed?.Invoke(当前角色);
        }

        public bool 可应用(GameObject 上, GameObject 中, GameObject 下) =>
            主体骨架Prefab != null && 上 != null && 中 != null && 下 != null;

        public void 配置(GameObject basePrefab, Transform outputParent, GameObject initialCharacter,
            完整服装方案[] bakedVariants)
        {
            主体骨架Prefab = basePrefab;
            输出父节点 = outputParent;
            当前角色 = initialCharacter;
            已烘焙方案 = bakedVariants ?? Array.Empty<完整服装方案>();
        }

        /// <summary>接收三个服装部件，构建完成后返回一个新人物并替换旧人物。</summary>
        public GameObject 应用(GameObject 上, GameObject 中, GameObject 下)
        {
            if (上 == null || 中 == null || 下 == null) throw new ArgumentNullException("服装处理：上、中、下部件必须全部指定。");
            GameObject next = null;
            try
            {
                var templateAnimator = 当前角色 == null ? null : 当前角色.GetComponentInChildren<Animator>(true);
                next = RuntimeWardrobeAssembler.Build(主体骨架Prefab, 上, 中, 下,
                    templateAnimator == null ? null : templateAnimator.runtimeAnimatorController, out string runtimeReport);
                RuntimeWardrobeAssembler.MatchVisualHeight(next, 当前角色);
                next.transform.SetParent(输出父节点, false);
                Debug.Log(runtimeReport, next);
                next.name = "当前换装角色";
                next.transform.localPosition = Vector3.zero;
                next.transform.localRotation = Quaternion.identity;
                next.transform.localScale = Vector3.one;
                next.SetActive(false);

                // Movement/collision live on the stable PlayerRoot. The complete Human prefab is
                // used here only for its authoritative skeleton, Avatar, Animator and attachments.
                DisableOptionalBehaviours(next, "SimpleWASDController");
                foreach (var duplicateController in next.GetComponentsInChildren<CharacterController>(true))
                    duplicateController.enabled = false;

                var animator = next.GetComponentInChildren<Animator>(true) ?? next.AddComponent<Animator>();
                if (animator.avatar == null)
                {
                    var sourceAnimator = 主体骨架Prefab.GetComponentInChildren<Animator>(true);
                    if (sourceAnimator != null) animator.avatar = sourceAnimator.avatar;
                }

                next.SetActive(true);
                GameObject previous = 当前角色;
                if (previous != null) previous.SetActive(false);
                当前角色 = next;
                next = null;
                if (previous != null) SafeDestroy(previous);
                NotifyCharacterVisualChanged();
                CharacterReplaced?.Invoke(当前角色);
                return 当前角色;
            }
            catch
            {
                if (next != null) SafeDestroy(next);
                throw;
            }
        }

        static void SafeDestroy(UnityEngine.Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value); else DestroyImmediate(value);
        }

        static void DisableOptionalBehaviours(GameObject root, string typeName)
        {
            foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour != null && string.Equals(behaviour.GetType().Name, typeName, StringComparison.Ordinal)) behaviour.enabled = false;
        }

        void NotifyCharacterVisualChanged()
        {
            if (输出父节点 == null) return;
            // Notify once along the parent chain. Calling SendMessage once per component
            // caused the same receiver to refresh repeatedly in projects with many scripts.
            输出父节点.SendMessageUpwards("RefreshCharacterVisual", SendMessageOptions.DontRequireReceiver);
        }
    }
}
