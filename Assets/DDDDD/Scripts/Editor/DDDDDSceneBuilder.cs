using System;
using System.IO;
using System.Linq;
using DDDDD.Wardrobe;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DDDDD.Wardrobe.Editor
{
    public static class DDDDDSceneBuilder
    {
        const string Root = "Assets/DDDDD";
        const string Sources = Root + "/SourceModels";
        const string SceneFolder = Root + "/Scenes";
        const string MaterialFolder = Root + "/Materials";
        const string ScenePath = SceneFolder + "/DDDDD_五对象接缝应用测试.unity";
        const string Marker = Root + "/Build.once";
        const string RunMarker = Root + "/Run.once";
        const string ManualTestMarker = Root + "/Manual12121.once";
        const string LocomotionController =
            "Assets/CCCCC_SevenSlot_Experiment/CharacterController/SimpleLocomotion.controller";

        [InitializeOnLoadMethod]
        static void InstallWatcher()
        {
            EditorApplication.update -= Watch;
            EditorApplication.update += Watch;
        }

        static void Watch()
        {
            if (File.Exists(Absolute(ManualTestMarker)) && EditorApplication.isPlaying)
            {
                AssetDatabase.DeleteAsset(ManualTestMarker);
                RunManual12121Test();
                return;
            }
            if (File.Exists(Absolute(RunMarker)) && EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false;
                return;
            }
            if (File.Exists(Absolute(RunMarker)) && !EditorApplication.isCompiling &&
                !EditorApplication.isUpdating && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                AssetDatabase.DeleteAsset(RunMarker);
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                EditorApplication.isPlaying = true;
                return;
            }
            if (!File.Exists(Absolute(Marker)) || EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;
            if (EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false;
                return;
            }
            AssetDatabase.DeleteAsset(Marker);
            Build();
        }

        [MenuItem("Tools/DDDDD/重建五对象接缝测试场景")]
        public static void Build()
        {
            Directory.CreateDirectory(Absolute(SceneFolder));
            Directory.CreateDirectory(Absolute(MaterialFolder));
            AssetDatabase.Refresh();
            CleanupOldCaptures();
            foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { Sources }))
                ConfigureImporter(AssetDatabase.GUIDToAssetPath(guid));

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject player = new GameObject("PlayerRoot_DDDDD");
            CharacterController characterController = player.AddComponent<CharacterController>();
            characterController.height = 1.5f;
            characterController.radius = 0.23f;
            characterController.center = new Vector3(0f, 0.75f, 0f);
            characterController.stepOffset = 0.3f;

            GameObject visual = new GameObject("CharacterVisual_DDDDD");
            visual.transform.SetParent(player.transform, false);
            var demo = visual.AddComponent<DDDDDFiveObjectWardrobeDemo>();
            RuntimeAnimatorController runtimeController =
                AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(LocomotionController);
            if (runtimeController == null)
                throw new InvalidOperationException("DDDDD 状态机资源不存在：" + LocomotionController);
            demo.Configure(
                Load("初始_BODY_主体"), Load("初始_GL_左手"), Load("初始_GR_右手"),
                Load("初始_SL_左鞋"), Load("初始_SR_右鞋"),
                Load("久经沙场_BODY_主体"), Load("久经沙场_GL_左手"), Load("久经沙场_GR_右手"),
                Load("久经沙场_SL_左鞋"), Load("久经沙场_SR_右鞋"),
                EnsureMaterial("初始", Root + "/Textures/初始_basecolor.jpg"),
                EnsureMaterial("久经沙场", Root + "/Textures/久经沙场_basecolor.jpg"),
                runtimeController);

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground_保留地面";
            ground.transform.position = Vector3.zero;
            ground.transform.localScale = new Vector3(3f, 1f, 3f);

            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            camera.fieldOfView = 50f;
            camera.clearFlags = CameraClearFlags.Skybox;
            var cameraFollow = cameraObject.AddComponent<DDDDDTopDownCameraFollow>();
            cameraFollow.Configure(player.transform);
            var movement = player.AddComponent<DDDDDPlayerController>();
            movement.Configure(camera.transform);

            GameObject lightObject = new GameObject("Directional Light");
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            light.transform.rotation = Quaternion.Euler(45f, -35f, 0f);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Selection.activeGameObject = player;
            Debug.Log("DDDDD_BUILD_PASS scene=" + ScenePath);
        }

        [MenuItem("Tools/DDDDD/运行时测试手动组合 12121")]
        public static void RunManual12121Test()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogError("DDDDD_MANUAL_SELECTION_TEST_FAIL 请先进入 Play Mode。");
                return;
            }
            DDDDDFiveObjectWardrobeDemo demo = UnityEngine.Object.FindObjectOfType<DDDDDFiveObjectWardrobeDemo>();
            if (demo == null)
            {
                Debug.LogError("DDDDD_MANUAL_SELECTION_TEST_FAIL 场景中没有换装组件。");
                return;
            }
            demo.Apply(1, 2, 1, 2, 1);
            Debug.Log("DDDDD_MANUAL_SELECTION_TEST_PASS code=12121");
        }

        static void CleanupOldCaptures()
        {
            string[] obsolete =
            {
                "DDDDD_11111_BODY模板.png", "DDDDD_BODY绑定模板修复.png", "DDDDD_对齐修复.png",
                "DDDDD_当前Unity.png", "DDDDD_组合1.png", "DDDDD_组合1_最终.png",
                "DDDDD_组合1_材质检测修复.png", "DDDDD_组合2_最终.png", "DDDDD_组合3_最终.png",
                "DDDDD_组合4.png", "DDDDD_组合4_最终.png", "DDDDD_首次应用.png",
            };
            foreach (string file in obsolete)
                AssetDatabase.DeleteAsset(Root + "/Validation/" + file);
        }

        static void ConfigureImporter(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) return;
            importer.globalScale = 1f;
            importer.useFileScale = true;
            bool isBody = Path.GetFileNameWithoutExtension(path)
                .IndexOf("_BODY_", StringComparison.OrdinalIgnoreCase) >= 0;
            importer.animationType = isBody
                ? ModelImporterAnimationType.Human
                : ModelImporterAnimationType.Generic;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            if (isBody) importer.humanDescription = BuildHumanDescription(path);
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

        static HumanDescription BuildHumanDescription(string path)
        {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(path) ??
                               throw new InvalidOperationException("无法读取 BODY 骨架：" + path);
            Transform[] transforms = model.GetComponentsInChildren<Transform>(true);
            var byKey = new System.Collections.Generic.Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (Transform value in transforms)
            {
                string key = BoneKey(value.name);
                if (!byKey.ContainsKey(key)) byKey.Add(key, value.name);
            }

            string[,] map =
            {
                { "Hips", "hips" }, { "Spine", "spine" }, { "Chest", "spine1" },
                { "UpperChest", "spine2" }, { "Neck", "neck" }, { "Head", "head" },
                { "LeftShoulder", "leftshoulder" }, { "LeftUpperArm", "leftarm" },
                { "LeftLowerArm", "leftforearm" }, { "LeftHand", "lefthand" },
                { "RightShoulder", "rightshoulder" }, { "RightUpperArm", "rightarm" },
                { "RightLowerArm", "rightforearm" }, { "RightHand", "righthand" },
                { "LeftUpperLeg", "leftupleg" }, { "LeftLowerLeg", "leftleg" },
                { "LeftFoot", "leftfoot" }, { "LeftToes", "lefttoebase" },
                { "RightUpperLeg", "rightupleg" }, { "RightLowerLeg", "rightleg" },
                { "RightFoot", "rightfoot" }, { "RightToes", "righttoebase" },
                { "Left Eye", "lefteye" }, { "Right Eye", "righteye" }, { "Jaw", "jaw" },
            };
            var human = new System.Collections.Generic.List<HumanBone>();
            for (int i = 0; i < map.GetLength(0); i++)
            {
                if (!byKey.TryGetValue(map[i, 1], out string boneName)) continue;
                human.Add(new HumanBone
                {
                    humanName = map[i, 0], boneName = boneName,
                    limit = new HumanLimit { useDefaultValues = true },
                });
            }

            SkeletonBone[] skeleton = transforms.Select(value => new SkeletonBone
            {
                name = value.name,
                position = value.localPosition,
                rotation = value.localRotation,
                scale = value.localScale,
            }).ToArray();
            return new HumanDescription
            {
                human = human.ToArray(), skeleton = skeleton,
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f,
                upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
                armStretch = 0.05f, legStretch = 0.05f,
                feetSpacing = 0f, hasTranslationDoF = false,
            };
        }

        static string BoneKey(string value)
        {
            int colon = value.LastIndexOf(':');
            if (colon >= 0) value = value.Substring(colon + 1);
            return new string(value.Where(char.IsLetterOrDigit)
                .Select(char.ToLowerInvariant).ToArray());
        }

        static GameObject Load(string name)
        {
            string path = Sources + "/" + name + ".fbx";
            return AssetDatabase.LoadAssetAtPath<GameObject>(path) ??
                   throw new InvalidOperationException("找不到模型：" + path);
        }

        static Material EnsureMaterial(string name, string texturePath)
        {
            string path = MaterialFolder + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
            material.color = Color.white;
            EditorUtility.SetDirty(material);
            return material;
        }

        static string Absolute(string assetPath) =>
            Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                assetPath.Replace('/', Path.DirectorySeparatorChar));
    }
}
