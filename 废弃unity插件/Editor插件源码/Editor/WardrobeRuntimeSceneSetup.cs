#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Wasteland.Wardrobe.Editor
{
    /// <summary>把六个准备好的部件接入运行时服装处理、T-Pose预览和C键界面。</summary>
    public static class WardrobeRuntimeSceneSetup
    {
        const string ScenePath = "Assets/h换装系统/脚本流程/场景/换装测试场景.unity";
        const string PartRoot = "Assets/h换装系统/脚本流程/六个模型/";
        const string HumanModelPath = "Assets/BONE/Human.prefab";
        const string Marker = "Assets/h换装系统/脚本流程/配置运行时换装场景.txt";

        [MenuItem("Tools/Wasteland Wardrobe/脚本流程/4 配置C键T姿势换装界面")]
        public static void ConfigureScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请先退出 Play Mode，再配置换装场景。");
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            var sceneRoots = scene.GetRootGameObjects();
            var oldSystems = sceneRoots.FirstOrDefault(x => x.name == "服装系统");
            if (oldSystems != null) UnityEngine.Object.DestroyImmediate(oldSystems);
            foreach (var oldPlayer in scene.GetRootGameObjects().Where(x => x.name == "PlayerRoot_Human").ToArray())
                UnityEngine.Object.DestroyImmediate(oldPlayer);

            GameObject oldCurrent = scene.GetRootGameObjects()
                .SelectMany(x => x.GetComponentsInChildren<Transform>(true))
                .Select(x => x.gameObject)
                .FirstOrDefault(x => x.name == "CurrentWardrobeCharacter" || x.name == "当前换装角色");
            if (oldCurrent != null) UnityEngine.Object.DestroyImmediate(oldCurrent);

            var systems = new GameObject("服装系统");
            SceneManager.MoveGameObjectToScene(systems, scene);
            var playerRoot = new GameObject("PlayerRoot_Human");
            SceneManager.MoveGameObjectToScene(playerRoot, scene);
            var displayRoot = new GameObject("正式角色输出");
            displayRoot.transform.SetParent(playerRoot.transform, false);
            GameObject humanModel = AssetDatabase.LoadAssetAtPath<GameObject>(HumanModelPath) ??
                throw new FileNotFoundException("找不到初始 Human 模型", HumanModelPath);
            var current = PrefabUtility.InstantiatePrefab(humanModel, scene) as GameObject;
            if (current == null) throw new InvalidOperationException("无法实例化初始 Human。");
            current.name = "当前换装角色";
            current.transform.SetParent(displayRoot.transform, false);
            current.transform.localPosition = Vector3.zero;
            current.transform.localRotation = Quaternion.identity;
            current.transform.localScale = Vector3.one;

            var sourceCapsule = current.GetComponent<CharacterController>();
            var capsule = playerRoot.AddComponent<CharacterController>();
            if (sourceCapsule != null)
            {
                capsule.center = sourceCapsule.center;
                capsule.height = sourceCapsule.height;
                capsule.radius = sourceCapsule.radius;
                capsule.slopeLimit = sourceCapsule.slopeLimit;
                capsule.stepOffset = sourceCapsule.stepOffset;
                capsule.skinWidth = sourceCapsule.skinWidth;
                capsule.minMoveDistance = sourceCapsule.minMoveDistance;
                sourceCapsule.enabled = false;
            }
            else
            {
                capsule.center = new Vector3(0f, .9f, 0f);
                capsule.height = 1.8f;
                capsule.radius = .3f;
            }
            var duplicateMovement = current.GetComponent<SimpleWASDController>();
            if (duplicateMovement != null) duplicateMovement.enabled = false;
            var movement = playerRoot.AddComponent<SimpleWASDController>();
            var previewRoot = new GameObject("T姿势预览台");
            previewRoot.transform.SetParent(playerRoot.transform, false);

            var processor = systems.AddComponent<服装处理>();
            var previewer = systems.AddComponent<T姿势服装预览>();
            var ui = systems.AddComponent<简单换装界面>();
            var animationCheck = systems.AddComponent<换装动作自检>();

            WardrobeBatchScript.PrepareSixModels();
            GameObject humanTop = LoadPart("人上");
            GameObject humanMiddle = LoadPart("人中");
            GameObject humanBottom = LoadPart("人下");
            GameObject veteranTop = LoadPart("久经沙场上");
            GameObject veteranMiddle = LoadPart("久经沙场中");
            GameObject veteranBottom = LoadPart("久经沙场下");

            var baked = WardrobeCombinationBaker.BakeAll();
            var plans = baked.Select(x => new 完整服装方案
            {
                上 = x.headVeteran ? veteranTop : humanTop,
                中 = x.middleVeteran ? veteranMiddle : humanMiddle,
                下 = x.lowerVeteran ? veteranBottom : humanBottom,
                完整人物Prefab = x.prefab
            }).ToArray();

            processor.配置(humanTop, displayRoot.transform, current, plans);
            previewer.配置(previewRoot.transform, processor);
            animationCheck.配置(processor);
            ui.配置(processor, previewer,
                Options(("人物头部", humanTop), ("久经沙场头部", veteranTop)),
                Options(("人物上衣", humanMiddle), ("久经沙场上衣", veteranMiddle)),
                Options(("人物下装", humanBottom), ("久经沙场下装", veteranBottom)));

            var camera = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<Camera>(true)).FirstOrDefault();
            if (camera != null)
            {
                var follow = camera.GetComponent<TopDownCameraFollow>() ?? camera.gameObject.AddComponent<TopDownCameraFollow>();
                follow.SetTarget(playerRoot.transform);
                follow.SetViewOffset(new Vector3(0f, 2f, -3.5f));
                EditorUtility.SetDirty(follow);
            }

            EditorUtility.SetDirty(processor);
            EditorUtility.SetDirty(previewer);
            EditorUtility.SetDirty(ui);
            EditorUtility.SetDirty(animationCheck);
            EditorUtility.SetDirty(movement);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new IOException("保存换装场景失败：" + ScenePath);
            Selection.activeGameObject = systems;
            Debug.Log("运行时换装场景配置完成：C键界面、T-Pose预览、应用时生成角色。", systems);
        }

        static GameObject LoadPart(string name)
        {
            string path = PartRoot + name + ".prefab";
            return AssetDatabase.LoadAssetAtPath<GameObject>(path) ??
                   throw new FileNotFoundException("找不到换装部件", path);
        }

        static 服装选项[] Options(params (string name, GameObject prefab)[] values) =>
            values.Select(x => new 服装选项 { 名称 = x.name, Prefab = x.prefab }).ToArray();

        [InitializeOnLoadMethod]
        static void Initialize() => EditorApplication.delayCall += AutoRun;

        [UnityEditor.Callbacks.DidReloadScripts]
        static void Reloaded() => EditorApplication.delayCall += AutoRun;

        static void AutoRun()
        {
            string markerPath = Path.Combine(Directory.GetCurrentDirectory(), Marker);
            if (!File.Exists(markerPath)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.delayCall += AutoRun;
                return;
            }
            AssetDatabase.DeleteAsset(Marker);
            try { ConfigureScene(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }
    }
}
#endif
