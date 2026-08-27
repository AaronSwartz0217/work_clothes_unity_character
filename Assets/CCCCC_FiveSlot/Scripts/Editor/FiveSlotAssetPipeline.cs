#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Wasteland.Wardrobe.FiveSlot;

namespace Wasteland.Wardrobe.FiveSlot.Editor
{
    public static class FiveSlotAssetPipeline
    {
        const string Root = "Assets/CCCCC_FiveSlot";
        const string SourceRoot = Root + "/SourceModels";
        const string PartRoot = Root + "/Parts";
        const string DataRoot = Root + "/Data";
        const string SceneRoot = Root + "/Scenes";
        const string TestScenePath = SceneRoot + "/五槽位换装测试.unity";
        const string CatalogPath = DataRoot + "/五槽位标准搭配.asset";
        const string Marker = Root + "/RunPipeline.once";
        const string ControlsMarker = Root + "/InstallPlayerControls.once";
        const string ControlsValidationMarker = Root + "/ValidatePlayerControls.once";
        const string SubjectPath = "Assets/CCCCC/BONE/Human.prefab";

        static readonly Dictionary<string, string> SlotLabels = new Dictionary<string, string>
        {
            { "H", "头部" }, { "T", "上衣" }, { "G", "手套" }, { "P", "裤子" }, { "S", "鞋子" },
        };

        [InitializeOnLoadMethod]
        static void ScheduleMarker()
        {
            EditorApplication.delayCall += TryRunMarker;
        }

        static void TryRunMarker()
        {
            bool runPipeline = File.Exists(Absolute(Marker));
            bool installControls = File.Exists(Absolute(ControlsMarker));
            bool validateControls = File.Exists(Absolute(ControlsValidationMarker));
            if (!runPipeline && !installControls && !validateControls) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += TryRunMarker;
                return;
            }

            if (installControls)
            {
                File.Delete(Absolute(ControlsMarker));
                AssetDatabase.Refresh();
                try
                {
                    InstallPlayerControlsInTestScene();
                }
                catch (Exception exception)
                {
                    File.WriteAllText(
                        Absolute(Root + "/Validation/相机与移动安装问题_自动生成.txt"),
                        exception.ToString());
                    AssetDatabase.Refresh();
                    Debug.LogException(exception);
                }
            }

            if (validateControls)
            {
                File.Delete(Absolute(ControlsValidationMarker));
                AssetDatabase.Refresh();
                try
                {
                    ValidatePlayerControlsAndWardrobe();
                }
                catch (Exception exception)
                {
                    File.WriteAllText(
                        Absolute(Root + "/Validation/相机移动与换装回归问题_自动生成.txt"),
                        exception.ToString());
                    AssetDatabase.Refresh();
                    Debug.LogException(exception);
                }
            }

            if (!runPipeline) return;
            File.Delete(Absolute(Marker));
            AssetDatabase.Refresh();
            try
            {
                PrepareAssets();
                FiveSlotCombinationTest.RunAll32();
                Debug.Log("FIVE_SLOT_PIPELINE_PASS");
            }
            catch (Exception exception)
            {
                File.WriteAllText(Absolute(Root + "/Validation/五槽位问题记录_自动生成.txt"), exception.ToString());
                AssetDatabase.Refresh();
                Debug.LogException(exception);
            }
        }

        [MenuItem("Tools/服装系统/五槽位/1 准备十个部件与测试场景")]
        public static void PrepareAssets()
        {
            EnsureFolder(PartRoot);
            EnsureFolder(DataRoot);
            EnsureFolder(SceneRoot);
            EnsureFolder(Root + "/Validation");

            Material humanMaterial = MaterialFromPrefab("Assets/CCCCC/Parts/人/Prefabs/人上.prefab");
            Material veteranMaterial = MaterialFromPrefab("Assets/CCCCC/Parts/久经沙场/Prefabs/久经沙场中.prefab");
            foreach (string character in new[] { "人", "久经沙场" })
            {
                EnsureFolder(PartRoot + "/" + character);
                foreach (var pair in SlotLabels)
                {
                    string source = $"{SourceRoot}/{character}_{pair.Key}_{pair.Value}.fbx";
                    ConfigureImporter(source);
                    CreatePartPrefab(source, $"{PartRoot}/{character}/{character}_{pair.Key}_{pair.Value}.prefab",
                        character == "人" ? humanMaterial : veteranMaterial);
                }
            }

            var catalog = AssetDatabase.LoadAssetAtPath<FiveSlotCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<FiveSlotCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            catalog.subjectSkeletonPrefab = Load<GameObject>(SubjectPath);
            catalog.outfit1 = MakeSet("11111 第一套完整搭配", "人");
            catalog.outfit2 = MakeSet("22222 第二套完整搭配", "久经沙场");
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            CreateScene(catalog);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        [MenuItem("Tools/服装系统/五槽位/5 安装测试角色相机与移动逻辑")]
        public static void InstallPlayerControlsInTestScene()
        {
            var scene = EditorSceneManager.OpenScene(TestScenePath, OpenSceneMode.Single);
            var playerRoot = GameObject.Find("PlayerRoot");
            if (playerRoot == null)
                throw new InvalidOperationException("测试场景缺少 PlayerRoot。");
            var processor = UnityEngine.Object.FindObjectOfType<FiveSlotWardrobeProcessor>();
            if (processor == null)
                throw new InvalidOperationException("测试场景缺少 FiveSlotWardrobeProcessor。");
            var camera = Camera.main;
            if (camera == null) camera = UnityEngine.Object.FindObjectOfType<Camera>();
            ConfigurePlayerControls(playerRoot, processor.CurrentCharacter, camera);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, TestScenePath);
            File.WriteAllText(
                Absolute(Root + "/Validation/相机与移动安装问题_自动生成.txt"),
                "已解决：PlayerRoot 已安装 CharacterController、SimpleWASDController，" +
                "Main Camera 已恢复 TopDownCameraFollow。换装后会自动刷新 Animator 引用。\n");
            AssetDatabase.Refresh();
            Debug.Log("FIVE_SLOT_PLAYER_CONTROLS_INSTALLED scene=" + TestScenePath);
        }

        [MenuItem("Tools/服装系统/五槽位/6 校验相机移动并回归32种换装")]
        public static void ValidatePlayerControlsAndWardrobe()
        {
            var scene = EditorSceneManager.OpenScene(TestScenePath, OpenSceneMode.Single);
            var playerRoot = GameObject.Find("PlayerRoot");
            if (playerRoot == null) throw new InvalidOperationException("测试场景缺少 PlayerRoot。");
            var capsule = playerRoot.GetComponent<CharacterController>();
            var movement = playerRoot.GetComponent<SimpleWASDController>();
            if (capsule == null || !capsule.enabled)
                throw new InvalidOperationException("PlayerRoot 缺少启用的 CharacterController。");
            if (movement == null || !movement.enabled)
                throw new InvalidOperationException("PlayerRoot 缺少启用的 SimpleWASDController。");

            var camera = Camera.main;
            if (camera == null) throw new InvalidOperationException("场景缺少 Main Camera。");
            var follow = camera.GetComponent<TopDownCameraFollow>();
            if (follow == null || !follow.enabled)
                throw new InvalidOperationException("Main Camera 缺少启用的 TopDownCameraFollow。");
            var followData = new SerializedObject(follow);
            var target = followData.FindProperty("target");
            if (target == null || target.objectReferenceValue != playerRoot.transform)
                throw new InvalidOperationException("俯视相机没有跟随 PlayerRoot。");

            FiveSlotCombinationTest.RunAll32();
            EditorSceneManager.SaveScene(scene, TestScenePath);
            File.WriteAllText(
                Absolute(Root + "/Validation/相机移动与换装回归问题_自动生成.txt"),
                "通过：移动组件、俯视跟随目标和 32 种换装组合均已验证。\n");
            AssetDatabase.Refresh();
            Debug.Log("FIVE_SLOT_PLAYER_AND_WARDROBE_VALIDATION_PASS");
        }

        static void ConfigureImporter(string path)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) throw new InvalidOperationException("不是可导入 FBX：" + path);
            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.importAnimation = false;
            importer.isReadable = true;
            importer.weldVertices = false;
            importer.optimizeMeshPolygons = false;
            importer.optimizeMeshVertices = false;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.preserveHierarchy = true;
            importer.SaveAndReimport();
        }

        static void CreatePartPrefab(string sourcePath, string prefabPath, Material material)
        {
            GameObject model = Load<GameObject>(sourcePath);
            GameObject instance = PrefabUtility.InstantiatePrefab(model) as GameObject;
            if (instance == null) throw new InvalidOperationException("无法实例化：" + sourcePath);
            try
            {
                instance.name = Path.GetFileNameWithoutExtension(prefabPath);
                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                instance.transform.localScale = Vector3.one;
                var renderers = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(value => value.sharedMesh != null).ToArray();
                if (renderers.Length != 1)
                    throw new InvalidOperationException($"{sourcePath} 预期 1 个蒙皮网格，实际 {renderers.Length}。");
                renderers[0].enabled = true;
                renderers[0].updateWhenOffscreen = true;
                int materialCount = Mathf.Max(1, renderers[0].sharedMesh.subMeshCount);
                renderers[0].sharedMaterials = Enumerable.Repeat(material, materialCount).ToArray();
                PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        static FiveSlotOutfitSet MakeSet(string displayName, string character)
        {
            return new FiveSlotOutfitSet
            {
                displayName = displayName,
                parts = new FiveSlotParts
                {
                    head = LoadPart(character, "H", "头部"),
                    top = LoadPart(character, "T", "上衣"),
                    gloves = LoadPart(character, "G", "手套"),
                    pants = LoadPart(character, "P", "裤子"),
                    shoes = LoadPart(character, "S", "鞋子"),
                },
            };
        }

        static void CreateScene(FiveSlotCatalog catalog)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var systems = new GameObject("五槽位换装系统");
            var playerRoot = new GameObject("PlayerRoot");
            var output = new GameObject("CharacterVisual");
            output.transform.SetParent(playerRoot.transform, false);
            GameObject initial = PrefabUtility.InstantiatePrefab(catalog.subjectSkeletonPrefab) as GameObject;
            initial.name = "InitialHuman";
            initial.transform.SetParent(output.transform, false);
            initial.transform.localPosition = Vector3.zero;
            initial.transform.localRotation = Quaternion.identity;
            initial.transform.localScale = Vector3.one;

            var previewPlatform = new GameObject("FiveSlotPreviewRoot");
            previewPlatform.transform.position = new Vector3(2.3f, 0f, 0f);
            var processor = systems.AddComponent<FiveSlotWardrobeProcessor>();
            processor.Configure(catalog.subjectSkeletonPrefab, output.transform, initial, catalog.outfit1, catalog.outfit2);
            var preview = systems.AddComponent<FiveSlotTPosePreview>();
            preview.Configure(processor, previewPlatform.transform);
            var ui = systems.AddComponent<FiveSlotWardrobeUI>();
            ui.Configure(processor, preview);
            var smoke = systems.AddComponent<FiveSlotRuntimeSmokeDriver>();
            smoke.Configure(processor, preview);

            Camera camera = UnityEngine.Object.FindObjectOfType<Camera>();
            if (camera != null)
            {
                camera.transform.position = new Vector3(0f, 1.05f, -4.5f);
                camera.transform.rotation = Quaternion.Euler(5f, 0f, 0f);
            }
            ConfigurePlayerControls(playerRoot, initial, camera);
            EditorSceneManager.SaveScene(scene, TestScenePath);
        }

        static void ConfigurePlayerControls(GameObject playerRoot, GameObject visual, Camera camera)
        {
            var capsule = playerRoot.GetComponent<CharacterController>();
            if (capsule == null) capsule = playerRoot.AddComponent<CharacterController>();
            FitCapsuleToVisual(playerRoot.transform, visual, capsule);

            if (playerRoot.GetComponent<SimpleWASDController>() == null)
                playerRoot.AddComponent<SimpleWASDController>();

            if (camera == null)
            {
                var cameraObject = new GameObject("Main Camera");
                cameraObject.tag = "MainCamera";
                camera = cameraObject.AddComponent<Camera>();
                cameraObject.AddComponent<AudioListener>();
            }

            var follow = camera.GetComponent<TopDownCameraFollow>();
            if (follow == null) follow = camera.gameObject.AddComponent<TopDownCameraFollow>();
            follow.SetTarget(playerRoot.transform);
            follow.SetViewOffset(new Vector3(0f, 2f, -3f));
            EditorUtility.SetDirty(playerRoot);
            EditorUtility.SetDirty(camera.gameObject);
        }

        static void FitCapsuleToVisual(Transform playerRoot, GameObject visual, CharacterController capsule)
        {
            if (visual == null) return;
            var renderers = visual.GetComponentsInChildren<Renderer>(true)
                .Where(value => !(value is TrailRenderer)).ToArray();
            if (renderers.Length == 0) return;

            Bounds bounds = renderers[0].bounds;
            for (int index = 1; index < renderers.Length; index++)
                bounds.Encapsulate(renderers[index].bounds);

            Vector3 localCenter = playerRoot.InverseTransformPoint(bounds.center);
            Vector3 scale = playerRoot.lossyScale;
            float scaleY = Mathf.Max(Mathf.Abs(scale.y), 0.0001f);
            float scaleXZ = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z), 0.0001f);
            float height = Mathf.Max(bounds.size.y / scaleY, 0.2f);
            float radius = Mathf.Clamp(
                Mathf.Min(bounds.size.x, bounds.size.z) * 0.35f / scaleXZ,
                height * 0.08f,
                height * 0.45f);
            capsule.height = height;
            capsule.radius = radius;
            capsule.center = localCenter;
            capsule.skinWidth = Mathf.Clamp(radius * 0.1f, 0.005f, 0.08f);
            capsule.stepOffset = Mathf.Min(0.3f, height * 0.2f);
        }

        static Material MaterialFromPrefab(string path)
        {
            var prefab = Load<GameObject>(path);
            var renderer = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(value => value.sharedMaterial != null);
            if (renderer == null) throw new InvalidOperationException("基准 Prefab 缺少材质：" + path);
            return renderer.sharedMaterial;
        }

        static GameObject LoadPart(string character, string slot, string label) =>
            Load<GameObject>($"{PartRoot}/{character}/{character}_{slot}_{label}.prefab");

        static T Load<T>(string path) where T : UnityEngine.Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("缺少资源：" + path);

        static void EnsureFolder(string path)
        {
            string[] parts = path.Split('/');
            string current = parts[0];
            for (int index = 1; index < parts.Length; index++)
            {
                string next = current + "/" + parts[index];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[index]);
                current = next;
            }
        }

        static string Absolute(string assetPath) =>
            Path.Combine(Directory.GetCurrentDirectory(), assetPath.Replace('/', Path.DirectorySeparatorChar));
    }
}
#endif
